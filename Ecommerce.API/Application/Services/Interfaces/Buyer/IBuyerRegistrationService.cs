using Ecommerce_Backend.Application.DTOs.Auth;

namespace Ecommerce_Backend.Application.Services.Interfaces.Buyer;

public interface IBuyerRegistrationService
{
    Task<BuyerRegistrationResult> RegisterAsync(
        RegisterBuyerRequest request,
        CancellationToken cancellationToken = default);
}

public enum BuyerRegistrationStatus
{
    Succeeded,
    DuplicateEmail,
    InvalidRequest
}

public sealed record BuyerRegistrationResult(
    BuyerRegistrationStatus Status,
    Guid? UserId = null);
