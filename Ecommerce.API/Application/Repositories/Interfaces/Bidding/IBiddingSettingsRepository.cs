using Ecommerce_Backend.Domain.Entities.Bidding;

namespace Ecommerce_Backend.Application.Repositories.Interfaces.Bidding;

public interface IBiddingSettingsRepository
{
    Task<ReverseBiddingSettingsVersion> GetCurrentAsync(CancellationToken cancellationToken);
    Task<ReverseBiddingSettingsVersion?> GetVersionAsync(long versionId, CancellationToken cancellationToken);
    Task<bool> TryAppendAsync(ReverseBiddingSettingsVersion version, CancellationToken cancellationToken);
}
