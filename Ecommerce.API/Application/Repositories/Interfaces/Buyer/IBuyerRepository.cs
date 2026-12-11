using Ecommerce_Backend.Application.DTOs.Buyer;
using BuyerEntity = Ecommerce_Backend.Domain.Entities.Buyer.Buyer;

namespace Ecommerce_Backend.Application.Repositories.Interfaces.Buyer;

public interface IBuyerRepository
{
    Task AddAsync(BuyerEntity buyer, CancellationToken cancellationToken = default);
    Task<BuyerProfileResponse?> FindProfileAsync(Guid applicationUserId, CancellationToken cancellationToken);
    Task<BuyerProfileUpdateResult> ReplaceProfileAsync(
        Guid applicationUserId, long tokenVersion, Guid sessionId, UpdateBuyerProfileRequest request, byte[] expectedVersion, CancellationToken cancellationToken);
}

public sealed record BuyerProfileUpdateResult(BuyerProfileResponse? Profile, bool IsIneligible = false, bool IsStale = false, bool IsUnauthorized = false);
