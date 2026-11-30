using Ecommerce_Backend.Application.DTOs.Product;

namespace Ecommerce_Backend.Application.Services.Interfaces.Product
{
    public interface IProductService
    {
        /// <summary>
        /// Creates a Draft for a Supplier verified through the shared Auth and eligibility contracts.
        /// Checks category existence and assignment eligibility, sets the server-generated UTC creation time,
        /// maps validated specifications, and returns the persisted product.
        /// </summary>
        /// <param name="supplierId">The verified Supplier ID supplied by the authoritative identity integration.</param>
        /// <param name="request">Client-supplied draft fields. Ownership comes from the verified Supplier ID.</param>
        /// <param name="cancellationToken">Token for cancelling the operation.</param>
        /// <returns>
        /// The persisted response, or null for a missing or ineligible category.
        /// Authentication and unexpected database failures use their respective error paths.
        /// </returns>
        Task<SupplierProductResponse?> CreateDraftAsync(
            int supplierId,
            CreateProductRequest request,
            CancellationToken cancellationToken);

        /// <summary>
        /// Returns the public catalogue and accurate pagination metadata for the supplied query.
        /// Includes eligible published products with zero stock.
        /// </summary>
        Task<ProductPageResponse> ListPublishedAsync(
            ProductListQuery query,
            CancellationToken cancellationToken);

        /// <summary>
        /// Returns public details for anonymous callers and permits verified suppliers to view their own drafts.
        /// Returns null for missing or inaccessible products, including drafts owned by another supplier.
        /// The controller must set Cache-Control: private, no-store unless a separate caching design is approved.
        /// </summary>
        /// <param name="productId">The requested Product ID.</param>
        /// <param name="viewerSupplierId">The verified Supplier ID, or null when none is available.</param>
        /// <param name="cancellationToken">Token for cancelling the operation.</param>
        Task<ProductDetailResponse?> GetDetailAsync(
            int productId,
            int? viewerSupplierId,
            CancellationToken cancellationToken);

        /// <summary>Returns public details for the product, or null when missing or ineligible.</summary>
        Task<ProductDetailResponse?> GetPublicDetailAsync(
            int productId,
            CancellationToken cancellationToken);

        /// <summary>
        /// Returns details scoped to the Supplier ID obtained through verified authentication,
        /// or null when the product is missing or inaccessible.
        /// </summary>
        Task<SupplierProductDetailResponse?> GetOwnedDetailAsync(
            int productId,
            int supplierId,
            CancellationToken cancellationToken);

        /// <summary>Returns the requested page for a Supplier identified through verified authentication.</summary>
        Task<SupplierProductPageResponse> ListOwnedProductsAsync(
            int supplierId,
            SupplierProductListQuery query,
            CancellationToken cancellationToken);
    }
}
