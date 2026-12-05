using Ecommerce_Backend.Application.DTOs.Review;
using Ecommerce_Backend.Application.Validators.Review;
using Xunit;

namespace Ecommerce.Backend.Supplier.Tests.Unit;

public sealed class ProductReviewsQueryValidatorTests
{
    [Fact]
    public void DefaultsAreValid()
    {
        var query = new ProductReviewsQuery();

        Assert.Equal(1, query.Page);
        Assert.Equal(20, query.PageSize);
        Assert.True(new ProductReviewsQueryValidator().Validate(query).IsValid);
    }

    [Theory]
    [InlineData(0, 20, false)]
    [InlineData(-1, 20, false)]
    [InlineData(1, 0, false)]
    [InlineData(1, 101, false)]
    [InlineData(1, 1, true)]
    [InlineData(int.MaxValue, 100, true)]
    public void ValidatesPageBounds(int page, int pageSize, bool isValid)
    {
        var query = new ProductReviewsQuery { Page = page, PageSize = pageSize };

        Assert.Equal(isValid, new ProductReviewsQueryValidator().Validate(query).IsValid);
    }
}
