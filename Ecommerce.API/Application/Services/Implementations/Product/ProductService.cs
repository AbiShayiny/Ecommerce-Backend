using Ecommerce_Backend.Application.DTOs.Product;
using Ecommerce_Backend.Application.Repositories.Interfaces.Product;

namespace Ecommerce_Backend.Application.Services.Implementations.Product
{
    public sealed class ProductService
    {
        private readonly IProductRepository _repository;

        public ProductService(IProductRepository repository)
        {
            ArgumentNullException.ThrowIfNull(repository);
            _repository = repository;
        }

        public async Task<ProductPageResponse> ListPublishedAsync(
            ProductListQuery query,
            CancellationToken cancellationToken)
        {
            var (items, totalCount) = await _repository.ListPublishedAsync(query, cancellationToken);
            var pageSize = query.PageSize;
            var totalPages = (int)(((long)totalCount + pageSize - 1) / pageSize);

            return new ProductPageResponse
            {
                Items = items,
                Page = query.Page,
                PageSize = pageSize,
                TotalCount = totalCount,
                TotalPages = totalPages
            };
        }

        public async Task<ProductDetailResponse?> GetDetailAsync(
            int productId,
            int? viewerSupplierId,
            CancellationToken cancellationToken)
        {
            var published = await _repository.GetPublishedDetailAsync(productId, cancellationToken);
            if (published is not null || viewerSupplierId is null)
            {
                return published;
            }

            return await _repository.GetOwnedDraftDetailAsync(
                productId, viewerSupplierId.Value, cancellationToken);
        }

        public async Task<ProductDetailResponse?> GetPublicDetailAsync(
            int productId,
            CancellationToken cancellationToken)
        {
            var product = await _repository.GetPublicDetailProductAsync(productId, cancellationToken);
            return product is null ? null : PublicProductDetailMapper.Map(product);
        }

        public async Task<SupplierProductDetailResponse?> GetOwnedDetailAsync(
            int productId,
            int supplierId,
            CancellationToken cancellationToken)
        {
            var product = await _repository.GetOwnedDetailProductAsync(productId, supplierId, cancellationToken);
            return product is null ? null : SupplierProductDetailMapper.Map(product);
        }

        public async Task<SupplierProductPageResponse> ListOwnedProductsAsync(
            int supplierId,
            SupplierProductListQuery query,
            CancellationToken cancellationToken)
        {
            var (items, totalCount) = await _repository.ListOwnedProductsAsync(supplierId, query, cancellationToken);
            var pageSize = query.PageSize;
            var totalPages = (int)(((long)totalCount + pageSize - 1) / pageSize);

            return new SupplierProductPageResponse
            {
                Items = items.Select(SupplierProductMapper.Map).ToArray(),
                Page = query.Page,
                PageSize = pageSize,
                TotalCount = totalCount,
                TotalPages = totalPages
            };
        }
    }
}
