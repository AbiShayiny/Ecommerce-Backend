using System.Data.Common;

namespace Ecommerce_Backend.Application.Services.Interfaces.Product;

public enum ProductImagePersistenceVerificationOutcome
{
    Committed,
    NotCommitted,
    Unknown
}

public readonly record struct ProductImagePersistenceIdentity(
    int Id,
    int ProductId,
    string StorageKey);

public interface IProductImagePersistenceVerifier
{
    Task<ProductImagePersistenceVerificationOutcome> VerifyAsync(
        DbConnection originalConnection,
        ProductImagePersistenceIdentity expected,
        Guid uploadId);
}
