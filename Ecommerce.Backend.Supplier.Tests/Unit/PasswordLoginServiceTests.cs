using System.IdentityModel.Tokens.Jwt;
using System.Text;
using Ecommerce.Backend.Supplier.Tests.TestDoubles;
using Ecommerce_Backend.Application.DTOs.Auth;
using Ecommerce_Backend.Application.Services.Implementations.Auth;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Ecommerce_Backend.Domain.Constants;
using Ecommerce_Backend.Domain.Entities.Identity;
using Ecommerce_Backend.Infrastructure.ExternalServices.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.IdentityModel.Tokens;
using Xunit;

namespace Ecommerce.Backend.Supplier.Tests.Unit;

public sealed class PasswordLoginServiceTests
{
    [Fact]
    public async Task AdminLoginStillIssuesAdminRoleToken()
    {
        var user = new ApplicationUser
        {
            Id = Guid.NewGuid(),
            Email = "admin@example.test",
            IsActive = true
        };
        var userManager = new FakeUserManager { User = user, Roles = [UserRoles.Admin] };
        var signInManager = new FakeSignInManager(userManager);
        var tokenService = new RealJwtTokenService();
        var service = new PasswordLoginService(userManager, signInManager, tokenService);

        var response = await service.LoginAsync(new LoginRequest
        {
            Email = user.Email!,
            Password = "valid-password"
        });

        Assert.NotNull(response);
        Assert.Equal(UserRoles.Admin, response.Role);
        Assert.True(signInManager.LockoutOnFailure);
        var token = new JwtSecurityTokenHandler().ReadJwtToken(response.AccessToken);
        Assert.Equal(UserRoles.Admin, token.Claims.Single(claim => claim.Type == "role").Value);
    }

    [Fact]
    public async Task SupplierRoleRemainsDeniedByAdminLoginService()
    {
        var user = new ApplicationUser
        {
            Id = Guid.NewGuid(),
            Email = "supplier@example.test",
            IsActive = true
        };
        var userManager = new FakeUserManager { User = user, Roles = [UserRoles.Supplier] };
        var signInManager = new FakeSignInManager(userManager);
        var service = new PasswordLoginService(userManager, signInManager, new RealJwtTokenService());

        var response = await service.LoginAsync(new LoginRequest
        {
            Email = user.Email!,
            Password = "valid-password"
        });

        Assert.Null(response);
        Assert.Equal(0, signInManager.PasswordCheckCalls);
    }

    private sealed class RealJwtTokenService : IJwtTokenService
    {
        private readonly JwtTokenService _inner = new(
            "admin-login-regression",
            "admin-login-regression-client",
            new SymmetricSecurityKey(Encoding.UTF8.GetBytes(new string('a', 32))));

        public AccessTokenIssuanceResult IssueAccessToken(Guid userId, string role) =>
            _inner.IssueAccessToken(userId, role);
    }
}
