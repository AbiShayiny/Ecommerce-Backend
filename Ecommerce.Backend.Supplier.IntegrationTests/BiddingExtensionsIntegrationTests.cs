using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using Ecommerce.Backend.Supplier.IntegrationTests.Infrastructure;
using Ecommerce_Backend.Application.DTOs.Bidding;
using Ecommerce_Backend.Application.Services.Implementations.Bidding;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Ecommerce_Backend.Application.Services.Interfaces.Bidding;
using Ecommerce_Backend.Configuration;
using Ecommerce_Backend.Domain.Constants;
using Ecommerce_Backend.Domain.Entities.Bidding;
using Ecommerce_Backend.Domain.Entities.Product;
using Ecommerce_Backend.Domain.Enums.Product;
using Ecommerce_Backend.Domain.Enums.Supplier;
using Ecommerce_Backend.Infrastructure.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Swashbuckle.AspNetCore.Swagger;
using Xunit;

namespace Ecommerce.Backend.Supplier.IntegrationTests;

public sealed class BiddingExtensionsIntegrationTests(SupplierIntegrationFixture fixture)
    : IClassFixture<SupplierIntegrationFixture>
{
    private const string Requests = "/api/buyer/bidding/requests";
    private const string SupplierRequests = "/api/supplier/bidding/requests";
    private const string Bids = "/api/supplier/bidding/bids";
    private const string Settings = "/api/admin/bidding/settings";

    [Fact]
    public async Task AwardEligibilityAndSplitBasketUseTheExtendedEndAndPinnedWindowAtExactBoundaries()
    {
        var admin = fixture.IssueToken(fixture.AdminUserId, UserRoles.Admin);
        var original = await Read<AdminBiddingSettingsResponse>(HttpStatusCode.OK, HttpMethod.Get, Settings, admin);
        var pinned = await ChangeSettings(admin, original, original.Settings with
        {
            AllowExtensions = true, MaximumExtensions = 2, MaximumExtensionMinutes = 60, AwardWindowMinutes = 120
        });
        try
        {
            var buyer = await BuyerToken();
            var request = await Publish(buyer, await Draft(buyer));
            var extension = await Read<BiddingExtensionResponse>(HttpStatusCode.OK, HttpMethod.Post,
                ExtendPath(request.Id), buyer, Input(request, 30));
            await ChangeSettings(admin, pinned, pinned.Settings with { AwardWindowMinutes = 30 });

            await using var scope = fixture.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var buyerId = await db.BiddingRequests.Where(row => row.Id == request.Id).Select(row => row.BuyerId).SingleAsync();
            var end = extension.NewEndAtUtc;
            var awardDeadline = end.AddMinutes(120);
            Assert.Equal(BiddingRequestOutcome.Conflict, (await At(end.AddTicks(-1))).Outcome);
            var result = await At(end);
            Assert.Equal(BiddingRequestOutcome.Success, result.Outcome);
            var response = Assert.IsType<BiddingAwardEligibilityResponse>(result.Eligibility);
            Assert.Equal(end, response.BiddingEndAtUtc);
            Assert.Equal(awardDeadline, response.AwardDeadlineUtc);
            Assert.Equal(7200, response.SecondsUntilAwardDeadline);
            Assert.Equal(request.SettingsVersionId, response.SettingsVersionId);
            Assert.Equal(extension.RowVersion, response.RequestRowVersion);
            Assert.Equal(BiddingRequestOutcome.Success, (await At(awardDeadline.AddTicks(-1))).Outcome);
            Assert.Equal(BiddingRequestOutcome.Conflict, (await At(awardDeadline)).Outcome);
            Assert.Equal(BiddingRequestOutcome.Conflict, (await At(awardDeadline.AddTicks(-1), awardDeadline)).Outcome);

            Assert.Equal(BiddingRequestOutcome.Conflict, (await SplitAt(end.AddTicks(-1))).Outcome);
            var split = await SplitAt(end);
            Assert.Equal(BiddingRequestOutcome.Success, split.Outcome);
            Assert.Equal(awardDeadline, split.Recommendation!.AwardDeadlineUtc);
            Assert.Equal(extension.RowVersion, split.Recommendation.RequestRowVersion);
            Assert.Equal(BiddingRequestOutcome.Success, (await SplitAt(awardDeadline.AddTicks(-1))).Outcome);
            Assert.Equal(BiddingRequestOutcome.Conflict, (await SplitAt(awardDeadline)).Outcome);
            Assert.Equal(BiddingRequestOutcome.Conflict, (await SplitAt(awardDeadline.AddTicks(-1), awardDeadline)).Outcome);

            Task<BiddingAwardEligibilityResult> At(DateTimeOffset start, DateTimeOffset? finish = null) =>
                AtTime(start, finish, service => service.GetAwardEligibilityAsync(buyerId, request.Id, new(), default));

            Task<BiddingSplitBasketResult> SplitAt(DateTimeOffset start, DateTimeOffset? finish = null) =>
                AtTime(start, finish, service => service.GetSplitBasketRecommendationAsync(buyerId, request.Id, new(), default));

            async Task<T> AtTime<T>(DateTimeOffset start, DateTimeOffset? finish, Func<BiddingRequestService, Task<T>> evaluate)
            {
                await using var readScope = fixture.Services.CreateAsyncScope();
                var service = ActivatorUtilities.CreateInstance<BiddingRequestService>(readScope.ServiceProvider,
                    new AwardEligibilityClock(start, finish ?? start));
                return await evaluate(service);
            }
        }
        finally
        {
            var latest = await Read<AdminBiddingSettingsResponse>(HttpStatusCode.OK, HttpMethod.Get, Settings, admin);
            await ChangeSettings(admin, latest, original.Settings);
        }
    }

    private sealed class AwardEligibilityClock(DateTimeOffset start, DateTimeOffset finish) : TimeProvider
    {
        private int _reads;
        public override DateTimeOffset GetUtcNow() => ++_reads == 1 ? start : finish;
    }

    [Fact]
    public async Task ExtendsFromPersistedDeadlineUsingPinnedPolicyAndImmutableHistory()
    {
        var buyer = await BuyerToken();
        var supplier = await NewSupplier();
        var admin = fixture.IssueToken(fixture.AdminUserId, UserRoles.Admin);
        var original = await Read<AdminBiddingSettingsResponse>(HttpStatusCode.OK, HttpMethod.Get, Settings, admin);
        var policy = await ChangeSettings(admin, original, original.Settings with
        {
            MaximumDurationMinutes = 60, DefaultDurationMinutes = 60, MaximumExtensionMinutes = 60,
            MaximumExtensions = 2, AwardWindowMinutes = 120
        });
        var request = await Publish(buyer, await Draft(buyer));
        var bid = await Submit(supplier, request);
        await ChangeSettings(admin, policy, policy.Settings with { AllowExtensions = false, AwardWindowMinutes = 30 });
        try
        {
            var disabled = await Publish(buyer, await Draft(buyer));
            await Expect(HttpStatusCode.Conflict, HttpMethod.Post, ExtendPath(disabled.Id), buyer, Input(disabled));
            await Expect(HttpStatusCode.BadRequest, HttpMethod.Post, ExtendPath(request.Id), buyer, Input(request, 61));
            using var scope = fixture.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var before = await CommerceSnapshot(db, bid.Id, supplier.Product);
            var first = await Read<BiddingExtensionResponse>(HttpStatusCode.OK, HttpMethod.Post,
                ExtendPath(request.Id), buyer, Input(request, 30));
            Assert.Equal(request.EndAtUtc, first.PreviousEndAtUtc);
            Assert.Equal(request.EndAtUtc!.Value.AddMinutes(30), first.NewEndAtUtc);
            Assert.Equal(first.NewEndAtUtc.AddMinutes(120), first.AwardDeadlineUtc);
            Assert.Equal(1, first.ExtensionNumber);
            Assert.Equal(1, first.ExtensionsRemaining);
            Assert.Equal("Additional quotation time", first.Reason);
            Assert.NotEqual(request.RowVersion, first.RowVersion);
            await Expect(HttpStatusCode.Conflict, HttpMethod.Post, ExtendPath(request.Id), buyer, Input(request));

            var second = await Read<BiddingExtensionResponse>(HttpStatusCode.OK, HttpMethod.Post,
                ExtendPath(request.Id), buyer, Input(request with { RowVersion = first.RowVersion }, 60));
            Assert.Equal(first.NewEndAtUtc, second.PreviousEndAtUtc);
            Assert.Equal(first.NewEndAtUtc.AddMinutes(60), second.NewEndAtUtc);
            Assert.Equal(2, second.ExtensionsUsed);
            Assert.Equal(0, second.ExtensionsRemaining);
            await Expect(HttpStatusCode.Conflict, HttpMethod.Post, ExtendPath(request.Id), buyer,
                Input(request with { RowVersion = second.RowVersion }));

            var lifecycle = await Read<BiddingLifecycleResponse>(HttpStatusCode.OK, HttpMethod.Get,
                $"{Requests}/{request.Id}/lifecycle", buyer);
            Assert.Equal(request.StartAtUtc, lifecycle.Timestamps.StartAtUtc);
            Assert.Equal(request.PublishedAtUtc, lifecycle.Timestamps.PublishedAtUtc);
            Assert.Equal(request.DurationMinutes, lifecycle.DurationMinutes);
            Assert.Equal(150L, lifecycle.TotalEffectiveDurationMinutes);
            Assert.Equal(second.NewEndAtUtc, lifecycle.Timestamps.EndAtUtc);
            Assert.Equal(second.AwardDeadlineUtc, lifecycle.Timestamps.AwardDeadlineUtc);
            Assert.Equal((long)Math.Ceiling((second.NewEndAtUtc - lifecycle.ServerTimeUtc).TotalSeconds),
                lifecycle.Countdowns.SecondsUntilClose);
            Assert.Equal(policy.Id, lifecycle.PinnedSettings!.SettingsVersionId);
            Assert.Equal(new BiddingLifecycleExtensions(2, 0, 2, 60, "The request has used all permitted extensions."),
                lifecycle.Extensions);
            Assert.False(lifecycle.FutureActions.ExtensionSubmissionAvailable);
            Assert.False(lifecycle.FutureActions.AwardSubmissionAvailable);
            Assert.Equal(before, await CommerceSnapshot(db, bid.Id, supplier.Product));
            var persisted = await Read<BiddingRequestResponse>(HttpStatusCode.OK, HttpMethod.Get, $"{Requests}/{request.Id}", buyer);
            Assert.Equal(request.Items.ToArray(), persisted.Items.ToArray());
            Assert.Equal(second.NewEndAtUtc, persisted.EndAtUtc);
            Assert.Equal(second.RowVersion, persisted.RowVersion);
            var lateSupplier = await NewSupplier();
            var supplierId = await db.Set<Product>().Where(row => row.Id == lateSupplier.Product)
                .Select(row => row.SupplierId).SingleAsync();
            var userId = await db.Suppliers.Where(row => row.Id == supplierId).Select(row => row.ApplicationUserId).SingleAsync();
            var version = await db.Users.Where(row => row.Id == userId).Select(row => row.TokenVersion).SingleAsync();
            var principal = new ClaimsPrincipal(new ClaimsIdentity(
                [new Claim(JwtOptions.SubjectClaimType, userId.ToString())], "Fixture"));
            var supplierAfterOldDeadline = ActivatorUtilities.CreateInstance<SupplierBidService>(scope.ServiceProvider,
                new DeadlineClock(request.EndAtUtc.Value, false));
            var discovery = await supplierAfterOldDeadline.GetRequestAsync(supplierId, request.Id, default);
            Assert.Equal(second.NewEndAtUtc, discovery!.Request.EndAtUtc);
            var lateBid = await supplierAfterOldDeadline.SubmitAsync(supplierId, request.Id, Quote(lateSupplier.Product, request),
                principal, new AuthenticatedJwtAccount(userId, version), default);
            Assert.Equal(SupplierBidOutcome.Success, lateBid.Outcome);
            Assert.Equal(second.NewEndAtUtc, lateBid.Bid!.RequestDeadlineUtc);

            var history = await db.BiddingExtensions.AsNoTracking().Where(row => row.BiddingRequestId == request.Id)
                .OrderBy(row => row.ExtensionNumber).ToArrayAsync();
            Assert.Equal(new[] { 1, 2 }, history.Select(row => row.ExtensionNumber));
            var actor = await db.BiddingRequests.Where(row => row.Id == request.Id).Select(row => row.BuyerId).SingleAsync();
            Assert.All(history, row => Assert.Equal(actor, row.ExtendedByBuyerId));
            Assert.Equal(first.ExtendedAtUtc, history[0].CreatedAtUtc);
            Assert.Equal(second.NewEndAtUtc, history[1].NewEndAtUtc);
            var edit = await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlInterpolatedAsync(
                $"UPDATE dbo.BiddingExtensions SET Reason = 'Changed' WHERE Id = {history[0].Id}"));
            var delete = await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlInterpolatedAsync(
                $"DELETE dbo.BiddingExtensions WHERE Id = {history[0].Id}"));
            Assert.Equal(51002, edit.Number);
            Assert.Equal(51002, delete.Number);
            var duplicate = await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT dbo.BiddingExtensions (BiddingRequestId, ExtensionNumber, PreviousEndAtUtc, NewEndAtUtc,
                    ExtensionMinutes, Reason, ExtendedByBuyerId, CreatedAtUtc)
                SELECT BiddingRequestId, ExtensionNumber, PreviousEndAtUtc, NewEndAtUtc,
                    ExtensionMinutes, Reason, ExtendedByBuyerId, CreatedAtUtc FROM dbo.BiddingExtensions WHERE Id = {history[0].Id}
                """));
            Assert.Equal(2601, duplicate.Number);
            var inconsistent = await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT dbo.BiddingExtensions (BiddingRequestId, ExtensionNumber, PreviousEndAtUtc, NewEndAtUtc,
                    ExtensionMinutes, Reason, ExtendedByBuyerId, CreatedAtUtc)
                SELECT BiddingRequestId, 3, PreviousEndAtUtc, NewEndAtUtc,
                    ExtensionMinutes + 1, Reason, ExtendedByBuyerId, CreatedAtUtc FROM dbo.BiddingExtensions WHERE Id = {history[0].Id}
                """));
            Assert.Equal(547, inconsistent.Number);
            var migrations = await db.Database.GetAppliedMigrationsAsync();
            var previous = migrations.Single(name => name.EndsWith("_AddSupplierBids", StringComparison.Ordinal));
            await db.Notifications.Where(row => row.NotificationType == Ecommerce_Backend.Domain.Entities.Notification.NotificationType.BiddingUpdate)
                .ExecuteDeleteAsync();
            var downgrade = await Assert.ThrowsAsync<SqlException>(() => db.GetService<IMigrator>().MigrateAsync(previous));
            Assert.Equal(51003, downgrade.Number);
            await db.GetService<IMigrator>().MigrateAsync();
        }
        finally
        {
            var current = await Read<AdminBiddingSettingsResponse>(HttpStatusCode.OK, HttpMethod.Get, Settings, admin);
            await ChangeSettings(admin, current, original.Settings);
        }
    }

    [Fact]
    public async Task RejectsUnauthorizedInvalidAndNonOpenRequests()
    {
        var buyer = await BuyerToken();
        var other = await BuyerToken();
        var supplier = await NewSupplier();
        var admin = fixture.IssueToken(fixture.AdminUserId, UserRoles.Admin);
        var draft = await Draft(buyer);
        var open = await Publish(buyer, await Draft(buyer));
        await Expect(HttpStatusCode.Unauthorized, HttpMethod.Post, ExtendPath(open.Id), null, Input(open));
        await Expect(HttpStatusCode.Forbidden, HttpMethod.Post, ExtendPath(open.Id), supplier.Token, Input(open));
        await Expect(HttpStatusCode.Forbidden, HttpMethod.Post, ExtendPath(open.Id), admin, Input(open));
        await Expect(HttpStatusCode.NotFound, HttpMethod.Post, ExtendPath(open.Id), other, Input(open));
        await Expect(HttpStatusCode.NotFound, HttpMethod.Post, ExtendPath(long.MaxValue), buyer, Input(open));

        foreach (var body in new object[]
        {
            Input(open, 0), Input(open, -1), Input(open) with { Reason = " " },
            Input(open) with { Reason = new string('x', 501) }, Input(open) with { RowVersion = [1, 2] },
            new { extensionMinutes = 1, open.RowVersion },
            new { extensionMinutes = 1, reason = "Time", rowVersion = "malformed!" },
            new { extensionMinutes = 1, reason = "Time", open.RowVersion, newEndAtUtc = open.EndAtUtc, buyerId = 1 }
        })
            await Expect(HttpStatusCode.BadRequest, HttpMethod.Post, ExtendPath(open.Id), buyer, body);

        var scheduled = await Publish(buyer, await Draft(buyer, DateTimeOffset.UtcNow.AddDays(2)));
        foreach (var unavailable in new[] { draft, scheduled })
            await Expect(HttpStatusCode.Conflict, HttpMethod.Post, ExtendPath(unavailable.Id), buyer, Input(unavailable));
        var cancelled = await Read<BiddingRequestResponse>(HttpStatusCode.OK, HttpMethod.Post,
            $"{Requests}/{open.Id}/cancel", buyer, new { operationId = Guid.NewGuid(), open.RowVersion, reason = "Cancelled" });
        await Expect(HttpStatusCode.Conflict, HttpMethod.Post, ExtendPath(open.Id), buyer, Input(cancelled));

        using var scope = fixture.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        foreach (var status in new[] { BiddingRequestStatus.Closed, BiddingRequestStatus.Awarded, BiddingRequestStatus.Expired })
        {
            var row = await Publish(buyer, await Draft(buyer));
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"UPDATE dbo.BiddingRequests SET Status = {(int)status} WHERE Id = {row.Id}");
            var current = await Read<BiddingRequestResponse>(HttpStatusCode.OK, HttpMethod.Get, $"{Requests}/{row.Id}", buyer);
            await Expect(HttpStatusCode.Conflict, HttpMethod.Post, ExtendPath(row.Id), buyer, Input(current));
            Assert.False(await db.BiddingExtensions.AnyAsync(extension => extension.BiddingRequestId == row.Id));
        }
        var nearMaximum = await Publish(buyer, await Draft(buyer));
        var end = DateTimeOffset.MaxValue.AddMinutes(-2);
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE dbo.BiddingRequests SET EndAtUtc = {end} WHERE Id = {nearMaximum.Id}");
        var nearMaximumVersion = await Read<BiddingRequestResponse>(HttpStatusCode.OK, HttpMethod.Get,
            $"{Requests}/{nearMaximum.Id}", buyer);
        await Expect(HttpStatusCode.BadRequest, HttpMethod.Post, ExtendPath(nearMaximum.Id), buyer, Input(nearMaximumVersion, 3));
        Assert.Equal(end, await db.BiddingRequests.Where(row => row.Id == nearMaximum.Id).Select(row => row.EndAtUtc).SingleAsync());
        Assert.False(await db.BiddingExtensions.AnyAsync(row => row.BiddingRequestId == nearMaximum.Id));
        var document = scope.ServiceProvider.GetRequiredService<ISwaggerProvider>().GetSwagger("v1");
        Assert.Equal(new[] { "200", "400", "401", "403", "404", "409" },
            document.Paths[Requests + "/{id}/extend"].Operations![HttpMethod.Post].Responses!.Keys.Order());
    }

    [Fact]
    public async Task ExactDeadlineAndCrossingDuringSaveBothLeaveDataUnchanged()
    {
        var buyer = await BuyerToken();
        var request = await Publish(buyer, await Draft(buyer));
        foreach (var beforeDeadline in new[] { false, true })
        {
            await using var scope = fixture.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var actor = await db.BiddingRequests.Where(row => row.Id == request.Id).Select(row => row.BuyerId).SingleAsync();
            var service = ActivatorUtilities.CreateInstance<BiddingRequestService>(scope.ServiceProvider,
                new DeadlineClock(request.EndAtUtc!.Value, beforeDeadline));
            var result = await service.ExtendAsync(actor, request.Id, Input(request), default);
            Assert.Equal(BiddingRequestOutcome.Conflict, result.Outcome);
            Assert.Contains(beforeDeadline ? "before the extension" : "Only open", result.Error);
            var stored = await db.BiddingRequests.AsNoTracking().SingleAsync(row => row.Id == request.Id);
            Assert.Equal(request.EndAtUtc, stored.EndAtUtc);
            Assert.Equal(request.RowVersion, stored.RowVersion);
            Assert.False(await db.BiddingExtensions.AnyAsync(row => row.BiddingRequestId == request.Id));
        }
    }

    [Fact]
    public async Task ConcurrentExtensionsCancellationAndSupplierMutationsRespectRequestLock()
    {
        var buyer = await BuyerToken();
        var supplier = await NewSupplier();
        var request = await Publish(buyer, await Draft(buyer));
        var extension = Send(HttpMethod.Post, ExtendPath(request.Id), buyer, Input(request));
        var otherExtension = Send(HttpMethod.Post, ExtendPath(request.Id), buyer, Input(request));
        var submit = Send(HttpMethod.Post, $"{SupplierRequests}/{request.Id}/bids", supplier.Token, Quote(supplier.Product, request));
        var batch = await Task.WhenAll(extension, otherExtension, submit);
        using var responseA = batch[0];
        using var responseB = batch[1];
        using var submission = batch[2];
        Assert.Single(batch[..2], message => message.StatusCode == HttpStatusCode.OK);
        Assert.Single(batch[..2], message => message.StatusCode == HttpStatusCode.Conflict);
        Assert.Equal(HttpStatusCode.Created, submission.StatusCode);

        var cancellation = await Publish(buyer, await Draft(buyer));
        var pair = await Task.WhenAll(
            Send(HttpMethod.Post, ExtendPath(cancellation.Id), buyer, Input(cancellation)),
            Send(HttpMethod.Post, $"{Requests}/{cancellation.Id}/cancel", buyer,
                new { operationId = Guid.NewGuid(), cancellation.RowVersion, reason = "Cancelled" }));
        using var ext = pair[0];
        using var cancel = pair[1];
        Assert.Single(pair, message => message.StatusCode == HttpStatusCode.OK);
        Assert.Single(pair, message => message.StatusCode == HttpStatusCode.Conflict);

        foreach (var mutation in new[] { "revise", "withdraw" })
        {
            var target = await Publish(buyer, await Draft(buyer));
            var bid = await Submit(supplier, target);
            var change = mutation == "revise"
                ? Send(HttpMethod.Put, $"{Bids}/{bid.Id}", supplier.Token, Quote(supplier.Product, target) with { RowVersion = bid.RowVersion })
                : Send(HttpMethod.Post, $"{Bids}/{bid.Id}/withdraw", supplier.Token,
                    new WithdrawSupplierBid { OperationId = Guid.NewGuid(), RowVersion = bid.RowVersion, Reason = "Withdraw" });
            var responses = await Task.WhenAll(change, Send(HttpMethod.Post, ExtendPath(target.Id), buyer, Input(target)));
            using var changed = responses[0];
            using var extended = responses[1];
            Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
            Assert.Equal(HttpStatusCode.OK, extended.StatusCode);
        }

        using var scope = fixture.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.Equal(1, await db.BiddingExtensions.CountAsync(row => row.BiddingRequestId == request.Id));
        Assert.Equal(ext.IsSuccessStatusCode ? 1 : 0,
            await db.BiddingExtensions.CountAsync(row => row.BiddingRequestId == cancellation.Id));
    }

    [Fact]
    public async Task TimelinePagesAuthoritativeQuotationAndExtensionHistoryAgainstTheCurrentDeadline()
    {
        var buyer = await BuyerToken();
        var supplier = await NewSupplier();
        var admin = fixture.IssueToken(fixture.AdminUserId, UserRoles.Admin);
        var original = await Read<AdminBiddingSettingsResponse>(HttpStatusCode.OK, HttpMethod.Get, Settings, admin);
        var policy = await ChangeSettings(admin, original, original.Settings with { MaximumExtensions = 2, AwardWindowMinutes = 120 });
        try
        {
            var request = await Publish(buyer, await Draft(buyer));
            await ChangeSettings(admin, policy, policy.Settings with { AwardWindowMinutes = 30 });
            var bid = await Submit(supplier, request);
            var revision = bid;
            for (var index = 2; index <= 3; index++)
                revision = await Read<SupplierBidResponse>(HttpStatusCode.OK, HttpMethod.Put, $"{Bids}/{bid.Id}", supplier.Token,
                    Quote(supplier.Product, request) with { RowVersion = revision.RowVersion, RevisionReason = "Private revision marker" });

            var first = await Read<BiddingExtensionResponse>(HttpStatusCode.OK, HttpMethod.Post,
                ExtendPath(request.Id), buyer, Input(request, 15));
            var second = await Read<BiddingExtensionResponse>(HttpStatusCode.OK, HttpMethod.Post,
                ExtendPath(request.Id), buyer, Input(request with { RowVersion = first.RowVersion }, 20));
            var withdrawn = await Read<SupplierBidResponse>(HttpStatusCode.OK, HttpMethod.Post, $"{Bids}/{bid.Id}/withdraw",
                supplier.Token, new WithdrawSupplierBid { OperationId = Guid.NewGuid(), RowVersion = revision.RowVersion, Reason = "Private withdrawal marker" });

            await using var scope = fixture.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var before = await CommerceSnapshot(db, bid.Id, supplier.Product);
            var path = $"{Requests}/{request.Id}/timeline";
            using var raw = await Send(HttpMethod.Get, path, buyer, null);
            Assert.Equal(HttpStatusCode.OK, raw.StatusCode);
            Assert.True(raw.Headers.CacheControl?.NoStore);
            var json = await raw.Content.ReadAsStringAsync();
            var timeline = (await raw.Content.ReadFromJsonAsync<BiddingTimelineResponse>())!;
            Assert.DoesNotContain("Private revision marker", json, StringComparison.Ordinal);
            Assert.DoesNotContain("Private withdrawal marker", json, StringComparison.Ordinal);
            Assert.DoesNotContain("snapshot", json, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("supplierId", json, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("changedByAdminUserId", json, StringComparison.OrdinalIgnoreCase);

            Assert.Equal(BiddingRequestStatus.Open, timeline.EffectiveStatus);
            Assert.Equal(9, timeline.TotalEventCount);
            Assert.Equal(new[]
            {
                BiddingTimelineEventType.RequestCreated, BiddingTimelineEventType.RequestPublished,
                BiddingTimelineEventType.BiddingOpened, BiddingTimelineEventType.QuotationSubmitted,
                BiddingTimelineEventType.QuotationRevised, BiddingTimelineEventType.QuotationRevised,
                BiddingTimelineEventType.DeadlineExtended, BiddingTimelineEventType.DeadlineExtended,
                BiddingTimelineEventType.QuotationWithdrawn
            }, timeline.HistoricalEvents.Select(row => row.EventType));
            Assert.Equal(timeline.HistoricalEvents[1].OccurredAtUtc, timeline.HistoricalEvents[2].OccurredAtUtc);
            Assert.Equal(BiddingTimelineEventSource.Derived, timeline.HistoricalEvents[2].EventSource);
            Assert.Equal(bid.CreatedAtUtc, timeline.HistoricalEvents[3].OccurredAtUtc);
            Assert.Equal(bid.Id, timeline.HistoricalEvents[3].QuotationId);
            Assert.Equal(new int?[] { 2, 3 }, timeline.HistoricalEvents.Skip(4).Take(2).Select(row => row.RevisionNumber));
            Assert.All(timeline.HistoricalEvents.Where(row => row.EventType != BiddingTimelineEventType.BiddingOpened),
                row => Assert.Equal(BiddingTimelineEventSource.Persisted, row.EventSource));
            Assert.Equal(withdrawn.WithdrawnAtUtc, timeline.HistoricalEvents[^1].OccurredAtUtc);
            var firstEvent = timeline.HistoricalEvents[6];
            var secondEvent = timeline.HistoricalEvents[7];
            Assert.Equal(first.PreviousEndAtUtc, firstEvent.PreviousEndAtUtc);
            Assert.Equal(first.NewEndAtUtc, firstEvent.NewEndAtUtc);
            Assert.Equal(first.ExtendedAtUtc, firstEvent.OccurredAtUtc);
            Assert.Equal(first.Reason, firstEvent.Reason);
            Assert.Equal(15, firstEvent.ExtensionMinutes);
            Assert.Equal(1, firstEvent.ExtensionNumber);
            Assert.Equal(first.NewEndAtUtc, secondEvent.PreviousEndAtUtc);
            Assert.Equal(second.NewEndAtUtc, secondEvent.NewEndAtUtc);
            Assert.Equal(2, secondEvent.ExtensionNumber);
            Assert.Equal(second.NewEndAtUtc, timeline.UpcomingMilestones[0].ExpectedAtUtc);
            Assert.Equal(second.NewEndAtUtc.AddMinutes(120), timeline.UpcomingMilestones[1].ExpectedAtUtc);

            var combined = new List<BiddingTimelineEvent>();
            for (var page = 1; page <= 6; page++)
            {
                var slice = await Read<BiddingTimelineResponse>(HttpStatusCode.OK, HttpMethod.Get,
                    path + $"?page={page}&pageSize=2", buyer);
                Assert.Equal(9, slice.TotalEventCount);
                Assert.InRange(slice.HistoricalEvents.Count, 0, 2);
                Assert.Equal(timeline.UpcomingMilestones.ToArray(), slice.UpcomingMilestones.ToArray());
                combined.AddRange(slice.HistoricalEvents);
            }
            Assert.Equal(timeline.HistoricalEvents.ToArray(), combined.ToArray());
            Assert.Equal(before, await CommerceSnapshot(db, bid.Id, supplier.Product));

            var actor = await db.BiddingRequests.Where(row => row.Id == request.Id).Select(row => row.BuyerId).SingleAsync();
            var atStart = await At(request.StartAtUtc!.Value);
            Assert.Equal(BiddingRequestStatus.Open, atStart.EffectiveStatus);
            Assert.Contains(atStart.HistoricalEvents, row => row.EventType == BiddingTimelineEventType.BiddingOpened &&
                row.OccurredAtUtc == request.StartAtUtc);
            var atOldDeadline = await At(request.EndAtUtc!.Value);
            Assert.Equal(BiddingRequestStatus.Open, atOldDeadline.EffectiveStatus);
            Assert.DoesNotContain(atOldDeadline.HistoricalEvents, row => row.EventType == BiddingTimelineEventType.BiddingClosed);
            var atNewDeadline = await At(second.NewEndAtUtc);
            Assert.Equal(BiddingRequestStatus.Closed, atNewDeadline.EffectiveStatus);
            var closed = Assert.Single(atNewDeadline.HistoricalEvents, row => row.EventType == BiddingTimelineEventType.BiddingClosed);
            Assert.Equal(second.NewEndAtUtc, closed.OccurredAtUtc);
            Assert.Equal(BiddingTimelineEventSource.Derived, closed.EventSource);
            Assert.Equal(BiddingTimelineMilestoneType.CalculatedAwardDeadline, Assert.Single(atNewDeadline.UpcomingMilestones).MilestoneType);

            async Task<BiddingTimelineResponse> At(DateTimeOffset now)
            {
                var service = ActivatorUtilities.CreateInstance<BiddingRequestService>(scope.ServiceProvider, new DeadlineClock(now, false));
                return (await service.GetTimelineAsync(actor, request.Id, new(), default))!;
            }
        }
        finally
        {
            var current = await Read<AdminBiddingSettingsResponse>(HttpStatusCode.OK, HttpMethod.Get, Settings, admin);
            await ChangeSettings(admin, current, original.Settings);
        }
    }

    [Fact]
    public async Task TimelineReadRacingExtensionUsesEitherCompleteDeadlineVersion()
    {
        var buyer = await BuyerToken();
        var request = await Publish(buyer, await Draft(buyer));
        var path = $"{Requests}/{request.Id}/timeline";
        var reading = Read<BiddingTimelineResponse>(HttpStatusCode.OK, HttpMethod.Get, path, buyer);
        var extending = Read<BiddingExtensionResponse>(HttpStatusCode.OK, HttpMethod.Post,
            ExtendPath(request.Id), buyer, Input(request));
        await Task.WhenAll(reading, extending);
        var observed = await reading;
        var committed = await extending;
        var extension = observed.HistoricalEvents.SingleOrDefault(row => row.EventType == BiddingTimelineEventType.DeadlineExtended);
        var deadline = observed.UpcomingMilestones.Single(row => row.MilestoneType == BiddingTimelineMilestoneType.BiddingDeadline);
        Assert.Equal(extension is null ? request.EndAtUtc : committed.NewEndAtUtc, deadline.ExpectedAtUtc);
        Assert.Equal(extension is null ? 3 : 4, observed.TotalEventCount);
        var after = await Read<BiddingTimelineResponse>(HttpStatusCode.OK, HttpMethod.Get, path, buyer);
        Assert.Single(after.HistoricalEvents, row => row.EventType == BiddingTimelineEventType.DeadlineExtended);
        Assert.Equal(committed.NewEndAtUtc, after.UpcomingMilestones[0].ExpectedAtUtc);
    }

    private sealed class DeadlineClock(DateTimeOffset deadline, bool startsBeforeDeadline) : TimeProvider
    {
        private int _reads;
        public override DateTimeOffset GetUtcNow() =>
            ++_reads == 1 && startsBeforeDeadline ? deadline.AddTicks(-1) : deadline;
    }

    private static string ExtendPath(long id) => $"{Requests}/{id}/extend";
    private static ExtendBiddingRequest Input(BiddingRequestResponse request, int minutes = 10) =>
        new() { OperationId = Guid.NewGuid(), ExtensionMinutes = minutes, Reason = "  Additional quotation time  ", RowVersion = request.RowVersion };

    private async Task<string> BuyerToken()
    {
        var buyer = await fixture.CreateUserAsync(UserRoles.Buyer);
        return fixture.IssueToken(buyer.UserId, UserRoles.Buyer);
    }

    private async Task<(string Token, int Product)> NewSupplier()
    {
        var account = await fixture.CreateSupplierAsync(SupplierApprovalStatus.Approved, categoryIds: [fixture.RegistrationCategoryId]);
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var product = new Product { SupplierId = account.SupplierId, CategoryId = fixture.RegistrationCategoryId,
            Name = "Keyboard", Description = "Stock for bidding", Price = 200, StockQuantity = 10, CreatedAt = DateTime.UtcNow };
        db.Add(product);
        db.Entry(product).Property(nameof(Product.Status)).CurrentValue = ProductStatus.Published;
        await db.SaveChangesAsync();
        return (fixture.IssueToken(account.UserId, UserRoles.Supplier), product.Id);
    }

    private Task<BiddingRequestResponse> Draft(string buyer, DateTimeOffset? start = null) =>
        Read<BiddingRequestResponse>(HttpStatusCode.Created, HttpMethod.Post, Requests, buyer,
            new SaveBiddingDraft { Title = "Extension test", DeliveryLocation = "Location", RequestedStartAtUtc = start,
                Items = [new() { CategoryId = fixture.RegistrationCategoryId, ProductName = "Keyboard",
                    Quantity = 2, Specifications = "USB" }] });

    private Task<BiddingRequestResponse> Publish(string buyer, BiddingRequestResponse request) =>
        Read<BiddingRequestResponse>(HttpStatusCode.OK, HttpMethod.Post, $"{Requests}/{request.Id}/publish", buyer,
            new { operationId = Guid.NewGuid(), request.RowVersion });

    private static SaveSupplierBid Quote(int product, BiddingRequestResponse request) => new()
    {
        OperationId = Guid.NewGuid(),
        Items = [new() { BiddingRequestItemId = request.Items[0].Id, ProductId = product,
            Quantity = request.Items[0].Quantity, UnitPrice = 15, DeliveryDays = 2, WarrantyMonths = 12 }]
    };

    private Task<SupplierBidResponse> Submit((string Token, int Product) supplier, BiddingRequestResponse request) =>
        Read<SupplierBidResponse>(HttpStatusCode.Created, HttpMethod.Post, $"{SupplierRequests}/{request.Id}/bids",
            supplier.Token, Quote(supplier.Product, request));

    private Task<AdminBiddingSettingsResponse> ChangeSettings(string admin, AdminBiddingSettingsResponse current,
        BiddingSettingsResponse settings) => Read<AdminBiddingSettingsResponse>(HttpStatusCode.OK, HttpMethod.Put,
            Settings, admin, new UpdateBiddingSettingsRequest { ExpectedCurrentVersionId = current.Id,
                ChangeReason = "Extension test", Settings = settings });

    private static async Task<string> CommerceSnapshot(ApplicationDbContext db, long bidId, int productId)
    {
        var bid = await db.SupplierBids.AsNoTracking().Where(row => row.Id == bidId).Select(row => new
        {
            row.RowVersion, row.Status, row.TotalAmount, row.CurrentRevisionNumber,
            Items = row.Items.OrderBy(item => item.Id).Select(item => new { item.Id, item.UnitPrice, item.Quantity }).ToArray(),
            Revisions = row.Revisions.OrderBy(revision => revision.Id).Select(revision => revision.Snapshot).ToArray()
        }).SingleAsync();
        var product = await db.Set<Product>().Where(row => row.Id == productId)
            .Select(row => new { row.Price, row.StockQuantity }).SingleAsync();
        return System.Text.Json.JsonSerializer.Serialize(new { bid, product, Orders = await db.Orders.CountAsync() });
    }

    private async Task<T> Read<T>(HttpStatusCode code, HttpMethod method, string path, string token, object? body = null)
    {
        using var response = await Send(method, path, token, body);
        Assert.Equal(code, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }

    private async Task Expect(HttpStatusCode code, HttpMethod method, string path, string? token, object? body = null)
    {
        using var response = await Send(method, path, token, body);
        Assert.Equal(code, response.StatusCode);
    }

    private async Task<HttpResponseMessage> Send(HttpMethod method, string path, string? token, object? body)
    {
        using var request = new HttpRequestMessage(method, path);
        if (token is not null)
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (body is not null)
            request.Content = JsonContent.Create(body);
        return await fixture.Client.SendAsync(request);
    }
}
