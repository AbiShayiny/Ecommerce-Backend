using Ecommerce_Backend.Application.Repositories.Interfaces.Product;
using Ecommerce_Backend.Domain.Entities.Product;
using Ecommerce_Backend.Domain.Enums.Product;

namespace Ecommerce_Backend.Application.Services.Implementations.Admin;

public sealed class AdminProductModerationService(IProductModerationRepository products)
{
    public Task<ProductModerationStatus?> DecideAsync(
        int productId, Guid actorUserId, ProductModerationStatus decision, string? reason,
        CancellationToken cancellationToken) =>
        products.ModerateAsync(productId, product =>
        {
            var previousStatus = product.ModerationStatus;
            if (previousStatus == decision)
            {
                return null;
            }

            var now = DateTimeOffset.UtcNow;
            var changed = decision switch
            {
                ProductModerationStatus.Suspended => product.TrySuspend(reason, now.UtcDateTime),
                ProductModerationStatus.Active => product.TryReinstate(),
                _ => throw new ArgumentOutOfRangeException(nameof(decision))
            };

            return changed ? new ProductModerationAudit
            {
                Id = Guid.NewGuid(),
                ProductId = product.Id,
                ActorUserId = actorUserId,
                PreviousStatus = previousStatus,
                NewStatus = product.ModerationStatus,
                Reason = product.SuspensionReason,
                OccurredAtUtc = now
            } : null;
        }, cancellationToken);
}
