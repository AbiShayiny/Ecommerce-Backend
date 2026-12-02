using Ecommerce_Backend.Application.DTOs.Pickup;

namespace Ecommerce_Backend.Application.Services.Interfaces.Pickup;

public interface IPickupReadService
{
    Task<PickupReadResult> FindOwnedAsync(Guid orderId, Guid buyerUserId, CancellationToken cancellationToken);
}

public sealed record PickupReadResult(PickupDetailsResponse? Details, bool PaymentRecordInconsistent = false);
