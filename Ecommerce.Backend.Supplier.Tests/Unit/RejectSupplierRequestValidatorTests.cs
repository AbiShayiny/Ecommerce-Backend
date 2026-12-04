using Ecommerce_Backend.Application.DTOs.Supplier;
using Ecommerce_Backend.Application.Validators.Supplier;
using Xunit;

namespace Ecommerce.Backend.Supplier.Tests.Unit;

public sealed class RejectSupplierRequestValidatorTests
{
    private readonly RejectSupplierRequestValidator _validator = new();

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\t\r\n")]
    public void RejectsEmptyOrWhitespaceReason(string reason)
    {
        var result = _validator.Validate(new RejectSupplierRequest { RejectionReason = reason });

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, error => error.PropertyName == nameof(RejectSupplierRequest.RejectionReason));
    }

    [Fact]
    public void RejectsReasonLongerThanOneThousandCharacters()
    {
        var result = _validator.Validate(new RejectSupplierRequest
        {
            RejectionReason = new string('x', 1001)
        });

        Assert.False(result.IsValid);
    }

    [Fact]
    public void AcceptsReasonAtMaximumLength()
    {
        var result = _validator.Validate(new RejectSupplierRequest
        {
            RejectionReason = new string('x', 1000)
        });

        Assert.True(result.IsValid);
    }
}
