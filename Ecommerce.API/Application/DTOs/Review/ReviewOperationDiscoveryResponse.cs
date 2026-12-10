namespace Ecommerce_Backend.Application.DTOs.Review;

/// <summary>
/// A bounded set of durable commits for one Buyer-owned order item. An empty set only
/// means there is no receipt for an operation-ID-backed commit; it does not prove that
/// an older request without an operation ID did not change the review.
/// </summary>
public sealed record ReviewOperationDiscoveryResponse(
    IReadOnlyList<ReviewOperationReceiptResponse> Items);

public sealed record ReviewOperationReceiptResponse(
    string OperationId,
    string Action,
    Guid OrderId,
    int ProductId,
    string ReviewId,
    string? Version,
    DateTimeOffset CompletedAtUtc);
