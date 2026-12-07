using Ecommerce_Backend.Application.DTOs.Bidding;
using Ecommerce_Backend.Application.Repositories.Interfaces.Bidding;
using Ecommerce_Backend.Application.Repositories.Interfaces.Product;
using Ecommerce_Backend.Application.Services.Interfaces.Bidding;
using Ecommerce_Backend.Application.Services.Interfaces.Category;
using Ecommerce_Backend.Domain.Entities.Bidding;
using Microsoft.EntityFrameworkCore;

namespace Ecommerce_Backend.Application.Services.Implementations.Bidding;

public sealed class BiddingRequestService(
    IBiddingRequestRepository repository,
    IBiddingSettingsService settings,
    ICategoryEligibilityService categories,
    IProductRepository products,
    TimeProvider clock) : IBiddingRequestService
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

    public Task<BiddingRequestResult> PublishAsync(int buyerId, long id, byte[] rowVersion,
        CancellationToken cancellationToken) =>
        MutateAsync(buyerId, id, rowVersion, async (request, _) =>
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
            return null;
        }, cancellationToken);

    public Task<BiddingRequestResult> CancelAsync(int buyerId, long id, byte[] rowVersion, string reason,
        CancellationToken cancellationToken) =>
        MutateAsync(buyerId, id, rowVersion, (request, now) =>
        {
            if (request.StatusAt(now) is not (BiddingRequestStatus.Scheduled or BiddingRequestStatus.Open))
                return Task.FromResult<BiddingRequestResult?>(Conflict("This request is ineligible for cancellation."));

            request.Cancel(reason.Trim(), now);
            return Task.FromResult<BiddingRequestResult?>(null);
        }, cancellationToken);

    private async Task<BiddingRequestResult> MutateAsync(int buyerId, long id, byte[] rowVersion,
        Func<BiddingRequest, DateTimeOffset, Task<BiddingRequestResult?>> mutate, CancellationToken cancellationToken)
    {
        await using var transaction = await repository.BeginWriteAsync(cancellationToken);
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
            await transaction.CommitAsync(cancellationToken);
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
