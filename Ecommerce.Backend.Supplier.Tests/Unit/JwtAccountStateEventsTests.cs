using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Ecommerce.Backend.Supplier.Tests.TestDoubles;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Ecommerce_Backend.Configuration;
using Ecommerce_Backend.Domain.Constants;
using Ecommerce_Backend.Domain.Enums.Supplier;
using Ecommerce_Backend.Infrastructure.ExternalServices.Authentication;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Http;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using Xunit;

namespace Ecommerce.Backend.Supplier.Tests.Unit;

public sealed class JwtAccountStateEventsTests
{
    [Fact]
    public async Task ApprovedActiveSupplierWithCurrentSupplierRoleIsAllowed()
    {
        var (valid, account) = await ValidateAsync(
            UserRoles.Supplier, true, [UserRoles.Supplier], SupplierApprovalStatus.Approved);

        Assert.True(valid);
        Assert.NotNull(account);
        Assert.NotEqual(Guid.Empty, account.UserId);
    }

    [Theory]
    [InlineData(SupplierApprovalStatus.Pending)]
    [InlineData(SupplierApprovalStatus.Rejected)]
    public async Task NonApprovedSupplierIsDenied(SupplierApprovalStatus status)
    {
        var (valid, _) = await ValidateAsync(
            UserRoles.Supplier, true, [UserRoles.Supplier], status);

        Assert.False(valid);
    }

    [Fact]
    public async Task InactiveSupplierIsDenied()
    {
        var (valid, _) = await ValidateAsync(
            UserRoles.Supplier, false, [UserRoles.Supplier], SupplierApprovalStatus.Approved);

        Assert.False(valid);
    }

    [Fact]
    public async Task SupplierTokenWithoutProfileIsDenied()
    {
        var (valid, _) = await ValidateAsync(
            UserRoles.Supplier, true, [UserRoles.Supplier], supplierStatus: null);

        Assert.False(valid);
    }

    [Theory]
    [MemberData(nameof(ChangedSupplierRoleCases))]
    public async Task SupplierTokenWithChangedOrRemovedRoleIsDenied(IReadOnlyList<string> roles)
    {
        var (valid, _) = await ValidateAsync(
            UserRoles.Supplier, true, roles, SupplierApprovalStatus.Approved);

        Assert.False(valid);
    }

    public static TheoryData<IReadOnlyList<string>> ChangedSupplierRoleCases => new()
    {
        Array.Empty<string>(),
        new[] { UserRoles.Admin },
        new[] { UserRoles.Supplier, UserRoles.Admin }
    };

    [Fact]
    public async Task StateStoreFailureDeniesSupplierToken()
    {
        var (valid, _) = await ValidateAsync(
            UserRoles.Supplier, true, [UserRoles.Supplier], SupplierApprovalStatus.Approved,
            storeUnavailable: true);

        Assert.False(valid);
    }

    [Fact]
    public async Task ActiveAdminTokenKeepsExistingValidationBehavior()
    {
        var (valid, account) = await ValidateAsync(
            UserRoles.Admin, true, [UserRoles.Admin], supplierStatus: null);

        Assert.True(valid);
        Assert.NotNull(account);
        Assert.NotEqual(Guid.Empty, account.UserId);
    }

    [Fact]
    public async Task RejectedTokenVersionIsDenied()
    {
        var (valid, _) = await ValidateAsync(
            UserRoles.Supplier, true, [UserRoles.Supplier], SupplierApprovalStatus.Approved,
            accountState: JwtAccountState.Rejected);

        Assert.False(valid);
    }

    [Fact]
    public async Task InvalidSessionIsDenied()
    {
        var (valid, _) = await ValidateAsync(
            UserRoles.Supplier, true, [UserRoles.Supplier], SupplierApprovalStatus.Approved,
            validSession: false);

        Assert.False(valid);
    }

    private static async Task<(bool Valid, AuthenticatedJwtAccount? Account)> ValidateAsync(
        string role,
        bool isActive,
        IReadOnlyList<string> roles,
        SupplierApprovalStatus? supplierStatus,
        JwtAccountState accountState = JwtAccountState.Current,
        bool storeUnavailable = false,
        bool validSession = true)
    {
        var userId = Guid.NewGuid();
        var sessionId = Guid.NewGuid();
        var stateStore = new FakeJwtAccountStateStore();
        stateStore.SetAccount(userId, isActive, roles, supplierStatus);
        stateStore.ThrowOnRead = storeUnavailable;
        var sessions = new FakeAuthSessionService { SessionValidationResult = validSession };
        var reader = new FakeAccountStateReader(accountState);
        var events = new JwtAccountStateEvents(reader, sessions, stateStore);
        var jwt = new JwtTokenService(
            "jwt-account-state-tests",
            "jwt-account-state-tests-client",
            new SymmetricSecurityKey(Encoding.UTF8.GetBytes(new string('j', 32))));
        var rawToken = jwt.IssueAccessToken(userId, role, sessionId, 0).AccessToken;
        var securityToken = new JsonWebToken(rawToken);
        var principal = new ClaimsPrincipal(new ClaimsIdentity(
        [
            new Claim(JwtOptions.SubjectClaimType, userId.ToString("D")),
            new Claim(JwtOptions.RoleClaimType, role),
            new Claim(JwtOptions.SessionClaimType, sessionId.ToString("D")),
            new Claim(JwtOptions.TokenVersionClaimType, "0")
        ], "unit-test"));
        var context = new TokenValidatedContext(
            new DefaultHttpContext(),
            new AuthenticationScheme("Bearer", "Bearer", typeof(JwtBearerHandler)),
            new JwtBearerOptions())
        {
            Principal = principal,
            SecurityToken = securityToken
        };

        await events.TokenValidated(context);
        return (context.Result is null,
            context.HttpContext.Features.Get<AuthenticatedJwtAccount>());
    }

    private sealed class FakeAccountStateReader(JwtAccountState state) : IJwtAccountStateReader
    {
        public Task<JwtAccountState> CheckAsync(
            Guid userId, long tokenVersion, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(state);
        }
    }
}