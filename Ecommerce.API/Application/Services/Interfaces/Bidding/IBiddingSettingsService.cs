using Ecommerce_Backend.Application.DTOs.Bidding;
using Ecommerce_Backend.Domain.Entities.Bidding;

namespace Ecommerce_Backend.Application.Services.Interfaces.Bidding;

public interface IBiddingSettingsService
{
    Task<ReverseBiddingSettingsVersion> GetCurrentVersionAsync(CancellationToken cancellationToken);
    Task<ReverseBiddingSettingsVersion?> GetVersionAsync(long versionId, CancellationToken cancellationToken);
    Task<AdminBiddingSettingsResponse> GetAdminSettingsAsync(CancellationToken cancellationToken);
    Task<BiddingSettingsResponse> GetBuyerSettingsAsync(CancellationToken cancellationToken);
    Task<AdminBiddingSettingsResponse?> UpdateAsync(
        Guid adminUserId, UpdateBiddingSettingsRequest request, CancellationToken cancellationToken);
}
