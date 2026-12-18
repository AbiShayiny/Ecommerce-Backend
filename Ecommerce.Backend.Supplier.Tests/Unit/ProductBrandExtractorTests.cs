using Ecommerce_Backend.Application.DTOs.Product;
using Ecommerce_Backend.Application.Services.Implementations.Product;
using Xunit;

namespace Ecommerce.Backend.Supplier.Tests.Unit;

public sealed class ProductBrandExtractorTests
{
    [Fact]
    public void ExtractsBrandCaseInsensitivelyAndTrimsWhitespace()
    {
        ProductSpecificationDto[] specifications = [new() { Key = " Brand ", Value = " ASUS " }];
        Assert.Equal("ASUS", ProductBrandExtractor.FromSpecifications(specifications));
    }

    [Theory]
    [InlineData("Samsung; RAM: 8GB; Storage: 256GB; Display: 6.6 inch", "Samsung")]
    [InlineData(" Apple ; RAM : 6GB ", "Apple")]
    [InlineData("ASUS", "ASUS")]
    public void ExtractsCleanAndClearlyStructuredBrands(string value, string expected)
    {
        Assert.Equal(expected, ProductBrandExtractor.FromSpecifications([new() { Key = "Brand", Value = value }]));
    }

    [Theory]
    [InlineData("")]
    [InlineData("Samsung; Apple")]
    [InlineData("Samsung; RAM:")]
    [InlineData("Samsung; : 8GB")]
    [InlineData("Samsung; RAM: 8GB;")]
    [InlineData("Samsung\nApple")]
    public void RejectsMissingOrAmbiguousValues(string value)
    {
        Assert.Null(ProductBrandExtractor.FromSpecifications([new() { Key = "Brand", Value = value }]));
    }

    [Fact]
    public void MissingOrConflictingBrandsAreNotInvented()
    {
        Assert.Null(ProductBrandExtractor.FromSpecifications(null));
        ProductSpecificationDto[] specifications = [
            new() { Key = "Brand", Value = "ASUS" },
            new() { Key = "brand", Value = "Dell" }
        ];
        Assert.Null(ProductBrandExtractor.FromSpecifications(specifications));
        Assert.Null(ProductBrandExtractor.FromSpecifications([
            new() { Key = "Brand", Value = "ASUS" },
            new() { Key = "brand", Value = "Samsung; unknown" }
        ]));
    }

    [Fact]
    public void DraftAndUpdatePersistBrandFromSpecifications()
    {
        var product = ProductDraftMapper.Map(new CreateProductRequest {
            Name = "Laptop", Description = "Demo", CategoryId = 3, Price = 10,
            StockQuantity = 1, WarrantyDurationMonths = 12,
            Specifications = [new() { Key = "Brand", Value = " ASUS " }]
        }, 1, DateTime.UtcNow);
        Assert.Equal("ASUS", product.Brand);
        var request = new UpdateProductRequest {
            Name = "Laptop", Description = "Demo", CategoryId = 3, Price = 10,
            StockQuantity = 1, ExpectedStockQuantity = 1, WarrantyDurationMonths = 12,
            Specifications = [new() { Key = "brand", Value = "Dell" }]
        };
        Assert.True(ProductUpdateMapper.Apply(product, request, DateTime.UtcNow));
        Assert.Equal("Dell", product.Brand);
    }

    [Fact]
    public void CombinedBrandIsExtractedOnCreateAndUpdateWithoutChangingSpecifications()
    {
        const string initial = "Samsung; RAM: 8GB; Storage: 256GB";
        var product = ProductDraftMapper.Map(new CreateProductRequest {
            Name = "Phone", Description = "Demo", CategoryId = 3, Price = 10,
            StockQuantity = 1, WarrantyDurationMonths = 12,
            Specifications = [new() { Key = "Brand", Value = initial }]
        }, 1, DateTime.UtcNow);
        Assert.Equal("Samsung", product.Brand);
        Assert.Equal(initial, Assert.Single(product.Specifications).Value);
        const string updated = "Apple; RAM: 6GB; Display: 6.1 inch";
        Assert.True(ProductUpdateMapper.Apply(product, new UpdateProductRequest {
            Name = "Phone", Description = "Demo", CategoryId = 3, Price = 10,
            StockQuantity = 1, ExpectedStockQuantity = 1, WarrantyDurationMonths = 12,
            Specifications = [new() { Key = "Brand", Value = updated }]
        }, DateTime.UtcNow));
        Assert.Equal("Apple", product.Brand);
        Assert.Equal(updated, Assert.Single(product.Specifications).Value);
    }

    [Fact]
    public void AmbiguousUpdateDoesNotInventOrOverwriteExistingBrand()
    {
        var product = ProductDraftMapper.Map(new CreateProductRequest {
            Name = "Phone", Description = "Demo", CategoryId = 3, Price = 10,
            StockQuantity = 1, WarrantyDurationMonths = 12,
            Specifications = [new() { Key = "Brand", Value = "Samsung" }]
        }, 1, DateTime.UtcNow);
        Assert.True(ProductUpdateMapper.Apply(product, new UpdateProductRequest {
            Name = "Phone", Description = "Demo", CategoryId = 3, Price = 10,
            StockQuantity = 1, ExpectedStockQuantity = 1, WarrantyDurationMonths = 12,
            Specifications = [new() { Key = "Brand", Value = "Apple; Samsung" }]
        }, DateTime.UtcNow));
        Assert.Equal("Samsung", product.Brand);
        Assert.Equal("Apple; Samsung", Assert.Single(product.Specifications).Value);
    }
}
