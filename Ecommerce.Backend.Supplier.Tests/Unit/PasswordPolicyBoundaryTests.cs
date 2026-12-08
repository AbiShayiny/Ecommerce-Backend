using System.ComponentModel.DataAnnotations;
using Ecommerce_Backend;
using Ecommerce_Backend.Application.DTOs.Auth;
using Ecommerce_Backend.Application.DTOs.Supplier;
using Ecommerce_Backend.Application.Validators.Auth;
using Ecommerce_Backend.Application.Validators.Supplier;
using Ecommerce_Backend.Domain.Entities.Identity;
using Ecommerce_Backend.Infrastructure.Data.Seed;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Ecommerce.Backend.Supplier.Tests.Unit;

public sealed class PasswordPolicyBoundaryTests
{
    [Theory]
    [InlineData(0, false)]
    [InlineData(7, false)]
    [InlineData(8, true)]
    [InlineData(15, true)]
    [InlineData(128, true)]
    [InlineData(129, false)]
    public async Task NewPasswordValidationUsesSameBounds(int length, bool expected)
    {
        var password = new string('x', length);
        var buyer = new RegisterBuyerRequest { Password = password };
        var supplierDto = new SupplierRegistrationRequest { Password = password };
        Assert.Equal(expected, ValidProperty(buyer, nameof(buyer.Password), password));
        Assert.Equal(expected, ValidProperty(supplierDto, nameof(supplierDto.Password), password));

        var supplier = new RegisterSupplierRequest { CategoryIds = Array.Empty<int>(), NicFrontDocument = null!, NicBackDocument = null!, Password = password, ConfirmPassword = password };
        var supplierErrors = new RegisterSupplierRequestValidator().Validate(supplier).Errors;
        Assert.Equal(expected, !supplierErrors.Any(e => e.PropertyName == nameof(supplier.Password)));
        var reset = new PasswordResetConfirmRequest { Email = "person@example.test", Token = "token", NewPassword = password, ConfirmPassword = password };
        var resetErrors = new PasswordResetConfirmRequestValidator().Validate(reset).Errors;
        Assert.Equal(expected, !resetErrors.Any(e => e.PropertyName == nameof(reset.NewPassword)));
        Assert.Equal(expected, length >= IdentityAdminSeeder.MinPasswordLength && length <= IdentityAdminSeeder.MaxPasswordLength);

        var key = Convert.ToBase64String(Enumerable.Range(0, 64).Select(i => (byte)i).ToArray());
        await using var app = Program.BuildApplication(new[] { "--environment=Development", "--ConnectionStrings:EcommerceDatabase=Server=(localdb)\\MSSQLLocalDB;Database=ValidationOnly;Trusted_Connection=True;TrustServerCertificate=True", "--Jwt:Issuer=tests", "--Jwt:Audience=tests", $"--Jwt:SigningKey={key}" }, false);
        using var scope = app.Services.CreateScope();
        var manager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var result = await manager.PasswordValidators.Single().ValidateAsync(manager, new ApplicationUser(), password);
        // Identity enforces the minimum; application entry points enforce the maximum.
        Assert.Equal(length >= 8, result.Succeeded);
    }

    [Fact]
    public void PasswordConfirmationMismatchIsRejected()
    {
        var reset = new PasswordResetConfirmRequest { Email = "person@example.test", Token = "token", NewPassword = "abcdefgh", ConfirmPassword = "different" };
        Assert.Contains(new PasswordResetConfirmRequestValidator().Validate(reset).Errors, e => e.PropertyName == nameof(reset.ConfirmPassword));
        var supplier = new RegisterSupplierRequest { CategoryIds = Array.Empty<int>(), NicFrontDocument = null!, NicBackDocument = null!, Password = "abcdefgh", ConfirmPassword = "different" };
        Assert.Contains(new RegisterSupplierRequestValidator().Validate(supplier).Errors, e => e.PropertyName == nameof(supplier.ConfirmPassword));
        var buyer = new RegisterBuyerRequest { Password = "abcdefgh", ConfirmPassword = "different" };
        Assert.False(ValidProperty(buyer, nameof(buyer.ConfirmPassword), buyer.ConfirmPassword));
    }

    private static bool ValidProperty(object instance, string name, object? value) =>
        Validator.TryValidateProperty(value, new ValidationContext(instance) { MemberName = name }, new List<ValidationResult>());
}
