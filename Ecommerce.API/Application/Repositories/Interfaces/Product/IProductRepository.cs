using Ecommerce_Backend.Application.DTOs.Product;
using ProductEntity = Ecommerce_Backend.Domain.Entities.Product.Product;

namespace Ecommerce_Backend.Application.Repositories.Interfaces.Product
{
    public interface IProductRepository
    {
        IQueryable<ProductEntity> SupplierBiddingProducts(int supplierId, int[] eligibleCategoryIds);
        IQueryable<ProductEntity> BiddingCatalogue(int[] eligibleCategoryIds);
        IQueryable<int> MarketplaceSupplierIds(DateTimeOffset now);

        /// <summary>
        /// Saves the complete draft and its specifications atomically and returns the persisted aggregate
        /// with database-generated IDs. The shared unit of work determines the save and transaction boundary.
        /// </summary>
        Task<ProductEntity> AddDraftAsync(
            ProductEntity draft,
            CancellationToken cancellationToken);

        /// <summary>
        /// Returns summaries of publicly eligible published products, including zero-stock items.
        /// Applies identical eligibility, search, category, and price filters to the page and total count.
        /// Sorts with Product ID as a stable tie-breaker and handles large page offsets safely.
        /// </summary>
        Task<(IReadOnlyList<ProductSummaryResponse> Items, int TotalCount)> ListPublishedAsync(
            ProductListQuery query,
            int[] eligibleCategoryIds,
            CancellationToken cancellationToken);

        /// <summary>
        /// Returns public details using the catalogue's eligibility rules, or null if missing or ineligible.
        /// </summary>
        Task<ProductDetailResponse?> GetPublishedDetailAsync(
            int productId,
            int[] eligibleCategoryIds,
            CancellationToken cancellationToken);

        /// <summary>Returns product-to-category mappings for publicly visible reference products.</summary>
        Task<Dictionary<int, int>> GetPublishedReferenceCategoriesAsync(
            int[] productIds, int[] eligibleCategoryIds, CancellationToken cancellationToken);

        /// <summary>
        /// Returns only the database-owned storage key for one Approved image attached to a
        /// Product that satisfies the public catalogue visibility predicate.
        /// </summary>
        Task<string?> GetPublicImageStorageKeyAsync(
            int productId,
            int imageId,
            int[] eligibleCategoryIds,
            CancellationToken cancellationToken);

        /// <summary>
        /// Returns the database-owned key for an image attached to the specified Product,
        /// without applying public catalogue or image moderation visibility rules.
        /// </summary>
        Task<string?> GetAdminImageStorageKeyAsync(
            int productId,
            int imageId,
            CancellationToken cancellationToken);

        /// <summary>
        /// Returns a read-only, untracked Product aggregate with complete Specifications and Images
        /// across all image moderation states. The database query must match the Product ID and the
        /// Supplier ID from verified authentication, regardless of Product lifecycle or moderation.
        /// Returns null for missing products or products the Supplier does not own.
        /// </summary>
        Task<ProductEntity?> GetOwnedDetailProductAsync(
            int productId,
            int supplierId,
            CancellationToken cancellationToken);

        /// <summary>
        /// Counts and projects the requested Supplier's filtered scalar Product page in SQL.
        /// </summary>
        /// <remarks>
        /// Search matches Name or Description. CategoryId filters by category, and MinPrice
        /// and MaxPrice apply independent inclusive bounds. Publication and moderation filters
        /// each apply only when provided.
        /// Availability filters StockQuantity using greater than zero for inStock, zero for
        /// outOfStock, and no stock filter for all. Apply CreatedFrom and CreatedTo independently
        /// to CreatedAt using the date boundaries and timezone agreed during persistence integration.
        /// Do not assume the server timezone. Map Sort explicitly to supported orderings with
        /// Product ID as the final tie-breaker. Count all matching products before returning
        /// only the requested Page and PageSize.
        /// </remarks>
        /// <param name="supplierId">The Supplier ID obtained through verified authentication.</param>
        /// <param name="query">Validated supplier list filters and pagination.</param>
        /// <param name="cancellationToken">The cancellation token for the lookup.</param>
        Task<(IReadOnlyList<SupplierProductListItemResponse> Items, int TotalCount)> ListOwnedProductsAsync(
            int supplierId,
            SupplierProductListQuery query,
            CancellationToken cancellationToken);

        /// <summary>Locks the Supplier's Product for a scalar write inside the caller's transaction.</summary>
        Task<ProductEntity?> LockOwnedProductAsync(int productId, int supplierId, CancellationToken cancellationToken);

        /// <summary>
        /// Locks and returns the tracked Product and its Specifications and Images for a supplier update.
        /// Returns null when the Product is missing or inaccessible.
        /// </summary>
        /// <remarks>
        /// Match both the Product ID and verified Supplier ID in the database query regardless of
        /// lifecycle or moderation state. The caller must own the write transaction.
        /// </remarks>
        /// <param name="productId">The Product ID to look up.</param>
        /// <param name="supplierId">The Supplier ID obtained through verified authentication.</param>
        /// <param name="cancellationToken">The cancellation token for the lookup.</param>
        Task<ProductEntity?> GetOwnedProductForUpdateAsync(
            int productId,
            int supplierId,
            CancellationToken cancellationToken);

        /// <summary>
        /// Looks up the Product ID in the database and returns a tracked Product entity for Admin
        /// image moderation, or null if missing. Load the complete Images collection, including
        /// Pending, Approved, and Rejected images, regardless of Product lifecycle or moderation
        /// status. Specifications are unnecessary for this lookup.
        /// </summary>
        /// <remarks>
        /// The application and API authorization layers must enforce Admin access separately.
        /// Persist tracked approval and rejection changes atomically, including the rejection reason,
        /// moderation status, and any primary flag cleared by the domain rejection rule.
        /// The concrete repository and shared unit of work are responsible for concurrency and persistence.
        /// </remarks>
        Task<ProductEntity?> GetProductForImageModerationAsync(
            int productId,
            CancellationToken cancellationToken);

        /// <summary>
        /// Matches both Product ID and verified Supplier ID in the database query and returns a
        /// tracked Product entity, or null if missing or inaccessible. Loads the complete Images
        /// collection, including Pending, Approved, and Rejected images, regardless of Product
        /// lifecycle or moderation status. Specifications are unnecessary for this lookup.
        /// </summary>
        /// <remarks>
        /// The full image collection supports primary selection, reordering, removal, and upload
        /// capacity checks. Commit image metadata changes atomically, preserving the single-primary
        /// rule on selection and persisting the complete order on reorder. Concurrent removals must
        /// leave at least one Approved image on Published products, and concurrent uploads must
        /// observe the five-image limit atomically. Transaction and concurrency mechanisms are
        /// deferred until shared persistence is available.
        /// </remarks>
        /// <param name="productId">The Product ID to look up.</param>
        /// <param name="supplierId">The Supplier ID obtained through verified authentication.</param>
        /// <param name="cancellationToken">The cancellation token for the lookup.</param>
        Task<ProductEntity?> GetOwnedProductForImageManagementAsync(
            int productId,
            int supplierId,
            CancellationToken cancellationToken);

        /// <summary>Reads only the state needed to reject ineligible uploads before file processing.</summary>
        Task<ProductEntity?> GetOwnedProductImageUploadPreflightAsync(
            int productId,
            int supplierId,
            CancellationToken cancellationToken);

        /// <summary>
        /// Locks the owned Product row using the catalogue write-lock protocol, then loads every image
        /// state. The caller must hold a transaction and acquire account/Supplier locks first.
        /// Every image mutation must use this order so count and display-order assignment serialize.
        /// </summary>
        Task<ProductEntity?> LockOwnedProductForImageUploadAsync(
            int productId,
            int supplierId,
            CancellationToken cancellationToken);

        /// <summary>
        /// Locks the owned Product row using the same write-lock protocol as upload and deletion,
        /// then loads the complete image collection for the reorder transaction.
        /// </summary>
        Task<ProductEntity?> LockOwnedProductForImageReorderingAsync(
            int productId,
            int supplierId,
            CancellationToken cancellationToken);

        /// <summary>
        /// Locks a Product row for an Admin Product Image moderation transaction, then loads its
        /// complete image collection. Account, role, and session locks must be acquired first.
        /// </summary>
        Task<ProductEntity?> LockProductForImageModerationAsync(
            int productId,
            CancellationToken cancellationToken);

        /// <summary>
        /// Queries by Product ID and returns a tracked Product entity, or null if missing.
        /// Includes Draft, Published, and Deactivated products in either Active or Suspended
        /// moderation states so suspended Products can be reinstated. Leaves Images and
        /// Specifications unloaded.
        /// </summary>
        /// <param name="productId">The Product ID to look up.</param>
        /// <param name="cancellationToken">The token used to cancel the database lookup.</param>
        Task<ProductEntity?> GetProductForAdminModerationAsync(
            int productId,
            CancellationToken cancellationToken);
    }
}
