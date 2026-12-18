using Ecommerce_Backend.Application.DTOs.Product;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;

namespace Ecommerce_Backend.Application.Services.Interfaces.Product
{
    public enum CreateProductDraftStatus
    {
        Created,
        Forbidden,
        InvalidCategory
    }

    public sealed record CreateProductDraftResult(
        CreateProductDraftStatus Status, SupplierProductDetailResponse? Product = null);

    public enum SupplierProductDetailStatus
    {
        Found,
        Forbidden,
        NotFound
    }

    public sealed record SupplierProductDetailResult(
        SupplierProductDetailStatus Status, SupplierProductDetailResponse? Product = null);

    public enum UpdateProductStatus
    {
        Updated,
        Forbidden,
        NotFound,
        InvalidCategory,
        StockChanged,
        ProductSuspended,
        PublicationRequirementsNotMet
    }

    public sealed record UpdateProductResult(
        UpdateProductStatus Status, SupplierProductDetailResponse? Product = null);

    public enum DeactivateProductStatus
    {
        Deactivated,
        Forbidden,
        NotFound,
        InvalidPublicationTransition
    }

    public sealed record DeactivateProductResult(
        DeactivateProductStatus Status, SupplierProductStateResponse? Product = null);

    public enum PublishProductStatus
    {
        Published,
        Forbidden,
        NotFound,
        ProductSuspended,
        PublicationRequirementsNotMet,
        InvalidPublicationTransition
    }

    public sealed record PublishProductResult(
        PublishProductStatus Status, SupplierProductStateResponse? Product = null);

    public interface IProductService
    {
        Task<IReadOnlyList<string>> ListBrandsAsync(int? categoryId, CancellationToken cancellationToken);
        Task<PublishProductResult> PublishOwnedAsync(
            int productId, AuthenticatedJwtAccount account, CancellationToken cancellationToken);

        Task<DeactivateProductResult> DeactivateOwnedAsync(
            int productId, AuthenticatedJwtAccount account, CancellationToken cancellationToken);

        Task<UpdateProductResult> UpdateOwnedAsync(
            int productId,
            AuthenticatedJwtAccount account,
            UpdateProductRequest request,
            CancellationToken cancellationToken);

        Task<CreateProductDraftResult> CreateDraftAsync(
            AuthenticatedJwtAccount account,
            CreateProductRequest request,
            CancellationToken cancellationToken);

        /// <summary>
        /// Returns the public catalogue and accurate pagination metadata for the supplied query.
        /// Includes eligible published products with zero stock.
        /// </summary>
        Task<ProductPageResponse> ListPublishedAsync(
            ProductListQuery query,
            CancellationToken cancellationToken);

        /// <summary>Returns public details for the product, or null when missing or ineligible.</summary>
        Task<ProductDetailResponse?> GetPublicDetailAsync(
            int productId,
            CancellationToken cancellationToken);

        /// <summary>
        /// Resolves the eligible Supplier from the authenticated account and reads their Product.
        /// </summary>
        Task<SupplierProductDetailResult> GetOwnedDetailAsync(
            int productId,
            AuthenticatedJwtAccount account,
            CancellationToken cancellationToken);

        /// <summary>Returns the authenticated Supplier's page, or null when the Supplier is ineligible.</summary>
        Task<SupplierProductPageResponse?> ListOwnedProductsAsync(
            AuthenticatedJwtAccount account,
            SupplierProductListQuery query,
            CancellationToken cancellationToken);
    }
}
