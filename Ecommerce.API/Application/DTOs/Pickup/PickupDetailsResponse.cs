namespace Ecommerce_Backend.Application.DTOs.Pickup;

public sealed record PickupDetailsResponse(
    Guid OrderId,
    string SupplierBusinessName,
    string OrderPaymentState,
    PickupPaymentResponse Payment,
    string PickupStatus,
    PickupCollectionLocationResponse? CollectionLocation,
    string? Instructions,
    PickupEligibilityResponse Eligibility,
    DateTime? ReadyAtUtc,
    DateTime? CollectedAtUtc);

public sealed record PickupPaymentResponse(
    string Method, string Status, decimal AmountDue, string Currency, DateTime? ConfirmedAtUtc);

public sealed record PickupCollectionLocationResponse(string Address, string District);

public sealed record PickupEligibilityResponse(
    bool CanArriveForPickup, bool CanConfirmCollection, IReadOnlyList<string> ReasonCodes);
