using Ecommerce_Backend.Application.DTOs.Buyer;
using Ecommerce_Backend.Application.Repositories.Interfaces.Buyer;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Ecommerce_Backend.Application.Services.Interfaces.Buyer;

namespace Ecommerce_Backend.Application.Services.Implementations.Buyer;

public sealed class BuyerProfileService(IBuyerRepository buyers) : IBuyerProfileService
{
    public Task<BuyerProfileResponse?> FindOwnedAsync(Guid applicationUserId, CancellationToken cancellationToken) =>
        buyers.FindProfileAsync(applicationUserId, cancellationToken);

    public Task<BuyerProfileUpdateResult> ReplaceOwnedAsync(
        AuthenticatedJwtAccount account, Guid sessionId, UpdateBuyerProfileRequest request, byte[] expectedVersion, CancellationToken cancellationToken) =>
        buyers.ReplaceProfileAsync(account.UserId, account.TokenVersion, sessionId, request, expectedVersion, cancellationToken);
}
