using System.ComponentModel.DataAnnotations;
using Ecommerce_Backend.Application.DTOs.Admin;
using Xunit;

namespace Ecommerce.Backend.Supplier.Tests.Unit;

public sealed class AdminPendingProductImagesQueryTests
{
    [Fact]
    public void DefaultsMatchAdminPaginationContract()
    {
        var query = new AdminPendingProductImagesQuery();

        Assert.Equal(1, query.Page);
        Assert.Equal(25, query.PageSize);
        Assert.Empty(Validate(query));
    }

    [Theory]
    [InlineData(0, 25)]
    [InlineData(-1, 25)]
    [InlineData(1, 0)]
    [InlineData(1, -1)]
    [InlineData(1, 101)]
    [InlineData(int.MaxValue, 100)]
    public void RejectsInvalidBoundsAndOverflowingOffsets(int page, int pageSize)
    {
        var query = new AdminPendingProductImagesQuery { Page = page, PageSize = pageSize };

        Assert.NotEmpty(Validate(query));
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(8, 100)]
    [InlineData(int.MaxValue, 1)]
    public void AcceptsSupportedNonOverflowingOffsets(int page, int pageSize)
    {
        var query = new AdminPendingProductImagesQuery { Page = page, PageSize = pageSize };

        Assert.Empty(Validate(query));
    }

    private static IReadOnlyList<ValidationResult> Validate(AdminPendingProductImagesQuery query)
    {
        var results = new List<ValidationResult>();
        Validator.TryValidateObject(query, new ValidationContext(query), results, validateAllProperties: true);
        return results;
    }
}
