using System.Data.Common;

namespace Ecommerce_Backend.Application.Services.Interfaces.Product;

public enum ProductImageReorderVerificationOutcome
{
    DesiredOrder,
    PreviousOrder,
    Unknown
}

public interface IProductImageReorderVerifier
{
    Task<ProductImageReorderVerificationOutcome> VerifyAsync(
        DbConnection originalConnection,
        int productId,
        IReadOnlyList<int> desiredOrder,
        IReadOnlyList<int> previousOrder,
        Guid reorderId);
}
