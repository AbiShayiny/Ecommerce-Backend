using Ecommerce_Backend.Application.DTOs.Bidding;
using Ecommerce_Backend.Domain.Entities.Bidding;
using Microsoft.EntityFrameworkCore.Storage;

namespace Ecommerce_Backend.Application.Repositories.Interfaces.Bidding;

public interface IBiddingRequestRepository
{
    Task<int?> FindBuyerIdAsync(Guid userId, CancellationToken cancellationToken);
    Task<BiddingRequest?> FindAsync(int buyerId, long id, bool forUpdate, CancellationToken cancellationToken);
    Task<BiddingRequest?> FindForUpdateAsync(long id, CancellationToken cancellationToken);
    Task<BiddingLifecycleRow?> FindLifecycleAsync(int? buyerId, long id, CancellationToken cancellationToken);
    Task<BiddingTimelineHeader?> FindTimelineForUpdateAsync(int? buyerId, long id, CancellationToken cancellationToken);
    Task<int?> FindAwardWindowMinutesAsync(long settingsVersionId, CancellationToken cancellationToken);
    Task<(IReadOnlyList<BiddingTimelineRow> Events, long TotalCount)> ListTimelineEventsAsync(long requestId,
        BiddingTimelineQuery query, DateTimeOffset now, DateTimeOffset? openedAt, DateTimeOffset? closedAt,
        CancellationToken cancellationToken);
    Task<(BiddingLifecycleSettings? Settings, int Used)> ReadExtensionStateAsync(
        long requestId, long? settingsVersionId, CancellationToken cancellationToken);
    void AddExtension(BiddingExtension extension);
    Task<bool> HasActiveBidsAsync(long id, CancellationToken cancellationToken);
    Task<(IReadOnlyList<ComparisonQuotationRow> Quotations, int TotalCount)> ListComparisonQuotationsAsync(
        long requestId, BiddingComparisonQuery query, CancellationToken cancellationToken);
    IAsyncEnumerable<ComparisonQuotationRow> ReadComparisonQuotationsAsync(
        long requestId, CancellationToken cancellationToken);
    IAsyncEnumerable<AwardQuotationRow> ReadAwardQuotationsAsync(long requestId, int[] categoryIds,
        DateTimeOffset now, CancellationToken cancellationToken, long[]? bidIds = null);
    Task<BiddingRequestPage> ListAsync(int buyerId, BiddingRequestQuery query, DateTimeOffset now,
        CancellationToken cancellationToken);
    Task<IDbContextTransaction> BeginWriteAsync(CancellationToken cancellationToken);
    void Add(BiddingRequest request);
    void Remove(BiddingRequest request);
    void MarkDraftEdited(BiddingRequest request);
    Task SaveAsync(CancellationToken cancellationToken);
}

public sealed record ComparisonQuotationRow(long Id, int SupplierId, string SupplierBusinessName,
    int RevisionNumber, decimal TotalAmount, string? Terms, DateTimeOffset SubmittedAtUtc, DateTimeOffset RevisedAtUtc,
    IReadOnlyList<BiddingComparisonOffer> Items);

public sealed record AwardQuotationRow(long Id, int SupplierId, string BusinessName, bool SupplierAvailable,
    int RevisionNumber, byte[] RowVersion, decimal TotalAmount, IReadOnlyList<AwardQuotationLineRow> Items);

public sealed record AwardQuotationLineRow(long Id, long RequestItemId, int ProductId, int Quantity,
    decimal UnitPrice, decimal LineTotal, int WarrantyMonths, int DeliveryDays, int? ProductOwnerId,
    string? ProductName, int? ProductCategoryId, int? AvailableStock, bool InBiddingCatalogue);

public sealed record BiddingLifecycleRow(BiddingRequest Request, BiddingLifecycleSettings? Settings,
    BiddingLifecycleQuotationCounts Quotations, int ExtensionsUsed = 0, DateTimeOffset? AwardedAtUtc = null);

public sealed record BiddingTimelineHeader(BiddingRequest Request, int? AwardWindowMinutes);

public sealed record BiddingTimelineRow(int EventType, DateTimeOffset OccurredAtUtc, long SourceId,
    long? QuotationId, int? RevisionNumber, int? ExtensionNumber, DateTimeOffset? PreviousEndAtUtc,
    DateTimeOffset? NewEndAtUtc, int? ExtensionMinutes, string? Reason);
