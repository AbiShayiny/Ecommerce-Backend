using Ecommerce.Backend.Supplier.Tests.TestDoubles;
using Ecommerce_Backend.Application.DTOs.Auth;
using Ecommerce_Backend.Application.Services.Implementations.Auth;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Ecommerce_Backend.Application.Services.Interfaces.Email;
using Ecommerce_Backend.Application.Validators.Auth;
using Ecommerce_Backend.Configuration;
using Ecommerce_Backend.Controllers.Auth;
using Ecommerce_Backend.Domain.Constants;
using Ecommerce_Backend.Domain.Entities.Identity;
using Ecommerce_Backend.Infrastructure.ExternalServices.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using FluentValidation.TestHelper;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace Ecommerce.Backend.Supplier.Tests.Unit;

public sealed class PasswordResetRequestTests
{
    [Theory]
    [InlineData(UserRoles.Buyer)]
    [InlineData(UserRoles.Supplier)]
    [InlineData(UserRoles.Admin)]
    public async Task EligiblePasswordAccountsQueueResetEmailWithoutChangingAccountState(string role)
    {
        var user = NewUser("Person@example.test");
        var manager = new ResetTestUserManager { User = user, Roles = [role] };
        var sender = new CapturingEmailSender();
        var service = CreateService(manager, sender, new AllowAllThrottle());

        await service.RequestAsync(" person@example.test ");

        var message = Assert.Single(sender.Messages);
        Assert.Equal(user.Email, message.ToAddress);
        Assert.Single(manager.GeneratedTokens);
        Assert.Equal("stored-reset-token+with/=symbols", manager.GeneratedTokens[0]);
        Assert.Equal("unchanged-password-hash", user.PasswordHash);
        Assert.Equal(42, user.TokenVersion);
        Assert.True(user.IsActive);
    }

    [Fact]
    public async Task ResetLinkUsesConfiguredHttpsDestinationAndEncodesParameters()
    {
        var user = NewUser("owner+tag@example.test");
        var manager = new ResetTestUserManager { User = user, Roles = [UserRoles.Buyer] };
        var sender = new CapturingEmailSender();
        var service = CreateService(manager, sender, new AllowAllThrottle());

        await service.RequestAsync("OWNER+TAG@example.test");

        var message = Assert.Single(sender.Messages);
        Assert.Contains("https://frontend.example.test/account/reset?email=owner%2Btag%40example.test&token=stored-reset-token%2Bwith%2F%3Dsymbols",
            message.TextBody,
            StringComparison.Ordinal);
        Assert.Equal("owner+tag@example.test", message.ToAddress);
    }

    [Fact]
    public async Task UnknownInactiveGoogleOnlyAndUnrecognizedAccountsDoNotGenerateTokens()
    {
        var sender = new CapturingEmailSender();
        var cases = new[]
        {
            (User: (ApplicationUser?)null, Roles: (IList<string>)new List<string>()),
            (User: NewUser("inactive@example.test", isActive: false), Roles: (IList<string>)[UserRoles.Buyer]),
            (User: NewUser("google@example.test", passwordHash: null), Roles: (IList<string>)[UserRoles.Buyer]),
            (User: NewUser("other-role@example.test"), Roles: (IList<string>)["Other"]),
            (User: NewUser("multiple-roles@example.test"), Roles: (IList<string>)[UserRoles.Buyer, UserRoles.Admin])
        };

        foreach (var item in cases)
        {
            var manager = new ResetTestUserManager { User = item.User, Roles = item.Roles };
            var lookupEmail = item.User?.Email ?? "lookup@example.test";
            await CreateService(manager, sender, new AllowAllThrottle())
                .RequestAsync(lookupEmail);
            Assert.Empty(manager.GeneratedTokens);
        }

        Assert.Empty(sender.Messages);
    }

    [Fact]
    public async Task ResendThrottlePreventsRepeatedResetEmailForNormalizedAccount()
    {
        var user = NewUser("buyer@example.test");
        var manager = new ResetTestUserManager { User = user, Roles = [UserRoles.Buyer] };
        var sender = new CapturingEmailSender();
        var throttle = new PasswordResetRequestThrottle(TimeProvider.System);
        var service = CreateService(manager, sender, throttle);

        await service.RequestAsync("buyer@example.test");
        await service.RequestAsync("BUYER@example.test");

        Assert.Single(sender.Messages);
        Assert.Single(manager.GeneratedTokens);
    }

    [Fact]
    public async Task UnavailableEmailDeliveryDoesNotThrowOrReturnSensitiveDetails()
    {
        var user = NewUser("buyer@example.test");
        var manager = new ResetTestUserManager { User = user, Roles = [UserRoles.Buyer] };
        var sender = new CapturingEmailSender { IsEnabledValue = false };
        var service = CreateService(manager, sender, new AllowAllThrottle());

        await service.RequestAsync("buyer@example.test");

        Assert.Empty(sender.Messages);
        Assert.Empty(manager.GeneratedTokens);
    }

    [Fact]
    public async Task DedicatedIdentityDataProtectorIssuesResetTokenWithThirtyMinuteOptions()
    {
        var manager = new ResetTestUserManager { User = NewUser("buyer@example.test") };
        var tokenOptions = new PasswordResetTokenProviderOptions
        {
            Name = PasswordResetDataProtectorTokenProvider.ProviderName,
            TokenLifespan = TimeSpan.FromMinutes(30)
        };
        var provider = new PasswordResetDataProtectorTokenProvider(
            new EphemeralDataProtectionProvider(),
            Options.Create(tokenOptions),
            NullLogger<DataProtectorTokenProvider<ApplicationUser>>.Instance);

        var token = await provider.GenerateAsync("ResetPassword", manager, manager.User!);

        Assert.False(string.IsNullOrWhiteSpace(token));
        Assert.True(await provider.ValidateAsync("ResetPassword", token, manager, manager.User!));
        Assert.Equal(TimeSpan.FromMinutes(30), tokenOptions.TokenLifespan);
    }

    [Fact]
    public void SmtpSettingsAreOptionalWhenDisabledAndValidatedWhenEnabled()
    {
        Assert.True(SmtpEmailOptions.IsValid(new SmtpEmailOptions()));
        Assert.False(SmtpEmailOptions.IsValid(new SmtpEmailOptions { Enabled = true }));
        Assert.False(PasswordResetOptions.IsTrustedResetUrl("http://frontend.example.test/reset"));
        Assert.False(PasswordResetOptions.IsTrustedResetUrl("https://frontend.example.test/reset?host=untrusted"));
        Assert.True(PasswordResetOptions.IsTrustedResetUrl("https://frontend.example.test/reset"));
    }

    [Fact]
    public async Task ControllerIsAnonymousAndHasDedicatedRateLimit()
    {
        var method = typeof(AuthController).GetMethod(nameof(AuthController.RequestPasswordReset))!;
        Assert.Single(method.GetCustomAttributes(typeof(AllowAnonymousAttribute), false));
        var policy = Assert.IsType<EnableRateLimitingAttribute>(
            method.GetCustomAttributes(typeof(EnableRateLimitingAttribute), false).Single());
        Assert.Equal("PasswordReset", policy.PolicyName);

        var service = new StubPasswordResetRequestService();
        var controller = CreateController(service);
        var result = await controller.RequestPasswordReset(
            new PasswordResetRequest { Email = "buyer@example.test" },
            new PasswordResetRequestValidator(), service, default);

        var response = Assert.IsType<PasswordResetResponse>(Assert.IsType<OkObjectResult>(result.Result).Value);
        Assert.Equal(PasswordResetResponse.GenericMessage, response.Message);
        Assert.Equal("buyer@example.test", service.RequestedEmail);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not-an-email")]
    [InlineData("one@example.test, two@example.test")]
    public void ValidatorRejectsMissingMalformedOrOversizedEmail(string? email)
    {
        var validator = new PasswordResetRequestValidator();

        var result = validator.TestValidate(new PasswordResetRequest { Email = email });

        result.ShouldHaveValidationErrorFor(request => request.Email);
    }

    [Fact]
    public void ValidatorRejectsEmailLongerThanIdentityEmailLimit()
    {
        var validator = new PasswordResetRequestValidator();
        var email = new string('a', 250) + "@example.test";

        var result = validator.TestValidate(new PasswordResetRequest { Email = email });

        result.ShouldHaveValidationErrorFor(request => request.Email);
    }

    [Fact]
    public async Task InvalidRequestReturns400WithoutCallingRequestService()
    {
        var service = new StubPasswordResetRequestService();
        var controller = CreateController(service);

        var result = await controller.RequestPasswordReset(
            new PasswordResetRequest { Email = "invalid" },
            new PasswordResetRequestValidator(), service, default);

        var badRequest = Assert.IsType<BadRequestObjectResult>(result.Result);
        Assert.Contains("Email", Assert.IsType<ValidationProblemDetails>(badRequest.Value).Errors.Keys);
        Assert.Null(service.RequestedEmail);
    }

    private static PasswordResetRequestService CreateService(
        ResetTestUserManager manager,
        CapturingEmailSender sender,
        IPasswordResetRequestThrottle throttle) =>
        new(
            manager,
            throttle,
            sender,
            Options.Create(new PasswordResetOptions
            {
                FrontendResetUrl = "https://frontend.example.test/account/reset"
            }),
            TimeProvider.System,
            NullLogger<PasswordResetRequestService>.Instance);

    private static AuthController CreateController(IPasswordResetRequestService service)
    {
        var controller = new AuthController(
            googleChallengeService: null!,
            new ConfigurationBuilder().Build(),
            NullLogger<AuthController>.Instance)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
        };
        controller.Request.Scheme = "https";
        return controller;
    }

    private static ApplicationUser NewUser(
        string email,
        bool isActive = true,
        string? passwordHash = "unchanged-password-hash") => new()
    {
        Id = Guid.NewGuid(),
        Email = email,
        UserName = email,
        PasswordHash = passwordHash,
        IsActive = isActive,
        TokenVersion = 42
    };

    private sealed class CapturingEmailSender : IEmailSender
    {
        public bool IsEnabledValue { get; init; } = true;
        public bool IsEnabled => IsEnabledValue;
        public List<EmailMessage> Messages { get; } = [];

        public Task<bool> SendAsync(EmailMessage message, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Messages.Add(message);
            return Task.FromResult(true);
        }
    }

    private sealed class AllowAllThrottle : IPasswordResetRequestThrottle
    {
        public bool TryAcquire(string normalizedEmail) => true;
    }

    private sealed class StubPasswordResetRequestService : IPasswordResetRequestService
    {
        public string? RequestedEmail { get; private set; }

        public Task RequestAsync(string email, CancellationToken cancellationToken = default)
        {
            RequestedEmail = email;
            return Task.CompletedTask;
        }
    }

    private sealed class ResetTestUserManager : UserManager<ApplicationUser>
    {
        public ApplicationUser? User { get; init; }
        public IList<string> Roles { get; init; } = [];
        public List<string> GeneratedTokens { get; } = [];

        public ResetTestUserManager()
            : base(
                new UnsupportedUserStore(),
                Microsoft.Extensions.Options.Options.Create(new IdentityOptions()),
                new PasswordHasher<ApplicationUser>(),
                Array.Empty<IUserValidator<ApplicationUser>>(),
                Array.Empty<IPasswordValidator<ApplicationUser>>(),
                new UpperInvariantLookupNormalizer(),
                new IdentityErrorDescriber(),
                new ServiceCollection().BuildServiceProvider(),
                NullLogger<UserManager<ApplicationUser>>.Instance)
        {
        }

        public override string? NormalizeEmail(string? email) => email?.Trim().ToUpperInvariant();

        public override Task<ApplicationUser?> FindByEmailAsync(string email) => Task.FromResult(User);

        public override Task<IList<string>> GetRolesAsync(ApplicationUser user) => Task.FromResult(Roles);

        public override Task<string> GeneratePasswordResetTokenAsync(ApplicationUser user)
        {
            const string token = "stored-reset-token+with/=symbols";
            GeneratedTokens.Add(token);
            return Task.FromResult(token);
        }
    }
}
