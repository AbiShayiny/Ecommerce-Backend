using Ecommerce_Backend.Application.DTOs.Auth;
using Ecommerce_Backend.Application.Validators.Auth;
using Xunit;

namespace Ecommerce.Backend.Supplier.Tests.Unit;

public sealed class PasswordResetConfirmRequestValidatorTests
{
    private readonly PasswordResetConfirmRequestValidator _validator = new();

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not-an-email")]
    public async Task RejectsMissingOrInvalidEmail(string? email)
    {
        var result = await _validator.ValidateAsync(WithEmail(email));

        Assert.Contains(result.Errors, failure => failure.PropertyName == nameof(PasswordResetConfirmRequest.Email));
    }

    [Fact]
    public async Task RejectsMissingAndOverlongTokens()
    {
        var missing = await _validator.ValidateAsync(WithToken(null));
        var overlong = await _validator.ValidateAsync(
            WithToken(new string('x', PasswordResetConfirmRequestValidator.MaximumTokenLength + 1)));

        Assert.Contains(missing.Errors, failure => failure.PropertyName == nameof(PasswordResetConfirmRequest.Token));
        Assert.Contains(overlong.Errors, failure => failure.PropertyName == nameof(PasswordResetConfirmRequest.Token));
    }

    [Fact]
    public async Task RequiresMatchingAndBoundedPasswords()
    {
        var missingPassword = await _validator.ValidateAsync(new PasswordResetConfirmRequest
        {
            Email = "person@example.test",
            Token = "token",
            NewPassword = null,
            ConfirmPassword = null
        });
        var missingConfirmation = await _validator.ValidateAsync(new PasswordResetConfirmRequest
        {
            Email = "person@example.test",
            Token = "token",
            NewPassword = "NewPasswordThatIsLongEnough!",
            ConfirmPassword = null
        });
        var mismatch = await _validator.ValidateAsync(new PasswordResetConfirmRequest
        {
            Email = "person@example.test",
            Token = "token",
            NewPassword = "NewPasswordThatIsLongEnough!",
            ConfirmPassword = "DifferentPasswordThatIsLongEnough!"
        });
        var overlong = await _validator.ValidateAsync(new PasswordResetConfirmRequest
        {
            Email = "person@example.test",
            Token = "token",
            NewPassword = new string('x', PasswordResetConfirmRequestValidator.MaximumPasswordLength + 1),
            ConfirmPassword = new string('x', PasswordResetConfirmRequestValidator.MaximumPasswordLength + 1)
        });

        Assert.Contains(missingPassword.Errors, failure => failure.PropertyName == nameof(PasswordResetConfirmRequest.NewPassword));
        Assert.Contains(missingConfirmation.Errors, failure => failure.PropertyName == nameof(PasswordResetConfirmRequest.ConfirmPassword));
        Assert.Contains(mismatch.Errors, failure => failure.PropertyName == nameof(PasswordResetConfirmRequest.ConfirmPassword));
        Assert.Contains(overlong.Errors, failure => failure.PropertyName == nameof(PasswordResetConfirmRequest.NewPassword));
    }

    private static PasswordResetConfirmRequest ValidRequest() => new()
    {
        Email = "person@example.test",
        Token = "valid-token-shape",
        NewPassword = "NewPasswordThatIsLongEnough!",
        ConfirmPassword = "NewPasswordThatIsLongEnough!"
    };

    private static PasswordResetConfirmRequest WithEmail(string? email) => new()
    {
        Email = email,
        Token = "valid-token-shape",
        NewPassword = "NewPasswordThatIsLongEnough!",
        ConfirmPassword = "NewPasswordThatIsLongEnough!"
    };

    private static PasswordResetConfirmRequest WithToken(string? token) => new()
    {
        Email = "person@example.test",
        Token = token,
        NewPassword = "NewPasswordThatIsLongEnough!",
        ConfirmPassword = "NewPasswordThatIsLongEnough!"
    };
}
