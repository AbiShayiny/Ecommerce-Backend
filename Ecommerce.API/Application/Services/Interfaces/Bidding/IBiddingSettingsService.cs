using Ecommerce_Backend.Application.DTOs.Bidding;

namespace Ecommerce_Backend.Application.Services.Interfaces.Bidding;

public interface IBiddingSettingsService
{
    Task<AdminBiddingSettingsResponse> GetAdminSettingsAsync(CancellationToken cancellationToken);
    Task<BiddingSettingsResponse> GetBuyerSettingsAsync(CancellationToken cancellationToken);
    Task<AdminBiddingSettingsResponse?> UpdateAsync(
        Guid adminUserId, UpdateBiddingSettingsRequest request, CancellationToken cancellationToken);
}
