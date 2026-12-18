using System.IdentityModel.Tokens.Jwt;
using System.Text;
using System.Text.Json;
using Ecommerce.Backend.Supplier.Tests.TestDoubles;
using Ecommerce_Backend.Application.DTOs.Auth;
using Ecommerce_Backend.Application.Services.Implementations.Auth;
using Ecommerce_Backend.Domain.Constants;
using Ecommerce_Backend.Domain.Entities.Identity;
using Ecommerce_Backend.Domain.Enums.Supplier;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Ecommerce_Backend.Infrastructure.ExternalServices.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.IdentityModel.Tokens;
using Xunit;

namespace Ecommerce.Backend.Supplier.Tests.Unit;

public sealed class SupplierLoginServiceTests
{
    [Fact]
    public void FrontendLoginJsonBindsToTheBackendEmailAndPasswordProperties()
    {
        var request = JsonSerializer.Deserialize<LoginRequest>(
            "{\"email\":\"supplier@example.test\",\"password\":\"correct-password\"}",
            new JsonSerializerOptions(JsonSerializerDefaults.Web));

        Assert.NotNull(request);
        Assert.Equal("supplier@example.test", request.Email);
        Assert.Equal("correct-password", request.Password);
    }

    [Fact]
    public async Task PendingSupplierIsDeniedWithoutJwt()
    {
        var fixture = CreateFixture(SupplierApprovalStatus.Pending);

        var result = await fixture.Service.LoginAsync(ValidRequest());

        Assert.Equal(SupplierLoginOutcome.Pending, result.Outcome);
        Assert.Equal("ApprovalPending", result.DiagnosticReasonCode);
        Assert.Null(result.LoginResponse);
        Assert.Null(result.RejectionReason);
        Assert.Equal(0, fixture.Jwt.IssueCount);
    }

    [Fact]
    public async Task ApprovedSupplierReceivesSupplierJwt()
    {
        var fixture = CreateFixture(SupplierApprovalStatus.Approved);

        var result = await fixture.Service.LoginAsync(ValidRequest());

        Assert.Equal(SupplierLoginOutcome.Authenticated, result.Outcome);
        Assert.NotNull(result.LoginResponse);
        Assert.Equal(UserRoles.Supplier, result.LoginResponse.Role);
        Assert.True(fixture.SignInManager.LockoutOnFailure);
        Assert.Equal(1, fixture.Jwt.IssueCount);
        Assert.Equal(UserRoles.Supplier, fixture.Jwt.LastRole);

        var token = new JwtSecurityTokenHandler().ReadJwtToken(result.LoginResponse.AccessToken);
        Assert.Equal(UserRoles.Supplier, token.Claims.Single(claim => claim.Type == "role").Value);
    }

    [Fact]
    public async Task RejectedSupplierDoesNotReceiveTokenAndReceivesStoredReason()
    {
        var fixture = CreateFixture(
            SupplierApprovalStatus.Rejected, rejectionReason: "Incomplete documents.");

        var result = await fixture.Service.LoginAsync(ValidRequest());

        Assert.Equal(SupplierLoginOutcome.Rejected, result.Outcome);
        Assert.Equal("SupplierRejected", result.DiagnosticReasonCode);
        Assert.Equal("Incomplete documents.", result.RejectionReason);
        Assert.Null(result.LoginResponse);
        Assert.Equal(0, fixture.Jwt.IssueCount);
    }

    [Fact]
    public async Task RejectionReasonIsReturnedOnlyAfterValidPasswordCheck()
    {
        var fixture = CreateFixture(
            SupplierApprovalStatus.Rejected,
            rejectionReason: "Incomplete documents.",
            passwordResult: SignInResult.Failed);

        var invalid = await fixture.Service.LoginAsync(ValidRequest());

        Assert.Equal(SupplierLoginOutcome.InvalidCredentials, invalid.Outcome);
        Assert.Null(invalid.RejectionReason);
        Assert.Equal(0, fixture.Jwt.IssueCount);

        fixture.SignInManager.PasswordResult = SignInResult.Success;
        var valid = await fixture.Service.LoginAsync(ValidRequest());

        Assert.Equal(SupplierLoginOutcome.Rejected, valid.Outcome);
        Assert.Equal("Incomplete documents.", valid.RejectionReason);
    }

    [Fact]
    public async Task InactiveAccountCannotAuthenticate()
    {
        var fixture = CreateFixture(SupplierApprovalStatus.Approved, isActive: false);

        var result = await fixture.Service.LoginAsync(ValidRequest());

        AssertGenericDenial(result, fixture);
        Assert.Equal("InactiveUser", result.DiagnosticReasonCode);
        Assert.Equal(0, fixture.SignInManager.PasswordCheckCalls);
    }

    [Fact]
    public async Task AdminRoleCannotAuthenticateThroughSupplierLogin()
    {
        var fixture = CreateFixture(
            SupplierApprovalStatus.Approved,
            roles: [UserRoles.Admin]);

        var result = await fixture.Service.LoginAsync(ValidRequest());

        AssertGenericDenial(result, fixture);
        Assert.Equal("SupplierRoleMismatch", result.DiagnosticReasonCode);
        Assert.Equal(0, fixture.SignInManager.PasswordCheckCalls);
    }

    [Fact]
    public async Task AccountWithAdditionalRoleIsNotExactlySupplier()
    {
        var fixture = CreateFixture(
            SupplierApprovalStatus.Approved,
            roles: [UserRoles.Supplier, UserRoles.Admin]);

        var result = await fixture.Service.LoginAsync(ValidRequest());

        AssertGenericDenial(result, fixture);
        Assert.Equal("SupplierRoleMismatch", result.DiagnosticReasonCode);
        Assert.Equal(0, fixture.SignInManager.PasswordCheckCalls);
    }

    [Fact]
    public async Task MissingSupplierProfileCannotAuthenticate()
    {
        var fixture = CreateFixture(supplierStatus: null);

        var result = await fixture.Service.LoginAsync(ValidRequest());

        AssertGenericDenial(result, fixture);
        Assert.Equal("SupplierProfileMissing", result.DiagnosticReasonCode);
        Assert.Equal(1, fixture.SignInManager.PasswordCheckCalls);
    }

    [Fact]
    public async Task InvalidPasswordReturnsGenericDenialAndUsesLockoutOnFailure()
    {
        var fixture = CreateFixture(
            SupplierApprovalStatus.Approved,
            passwordResult: SignInResult.Failed);

        var result = await fixture.Service.LoginAsync(ValidRequest());

        AssertGenericDenial(result, fixture);
        Assert.Equal("PasswordRejected", result.DiagnosticReasonCode);
        Assert.Equal(1, fixture.SignInManager.PasswordCheckCalls);
        Assert.True(fixture.SignInManager.LockoutOnFailure);
    }

    [Fact]
    public async Task LockedOutAccountCannotAuthenticate()
    {
        var fixture = CreateFixture(SupplierApprovalStatus.Approved, isLockedOut: true);

        var result = await fixture.Service.LoginAsync(ValidRequest());

        AssertGenericDenial(result, fixture);
        Assert.Equal("AccountLockedOut", result.DiagnosticReasonCode);
        Assert.Equal(0, fixture.SignInManager.PasswordCheckCalls);
    }

    [Fact]
    public async Task LockoutReportedByIdentityPasswordCheckHasLockoutReasonCode()
    {
        var fixture = CreateFixture(
            SupplierApprovalStatus.Approved,
            passwordResult: SignInResult.LockedOut);
        var result = await fixture.Service.LoginAsync(ValidRequest());
        AssertGenericDenial(result, fixture);
        Assert.Equal("AccountLockedOut", result.DiagnosticReasonCode);
        Assert.Equal(1, fixture.SignInManager.PasswordCheckCalls);
    }

    [Fact]
    public async Task UnknownEmailReturnsSameGenericDenial()
    {
        var fixture = CreateFixture(SupplierApprovalStatus.Approved, includeUser: false);

        var result = await fixture.Service.LoginAsync(ValidRequest());

        AssertGenericDenial(result, fixture);
        Assert.Equal("UserNotFound", result.DiagnosticReasonCode);
    }

    [Fact]
    public async Task InvalidIdentifierIsClassifiedWithoutChangingGenericOutcome()
    {
        var fixture = CreateFixture(SupplierApprovalStatus.Approved);
        var result = await fixture.Service.LoginAsync(new LoginRequest { Email = "not-an-email", Password = "secret" });
        AssertGenericDenial(result, fixture);
        Assert.Equal("EmptyOrInvalidIdentifier", result.DiagnosticReasonCode);
        Assert.Equal(0, fixture.SignInManager.PasswordCheckCalls);

        var missingPassword = await fixture.Service.LoginAsync(new LoginRequest
            { Email = "supplier@example.test", Password = string.Empty });
        AssertGenericDenial(missingPassword, fixture);
        Assert.Equal("EmptyPassword", missingPassword.DiagnosticReasonCode);
    }

    [Fact]
    public async Task MissingAndChangedSecurityStampsHaveDistinctReasonCodes()
    {
        var missing = CreateFixture(SupplierApprovalStatus.Approved, securityStamp: " ");
        var missingResult = await missing.Service.LoginAsync(ValidRequest());
        AssertGenericDenial(missingResult, missing);
        Assert.Equal("MissingSecurityStamp", missingResult.DiagnosticReasonCode);

        var changed = CreateFixture(SupplierApprovalStatus.Approved);
        changed.SignInManager.AfterPasswordCheck = () => changed.User!.SecurityStamp = "changed-after-password-check";
        var changedResult = await changed.Service.LoginAsync(ValidRequest());
        AssertGenericDenial(changedResult, changed);
        Assert.Equal("SecurityStampChanged", changedResult.DiagnosticReasonCode);
    }

    [Fact]
    public async Task RejectedWithoutReasonAndUnsupportedApprovalStatusAreClassified()
    {
        var rejected = CreateFixture(SupplierApprovalStatus.Rejected, rejectedWithoutReason: true);
        var rejectedResult = await rejected.Service.LoginAsync(ValidRequest());
        AssertGenericDenial(rejectedResult, rejected);
        Assert.Equal("RejectedWithoutReason", rejectedResult.DiagnosticReasonCode);

        var unsupported = CreateFixture((SupplierApprovalStatus)999);
        var unsupportedResult = await unsupported.Service.LoginAsync(ValidRequest());
        AssertGenericDenial(unsupportedResult, unsupported);
        Assert.Equal("UnsupportedApprovalStatus", unsupportedResult.DiagnosticReasonCode);
    }

    [Fact]
    public async Task SessionCreationRejectionIsClassified()
    {
        var fixture = CreateFixture(SupplierApprovalStatus.Approved);
        fixture.Sessions.RejectSessionCreation = true;
        var result = await fixture.Service.LoginAsync(ValidRequest());
        AssertGenericDenial(result, fixture);
        Assert.Equal("SessionCreationRejected", result.DiagnosticReasonCode);
    }

    [Fact]
    public async Task ReapplicationVerificationReturnsOnlyTheVerifiedIdentityAndIssuesNoJwt()
    {
        var fixture = CreateFixture(SupplierApprovalStatus.Rejected);

        var result = await fixture.Service.VerifyAsync("supplier@example.test", "correct-password", default);

        Assert.Equal(SupplierReapplicationCredentialOutcome.Verified, result.Outcome);
        Assert.Equal(fixture.UserId, result.ApplicationUserId);
        Assert.True(fixture.SignInManager.LockoutOnFailure);
        Assert.Equal(1, fixture.SignInManager.PasswordCheckCalls);
        Assert.Equal(0, fixture.Jwt.IssueCount);
    }

    [Fact]
    public async Task ReapplicationVerificationKeepsInvalidPasswordGenericAndAppliesLockout()
    {
        var fixture = CreateFixture(
            SupplierApprovalStatus.Rejected,
            rejectionReason: "Must never be returned by credential verification.",
            passwordResult: SignInResult.Failed);

        var result = await fixture.Service.VerifyAsync("supplier@example.test", "wrong-password", default);

        Assert.Equal(SupplierReapplicationCredentialOutcome.InvalidCredentials, result.Outcome);
        Assert.Null(result.ApplicationUserId);
        Assert.True(fixture.SignInManager.LockoutOnFailure);
        Assert.Equal(1, fixture.SignInManager.PasswordCheckCalls);
        Assert.Equal(0, fixture.Jwt.IssueCount);
    }

    [Fact]
    public async Task ReapplicationVerificationChecksPasswordBeforeReturningInactiveOrWrongRole()
    {
        var inactive = CreateFixture(SupplierApprovalStatus.Rejected, isActive: false);
        var inactiveResult = await inactive.Service.VerifyAsync("supplier@example.test", "correct-password", default);
        Assert.Equal(SupplierReapplicationCredentialOutcome.InactiveAccount, inactiveResult.Outcome);
        Assert.Null(inactiveResult.ApplicationUserId);
        Assert.Equal(1, inactive.SignInManager.PasswordCheckCalls);
        Assert.Equal(0, inactive.Jwt.IssueCount);

        var wrongRole = CreateFixture(SupplierApprovalStatus.Rejected, roles: [UserRoles.Buyer]);
        var roleResult = await wrongRole.Service.VerifyAsync("supplier@example.test", "correct-password", default);
        Assert.Equal(SupplierReapplicationCredentialOutcome.WrongRole, roleResult.Outcome);
        Assert.Null(roleResult.ApplicationUserId);
        Assert.Equal(1, wrongRole.SignInManager.PasswordCheckCalls);
        Assert.Equal(0, wrongRole.Jwt.IssueCount);
    }

    private static void AssertGenericDenial(SupplierLoginResult result, LoginFixture fixture)
    {
        Assert.Equal(SupplierLoginOutcome.InvalidCredentials, result.Outcome);
        Assert.Null(result.LoginResponse);
        Assert.Null(result.RejectionReason);
        Assert.Equal(0, fixture.Jwt.IssueCount);
    }

    private static LoginFixture CreateFixture(
        SupplierApprovalStatus? supplierStatus,
        string? rejectionReason = null,
        bool isActive = true,
        bool isLockedOut = false,
        SignInResult? passwordResult = null,
        IReadOnlyList<string>? roles = null,
        bool includeUser = true,
        string? securityStamp = null,
        bool rejectedWithoutReason = false)
    {
        var user = includeUser
            ? new ApplicationUser { Id = Guid.NewGuid(), Email = "supplier@example.test", IsActive = isActive, SecurityStamp = securityStamp ?? Guid.NewGuid().ToString("N") }
            : null;
        var userManager = new FakeUserManager
        {
            User = user,
            IsLockedOut = isLockedOut,
            Roles = roles?.ToList() ?? [UserRoles.Supplier]
        };
        var signInManager = new FakeSignInManager(userManager)
        {
            PasswordResult = passwordResult ?? SignInResult.Success
        };
        var repository = new FakeSupplierRepository(user is not null && supplierStatus is SupplierApprovalStatus status
            ? [FakeSupplierRepository.CreateSupplier(
                1, status, user.Email!, rejectionReason, user.Id, rejectedWithoutReason)]
            : []);
        var jwt = new RecordingJwtTokenService();
        var sessions = new FakeAuthSessionService();
        var service = new SupplierLoginService(userManager, signInManager, repository, jwt, sessions);

        return new LoginFixture(service, signInManager, jwt, user?.Id ?? Guid.Empty, sessions, user);
    }

    private static LoginRequest ValidRequest() => new()
    {
        Email = "supplier@example.test",
        Password = "correct-password"
    };

    private sealed record LoginFixture(
        SupplierLoginService Service,
        FakeSignInManager SignInManager,
        RecordingJwtTokenService Jwt,
        Guid UserId,
        FakeAuthSessionService Sessions,
        ApplicationUser? User);

    private sealed class RecordingJwtTokenService : IJwtTokenService
    {
        private readonly JwtTokenService _inner = new(
            "supplier-login-tests",
            "supplier-login-tests-client",
            new SymmetricSecurityKey(Encoding.UTF8.GetBytes(new string('k', 32))));

        internal int IssueCount { get; private set; }
        internal string? LastRole { get; private set; }

        public AccessTokenIssuanceResult IssueAccessToken(Guid userId, string role, Guid sessionId, long tokenVersion)
        {
            IssueCount++;
            LastRole = role;
            return _inner.IssueAccessToken(userId, role, sessionId, tokenVersion);
        }
    }
}
