using System.Data.Common;

namespace Ecommerce_Backend.Application.Services.Interfaces.Product;

public enum ProductImageDeletionVerificationOutcome
{
    Deleted,
    NotDeleted,
    Unknown
}

public interface IProductImageDeletionVerifier
{
    Task<ProductImageDeletionVerificationOutcome> VerifyAsync(
        DbConnection originalConnection,
        ProductImagePersistenceIdentity expected,
        Guid deletionId);
}
