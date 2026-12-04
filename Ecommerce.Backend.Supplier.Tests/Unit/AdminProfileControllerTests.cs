using System.Reflection;
using System.Text.Json;
using Ecommerce_Backend.Application.DTOs.Admin;
using Ecommerce_Backend.Application.Services.Interfaces.Admin;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Ecommerce_Backend.Controllers.Admin;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Ecommerce.Backend.Supplier.Tests.Unit;

public sealed class AdminProfileControllerTests
{
    [Fact]
    public async Task GetUsesValidatedAccountAndReturnsOnlyTheProfileProjection()
    {
        var account = new AuthenticatedJwtAccount(Guid.NewGuid(), 42);
        var profile = new AdminProfileResponse(account.UserId, null, null, "Admin", true);
        var service = new StubAdminProfileReadService(
            new AdminProfileReadResult(AdminProfileReadOutcome.Succeeded, profile));
        var controller = CreateController(service, account);

        var result = await controller.Get(CancellationToken.None);

        Assert.Same(profile, Assert.IsType<OkObjectResult>(result.Result).Value);
        Assert.Same(account, service.Account);
        Assert.Equal("no-store", GetCacheControlDirective());

        var json = JsonSerializer.Serialize(profile);
        using var document = JsonDocument.Parse(json);
        var properties = document.RootElement.EnumerateObject().Select(property => property.Name).ToArray();
        Assert.Equal(new[] { "UserId", "Email", "PhoneNumber", "Role", "IsActive" }, properties);
        Assert.Equal(JsonValueKind.Null, document.RootElement.GetProperty("Email").ValueKind);
        Assert.Equal(JsonValueKind.Null, document.RootElement.GetProperty("PhoneNumber").ValueKind);
        Assert.DoesNotContain("PasswordHash", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("SecurityStamp", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("ConcurrencyStamp", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("TokenVersion", json, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task GetChallengesWhenValidatedAccountFeatureIsMissing()
    {
        var service = new StubAdminProfileReadService(
            new AdminProfileReadResult(AdminProfileReadOutcome.Unauthenticated));
        var controller = CreateController(service, account: null);

        var result = await controller.Get(CancellationToken.None);

        Assert.IsType<ChallengeResult>(result.Result);
        Assert.Null(service.Account);
    }

    [Fact]
    public async Task GetForbidsWhenTheCurrentAccountIsNotAnAdmin()
    {
        var account = new AuthenticatedJwtAccount(Guid.NewGuid(), 3);
        var service = new StubAdminProfileReadService(
            new AdminProfileReadResult(AdminProfileReadOutcome.AccessDenied));
        var controller = CreateController(service, account);

        var result = await controller.Get(CancellationToken.None);

        Assert.IsType<ForbidResult>(result.Result);
    }

    [Fact]
    public void RouteHasNoClientSuppliedUserIdentifierAndDtoFieldsAreNullableOnlyWhereAppropriate()
    {
        var route = typeof(AdminProfileController).GetCustomAttribute<RouteAttribute>();
        var action = typeof(AdminProfileController).GetMethod(nameof(AdminProfileController.Get));

        Assert.Equal("api/admin/profile", route?.Template);
        Assert.NotNull(action);
        Assert.Single(action!.GetParameters());
        Assert.Equal(typeof(CancellationToken), action.GetParameters()[0].ParameterType);

        var properties = typeof(AdminProfileResponse).GetProperties().ToDictionary(property => property.Name);
        Assert.Equal(
            new[] { "Email", "IsActive", "PhoneNumber", "Role", "UserId" }.Order(),
            properties.Keys.Order());
        var nullability = new NullabilityInfoContext();
        Assert.Equal(NullabilityState.Nullable, nullability.Create(properties[nameof(AdminProfileResponse.Email)]).ReadState);
        Assert.Equal(NullabilityState.Nullable, nullability.Create(properties[nameof(AdminProfileResponse.PhoneNumber)]).ReadState);
        Assert.Equal(NullabilityState.NotNull, nullability.Create(properties[nameof(AdminProfileResponse.Role)]).ReadState);
    }

    private static AdminProfileController CreateController(
        StubAdminProfileReadService service, AuthenticatedJwtAccount? account)
    {
        var context = new DefaultHttpContext();
        if (account is not null)
        {
            context.Features.Set(account);
        }

        return new AdminProfileController(service, NullLogger<AdminProfileController>.Instance)
        {
            ControllerContext = new ControllerContext { HttpContext = context }
        };
    }

    private static string GetCacheControlDirective() =>
        typeof(AdminProfileController).GetCustomAttribute<ResponseCacheAttribute>()?.NoStore == true
            ? "no-store"
            : string.Empty;

    private sealed class StubAdminProfileReadService(AdminProfileReadResult result) : IAdminProfileReadService
    {
        public AuthenticatedJwtAccount? Account { get; private set; }

        public Task<AdminProfileReadResult> GetOwnProfileAsync(
            AuthenticatedJwtAccount account, CancellationToken cancellationToken)
        {
            Account = account;
            return Task.FromResult(result);
        }
    }
}
