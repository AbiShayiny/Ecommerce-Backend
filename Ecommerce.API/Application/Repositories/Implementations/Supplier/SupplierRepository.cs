using System.Data;
using Ecommerce_Backend.Application.Repositories.Interfaces.Supplier;
using Ecommerce_Backend.Application.DTOs.Supplier;
using Ecommerce_Backend.Domain.Entities.Supplier;
using Ecommerce_Backend.Domain.Enums.Supplier;
using Ecommerce_Backend.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using SupplierEntity = Ecommerce_Backend.Domain.Entities.Supplier.Supplier;
using CategoryEntity = Ecommerce_Backend.Domain.Entities.Category.Category;
using Ecommerce_Backend.Domain.Constants;

namespace Ecommerce_Backend.Application.Repositories.Implementations.Supplier;

public sealed class SupplierRepository : ISupplierRepository
{
    private readonly ApplicationDbContext _dbContext;

    public SupplierRepository(ApplicationDbContext dbContext)
    {
        ArgumentNullException.ThrowIfNull(dbContext);
        _dbContext = dbContext;
    }

    public async Task<SupplierEntity?> ReplaceCollectionInformationAsync(
        Guid applicationUserId,
        long tokenVersion,
        string address,
        string district,
        string? instructions,
        CancellationToken cancellationToken)
    {
        await using var transaction = await _dbContext.Database.BeginTransactionAsync(
            IsolationLevel.Serializable, cancellationToken);

        var user = await _dbContext.Users.FromSqlInterpolated($"""
            SELECT * FROM [dbo].[AspNetUsers] WITH (UPDLOCK, HOLDLOCK) WHERE [Id] = {applicationUserId}
            """).AsNoTracking().SingleOrDefaultAsync(cancellationToken);
        if (user is null || !user.IsActive || user.TokenVersion != tokenVersion ||
            (user.LockoutEnabled && user.LockoutEnd >= DateTimeOffset.UtcNow))
        {
            return null;
        }

        var roles = await (from membership in _dbContext.UserRoles
                           join role in _dbContext.Roles on membership.RoleId equals role.Id
                           where membership.UserId == applicationUserId
                           select role.Name).ToListAsync(cancellationToken);
        if (roles.Count != 1 || roles[0] != UserRoles.Supplier)
        {
            return null;
        }

        var supplier = await _dbContext.Suppliers.FromSqlInterpolated($"""
            SELECT * FROM [dbo].[Suppliers] WITH (UPDLOCK, HOLDLOCK)
            WHERE [ApplicationUserId] = {applicationUserId}
            """).SingleOrDefaultAsync(cancellationToken);
        if (supplier is null || supplier.ApprovalStatus != SupplierApprovalStatus.Approved)
        {
            return null;
        }

        if (supplier.ReplaceCollectionInformation(address, district, instructions, DateTimeOffset.UtcNow))
        {
            await _dbContext.SaveChangesAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return supplier;
    }

    public async Task<(SupplierEntity? Supplier, bool VersionConflict)> ReplaceCollectionInformationVersionedAsync(
        Guid applicationUserId, long tokenVersion, byte[] expectedRowVersion, string address, string district,
        string? instructions, CancellationToken cancellationToken)
    {
        await using var transaction = await _dbContext.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
        var user = await _dbContext.Users.FromSqlInterpolated($"""
            SELECT * FROM [dbo].[AspNetUsers] WITH (UPDLOCK, HOLDLOCK) WHERE [Id] = {applicationUserId}
            """).AsNoTracking().SingleOrDefaultAsync(cancellationToken);
        if (user is null || !user.IsActive || user.TokenVersion != tokenVersion ||
            (user.LockoutEnabled && user.LockoutEnd >= DateTimeOffset.UtcNow)) return (null, false);
        var roles = await (from membership in _dbContext.UserRoles join role in _dbContext.Roles on membership.RoleId equals role.Id
            where membership.UserId == applicationUserId select role.Name).ToListAsync(cancellationToken);
        if (roles.Count != 1 || roles[0] != UserRoles.Supplier) return (null, false);
        var supplier = await _dbContext.Suppliers.FromSqlInterpolated($"""
            SELECT * FROM [dbo].[Suppliers] WITH (UPDLOCK, HOLDLOCK) WHERE [ApplicationUserId] = {applicationUserId}
            """).SingleOrDefaultAsync(cancellationToken);
        if (supplier is null || supplier.ApprovalStatus != SupplierApprovalStatus.Approved) return (null, false);
        if (expectedRowVersion.Length != 8 || !System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(
            supplier.RowVersion, expectedRowVersion)) return (null, true);
        if (supplier.ReplaceCollectionInformation(address, district, instructions, DateTimeOffset.UtcNow))
            await _dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return (supplier, false);
    }

    public async Task<SupplierEntity?> GetCollectionInformationAsync(
        Guid applicationUserId, long tokenVersion, CancellationToken cancellationToken)
    {
        var user = await _dbContext.Users.AsNoTracking().SingleOrDefaultAsync(candidate =>
            candidate.Id == applicationUserId && candidate.IsActive && candidate.TokenVersion == tokenVersion &&
            (!candidate.LockoutEnabled || candidate.LockoutEnd == null || candidate.LockoutEnd < DateTimeOffset.UtcNow),
            cancellationToken);
        if (user is null) return null;

        var roles = await (from membership in _dbContext.UserRoles.AsNoTracking()
                           join role in _dbContext.Roles.AsNoTracking() on membership.RoleId equals role.Id
                           where membership.UserId == applicationUserId
                           select role.Name).ToListAsync(cancellationToken);
        if (roles.Count != 1 || roles[0] != UserRoles.Supplier) return null;

        return await _dbContext.Suppliers.AsNoTracking().SingleOrDefaultAsync(supplier =>
            supplier.ApplicationUserId == applicationUserId &&
            supplier.ApprovalStatus == SupplierApprovalStatus.Approved, cancellationToken);
    }

    public async Task<(int TotalCount, IReadOnlyList<AdminSupplierListItemResponse> Items)> GetAdminPageAsync(
        AdminSupplierListQuery query,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        cancellationToken.ThrowIfCancellationRequested();

        var offset = ((long)query.Page - 1) * query.PageSize;
        if (query.Page < 1 || query.PageSize < 1 || offset > int.MaxValue)
        {
            throw new ArgumentOutOfRangeException(nameof(query), "The Supplier page query is outside the supported range.");
        }

        var filtered = BuildAdminSupplierQuery(query);
        var totalCount = await filtered.CountAsync(cancellationToken);
        var items = await filtered
            .OrderBy(supplier => supplier.BusinessName)
            .ThenBy(supplier => supplier.Id)
            .Skip((int)offset)
            .Take(query.PageSize)
            .Select(supplier => new AdminSupplierListItemResponse
            {
                Id = supplier.Id,
                AccountEmail = supplier.ApplicationUser.Email ?? string.Empty,
                BusinessName = supplier.BusinessName,
                BusinessRegistrationNumber = supplier.BusinessRegistrationNumber,
                BusinessType = supplier.BusinessType,
                OwnerContactName = supplier.OwnerContactName,
                Phone = supplier.Phone,
                BusinessOfficialMail = supplier.BusinessOfficialMail,
                District = supplier.District,
                ApprovalStatus = supplier.ApprovalStatus,
                IsActive = supplier.ApplicationUser.IsActive
            })
            .ToListAsync(cancellationToken);

        return (totalCount, items);
    }

    public async Task<AdminSupplierDetailsResponse?> GetAdminDetailsAsync(
        int supplierId,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (supplierId <= 0)
        {
            return null;
        }

        // This projection deliberately selects only the approved administrative fields.
        // NIC, residential address, document data, and Identity internals are never loaded.
        var supplier = await _dbContext.Set<SupplierEntity>().AsNoTracking()
            .Where(candidate => candidate.Id == supplierId)
            .Select(candidate => new
            {
                candidate.Id,
                AccountEmail = candidate.ApplicationUser.Email,
                candidate.ApplicationUser.IsActive,
                candidate.ApprovalStatus,
                candidate.RejectionReason,
                candidate.BusinessName,
                candidate.BusinessRegistrationNumber,
                candidate.BusinessType,
                candidate.BusinessOfficialMail,
                candidate.BusinessAddress,
                candidate.District,
                candidate.CityOrTown,
                candidate.CompanyDescription,
                candidate.OwnerContactName,
                candidate.Phone,
                candidate.OwnerMobileNumber
            })
            .SingleOrDefaultAsync(cancellationToken);

        if (supplier is null)
        {
            return null;
        }

        var categories = await (
            from association in _dbContext.Set<SupplierCategory>().AsNoTracking()
            join category in _dbContext.Set<CategoryEntity>().AsNoTracking()
                on association.CategoryId equals category.Id
            where association.SupplierId == supplierId
            orderby category.Name, category.Id
            select new AdminSupplierCategoryResponse
            {
                CategoryId = category.Id,
                CategoryName = category.Name,
                IsActive = category.IsActive
            })
            .ToListAsync(cancellationToken);

        var history = await _dbContext.Set<SupplierReviewHistory>().AsNoTracking()
            .Where(review => review.SupplierId == supplierId)
            .OrderBy(review => review.ReviewedAtUtc)
            .ThenBy(review => review.Id)
            .Select(review => new AdminSupplierReviewHistoryResponse
            {
                PreviousApprovalStatus = review.PreviousApprovalStatus,
                ResultingApprovalStatus = review.ResultingApprovalStatus,
                RejectionReason = review.RejectionReason,
                ReviewedByAdminId = review.ReviewedByAdminId,
                ReviewedAtUtc = review.ReviewedAtUtc
            })
            .ToListAsync(cancellationToken);

        var legacyHistory = await _dbContext.SupplierApprovalAudits.AsNoTracking()
            .Where(review => review.SupplierId == supplierId &&
                !_dbContext.Set<SupplierReviewHistory>().Any(history => history.SupplierApprovalAuditId == review.Id))
            .Select(review => new AdminSupplierReviewHistoryResponse
            {
                PreviousApprovalStatus = review.PreviousStatus,
                ResultingApprovalStatus = review.NewStatus,
                RejectionReason = null,
                ReviewedByAdminId = review.ActorUserId,
                ReviewedAtUtc = review.OccurredAtUtc.UtcDateTime
            })
            .ToListAsync(cancellationToken);
        history.AddRange(legacyHistory);
        history = history.OrderBy(review => review.ReviewedAtUtc)
            .ThenBy(review => review.ReviewedByAdminId)
            .ToList();

        return new AdminSupplierDetailsResponse
        {
            Id = supplier.Id,
            AccountEmail = supplier.AccountEmail ?? string.Empty,
            IsActive = supplier.IsActive,
            ApprovalStatus = supplier.ApprovalStatus,
            RejectionReason = supplier.RejectionReason,
            BusinessName = supplier.BusinessName,
            BusinessRegistrationNumber = supplier.BusinessRegistrationNumber,
            BusinessType = supplier.BusinessType,
            BusinessOfficialMail = supplier.BusinessOfficialMail,
            BusinessAddress = supplier.BusinessAddress,
            District = supplier.District,
            CityOrTown = supplier.CityOrTown,
            CompanyDescription = supplier.CompanyDescription,
            OwnerContactName = supplier.OwnerContactName,
            Phone = supplier.Phone,
            OwnerMobileNumber = supplier.OwnerMobileNumber,
            SelectedCategories = categories,
            ReviewHistory = history
        };
    }

    private IQueryable<SupplierEntity> BuildAdminSupplierQuery(AdminSupplierListQuery query)
    {
        var suppliers = _dbContext.Set<SupplierEntity>().AsNoTracking();

        if (!string.IsNullOrWhiteSpace(query.BusinessName))
        {
            var businessNamePrefix = query.BusinessName.Trim();
            suppliers = suppliers.Where(supplier => supplier.BusinessName.StartsWith(businessNamePrefix));
        }

        if (!string.IsNullOrWhiteSpace(query.AccountEmail))
        {
            var normalizedEmailPrefix = query.AccountEmail.Trim().ToUpperInvariant();
            suppliers = suppliers.Where(supplier => supplier.ApplicationUser.NormalizedEmail != null &&
                supplier.ApplicationUser.NormalizedEmail.StartsWith(normalizedEmailPrefix));
        }

        if (query.ApprovalStatus is { } approvalStatus)
        {
            suppliers = suppliers.Where(supplier => supplier.ApprovalStatus == approvalStatus);
        }

        if (query.IsActive is { } isActive)
        {
            suppliers = suppliers.Where(supplier => supplier.ApplicationUser.IsActive == isActive);
        }

        return suppliers;
    }

    public async Task<IReadOnlyList<SupplierEntity>> GetPendingAsync(CancellationToken cancellationToken)
    {
        return await _dbContext.Set<SupplierEntity>().AsNoTracking()
            .Include(supplier => supplier.ApplicationUser)
            .Where(supplier => supplier.ApprovalStatus == SupplierApprovalStatus.Pending)
            .OrderBy(supplier => supplier.BusinessName)
            .ThenBy(supplier => supplier.Id)
            .ToListAsync(cancellationToken);
    }

    public Task<SupplierEntity?> GetByApplicationUserIdAsync(Guid applicationUserId, CancellationToken cancellationToken)
    {
        return _dbContext.Set<SupplierEntity>().AsNoTracking()
            .SingleOrDefaultAsync(supplier => supplier.ApplicationUserId == applicationUserId, cancellationToken);
    }

    public Task<SupplierEntity?> GetTrackedByApplicationUserIdAsync(Guid applicationUserId, CancellationToken cancellationToken)
    {
        return _dbContext.Set<SupplierEntity>().AsTracking()
            .SingleOrDefaultAsync(supplier => supplier.ApplicationUserId == applicationUserId, cancellationToken);
    }

    public Task<SupplierEntity?> GetByIdAsync(int supplierId, CancellationToken cancellationToken)
    {
        return _dbContext.Set<SupplierEntity>().AsNoTracking()
            .SingleOrDefaultAsync(supplier => supplier.Id == supplierId, cancellationToken);
    }

    public Task<bool> ExistsByIdAsync(int supplierId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return supplierId > 0
            ? _dbContext.Set<SupplierEntity>().AsNoTracking().AnyAsync(supplier => supplier.Id == supplierId, cancellationToken)
            : Task.FromResult(false);
    }

    public Task<SupplierEntity?> GetTrackedByIdAsync(int supplierId, CancellationToken cancellationToken)
    {
        return _dbContext.Set<SupplierEntity>().AsTracking()
            .Include(supplier => supplier.ApplicationUser)
            .SingleOrDefaultAsync(supplier => supplier.Id == supplierId, cancellationToken);
    }

    public async Task<SupplierEntity> AddAsync(SupplierEntity supplier, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(supplier);
        cancellationToken.ThrowIfCancellationRequested();

        await _dbContext.Set<SupplierEntity>().AddAsync(supplier, cancellationToken);
        await _dbContext.SaveChangesAsync(cancellationToken);
        return supplier;
    }

    public Task<int> SaveChangesAsync(CancellationToken cancellationToken)
    {
        return _dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task<int> SaveReviewAsync(
        SupplierReviewHistory history, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(history);
        cancellationToken.ThrowIfCancellationRequested();

        var audit = new SupplierApprovalAudit
        {
            Id = Guid.NewGuid(),
            SupplierId = history.SupplierId,
            ActorUserId = history.ReviewedByAdminId,
            PreviousStatus = history.PreviousApprovalStatus,
            NewStatus = history.ResultingApprovalStatus,
            OccurredAtUtc = new DateTimeOffset(history.ReviewedAtUtc, TimeSpan.Zero)
        };
        history.SupplierApprovalAuditId = audit.Id;
        await _dbContext.Set<SupplierReviewHistory>().AddAsync(history, cancellationToken);
        _dbContext.SupplierApprovalAudits.Add(audit);
        // One relational SaveChanges call commits the tracked status and both append-only histories atomically.
        return await _dbContext.SaveChangesAsync(cancellationToken);
    }
}
