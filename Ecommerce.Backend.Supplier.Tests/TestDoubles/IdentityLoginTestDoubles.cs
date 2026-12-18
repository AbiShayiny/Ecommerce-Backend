using System.Security.Claims;
using Ecommerce_Backend.Domain.Entities.Identity;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Ecommerce.Backend.Supplier.Tests.TestDoubles;

internal sealed class FakeUserManager : UserManager<ApplicationUser>
{
    internal ApplicationUser? User { get; set; }
    internal IList<string> Roles { get; set; } = new List<string>();
    internal bool IsLockedOut { get; set; }

    internal FakeUserManager()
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

    public override Task<ApplicationUser?> FindByEmailAsync(string email)
    {
        return Task.FromResult(User);
    }

    public override Task<IList<string>> GetRolesAsync(ApplicationUser user)
    {
        return Task.FromResult(Roles);
    }

    public override Task<bool> IsLockedOutAsync(ApplicationUser user)
    {
        return Task.FromResult(IsLockedOut);
    }
}

internal sealed class FakeSignInManager : SignInManager<ApplicationUser>
{
    internal SignInResult PasswordResult { get; set; } = SignInResult.Success;
    internal bool? LockoutOnFailure { get; private set; }
    internal int PasswordCheckCalls { get; private set; }
    internal Action? AfterPasswordCheck { get; set; }

    internal FakeSignInManager(FakeUserManager userManager)
        : base(
            userManager,
            new HttpContextAccessor(),
            new FakeClaimsPrincipalFactory(),
            Microsoft.Extensions.Options.Options.Create(new IdentityOptions()),
            NullLogger<SignInManager<ApplicationUser>>.Instance,
            new AuthenticationSchemeProvider(
                Microsoft.Extensions.Options.Options.Create(new AuthenticationOptions())),
            new FakeUserConfirmation())
    {
    }

    public override Task<SignInResult> CheckPasswordSignInAsync(
        ApplicationUser user, string password, bool lockoutOnFailure)
    {
        PasswordCheckCalls++;
        LockoutOnFailure = lockoutOnFailure;
        AfterPasswordCheck?.Invoke();
        return Task.FromResult(PasswordResult);
    }
}

internal sealed class FakeClaimsPrincipalFactory : IUserClaimsPrincipalFactory<ApplicationUser>
{
    public Task<ClaimsPrincipal> CreateAsync(ApplicationUser user)
    {
        return Task.FromResult(new ClaimsPrincipal(new ClaimsIdentity()));
    }
}

internal sealed class FakeUserConfirmation : IUserConfirmation<ApplicationUser>
{
    public Task<bool> IsConfirmedAsync(UserManager<ApplicationUser> manager, ApplicationUser user)
    {
        return Task.FromResult(true);
    }
}

internal sealed class UnsupportedUserStore : IUserStore<ApplicationUser>
{
    public Task<IdentityResult> CreateAsync(ApplicationUser user, CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    public Task<IdentityResult> UpdateAsync(ApplicationUser user, CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    public Task<IdentityResult> DeleteAsync(ApplicationUser user, CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    public Task<ApplicationUser?> FindByIdAsync(string userId, CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    public Task<ApplicationUser?> FindByNameAsync(string normalizedUserName, CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    public Task<string> GetUserIdAsync(ApplicationUser user, CancellationToken cancellationToken) =>
        Task.FromResult(user.Id.ToString("D"));

    public Task<string?> GetUserNameAsync(ApplicationUser user, CancellationToken cancellationToken) =>
        Task.FromResult(user.UserName);

    public Task SetUserNameAsync(ApplicationUser user, string? userName, CancellationToken cancellationToken) =>
        Task.CompletedTask;

    public Task<string?> GetNormalizedUserNameAsync(ApplicationUser user, CancellationToken cancellationToken) =>
        Task.FromResult(user.NormalizedUserName);

    public Task SetNormalizedUserNameAsync(ApplicationUser user, string? normalizedName, CancellationToken cancellationToken) =>
        Task.CompletedTask;

    public void Dispose()
    {
    }
}
