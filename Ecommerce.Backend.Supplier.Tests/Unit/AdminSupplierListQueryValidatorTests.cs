using Ecommerce_Backend.Application.DTOs.Supplier;
using Ecommerce_Backend.Application.Validators.Supplier;
using Ecommerce_Backend.Domain.Enums.Supplier;
using Xunit;

namespace Ecommerce.Backend.Supplier.Tests.Unit;

public sealed class AdminSupplierListQueryValidatorTests
{
    private readonly AdminSupplierListQueryValidator _validator = new();

    [Fact]
    public void DefaultsAndMaximumPageSizeAreValid()
    {
        var defaults = new AdminSupplierListQuery();
        Assert.Equal(1, defaults.Page);
        Assert.Equal(20, defaults.PageSize);
        Assert.True(_validator.Validate(defaults).IsValid);

        var maximum = _validator.Validate(new AdminSupplierListQuery { PageSize = 100 });
        Assert.True(maximum.IsValid);
    }

    [Theory]
    [InlineData(0, 20)]
    [InlineData(-1, 20)]
    [InlineData(1, 0)]
    [InlineData(1, 101)]
    public void InvalidPageAndPageSizeAreRejected(int page, int pageSize)
    {
        var result = _validator.Validate(new AdminSupplierListQuery { Page = page, PageSize = pageSize });

        Assert.False(result.IsValid);
    }

    [Fact]
    public void UndefinedApprovalStatusIncludingNumericValueIsRejected()
    {
        var result = _validator.Validate(new AdminSupplierListQuery
        {
            ApprovalStatus = (SupplierApprovalStatus)999
        });

        Assert.Contains(result.Errors, error => error.PropertyName == nameof(AdminSupplierListQuery.ApprovalStatus));
    }

    [Fact]
    public void SearchFieldsAreLimitedAfterTrimming()
    {
        var valid = _validator.Validate(new AdminSupplierListQuery
        {
            BusinessName = $"  {new string('a', 100)}  ",
            AccountEmail = new string('b', 100)
        });
        Assert.True(valid.IsValid);

        var invalid = _validator.Validate(new AdminSupplierListQuery
        {
            BusinessName = new string('a', 101)
        });
        Assert.Contains(invalid.Errors, error => error.PropertyName == nameof(AdminSupplierListQuery.BusinessName));
    }

    [Fact]
    public void PaginationOffsetBeyondEfSkipRangeIsRejected()
    {
        var result = _validator.Validate(new AdminSupplierListQuery
        {
            Page = int.MaxValue,
            PageSize = 100
        });

        Assert.Contains(result.Errors, error => error.PropertyName == nameof(AdminSupplierListQuery.Page));
    }
}
