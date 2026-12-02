namespace Ecommerce_Backend.Application.DTOs.Pickup;

public sealed record PickupTransitionResponse(
    Guid OrderId, string PickupStatus, DateTime? ReadyAtUtc, DateTime? CollectedAtUtc);
