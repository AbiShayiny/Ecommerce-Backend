using Ecommerce_Backend.Application.DTOs.Product;
using ProductEntity = Ecommerce_Backend.Domain.Entities.Product.Product;

namespace Ecommerce_Backend.Application.Services.Implementations.Product
{
    public static class ProductUpdateMapper
    {
        public static bool Apply(
            ProductEntity product,
            UpdateProductRequest request,
            DateTime updatedAtUtc)
        {
            ArgumentNullException.ThrowIfNull(product);
            ArgumentNullException.ThrowIfNull(request);

            if (updatedAtUtc.Kind != DateTimeKind.Utc)
            {
                throw new ArgumentException("The update timestamp must be UTC.", nameof(updatedAtUtc));
            }

            var name = request.Name.Trim();
            var description = request.Description.Trim();
            var brand = ProductBrandExtractor.FromSpecifications(request.Specifications) ?? product.Brand;
            var scalarsChanged = product.Name != name
                || product.Description != description
                || product.Brand != brand
                || product.CategoryId != request.CategoryId
                || product.Price != request.Price
                || product.StockQuantity != request.StockQuantity
                || product.WarrantyDurationMonths != request.WarrantyDurationMonths;

            // Replacement validates specification keys before the scalar fields are written.
            var specificationsChanged = ProductSpecificationMapper.Replace(product.Specifications, request.Specifications);
            if (!scalarsChanged && !specificationsChanged)
            {
                return false;
            }

            if (scalarsChanged)
            {
                product.Name = name;
                product.Description = description;
                product.Brand = brand;
                product.CategoryId = request.CategoryId;
                product.Price = request.Price;
                product.StockQuantity = request.StockQuantity;
                product.WarrantyDurationMonths = request.WarrantyDurationMonths;
            }

            product.UpdatedAt = updatedAtUtc;
            return true;
        }
    }
}
