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
    public async Task BuyerLoginUsesIdentityAndIssuesBuyerSessionToken()
    {
        var user = new ApplicationUser { Id = Guid.NewGuid(), Email = "buyer@example.test", IsActive = true, SecurityStamp = Guid.NewGuid().ToString("N") };
        var manager = new FakeUserManager { User = user, Roles = [UserRoles.Buyer] };
        var signIn = new FakeSignInManager(manager);
        var sessions = new FakeAuthSessionService();
        var result = await new PasswordLoginService(manager, signIn, new RealJwtTokenService(), sessions)
            .LoginAsync(new LoginRequest { Email = user.Email, Password = "valid-password" });
        Assert.NotNull(result);
        Assert.Equal(user.Id, result.Response.UserId);
        Assert.Equal(UserRoles.Buyer, result.Response.Role);
        Assert.Equal(UserRoles.Buyer, new JwtSecurityTokenHandler().ReadJwtToken(result.Response.AccessToken).Claims.Single(c => c.Type == "role").Value);
        Assert.Equal(1, signIn.PasswordCheckCalls);
        Assert.True(signIn.LockoutOnFailure);
        Assert.Equal(1, sessions.CreateSessionCalls);
    }

    [Theory]
    [InlineData("unknown")]
    [InlineData("inactive")]
    [InlineData("locked")]
    [InlineData("password")]
    [InlineData("multiple")]
    [InlineData("unsupported")]
    [InlineData("session")]
    public async Task BuyerLoginRejectsIneligibleAccounts(string condition)
    {
        var user = new ApplicationUser { Id = Guid.NewGuid(), Email = "buyer@example.test", IsActive = condition != "inactive", SecurityStamp = Guid.NewGuid().ToString("N") };
        var manager = new FakeUserManager { User = condition == "unknown" ? null : user, IsLockedOut = condition == "locked", Roles = condition switch { "multiple" => [UserRoles.Buyer, UserRoles.Admin], "unsupported" => ["Other"], _ => [UserRoles.Buyer] } };
        var signIn = new FakeSignInManager(manager) { PasswordResult = condition == "password" ? SignInResult.Failed : SignInResult.Success };
        var sessions = new FakeAuthSessionService { RejectSessionCreation = condition == "session" };
        var result = await new PasswordLoginService(manager, signIn, new RealJwtTokenService(), sessions)
            .LoginAsync(new LoginRequest { Email = user.Email, Password = "test-password" });
        Assert.Null(result);
        Assert.Equal(condition == "session" ? 1 : 0, sessions.CreateSessionCalls);
    }
    [Fact]
    public async Task AdminLoginStillIssuesAdminRoleToken()
    {
        var user = new ApplicationUser
        {
            Id = Guid.NewGuid(),
            Email = "admin@example.test",
            IsActive = true, SecurityStamp = Guid.NewGuid().ToString("N")
        };
        var userManager = new FakeUserManager { User = user, Roles = [UserRoles.Admin] };
        var signInManager = new FakeSignInManager(userManager);
        var tokenService = new RealJwtTokenService();
        var service = new PasswordLoginService(userManager, signInManager, tokenService, new FakeAuthSessionService());

        var response = await service.LoginAsync(new LoginRequest
        {
            Email = user.Email!,
            Password = "valid-password"
        });

        Assert.NotNull(response);
        Assert.Equal(UserRoles.Admin, response.Response.Role);
        Assert.True(signInManager.LockoutOnFailure);
        var token = new JwtSecurityTokenHandler().ReadJwtToken(response.Response.AccessToken);
        Assert.Equal(UserRoles.Admin, token.Claims.Single(claim => claim.Type == "role").Value);
    }

    [Fact]
    public async Task SupplierRoleUsesSessionBackedGenericLogin()
    {
        var user = new ApplicationUser
        {
            Id = Guid.NewGuid(),
            Email = "supplier@example.test",
            IsActive = true,
            SecurityStamp = Guid.NewGuid().ToString("N")
        };
        var userManager = new FakeUserManager { User = user, Roles = [UserRoles.Supplier] };
        var signInManager = new FakeSignInManager(userManager);
        var service = new PasswordLoginService(userManager, signInManager,
            new RealJwtTokenService(), new FakeAuthSessionService());

        var result = await service.LoginAsync(new LoginRequest
        {
            Email = user.Email!,
            Password = "valid-password"
        });

        Assert.NotNull(result);
        Assert.Equal(UserRoles.Supplier, result.Response.Role);
        Assert.Equal(1, signInManager.PasswordCheckCalls);
        var token = new JwtSecurityTokenHandler().ReadJwtToken(result.Response.AccessToken);
        Assert.Equal(UserRoles.Supplier, token.Claims.Single(claim => claim.Type == "role").Value);
        Assert.Contains(token.Claims, claim => claim.Type == "sid");
        Assert.Contains(token.Claims, claim => claim.Type == "token_version");
    }
    private sealed class RealJwtTokenService : IJwtTokenService
    {
        private readonly JwtTokenService _inner = new(
            "admin-login-regression",
            "admin-login-regression-client",
            new SymmetricSecurityKey(Encoding.UTF8.GetBytes(new string('a', 32))));

        public AccessTokenIssuanceResult IssueAccessToken(Guid userId, string role, Guid sessionId, long tokenVersion) =>
            _inner.IssueAccessToken(userId, role, sessionId, tokenVersion);
    }
}
