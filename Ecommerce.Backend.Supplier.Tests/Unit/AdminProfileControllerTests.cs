using System.Reflection;
using Ecommerce_Backend.Application.DTOs.Admin;
using Ecommerce_Backend.Application.Services.Interfaces.Admin;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Ecommerce_Backend.Application.Validators.Admin;
using Ecommerce_Backend.Controllers.Admin;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Ecommerce.Backend.Supplier.Tests.Unit;

public sealed class AdminProfileControllerTests
{
    private static readonly AdminProfileResponse Profile = new(
        Guid.NewGuid(), "admin@example.invalid", "0771234567", "Admin", true);

    [Fact]
    public void ControllerRequiresTheAdminRole()
    {
        var authorization = typeof(AdminProfileController)
            .GetCustomAttribute<AuthorizeAttribute>();

        Assert.NotNull(authorization);
        Assert.Equal("Admin", authorization!.Roles);
    }

    [Fact]
    public async Task GetReturnsOnlyTheAuthenticatedAdminProfile()
    {
        var service = new StubAdminProfileService
        {
            GetResult = new(AdminProfileOperationOutcome.Succeeded, Profile)
        };
        var controller = CreateController(service, new AuthenticatedJwtAccount(Profile.UserId, 4));

        var action = await controller.Get(default);

        var result = Assert.IsType<OkObjectResult>(action.Result);
        Assert.Same(Profile, result.Value);
        Assert.Equal(Profile.UserId, service.GetAccount!.UserId);
    }

    [Fact]
    public async Task PutUpdatesAndCanRemovePhoneNumberWithoutExposingPrivilegedFields()
    {
        var service = new StubAdminProfileService
        {
            UpdateResult = new(AdminProfileOperationOutcome.Succeeded, Profile with { PhoneNumber = null })
        };
        var controller = CreateController(service, new AuthenticatedJwtAccount(Profile.UserId, 4));
        var request = new UpdateAdminProfileRequest { PhoneNumber = null };

        var action = await controller.Put(request, default);

        var result = Assert.IsType<OkObjectResult>(action.Result);
        var response = Assert.IsType<AdminProfileResponse>(result.Value);
        Assert.Null(response.PhoneNumber);
        Assert.Equal(Profile.UserId, service.UpdateAccount!.UserId);
        Assert.Same(request, service.UpdateRequest);
    }

    [Fact]
    public async Task UnauthenticatedRequestsAreChallengedBeforeCallingTheService()
    {
        var service = new StubAdminProfileService();
        var controller = CreateController(service, account: null);

        var action = await controller.Get(default);

        Assert.IsType<ChallengeResult>(action.Result);
        Assert.Null(service.GetAccount);
    }

    [Theory]
    [InlineData(AdminProfileOperationOutcome.AccessDenied, 403)]
    [InlineData(AdminProfileOperationOutcome.NotFound, 404)]
    [InlineData(AdminProfileOperationOutcome.Conflict, 409)]
    public async Task ServiceFailuresMapToSafeHttpResults(
        AdminProfileOperationOutcome outcome, int expectedStatus)
    {
        var service = new StubAdminProfileService { GetResult = new(outcome) };
        var controller = CreateController(service, new AuthenticatedJwtAccount(Profile.UserId, 4));

        var action = await controller.Get(default);

        if (expectedStatus == StatusCodes.Status403Forbidden)
        {
            Assert.IsType<ForbidResult>(action.Result);
        }
        else
        {
            Assert.Equal(expectedStatus, Assert.IsType<ObjectResult>(action.Result).StatusCode);
        }
    }

    private static AdminProfileController CreateController(
        StubAdminProfileService service, AuthenticatedJwtAccount? account)
    {
        var context = new DefaultHttpContext();
        if (account is not null)
        {
            context.Features.Set(account);
        }

        return new AdminProfileController(
            service,
            new UpdateAdminProfileRequestValidator(),
            NullLogger<AdminProfileController>.Instance)
        {
            ControllerContext = new ControllerContext { HttpContext = context }
        };
    }

    private sealed class StubAdminProfileService : IAdminProfileService
    {
        public AdminProfileOperationResult GetResult { get; init; } =
            new(AdminProfileOperationOutcome.NotFound);
        public AdminProfileOperationResult UpdateResult { get; init; } =
            new(AdminProfileOperationOutcome.NotFound);
        public AuthenticatedJwtAccount? GetAccount { get; private set; }
        public AuthenticatedJwtAccount? UpdateAccount { get; private set; }
        public UpdateAdminProfileRequest? UpdateRequest { get; private set; }

        public Task<AdminProfileOperationResult> GetOwnProfileAsync(
            AuthenticatedJwtAccount account, CancellationToken cancellationToken)
        {
            GetAccount = account;
            return Task.FromResult(GetResult);
        }

        public Task<AdminProfileOperationResult> UpdateOwnProfileAsync(
            AuthenticatedJwtAccount account,
            UpdateAdminProfileRequest request,
            CancellationToken cancellationToken)
        {
            UpdateAccount = account;
            UpdateRequest = request;
            return Task.FromResult(UpdateResult);
        }
    }
}
