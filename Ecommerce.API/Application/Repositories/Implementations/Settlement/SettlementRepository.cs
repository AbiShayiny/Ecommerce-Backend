using System.Data;
using Ecommerce_Backend.Application.DTOs.Settlement;
using Ecommerce_Backend.Application.Repositories.Interfaces.Settlement;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Ecommerce_Backend.Domain.Constants;
using Ecommerce_Backend.Domain.Entities.Settlement;
using Ecommerce_Backend.Domain.Enums.Settlement;
using Ecommerce_Backend.Domain.Enums.Supplier;
using Ecommerce_Backend.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using SettlementEntity = Ecommerce_Backend.Domain.Entities.Settlement.Settlement;

namespace Ecommerce_Backend.Application.Repositories.Implementations.Settlement;

public sealed class SettlementRepository(ApplicationDbContext dbContext) : ISettlementRepository
{
    public void StagePending(SettlementEntity settlement)
    {
        ArgumentNullException.ThrowIfNull(settlement);
        dbContext.Settlements.Add(settlement);
    }

    public Task<int?> FindApprovedSupplierIdAsync(
        AuthenticatedJwtAccount account, CancellationToken cancellationToken) =>
        dbContext.Suppliers.AsNoTracking()
            .Where(supplier => supplier.ApplicationUserId == account.UserId &&
                supplier.ApprovalStatus == SupplierApprovalStatus.Approved &&
                supplier.ApplicationUser.IsActive && supplier.ApplicationUser.TokenVersion == account.TokenVersion &&
                (!supplier.ApplicationUser.LockoutEnabled || supplier.ApplicationUser.LockoutEnd == null ||
                    supplier.ApplicationUser.LockoutEnd < DateTimeOffset.UtcNow))
            .Select(supplier => (int?)supplier.Id)
            .SingleOrDefaultAsync(cancellationToken);

    public async Task<SettlementPageResponse> ListSupplierAsync(
        int supplierId, SettlementListQuery query, CancellationToken cancellationToken)
    {
        var settlements = Filter(dbContext.Settlements.AsNoTracking(), query)
            .Where(settlement => settlement.SupplierId == supplierId);
        var total = await settlements.CountAsync(cancellationToken);
        var items = await ProjectSummaries(settlements)
            .OrderByDescending(item => item.CreatedAtUtc)
            .ThenByDescending(item => item.SettlementId)
            .Skip((query.Page - 1) * query.PageSize)
            .Take(query.PageSize)
            .ToListAsync(cancellationToken);
        return new(items, query.Page, query.PageSize, total, TotalPages(total, query.PageSize));
    }

    public Task<SettlementDetailsResponse?> GetSupplierAsync(
        Guid settlementId, int supplierId, CancellationToken cancellationToken) =>
        ProjectDetails(dbContext.Settlements.AsNoTracking()
            .Where(settlement => settlement.Id == settlementId && settlement.SupplierId == supplierId))
            .SingleOrDefaultAsync(cancellationToken);

    public async Task<SettlementPageResponse> ListAdminAsync(
        AdminSettlementListQuery query, CancellationToken cancellationToken)
    {
        var settlements = Filter(dbContext.Settlements.AsNoTracking(), query);
        if (query.SupplierId is { } supplierId)
        {
            settlements = settlements.Where(settlement => settlement.SupplierId == supplierId);
        }

        var total = await settlements.CountAsync(cancellationToken);
        var items = await ProjectSummaries(settlements)
            .OrderByDescending(item => item.CreatedAtUtc)
            .ThenByDescending(item => item.SettlementId)
            .Skip((query.Page - 1) * query.PageSize)
            .Take(query.PageSize)
            .ToListAsync(cancellationToken);
        return new(items, query.Page, query.PageSize, total, TotalPages(total, query.PageSize));
    }

    public Task<SettlementDetailsResponse?> GetAdminAsync(
        Guid settlementId, CancellationToken cancellationToken) =>
        ProjectDetails(dbContext.Settlements.AsNoTracking()
            .Where(settlement => settlement.Id == settlementId))
            .SingleOrDefaultAsync(cancellationToken);

    public Task<bool> IsCurrentAdminAsync(
        AuthenticatedJwtAccount account, CancellationToken cancellationToken) =>
        (from user in dbContext.Users.AsNoTracking()
         join membership in dbContext.UserRoles on user.Id equals membership.UserId
         join role in dbContext.Roles on membership.RoleId equals role.Id
         where user.Id == account.UserId && user.IsActive && user.TokenVersion == account.TokenVersion &&
             (!user.LockoutEnabled || user.LockoutEnd == null || user.LockoutEnd < DateTimeOffset.UtcNow) &&
             role.Name == UserRoles.Admin
         select user.Id).AnyAsync(cancellationToken);

    public async Task<SettlementMutationResult> TransitionAsync(
        Guid settlementId, SettlementStatus target, CancellationToken cancellationToken)
    {
        await using var transaction = await dbContext.Database.BeginTransactionAsync(
            IsolationLevel.Serializable, cancellationToken);
        var settlement = await dbContext.Settlements.FromSqlInterpolated($"""
            SELECT * FROM [dbo].[Settlements] WITH (UPDLOCK, HOLDLOCK)
            WHERE [Id] = {settlementId}
            """).SingleOrDefaultAsync(cancellationToken);
        if (settlement is null)
        {
            return new(SettlementMutationStatus.NotFound);
        }

        var transition = target switch
        {
            SettlementStatus.Approved => settlement.Approve(DateTimeOffset.UtcNow),
            SettlementStatus.Rejected => settlement.Reject(DateTimeOffset.UtcNow),
            SettlementStatus.Paid => settlement.MarkPaid(DateTimeOffset.UtcNow),
            _ => throw new InvalidOperationException("Pending is not an Admin settlement transition.")
        };

        if (transition == Domain.Entities.Settlement.SettlementTransition.InvalidTransition)
        {
            return new(SettlementMutationStatus.InvalidTransition);
        }

        if (transition == Domain.Entities.Settlement.SettlementTransition.Applied)
        {
            try
            {
                await dbContext.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateConcurrencyException)
            {
                return new(SettlementMutationStatus.Conflict);
            }
        }

        await transaction.CommitAsync(cancellationToken);
        var details = await GetAdminAsync(settlementId, cancellationToken);
        return new(
            transition == Domain.Entities.Settlement.SettlementTransition.AlreadyApplied
                ? SettlementMutationStatus.AlreadyApplied
                : SettlementMutationStatus.Updated,
            details);
    }

    private static IQueryable<SettlementEntity> Filter(
        IQueryable<SettlementEntity> settlements, SettlementListQuery query)
    {
        if (query.Status is { } status)
        {
            settlements = settlements.Where(settlement => settlement.Status == status);
        }

        if (query.OrderId is { } orderId)
        {
            settlements = settlements.Where(settlement => settlement.OrderId == orderId);
        }

        return settlements;
    }

    private IQueryable<SettlementSummaryResponse> ProjectSummaries(IQueryable<SettlementEntity> settlements) =>
        from settlement in settlements
        join supplier in dbContext.Suppliers.AsNoTracking()
            on settlement.SupplierId equals supplier.Id
        select new SettlementSummaryResponse(
            settlement.Id, settlement.OrderId, settlement.SupplierId, supplier.BusinessName,
            settlement.OrderAmount, settlement.CommissionAmount, settlement.NetAmount, settlement.Currency,
            settlement.Status, settlement.CreatedAtUtc.UtcDateTime,
            settlement.ApprovedAtUtc.HasValue ? settlement.ApprovedAtUtc.Value.UtcDateTime : null,
            settlement.RejectedAtUtc.HasValue ? settlement.RejectedAtUtc.Value.UtcDateTime : null,
            settlement.PaidAtUtc.HasValue ? settlement.PaidAtUtc.Value.UtcDateTime : null);

    private IQueryable<SettlementDetailsResponse> ProjectDetails(IQueryable<SettlementEntity> settlements) =>
        from settlement in settlements
        join supplier in dbContext.Suppliers.AsNoTracking()
            on settlement.SupplierId equals supplier.Id
        join order in dbContext.Orders.AsNoTracking()
            on settlement.OrderId equals order.Id
        join payment in dbContext.Payments.AsNoTracking()
            on order.Id equals payment.OrderId
        select new SettlementDetailsResponse(
            settlement.Id, settlement.OrderId, settlement.SupplierId, supplier.BusinessName,
            settlement.OrderAmount, settlement.CommissionAmount, settlement.NetAmount, settlement.Currency,
            settlement.Status, settlement.CreatedAtUtc.UtcDateTime,
            settlement.ApprovedAtUtc.HasValue ? settlement.ApprovedAtUtc.Value.UtcDateTime : null,
            settlement.RejectedAtUtc.HasValue ? settlement.RejectedAtUtc.Value.UtcDateTime : null,
            settlement.PaidAtUtc.HasValue ? settlement.PaidAtUtc.Value.UtcDateTime : null,
            payment.Method, payment.Status,
            payment.ConfirmedAtUtc.HasValue ? payment.ConfirmedAtUtc.Value.UtcDateTime : null);

    private static int TotalPages(int total, int pageSize) =>
        (int)(((long)total + pageSize - 1) / pageSize);
}
