using System.Reflection;
using System.Security.Claims;
using System.Text.Json;
using Ecommerce_Backend.Application.DTOs.Admin;
using Ecommerce_Backend.Application.Services.Interfaces.Admin;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Ecommerce_Backend.Controllers.Admin;
using Ecommerce_Backend.Configuration;
using Ecommerce_Backend.Application.Validators.Admin;
using Microsoft.Data.SqlClient;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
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
    public async Task PutUsesOnlyTheValidatedAccountAndSessionClaims()
    {
        var account = new AuthenticatedJwtAccount(Guid.NewGuid(), 7);
        var sessionId = Guid.NewGuid();
        var profile = new AdminProfileResponse(account.UserId, "admin@example.test", "0771234567", "Admin", true);
        var updateService = new StubAdminProfileUpdateService(
            new AdminProfileUpdateResult(AdminProfileUpdateOutcome.Succeeded, profile));
        var controller = CreateController(
            new StubAdminProfileReadService(new AdminProfileReadResult(AdminProfileReadOutcome.Succeeded, profile)),
            updateService,
            account,
            sessionId);

        var result = await controller.Put(new UpdateAdminProfileRequest { PhoneNumber = " 0771234567 " }, default);

        Assert.Same(profile, Assert.IsType<OkObjectResult>(result.Result).Value);
        Assert.Same(account, updateService.Account);
        Assert.Equal(sessionId, updateService.SessionId);
        Assert.Equal("0771234567", updateService.Request?.PhoneNumber);
    }

    [Fact]
    public async Task PutChallengesWithoutTheValidatedAccountFeatureOrSessionClaim()
    {
        var profile = new AdminProfileResponse(Guid.NewGuid(), null, null, "Admin", true);
        var updateService = new StubAdminProfileUpdateService(
            new AdminProfileUpdateResult(AdminProfileUpdateOutcome.Unauthenticated));
        var controller = CreateController(
            new StubAdminProfileReadService(new AdminProfileReadResult(AdminProfileReadOutcome.Succeeded, profile)),
            updateService,
            account: null,
            sessionId: null);

        var result = await controller.Put(new UpdateAdminProfileRequest { PhoneNumber = null }, default);

        Assert.IsType<ChallengeResult>(result.Result);
        Assert.Null(updateService.Account);
    }

    [Fact]
    public async Task PutMapsConcurrencyConflictToHttp409()
    {
        var account = new AuthenticatedJwtAccount(Guid.NewGuid(), 7);
        var updateService = new StubAdminProfileUpdateService(
            new AdminProfileUpdateResult(AdminProfileUpdateOutcome.Conflict));
        var controller = CreateController(
            new StubAdminProfileReadService(new AdminProfileReadResult(AdminProfileReadOutcome.Unauthenticated)),
            updateService,
            account,
            Guid.NewGuid());

        var result = await controller.Put(new UpdateAdminProfileRequest { PhoneNumber = "0771234567" }, default);

        Assert.Equal(StatusCodes.Status409Conflict, Assert.IsType<ObjectResult>(result.Result).StatusCode);
    }

    [Fact]
    public async Task PutMapsDirectRecognizedSqlAvailabilityFailureTo503()
    {
        await AssertUnavailableAsync(CreateSqlException(53));
    }

    [Fact]
    public async Task PutMapsSingleWrappedRecognizedSqlAvailabilityFailureTo503()
    {
        await AssertUnavailableAsync(new DbUpdateException(
            "synthetic wrapper", CreateSqlException(40613)));
    }

    [Fact]
    public async Task PutMapsInvalidOperationDbUpdateSqlExceptionChainTo503()
    {
        await AssertUnavailableAsync(new InvalidOperationException(
            "synthetic outer wrapper",
            new DbUpdateException("synthetic update wrapper", CreateSqlException(53))));
    }

    [Fact]
    public async Task PutMapsDeeperAggregateSqlAvailabilityFailureTo503()
    {
        await AssertUnavailableAsync(new AggregateException(
            "synthetic aggregate wrapper",
            new InvalidOperationException(
                "synthetic outer wrapper",
                new DbUpdateException("synthetic update wrapper", CreateSqlException(40613)))));
    }

    [Fact]
    public async Task PutDoesNotMapUnrecognizedSqlErrorsTo503()
    {
        var result = await ExecutePutWithExceptionAsync(CreateSqlException(18456));

        Assert.Equal(StatusCodes.Status500InternalServerError, result.StatusCode);
        AssertDoesNotExposeExceptionDetails(result);
    }

    [Fact]
    public async Task PutPreservesGeneric500ForUnexpectedErrorsWithoutExposingDetails()
    {
        var result = await ExecutePutWithExceptionAsync(
            new InvalidOperationException("SENSITIVE-SQL-DETAIL-DO-NOT-RETURN"));

        Assert.Equal(StatusCodes.Status500InternalServerError, result.StatusCode);
        AssertDoesNotExposeExceptionDetails(result);
    }

    [Fact]
    public void RouteHasNoClientSuppliedUserIdentifierAndDtoFieldsAreNullableOnlyWhereAppropriate()
    {
        var route = typeof(AdminProfileController).GetCustomAttribute<RouteAttribute>();
        var getAction = typeof(AdminProfileController).GetMethod(nameof(AdminProfileController.Get));
        var putAction = typeof(AdminProfileController).GetMethod(nameof(AdminProfileController.Put));

        Assert.Equal("api/admin/profile", route?.Template);
        Assert.NotNull(getAction);
        Assert.Single(getAction!.GetParameters());
        Assert.Equal(typeof(CancellationToken), getAction.GetParameters()[0].ParameterType);
        Assert.NotNull(putAction);
        Assert.Equal(new[] { typeof(UpdateAdminProfileRequest), typeof(CancellationToken) },
            putAction!.GetParameters().Select(parameter => parameter.ParameterType));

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
        StubAdminProfileReadService service, AuthenticatedJwtAccount? account) =>
        CreateController(
            service,
            new StubAdminProfileUpdateService(new AdminProfileUpdateResult(AdminProfileUpdateOutcome.Unauthenticated)),
            account,
            sessionId: null);

    private static AdminProfileController CreateController(
        StubAdminProfileReadService service,
        IAdminProfileUpdateService updateService,
        AuthenticatedJwtAccount? account,
        Guid? sessionId)
    {
        var context = new DefaultHttpContext();
        if (account is not null)
        {
            context.Features.Set(account);
        }

        var identity = sessionId is Guid id
            ? new ClaimsIdentity([new Claim(JwtOptions.SessionClaimType, id.ToString("D"))], "Bearer")
            : new ClaimsIdentity();
        context.User = new ClaimsPrincipal(identity);

        return new AdminProfileController(
            service,
            updateService,
            new UpdateAdminProfileRequestValidator(),
            NullLogger<AdminProfileController>.Instance)
        {
            ControllerContext = new ControllerContext { HttpContext = context }
        };
    }

    private static string GetCacheControlDirective() =>
        typeof(AdminProfileController).GetCustomAttribute<ResponseCacheAttribute>()?.NoStore == true
            ? "no-store"
            : string.Empty;

    private static async Task AssertUnavailableAsync(Exception exception)
    {
        var result = await ExecutePutWithExceptionAsync(exception);

        Assert.Equal(StatusCodes.Status503ServiceUnavailable, result.StatusCode);
        AssertDoesNotExposeExceptionDetails(result);
    }

    private static async Task<ObjectResult> ExecutePutWithExceptionAsync(Exception exception)
    {
        var account = new AuthenticatedJwtAccount(Guid.NewGuid(), 7);
        var readService = new StubAdminProfileReadService(
            new AdminProfileReadResult(AdminProfileReadOutcome.Unauthenticated));
        var updateService = new ThrowingAdminProfileUpdateService(exception);
        var controller = CreateController(readService, updateService, account, Guid.NewGuid());

        var result = await controller.Put(new UpdateAdminProfileRequest { PhoneNumber = "0771234567" }, default);

        return Assert.IsType<ObjectResult>(result.Result);
    }

    private static void AssertDoesNotExposeExceptionDetails(ObjectResult result)
    {
        var serialized = JsonSerializer.Serialize(result.Value);
        Assert.DoesNotContain("SENSITIVE-SQL-DETAIL-DO-NOT-RETURN", serialized, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Synthetic SQL Server", serialized, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("SqlException", serialized, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("ConnectionString", serialized, StringComparison.OrdinalIgnoreCase);
    }

    private static SqlException CreateSqlException(int number)
    {
        const BindingFlags NonPublicInstance = BindingFlags.Instance | BindingFlags.NonPublic;
        var assembly = typeof(SqlException).Assembly;
        var errorType = assembly.GetType("Microsoft.Data.SqlClient.SqlError", throwOnError: true)!;
        var collectionType = assembly.GetType("Microsoft.Data.SqlClient.SqlErrorCollection", throwOnError: true)!;
        var errorConstructor = errorType.GetConstructor(
            NonPublicInstance,
            binder: null,
            types:
            [typeof(int), typeof(byte), typeof(byte), typeof(string), typeof(string), typeof(string), typeof(int), typeof(int), typeof(Exception)],
            modifiers: null)!;
        var error = errorConstructor.Invoke(
        [
            number,
            (byte)1,
            (byte)16,
            "synthetic-sql-server",
            "SENSITIVE-SQL-DETAIL-DO-NOT-RETURN",
            "SyntheticProcedure",
            1,
            0,
            null
        ]);
        var errors = Activator.CreateInstance(collectionType, nonPublic: true)!;
        collectionType.GetMethod("Add", NonPublicInstance)!.Invoke(errors, [error]);
        var exceptionConstructor = typeof(SqlException).GetConstructor(
            NonPublicInstance,
            binder: null,
            types: [typeof(string), collectionType, typeof(Exception), typeof(Guid)],
            modifiers: null)!;

        return (SqlException)exceptionConstructor.Invoke(
            ["SENSITIVE-SQL-DETAIL-DO-NOT-RETURN", errors, null, Guid.Empty]);
    }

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

    private sealed class StubAdminProfileUpdateService(AdminProfileUpdateResult result) : IAdminProfileUpdateService
    {
        public AuthenticatedJwtAccount? Account { get; private set; }
        public Guid? SessionId { get; private set; }
        public UpdateAdminProfileRequest? Request { get; private set; }

        public Task<AdminProfileUpdateResult> UpdateOwnProfileAsync(
            AuthenticatedJwtAccount account,
            Guid sessionId,
            UpdateAdminProfileRequest request,
            CancellationToken cancellationToken)
        {
            Account = account;
            SessionId = sessionId;
            Request = request;
            return Task.FromResult(result);
        }
    }

    private sealed class ThrowingAdminProfileUpdateService(Exception exception) : IAdminProfileUpdateService
    {
        public Task<AdminProfileUpdateResult> UpdateOwnProfileAsync(
            AuthenticatedJwtAccount account,
            Guid sessionId,
            UpdateAdminProfileRequest request,
            CancellationToken cancellationToken) => Task.FromException<AdminProfileUpdateResult>(exception);
    }
}
