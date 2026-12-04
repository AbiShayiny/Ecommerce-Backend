using System.Security.Claims;
using Ecommerce.Backend.Supplier.Tests.TestDoubles;
using Ecommerce_Backend.Configuration;
using Ecommerce_Backend.Domain.Constants;
using Ecommerce_Backend.Domain.Enums.Supplier;
using Ecommerce_Backend.Infrastructure.ExternalServices.Authentication;
using Xunit;

namespace Ecommerce.Backend.Supplier.Tests.Unit;

public sealed class JwtAccountStateEventsTests
{
    [Fact]
    public async Task ApprovedActiveSupplierWithCurrentSupplierRoleIsAllowed()
    {
        var (events, principal, _, _) = CreateSupplierState(SupplierApprovalStatus.Approved);

        Assert.True(await events.IsCurrentAccountStateValidAsync(principal, default));
    }

    [Theory]
    [InlineData(SupplierApprovalStatus.Pending)]
    [InlineData(SupplierApprovalStatus.Rejected)]
    public async Task NonApprovedSupplierIsDenied(SupplierApprovalStatus status)
    {
        var (events, principal, _, _) = CreateSupplierState(status);

        Assert.False(await events.IsCurrentAccountStateValidAsync(principal, default));
    }

    [Fact]
    public async Task InactiveSupplierIsDenied()
    {
        var (events, principal, store, userId) = CreateSupplierState(SupplierApprovalStatus.Approved);
        store.SetAccount(userId, false, [UserRoles.Supplier], SupplierApprovalStatus.Approved);

        Assert.False(await events.IsCurrentAccountStateValidAsync(principal, default));
    }

    [Fact]
    public async Task SupplierTokenWithoutProfileIsDenied()
    {
        var (events, principal, store, userId) = CreateSupplierState(SupplierApprovalStatus.Approved);
        store.SetAccount(userId, true, [UserRoles.Supplier], supplierApprovalStatus: null);

        Assert.False(await events.IsCurrentAccountStateValidAsync(principal, default));
    }

    [Theory]
    [MemberData(nameof(ChangedSupplierRoleCases))]
    public async Task SupplierTokenWithChangedOrRemovedRoleIsDenied(IReadOnlyList<string> currentRoles)
    {
        var (events, principal, store, userId) = CreateSupplierState(SupplierApprovalStatus.Approved);
        store.SetAccount(userId, true, currentRoles, SupplierApprovalStatus.Approved);

        Assert.False(await events.IsCurrentAccountStateValidAsync(principal, default));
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
        var (events, principal, store, _) = CreateSupplierState(SupplierApprovalStatus.Approved);
        store.ThrowOnRead = true;

        Assert.False(await events.IsCurrentAccountStateValidAsync(principal, default));
    }

    [Fact]
    public async Task ActiveAdminTokenKeepsExistingValidationBehavior()
    {
        var userId = Guid.NewGuid();
        var store = new FakeJwtAccountStateStore();
        store.SetAccount(userId, true, []);
        var events = new JwtAccountStateEvents(store);
        var principal = Principal(userId, UserRoles.Admin);

        Assert.True(await events.IsCurrentAccountStateValidAsync(principal, default));
    }

    [Fact]
    public async Task AccountStateIsReadAgainForEveryValidation()
    {
        var (events, principal, store, userId) = CreateSupplierState(SupplierApprovalStatus.Approved);
        Assert.True(await events.IsCurrentAccountStateValidAsync(principal, default));

        store.SetAccount(userId, true, [UserRoles.Supplier], SupplierApprovalStatus.Rejected);

        Assert.False(await events.IsCurrentAccountStateValidAsync(principal, default));
    }

    private static (JwtAccountStateEvents Events, ClaimsPrincipal Principal, FakeJwtAccountStateStore Store,
        Guid UserId) CreateSupplierState(SupplierApprovalStatus status)
    {
        var userId = Guid.NewGuid();
        var store = new FakeJwtAccountStateStore();
        store.SetAccount(userId, true, [UserRoles.Supplier], status);
        return (new JwtAccountStateEvents(store), Principal(userId, UserRoles.Supplier), store, userId);
    }

    private static ClaimsPrincipal Principal(Guid userId, string role) => new(
        new ClaimsIdentity(
        [
            new Claim(JwtOptions.SubjectClaimType, userId.ToString("D")),
            new Claim(JwtOptions.RoleClaimType, role)
        ], "unit-test"));
}
