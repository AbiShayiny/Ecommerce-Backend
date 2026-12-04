using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Ecommerce_Backend.Domain.Constants;
using Ecommerce_Backend.Domain.Enums.Supplier;

namespace Ecommerce.Backend.Supplier.Tests.TestDoubles;

internal sealed class FakeJwtAccountStateStore : IJwtAccountStateStore
{
    private readonly Dictionary<Guid, AccountState> _accounts = [];

    internal bool ThrowOnRead { get; set; }

    internal void SetAccount(
        Guid userId,
        bool isActive,
        IReadOnlyList<string> roles,
        SupplierApprovalStatus? supplierApprovalStatus = null)
    {
        _accounts[userId] = new AccountState(isActive, roles.ToArray(), supplierApprovalStatus);
    }

    public Task<bool> IsActiveAsync(Guid userId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(GetAccount(userId)?.IsActive == true);
    }

    public Task<bool> HasExactlySupplierRoleAsync(Guid userId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var roles = GetAccount(userId)?.Roles;
        return Task.FromResult(roles is { Length: 1 } &&
            string.Equals(roles[0], UserRoles.Supplier, StringComparison.Ordinal));
    }

    public Task<SupplierApprovalStatus?> GetSupplierApprovalStatusAsync(
        Guid userId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(GetAccount(userId)?.ApprovalStatus);
    }

    private AccountState? GetAccount(Guid userId)
    {
        if (ThrowOnRead)
        {
            throw new InvalidOperationException("Test account state is unavailable.");
        }

        return _accounts.TryGetValue(userId, out var account) ? account : null;
    }

    private sealed record AccountState(
        bool IsActive, string[] Roles, SupplierApprovalStatus? ApprovalStatus);
}
