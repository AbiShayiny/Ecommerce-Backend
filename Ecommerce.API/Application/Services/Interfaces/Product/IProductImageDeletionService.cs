using System.Security.Claims;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;

namespace Ecommerce_Backend.Application.Services.Interfaces.Product;

public enum ProductImageDeletionStatus
{
    Deleted,
    Unauthorized,
    Forbidden,
    NotFound,
    Conflict,
    DatabaseUnavailable,
    PersistenceOutcomeUnknown
}

public sealed record ProductImageDeletionResult(ProductImageDeletionStatus Status);

public interface IProductImageDeletionService
{
    Task<ProductImageDeletionResult> DeleteAsync(
        int productId,
        int imageId,
        ClaimsPrincipal principal,
        AuthenticatedJwtAccount account,
        Guid sessionId,
        CancellationToken cancellationToken);
}
