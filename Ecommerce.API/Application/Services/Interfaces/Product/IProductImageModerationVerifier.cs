using System.Data.Common;
using Ecommerce_Backend.Domain.Enums.Product;

namespace Ecommerce_Backend.Application.Services.Interfaces.Product;

public sealed record ProductImageModerationExpectedState(
    int ProductId,
    int ImageId,
    string StorageKey,
    ProductImageModerationStatus ModerationStatus,
    string? RejectionReason,
    int DisplayOrder,
    bool IsPrimary);

public enum ProductImageModerationVerificationOutcome
{
    ExpectedState,
    Unknown
}

public interface IProductImageModerationVerifier
{
    Task<ProductImageModerationVerificationOutcome> VerifyAsync(
        DbConnection originalConnection,
        ProductImageModerationExpectedState expected,
        Guid operationId);
}
