using Ecommerce_Backend.Application.DTOs.Bidding;
using Ecommerce_Backend.Domain.Constants;
using Ecommerce_Backend.Application.Repositories.Interfaces.Bidding;
using Ecommerce_Backend.Application.Repositories.Interfaces.Product;
using Ecommerce_Backend.Application.Services.Interfaces.Bidding;
using Ecommerce_Backend.Application.Services.Interfaces.Category;
using Ecommerce_Backend.Domain.Entities.Bidding;
using Ecommerce_Backend.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using System.Security.Cryptography;
using System.Text.Json;

namespace Ecommerce_Backend.Application.Services.Implementations.Bidding;

public sealed partial class BiddingRequestService(
    IBiddingRequestRepository repository,
    IBiddingSettingsService settings,
    ICategoryEligibilityService categories,
    IProductRepository products,
    ICategoryService publicCategories,
    TimeProvider clock,
    ApplicationDbContext db,
    IProductCheckoutInventory inventory,
    IConfiguration configuration,
    BiddingNotificationWriter notifications) : IBiddingRequestService
{
    public Task<int?> ResolveBuyerAsync(Guid userId, CancellationToken cancellationToken) =>
        repository.FindBuyerIdAsync(userId, cancellationToken);

    public Task<BiddingRequestPage> ListAsync(int buyerId, BiddingRequestQuery query, CancellationToken cancellationToken) =>
        repository.ListAsync(buyerId, query, clock.GetUtcNow(), cancellationToken);

    public async Task<BiddingRequestResponse?> GetAsync(int buyerId, long id, CancellationToken cancellationToken)
    {
        var request = await repository.FindAsync(buyerId, id, false, cancellationToken);
        return request is null ? null : ToResponse(request, clock.GetUtcNow());
    }

    public async Task<BiddingLifecycleResponse?> GetLifecycleAsync(int buyerId, long id, CancellationToken cancellationToken)
    {
        // A short serializable read keeps the parent and count ranges consistent without an update lock.
        await using var transaction = await repository.BeginWriteAsync(cancellationToken);
        var row = await repository.FindLifecycleAsync(buyerId, id, cancellationToken);
        if (row is null)
            return null;

        var now = clock.GetUtcNow().ToUniversalTime();
        await transaction.CommitAsync(cancellationToken);
        return ToLifecycle(row, now);
    }

    public async Task<BiddingTimelineResponse?> GetTimelineAsync(int? buyerId, long id, BiddingTimelineQuery query,
        CancellationToken cancellationToken)
    {
        await using var transaction = await repository.BeginWriteAsync(cancellationToken);
        var header = await repository.FindTimelineForUpdateAsync(buyerId, id, cancellationToken);
        if (header is null)
            return null;

        var now = clock.GetUtcNow().ToUniversalTime();
        var (status, openedAt, closedAt, upcoming) = TimelineMilestones(header.Request, header.AwardWindowMinutes, now);
        var (events, count) = await repository.ListTimelineEventsAsync(id, query, now, openedAt, closedAt, cancellationToken);
        var orderIds = events.Any(row => row.EventType == (int)BiddingTimelineEventType.AwardConfirmed)
            ? await db.BiddingOrderLinks.Where(link => db.BiddingAwards.Any(award =>
                    award.BiddingRequestId == id && award.Id == link.BiddingAwardId))
                .OrderBy(link => link.SupplierId).Select(link => link.OrderId).ToArrayAsync(cancellationToken)
            : null;
        await transaction.CommitAsync(cancellationToken);
        return new(id, status, now, events.Select(ToTimelineEvent).Select(row => row.EventType == BiddingTimelineEventType.AwardConfirmed
                ? row with { GeneratedOrderIds = orderIds } : row).ToArray(), upcoming, query.Page, query.PageSize,
            count, "The award window uses the current bidding deadline and the settings version pinned when the request was published.");
    }

    internal static (BiddingRequestStatus Status, DateTimeOffset? OpenedAt, DateTimeOffset? ClosedAt,
        IReadOnlyList<BiddingTimelineMilestone> Upcoming) TimelineMilestones(
        BiddingRequest request, int? awardWindowMinutes, DateTimeOffset now)
    {
        var status = EffectiveAwardStatus(request, awardWindowMinutes, now);
        var activeTimeline = HasBiddingTimeline(status);
        var terminalAfterClose = status is BiddingRequestStatus.Awarded or BiddingRequestStatus.Expired;
        var openedAt = request.StartAtUtc is { } start && start <= now &&
            (activeTimeline || terminalAfterClose || (status == BiddingRequestStatus.Cancelled && start < request.CancelledAtUtc))
            ? request.StartAtUtc : null;
        var closedAt = (status == BiddingRequestStatus.Closed || terminalAfterClose) && request.EndAtUtc <= now ? request.EndAtUtc : null;
        var upcoming = new List<BiddingTimelineMilestone>(3);
        if (status == BiddingRequestStatus.Scheduled)
            AddUpcoming(BiddingTimelineMilestoneType.ScheduledOpening, request.StartAtUtc);
        if (status is BiddingRequestStatus.Scheduled or BiddingRequestStatus.Open)
            AddUpcoming(BiddingTimelineMilestoneType.BiddingDeadline, request.EndAtUtc);
        if (activeTimeline)
            AddUpcoming(BiddingTimelineMilestoneType.CalculatedAwardDeadline, AddDeadlineMinutes(request.EndAtUtc, awardWindowMinutes));

        return (status, openedAt, closedAt, upcoming);

        void AddUpcoming(BiddingTimelineMilestoneType type, DateTimeOffset? timestamp)
        {
            if (timestamp is { } milestone && milestone > now)
                upcoming.Add(new(type, milestone.ToUniversalTime()));
        }
    }

    private static BiddingTimelineEvent ToTimelineEvent(BiddingTimelineRow row)
    {
        var type = (BiddingTimelineEventType)row.EventType;
        var (title, description, actor) = type switch
        {
            BiddingTimelineEventType.RequestCreated => ("Request created", "The Buyer created the bidding request.", UserRoles.Buyer),
            BiddingTimelineEventType.RequestPublished => ("Request published", "The Buyer published the bidding request.", UserRoles.Buyer),
            BiddingTimelineEventType.BiddingOpened => ("Bidding opened", "The effective bidding start time was reached.", null),
            BiddingTimelineEventType.QuotationSubmitted => ("Quotation submitted", "A Supplier submitted a quotation.", UserRoles.Supplier),
            BiddingTimelineEventType.QuotationRevised => ("Quotation revised", "A Supplier revised a quotation.", UserRoles.Supplier),
            BiddingTimelineEventType.QuotationWithdrawn => ("Quotation withdrawn", "A Supplier withdrew a quotation.", UserRoles.Supplier),
            BiddingTimelineEventType.DeadlineExtended => ("Deadline extended", "The Buyer extended the bidding deadline.", UserRoles.Buyer),
            BiddingTimelineEventType.BiddingClosed => ("Bidding closed", "The effective bidding deadline was reached.", null),
            BiddingTimelineEventType.RequestCancelled => ("Request cancelled", "The Buyer cancelled the bidding request.", UserRoles.Buyer),
            BiddingTimelineEventType.AwardConfirmed => ("Award confirmed", "The Buyer confirmed the award and orders were generated.", UserRoles.Buyer),
            BiddingTimelineEventType.AwardWindowExpired => ("Award window expired", "The unawarded request was marked expired.", null),
            _ => throw new InvalidOperationException("Unknown bidding timeline event.")
        };
        var source = type is BiddingTimelineEventType.BiddingOpened or BiddingTimelineEventType.BiddingClosed
            ? BiddingTimelineEventSource.Derived : BiddingTimelineEventSource.Persisted;
        return new(type, row.OccurredAtUtc.ToUniversalTime(), source, title, description, actor, row.QuotationId,
            row.RevisionNumber, row.ExtensionNumber, row.PreviousEndAtUtc?.ToUniversalTime(), row.NewEndAtUtc?.ToUniversalTime(),
            row.ExtensionMinutes, row.Reason);
    }

    private static bool HasBiddingTimeline(BiddingRequestStatus status) =>
        status is BiddingRequestStatus.Scheduled or BiddingRequestStatus.Open or BiddingRequestStatus.Closed;

    internal static BiddingRequestStatus EffectiveAwardStatus(BiddingRequest request, int? awardWindowMinutes, DateTimeOffset now)
    {
        var status = request.StatusAt(now);
        return status == BiddingRequestStatus.Closed && AddDeadlineMinutes(request.EndAtUtc, awardWindowMinutes) <= now
            ? BiddingRequestStatus.Expired : status;
    }

    internal static BiddingLifecycleResponse ToLifecycle(BiddingLifecycleRow row, DateTimeOffset now)
    {
        var request = row.Request;
        var status = EffectiveAwardStatus(request, row.Settings?.AwardWindowMinutes, now);
        var hasTimeline = HasBiddingTimeline(request.StatusAt(now));
        var awardDeadline = status is BiddingRequestStatus.Draft or BiddingRequestStatus.Cancelled
            ? null : AddDeadlineMinutes(request.EndAtUtc, row.Settings?.AwardWindowMinutes);
        var canReview = BiddingAwardEligibility.IsWindowOpen(request, awardDeadline, now);
        var canAward = canReview && row.Quotations.ActiveQuotationCount > 0;
        var awardInformation = canAward ? "Confirm a complete eligible selection before the award deadline." :
            canReview ? "An active quotation is required to submit an award." : status switch
            {
                BiddingRequestStatus.Awarded => "The request has already been awarded.",
                BiddingRequestStatus.Expired => "The award window elapsed.",
                BiddingRequestStatus.Closed => "The award deadline is unavailable.",
                _ => "Award submission requires a closed bidding request."
            };

        var draft = status == BiddingRequestStatus.Draft;
        var comparable = CanCompare(status);
        var cancellationReason = CancellationUnavailableReason(status, row.Quotations.ActiveQuotationCount > 0);
        var extensionReason = ExtensionUnavailableReason(status, row.Settings, row.ExtensionsUsed, request.EndAtUtc);
        var totalDuration = request.EndAtUtc is { } end && request.StartAtUtc is { } start
            ? (end - start).Ticks / TimeSpan.TicksPerMinute : (long?)null;
        return new(request.Id, status, now, request.DurationMinutes, totalDuration, request.RowVersion,
            new(request.CreatedAtUtc, request.PublishedAtUtc, request.RequestedStartAtUtc, request.StartAtUtc,
                request.EndAtUtc, request.CancelledAtUtc, awardDeadline)
            {
                AwardedAtUtc = row.AwardedAtUtc,
                ExpiredAtUtc = request.ExpiredAtUtc
            },
            new(SecondsUntil(hasTimeline ? request.StartAtUtc : null, now),
                SecondsUntil(hasTimeline ? request.EndAtUtc : null, now), SecondsUntil(hasTimeline ? awardDeadline : null, now)),
            row.Settings, row.Quotations,
            new(draft, draft, draft, cancellationReason is null, comparable, comparable,
                draft ? null : "Only drafts can be edited, deleted or published.",
                cancellationReason, comparable ? null : "Comparison and ranking are available for open and closed requests."),
            new(extensionReason is null, canAward, awardInformation)
            {
                AwardEligibilityAvailable = canReview
            },
            new(row.ExtensionsUsed, row.Settings is { } policy ? ExtensionsRemaining(policy, row.ExtensionsUsed) : null,
                row.Settings?.MaximumExtensions, row.Settings?.MaximumExtensionMinutes, extensionReason));
    }

    public async Task<BiddingExtensionResult> ExtendAsync(int buyerId, long id, ExtendBiddingRequest input,
        CancellationToken cancellationToken)
    {
        if (input.OperationId == Guid.Empty || input.RowVersion is not { Length: 8 })
            return new(BiddingRequestOutcome.Invalid, Error: "A non-empty operation ID and valid row version are required.");
        await using var transaction = await repository.BeginWriteAsync(cancellationToken);
        var actorId = await db.Buyers.Where(row => row.Id == buyerId).Select(row => row.ApplicationUserId).SingleOrDefaultAsync(cancellationToken);
        if (actorId == Guid.Empty) return new(BiddingRequestOutcome.Missing);
        var hash = SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            action = "extend", id, input.RowVersion, input.ExtensionMinutes, reason = input.Reason.Trim()
        }));
        var receipt = await db.BiddingOperationReceipts.FromSqlInterpolated($"SELECT * FROM dbo.BiddingOperationReceipts WITH (UPDLOCK, HOLDLOCK) WHERE OperationId = {input.OperationId}")
            .AsNoTracking().SingleOrDefaultAsync(cancellationToken);
        if (receipt is not null)
        {
            if (receipt.BuyerUserId != actorId || receipt.BiddingRequestId != id || receipt.Action != "extend" || receipt.ResponseJson is null ||
                !CryptographicOperations.FixedTimeEquals(receipt.RequestHash, hash))
                return new(BiddingRequestOutcome.Conflict, Error: "The operation ID was already used for another request.");
            var prior = JsonSerializer.Deserialize<BiddingExtensionResponse>(receipt.ResponseJson);
            return prior is null ? new(BiddingRequestOutcome.Conflict, Error: "The saved operation receipt could not be verified.") :
                new(BiddingRequestOutcome.Success, prior);
        }
        var request = await repository.FindAsync(buyerId, id, true, cancellationToken);
        if (request is null)
            return new(BiddingRequestOutcome.Missing);
        if (!request.RowVersion.AsSpan().SequenceEqual(input.RowVersion))
            return new(BiddingRequestOutcome.Conflict, Error: "The request has changed. Retrieve it and retry.");

        var (policy, used) = await repository.ReadExtensionStateAsync(id, request.SettingsVersionId, cancellationToken);
        var now = clock.GetUtcNow().ToUniversalTime();
        var status = request.StatusAt(now);
        var unavailable = ExtensionUnavailableReason(status, policy, used, request.EndAtUtc);
        if (unavailable is not null)
            return new(BiddingRequestOutcome.Conflict, Error: unavailable);
        if (input.ExtensionMinutes < 1 || input.ExtensionMinutes > policy!.MaximumExtensionMinutes)
            return new(BiddingRequestOutcome.Invalid, Error: "Extension minutes must be within the pinned per-extension limit.");

        var previous = request.EndAtUtc!.Value;
        var nextEnd = AddDeadlineMinutes(previous, input.ExtensionMinutes);
        if (nextEnd is null)
            return new(BiddingRequestOutcome.Invalid, Error: "The calculated deadline is outside the supported timestamp range.");

        var extension = new BiddingExtension(id, used + 1, previous, nextEnd.Value, input.ExtensionMinutes,
            input.Reason.Trim(), buyerId, now);
        request.ExtendDeadline(extension.NewEndAtUtc, now);
        repository.AddExtension(extension);

        try
        {
            var work = await db.BiddingLifecycleWork.SingleOrDefaultAsync(row => row.BiddingRequestId == id, cancellationToken);
            if (work is null)
                db.BiddingLifecycleWork.Add(new BiddingLifecycleWork { BiddingRequestId = id, NextAtUtc = now });
            else
                work.NextAtUtc = now;
            await notifications.RequestEventAsync(id, $"extended:{extension.ExtensionNumber}", "Bidding deadline extended",
                "The buyer extended the bidding deadline.", now, cancellationToken, notifyParticipants: true);
            await repository.SaveAsync(cancellationToken);
            var response = new BiddingExtensionResponse(id, status, extension.ExtensionNumber,
                extension.ExtensionMinutes, extension.PreviousEndAtUtc, request.EndAtUtc!.Value,
                AddDeadlineMinutes(request.EndAtUtc, policy.AwardWindowMinutes), extension.ExtensionNumber,
                ExtensionsRemaining(policy, extension.ExtensionNumber), extension.Reason, extension.CreatedAtUtc,
                request.RowVersion);

            // The original deadline governs this transaction even after EndAtUtc has been updated.
            if (clock.GetUtcNow() >= previous)
                return new(BiddingRequestOutcome.Conflict, Error: "The bidding request closed before the extension could be committed.");

            db.BiddingOperationReceipts.Add(new BiddingOperationReceipt
            {
                OperationId = input.OperationId, BuyerUserId = actorId, BiddingRequestId = id, RequestHash = hash,
                Action = "extend", ResponseJson = JsonSerializer.Serialize(response), CompletedAtUtc = clock.GetUtcNow().ToUniversalTime()
            });
            await repository.SaveAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return new(BiddingRequestOutcome.Success, response);
        }
        catch (DbUpdateConcurrencyException)
        {
            return new(BiddingRequestOutcome.Conflict, Error: "The request has changed. Retrieve it and retry.");
        }
    }

    internal static DateTimeOffset? AddDeadlineMinutes(DateTimeOffset? deadline, int? minutes) =>
        deadline is { } end && minutes is > 0 && end <= DateTimeOffset.MaxValue.AddMinutes(-minutes.Value)
            ? end.ToUniversalTime().AddMinutes(minutes.Value) : null;

    private static int ExtensionsRemaining(BiddingLifecycleSettings policy, int used) =>
        policy.AllowExtensions ? Math.Max(0, policy.MaximumExtensions - used) : 0;

    private static string? ExtensionUnavailableReason(BiddingRequestStatus status, BiddingLifecycleSettings? policy,
        int used, DateTimeOffset? deadline)
    {
        if (status != BiddingRequestStatus.Open)
            return "Only open bidding requests can be extended.";
        if (policy is not { AllowExtensions: true, MaximumExtensionMinutes: > 0 })
            return "The pinned bidding settings do not allow extensions.";
        if (ExtensionsRemaining(policy, used) == 0)
            return "The request has used all permitted extensions.";
        if (AddDeadlineMinutes(deadline, 1) is null)
            return "The deadline cannot be extended within the supported timestamp range.";
        return null;
    }

    private static long? SecondsUntil(DateTimeOffset? target, DateTimeOffset now) =>
        target is { } deadline
            ? (Math.Max(0, (deadline - now).Ticks) + TimeSpan.TicksPerSecond - 1) / TimeSpan.TicksPerSecond
            : null;

    private static bool CanCompare(BiddingRequestStatus status) =>
        status is BiddingRequestStatus.Open or BiddingRequestStatus.Closed;

    public async Task<BiddingAwardEligibilityResult> GetAwardEligibilityAsync(int buyerId, long id,
        BiddingAwardEligibilityQuery query, CancellationToken cancellationToken)
    {
        // Take the parent lock before reading quotations. Serializable reads retain the marketplace
        // and stock state used by all batches until this read-only transaction ends.
        await using var transaction = await repository.BeginWriteAsync(cancellationToken);
        var (window, outcome) = await FindAwardWindowAsync(buyerId, id, cancellationToken);
        if (window is null)
            return new(outcome);
        var (request, awardDeadline, now) = window;

        var requestedItems = ReadRequirements(request);
        var missing = requestedItems.Select(item => item.Id).ToHashSet();
        var page = new List<BiddingAwardEligibleQuotation>(query.PageSize);
        var offset = query.Offset;
        var total = 0;
        var eligible = 0;
        var complete = 0;
        await foreach (var (_, quotation) in ReadAwardEligibilityAsync(window, requestedItems, cancellationToken))
        {
            if (total++ >= offset && page.Count < query.PageSize)
                page.Add(quotation);
            if (quotation.EligibleCoveredItemCount > 0)
            {
                eligible++;
                missing.ExceptWith(quotation.Items.Where(item => item.IsEligible).Select(item => item.BiddingRequestItemId));
            }
            if (quotation.IsCompleteBasketEligible)
                complete++;
        }

        await transaction.CommitAsync(cancellationToken);
        if (!BiddingAwardEligibility.IsWindowOpen(request, awardDeadline, clock.GetUtcNow()))
            return new(BiddingRequestOutcome.Conflict);

        var information = total == 0 ? "No active quotations." : eligible == 0 ? "No quotations have eligible lines."
            : missing.Count > 0 ? "Some requested items have no eligible offers." : null;
        return new(BiddingRequestOutcome.Success, new(id, request.StatusAt(now), now, request.EndAtUtc!.Value.ToUniversalTime(),
            awardDeadline, SecondsUntil(awardDeadline, now)!.Value, request.SettingsVersionId!.Value, request.RowVersion,
            requestedItems, total, eligible, complete, requestedItems.Where(item => missing.Contains(item.Id))
                .Select(item => item.Id).ToArray(), query.Page, query.PageSize, page, information));
    }

    private sealed record AwardWindow(BiddingRequest Request, DateTimeOffset Deadline, DateTimeOffset ObservedAt);

    private async Task<(AwardWindow? Window, BiddingRequestOutcome Outcome)> FindAwardWindowAsync(int buyerId, long id,
        CancellationToken cancellationToken)
    {
        var request = await repository.FindAsync(buyerId, id, true, cancellationToken);
        if (request is null)
            return (null, BiddingRequestOutcome.Missing);
        if (request.SettingsVersionId is not { } policyId)
            return (null, BiddingRequestOutcome.Conflict);

        var minutes = await repository.FindAwardWindowMinutesAsync(policyId, cancellationToken);
        var deadline = AddDeadlineMinutes(request.EndAtUtc, minutes);
        var now = clock.GetUtcNow().ToUniversalTime();
        if (deadline is not { } awardDeadline || !BiddingAwardEligibility.IsWindowOpen(request, awardDeadline, now))
            return (null, BiddingRequestOutcome.Conflict);

        return (new(request, awardDeadline, now), BiddingRequestOutcome.Success);
    }

    private async IAsyncEnumerable<(AwardQuotationRow Raw, BiddingAwardEligibleQuotation Evaluated)> ReadAwardEligibilityAsync(
        AwardWindow window, IReadOnlyList<BiddingComparisonRequirement> requestedItems,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken, long[]? bidIds = null)
    {
        var requirements = requestedItems.ToDictionary(item => item.Id);
        var categoryIds = (await publicCategories.ListPublicAsync(cancellationToken)).Select(category => category.Id).ToArray();
        await foreach (var raw in repository.ReadAwardQuotationsAsync(window.Request.Id, categoryIds, window.ObservedAt, cancellationToken, bidIds))
            yield return (raw, BiddingAwardEligibility.Evaluate(raw, requirements));
    }

    public async Task<BiddingSplitBasketResult> GetSplitBasketRecommendationAsync(int buyerId, long id,
        BiddingRankingPreferences preferences, CancellationToken cancellationToken)
    {
        AwardWindow window;
        BiddingSplitBasketCandidates snapshot;
        int itemCount;
        await using (var transaction = await repository.BeginWriteAsync(cancellationToken))
        {
            var (found, outcome) = await FindAwardWindowAsync(buyerId, id, cancellationToken);
            if (found is null)
                return new(outcome);

            window = found;
            var requestedItems = ReadRequirements(window.Request);
            itemCount = requestedItems.Length;
            snapshot = new(requestedItems);
            await foreach (var (raw, evaluated) in ReadAwardEligibilityAsync(window, requestedItems, cancellationToken))
                snapshot.Observe(raw, evaluated);

            await transaction.CommitAsync(cancellationToken);
        }

        var result = new BiddingSplitBasketOptimizer().Optimize(snapshot, itemCount, preferences, cancellationToken);
        var current = await repository.FindAsync(buyerId, id, false, cancellationToken);
        if (current is null || !current.RowVersion.AsSpan().SequenceEqual(window.Request.RowVersion) ||
            !BiddingAwardEligibility.IsWindowOpen(current, window.Deadline, clock.GetUtcNow()))
            return new(BiddingRequestOutcome.Conflict);

        return new(BiddingRequestOutcome.Success, new(id, BiddingRequestStatus.Closed, window.ObservedAt,
            window.Deadline, window.Request.RowVersion, BiddingSplitBasketOptimizer.Algorithm,
            BiddingQuotationRanking.Algorithm, BiddingQuotationRanking.EffectiveWeights(preferences), itemCount,
            snapshot.EligibleCount, result.MissingItemIds, result.Lowest, result.BestValue, result.Single, result.Multi,
            result.Search, result.Explanation,
            [
                "Best value maximizes the equal-weight mean of the six-decimal item scores within eligible offer cohorts.",
                "Negotiated merchandise totals exclude shipping, taxes and other charges.",
                "Recommendations are advisory. Supplier eligibility and inventory can change after evaluation."
            ]));
    }

    private static bool CanCancelInStatus(BiddingRequestStatus status) =>
        status is BiddingRequestStatus.Scheduled or BiddingRequestStatus.Open;

    private static string? CancellationUnavailableReason(BiddingRequestStatus status, bool hasActiveQuotations) =>
        !CanCancelInStatus(status) ? "This request is ineligible for cancellation."
            : hasActiveQuotations ? "A request with an active quotation cannot be cancelled." : null;

    public async Task<BiddingComparisonResult> CompareAsync(int buyerId, long id, BiddingComparisonQuery query,
        CancellationToken cancellationToken)
    {
        // Share the parent lock protocol so the count and page see the same quotation state.
        await using var transaction = await repository.BeginWriteAsync(cancellationToken);
        var (request, status, outcome) = await FindComparableAsync(buyerId, id, cancellationToken);
        if (request is null)
            return new(outcome);

        var requirements = ReadRequirements(request);
        var (quotations, total) = await repository.ListComparisonQuotationsAsync(id, query, cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        var summary = new BiddingComparisonRequest(request.Id, request.Title, status, request.StartAtUtc,
            request.EndAtUtc, request.TargetBudget, requirements.Length, total);
        var requirementIds = requirements.Select(item => item.Id).ToArray();
        return new(BiddingRequestOutcome.Success, new(summary, requirements,
            quotations.Select(quote => ToComparisonQuotation(quote, requirementIds)).ToArray(), query.Page, query.PageSize));
    }

    internal static BiddingComparisonQuotation ToComparisonQuotation(ComparisonQuotationRow quote, long[] requirementIds)
    {
        var validIds = requirementIds.ToHashSet();
        var items = quote.Items.Where(item => validIds.Contains(item.BiddingRequestItemId)).ToArray();
        var covered = items.Select(item => item.BiddingRequestItemId).ToHashSet();
        var missing = requirementIds.Where(id => !covered.Contains(id)).ToArray();
        var percentage = validIds.Count == 0 ? 0 : Math.Round(100m * covered.Count / validIds.Count, 2);
        return new(quote.Id, quote.SupplierId, quote.SupplierBusinessName, quote.RevisionNumber, quote.TotalAmount,
            quote.Terms, quote.SubmittedAtUtc, quote.RevisedAtUtc, covered.Count, percentage,
            validIds.Count != 0 && missing.Length == 0, missing, items);
    }

    public async Task<BiddingRankingResult> RankAsync(int buyerId, long id, BiddingRankingQuery query,
        CancellationToken cancellationToken)
    {
        // Keep both passes on the same quotation state as supplier revisions and withdrawals.
        await using var transaction = await repository.BeginWriteAsync(cancellationToken);
        var (request, status, outcome) = await FindComparableAsync(buyerId, id, cancellationToken);
        if (request is null)
            return new(outcome);

        var ranking = new BiddingQuotationRanking(ReadRequirements(request), query);
        await foreach (var quotation in repository.ReadComparisonQuotationsAsync(id, cancellationToken))
            ranking.Observe(quotation);

        await foreach (var quotation in repository.ReadComparisonQuotationsAsync(id, cancellationToken))
            ranking.Score(quotation);

        await transaction.CommitAsync(cancellationToken);
        return new(BiddingRequestOutcome.Success, ranking.ToResponse(id, status));
    }

    private async Task<(BiddingRequest? Request, BiddingRequestStatus Status, BiddingRequestOutcome Outcome)>
        FindComparableAsync(int buyerId, long id, CancellationToken cancellationToken)
    {
        var request = await repository.FindAsync(buyerId, id, true, cancellationToken);
        if (request is null)
            return (null, default, BiddingRequestOutcome.Missing);

        var status = request.StatusAt(clock.GetUtcNow());
        return CanCompare(status)
            ? (request, status, BiddingRequestOutcome.Success)
            : (null, status, BiddingRequestOutcome.Conflict);
    }

    internal static BiddingComparisonRequirement[] ReadRequirements(BiddingRequest request) =>
        request.Items.OrderBy(item => item.DisplayOrder).ThenBy(item => item.Id)
            .Select(item => new BiddingComparisonRequirement(item.Id, item.ProductName, item.CategoryId,
                item.Quantity, item.Specifications, item.TargetBudget)).ToArray();

    public async Task<BiddingRequestResult> CreateAsync(int buyerId, SaveBiddingDraft input,
        CancellationToken cancellationToken)
    {
        if (input.RowVersion is not null || input.Items.Any(item => item.Id.HasValue))
            return Invalid("A new draft cannot supply a row version or item IDs.");

        await using var transaction = await repository.BeginWriteAsync(cancellationToken);
        var request = new BiddingRequest(buyerId, clock.GetUtcNow());
        ApplyDraft(request, input, request.CreatedAtUtc);
        var error = await ValidateCatalogueAsync(request, cancellationToken);
        if (error is not null)
            return Invalid(error);

        repository.Add(request);
        await repository.SaveAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Success(request, request.CreatedAtUtc);
    }

    public Task<BiddingRequestResult> EditAsync(int buyerId, long id, SaveBiddingDraft input,
        CancellationToken cancellationToken) =>
        MutateAsync(buyerId, id, input.RowVersion!, async (request, now) =>
        {
            if (request.Status != BiddingRequestStatus.Draft)
                return Conflict("Only a draft can be edited.");

            var ownedIds = request.Items.Select(item => item.Id).ToHashSet();
            if (input.Items.Any(item => item.Id is long itemId && !ownedIds.Contains(itemId)))
                return Invalid("Each supplied item ID must belong to this draft.");

            ApplyDraft(request, input, now);
            var error = await ValidateCatalogueAsync(request, cancellationToken);
            if (error is not null)
                return Invalid(error);

            repository.MarkDraftEdited(request);
            return null;
        }, cancellationToken);

    public Task<BiddingRequestResult> DeleteAsync(int buyerId, long id, byte[] rowVersion,
        CancellationToken cancellationToken) =>
        MutateAsync(buyerId, id, rowVersion, (request, _) =>
        {
            if (request.Status != BiddingRequestStatus.Draft)
                return Task.FromResult<BiddingRequestResult?>(Conflict("Only a draft can be deleted."));

            repository.Remove(request);
            return Task.FromResult<BiddingRequestResult?>(null);
        }, cancellationToken);

    public async Task<BiddingRequestResult> PublishAsync(int buyerId, long id, Guid operationId, byte[] rowVersion,
        CancellationToken cancellationToken)
    {
        if (operationId == Guid.Empty || rowVersion is not { Length: 8 })
            return Invalid("A non-empty operation ID and valid row version are required.");
        await using var transaction = await repository.BeginWriteAsync(cancellationToken);
        var actorId = await db.Buyers.Where(row => row.Id == buyerId).Select(row => row.ApplicationUserId)
            .SingleOrDefaultAsync(cancellationToken);
        if (actorId == Guid.Empty) return new(BiddingRequestOutcome.Missing);
        var hash = SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new { action = "publish", id, rowVersion }));
        var receipt = await db.BiddingOperationReceipts.FromSqlInterpolated($"""
            SELECT * FROM dbo.BiddingOperationReceipts WITH (UPDLOCK, HOLDLOCK) WHERE OperationId = {operationId}
            """).AsNoTracking().SingleOrDefaultAsync(cancellationToken);
        if (receipt is not null)
        {
            if (receipt.BuyerUserId != actorId || receipt.BiddingRequestId != id || receipt.Action != "publish" ||
                !CryptographicOperations.FixedTimeEquals(receipt.RequestHash, hash) || receipt.ResponseJson is null)
                return Conflict("The operation ID was already used for another request.");
            var recovered = JsonSerializer.Deserialize<BiddingRequestResponse>(receipt.ResponseJson);
            return recovered is null ? Conflict("The saved operation receipt could not be verified.") : new(BiddingRequestOutcome.Success, recovered);
        }

        var result = await MutateInsideTransactionAsync(buyerId, id, rowVersion, async (request, _) =>
        {
            if (request.Status != BiddingRequestStatus.Draft)
                return Conflict("Only a draft can be published.");

            var error = await ValidateCatalogueAsync(request, cancellationToken);
            if (error is not null)
                return Invalid(error);

            // Use the same immutable row for all validation and for the persisted FK.
            var policy = await settings.GetCurrentVersionAsync(cancellationToken);
            var duration = request.DurationMinutes ?? policy.DefaultDurationMinutes;
            if (duration < policy.MinimumDurationMinutes || duration > policy.MaximumDurationMinutes)
                return Invalid("Duration is outside the current bidding settings.");

            var now = clock.GetUtcNow();
            if (request.RequestedStartAtUtc is { } scheduled && (!policy.AllowScheduledBidding || scheduled <= now))
                return Invalid("A scheduled start requires enabled scheduling and a future timestamp.");

            var start = request.RequestedStartAtUtc ?? now;
            if (start > DateTimeOffset.MaxValue.AddMinutes(-duration))
                return Invalid("The calculated end timestamp is outside the supported range.");

            request.Publish(policy.Id, duration, start, start.AddMinutes(duration), now);
            db.BiddingLifecycleWork.Add(new BiddingLifecycleWork { BiddingRequestId = request.Id, NextAtUtc = start });
            await notifications.RequestEventAsync(request.Id, "published", "Bidding request published",
                "Your bidding request was published.", now, cancellationToken);
            return null;
        }, cancellationToken, transaction, commitOnSuccess: false);
        if (result.Outcome != BiddingRequestOutcome.Success || result.Request is null) return result;
        db.BiddingOperationReceipts.Add(new BiddingOperationReceipt
        {
            OperationId = operationId, BuyerUserId = actorId, BiddingRequestId = id, RequestHash = hash,
            Action = "publish", ResponseJson = JsonSerializer.Serialize(result.Request), CompletedAtUtc = clock.GetUtcNow().ToUniversalTime()
        });
        await repository.SaveAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return result;
    }

    public async Task<BiddingRequestResult> CancelAsync(int buyerId, long id, Guid operationId, byte[] rowVersion, string reason,
        CancellationToken cancellationToken)
    {
        if (operationId == Guid.Empty || rowVersion is not { Length: 8 }) return Invalid("A non-empty operation ID and valid row version are required.");
        await using var transaction = await repository.BeginWriteAsync(cancellationToken);
        var actorId = await db.Buyers.Where(row => row.Id == buyerId).Select(row => row.ApplicationUserId).SingleOrDefaultAsync(cancellationToken);
        if (actorId == Guid.Empty) return new(BiddingRequestOutcome.Missing);
        var hash = SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new { action = "cancel", id, rowVersion, reason = reason.Trim() }));
        var receipt = await db.BiddingOperationReceipts.FromSqlInterpolated($"SELECT * FROM dbo.BiddingOperationReceipts WITH (UPDLOCK, HOLDLOCK) WHERE OperationId = {operationId}")
            .AsNoTracking().SingleOrDefaultAsync(cancellationToken);
        if (receipt is not null)
        {
            if (receipt.BuyerUserId != actorId || receipt.BiddingRequestId != id || receipt.Action != "cancel" || receipt.ResponseJson is null ||
                !CryptographicOperations.FixedTimeEquals(receipt.RequestHash, hash)) return Conflict("The operation ID was already used for another request.");
            var prior = JsonSerializer.Deserialize<BiddingRequestResponse>(receipt.ResponseJson);
            return prior is null ? Conflict("The saved operation receipt could not be verified.") : new(BiddingRequestOutcome.Success, prior);
        }
        var result = await MutateInsideTransactionAsync(buyerId, id, rowVersion, async (request, now) =>
        {
            var status = request.StatusAt(now);
            var reasonUnavailable = CancellationUnavailableReason(status, CanCancelInStatus(status) &&
                await repository.HasActiveBidsAsync(request.Id, cancellationToken));
            if (reasonUnavailable is not null)
                return Conflict(reasonUnavailable);

            request.Cancel(reason.Trim(), now);
            return null;
        }, cancellationToken, transaction, commitOnSuccess: false);
        if (result.Outcome != BiddingRequestOutcome.Success || result.Request is null) return result;
        db.BiddingOperationReceipts.Add(new BiddingOperationReceipt { OperationId = operationId, BuyerUserId = actorId,
            BiddingRequestId = id, RequestHash = hash, Action = "cancel", ResponseJson = JsonSerializer.Serialize(result.Request),
            CompletedAtUtc = clock.GetUtcNow().ToUniversalTime() });
        await repository.SaveAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return result;
    }

    private async Task<BiddingRequestResult> MutateAsync(int buyerId, long id, byte[] rowVersion,
        Func<BiddingRequest, DateTimeOffset, Task<BiddingRequestResult?>> mutate, CancellationToken cancellationToken)
    {
        await using var transaction = await repository.BeginWriteAsync(cancellationToken);
        return await MutateInsideTransactionAsync(buyerId, id, rowVersion, mutate, cancellationToken, transaction, commitOnSuccess: true);
    }

    private async Task<BiddingRequestResult> MutateInsideTransactionAsync(int buyerId, long id, byte[] rowVersion,
        Func<BiddingRequest, DateTimeOffset, Task<BiddingRequestResult?>> mutate, CancellationToken cancellationToken,
        Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction transaction, bool commitOnSuccess)
    {
        var request = await repository.FindAsync(buyerId, id, true, cancellationToken);
        if (request is null)
            return new(BiddingRequestOutcome.Missing);
        if (!request.RowVersion.AsSpan().SequenceEqual(rowVersion))
            return Conflict("The request has changed. Retrieve it and retry.");

        try
        {
            var error = await mutate(request, clock.GetUtcNow());
            if (error is not null)
                return error;

            await repository.SaveAsync(cancellationToken);
            if (commitOnSuccess) await transaction.CommitAsync(cancellationToken);
            return Success(request, clock.GetUtcNow());
        }
        catch (DbUpdateConcurrencyException)
        {
            return Conflict("The request has changed. Retrieve it and retry.");
        }
    }

    private async Task<string?> ValidateCatalogueAsync(BiddingRequest request, CancellationToken cancellationToken)
    {
        if (request.Items.Count == 0)
            return "At least one requirement is required.";

        var categoryIds = request.Items.Select(item => item.CategoryId).Distinct().ToArray();
        if (!await categories.AreEligibleSubcategoriesAsync(categoryIds, cancellationToken))
            return "Every item must use an eligible catalogue subcategory.";

        var references = request.Items.Where(item => item.ReferenceProductId.HasValue)
            .Select(item => (ProductId: item.ReferenceProductId!.Value, item.CategoryId)).Distinct().ToArray();
        if (references.Length == 0)
            return null;

        var productCategories = await products.GetPublishedReferenceCategoriesAsync(
            references.Select(reference => reference.ProductId).Distinct().ToArray(), categoryIds, cancellationToken);
        return references.Any(reference => !productCategories.TryGetValue(reference.ProductId, out var categoryId) ||
            categoryId != reference.CategoryId)
            ? "Every reference product must be publicly visible and match its item's category."
            : null;
    }

    private static void ApplyDraft(BiddingRequest request, SaveBiddingDraft input, DateTimeOffset now)
    {
        request.Edit(input.Title.Trim(), input.DeliveryLocation.Trim(), input.TargetBudget,
            input.DurationMinutes, input.RequestedStartAtUtc?.ToUniversalTime(), now);

        var existing = request.Items.ToDictionary(item => item.Id);
        var retained = input.Items.Where(item => item.Id.HasValue).Select(item => item.Id!.Value).ToHashSet();
        foreach (var item in existing.Values.Where(item => !retained.Contains(item.Id)))
            request.Items.Remove(item);

        for (var index = 0; index < input.Items.Length; index++)
        {
            var requirement = input.Items[index];
            var item = requirement.Id is long id ? existing[id] : new BiddingRequestItem();
            item.SetRequirements(requirement.CategoryId, requirement.ReferenceProductId, requirement.ProductName.Trim(),
                requirement.Quantity, requirement.Specifications.Trim(), requirement.TargetBudget, index);
            if (requirement.Id is null)
                request.Items.Add(item);
        }
    }

    private static BiddingRequestResult Invalid(string message) => new(BiddingRequestOutcome.Invalid, Error: message);
    private static BiddingRequestResult Conflict(string message) => new(BiddingRequestOutcome.Conflict, Error: message);
    private static BiddingRequestResult Success(BiddingRequest request, DateTimeOffset now) =>
        new(BiddingRequestOutcome.Success, ToResponse(request, now));

    private static BiddingRequestResponse ToResponse(BiddingRequest request, DateTimeOffset now) =>
        new(request.Id, request.SettingsVersionId, request.Title, request.DeliveryLocation, request.TargetBudget,
            request.StatusAt(now), request.DurationMinutes, request.RequestedStartAtUtc, request.StartAtUtc,
            request.EndAtUtc, request.PublishedAtUtc, request.CreatedAtUtc, request.UpdatedAtUtc, request.CancelledAtUtc,
            request.CancellationReason, request.RowVersion, request.Items.OrderBy(item => item.DisplayOrder)
                .ThenBy(item => item.Id).Select(item => new BiddingRequestItemResponse(item.Id, item.CategoryId,
                    item.ReferenceProductId, item.ProductName, item.Quantity, item.Specifications, item.TargetBudget,
                    item.DisplayOrder)).ToArray());
}
