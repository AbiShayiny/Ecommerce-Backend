using Ecommerce_Backend.Application.DTOs.Buyer;
using Ecommerce_Backend.Application.Repositories.Interfaces.Buyer;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;

namespace Ecommerce_Backend.Application.Services.Interfaces.Buyer;

public interface IBuyerProfileService
{
    Task<BuyerProfileResponse?> FindOwnedAsync(Guid applicationUserId, CancellationToken cancellationToken);
    Task<BuyerProfileUpdateResult> ReplaceOwnedAsync(
        AuthenticatedJwtAccount account, Guid sessionId, UpdateBuyerProfileRequest request, byte[] expectedVersion, CancellationToken cancellationToken);
}
