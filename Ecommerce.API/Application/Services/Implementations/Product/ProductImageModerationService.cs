using System.Data;
using Ecommerce_Backend.Application.DTOs.Product;
using Ecommerce_Backend.Application.Services.Interfaces.Product;
using Ecommerce_Backend.Domain.Entities.Product;
using Ecommerce_Backend.Domain.Enums.Product;
using Ecommerce_Backend.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using SupplierApprovalStatus = Ecommerce_Backend.Domain.Enums.Supplier.SupplierApprovalStatus;

namespace Ecommerce_Backend.Application.Services.Implementations.Product;

public sealed class ProductImageModerationService(ApplicationDbContext dbContext)
    : IProductImageModerationService
{
    public async Task<AdminProductImagePageResponse> ListAsync(
        AdminProductImageListQuery query, CancellationToken cancellationToken)
    {
        var images = from image in dbContext.Set<ProductImage>().AsNoTracking()
                     join product in dbContext.Set<Domain.Entities.Product.Product>() on image.ProductId equals product.Id
                     join supplier in dbContext.Suppliers on product.SupplierId equals supplier.Id
                     join user in dbContext.Users on supplier.ApplicationUserId equals user.Id
                     join category in dbContext.Set<Domain.Entities.Category.Category>() on product.CategoryId equals category.Id
                     select new AdminProductImageResponse
                     {
                         ImageId = image.Id,
                         ProductId = product.Id,
                         ProductName = product.Name,
                         SupplierId = supplier.Id,
                         SupplierBusinessName = supplier.BusinessName,
                         ModerationStatus = image.ModerationStatus.ToString(),
                         RejectionReason = image.ModerationStatus == ProductImageModerationStatus.Rejected
                             ? image.RejectionReason : null,
                         DisplayOrder = image.DisplayOrder,
                         IsPrimary = image.IsPrimary,
                         ProductStatus = product.Status.ToString(),
                         ProductModerationStatus = product.ModerationStatus.ToString(),
                         SupplierApprovalStatus = supplier.ApprovalStatus.ToString(),
                         SupplierAccountActive = user.IsActive,
                         CategoryActive = category.IsActive,
                         PreviewUrl = $"/api/admin/product-images/{image.Id}"
                     };

        if (query.Status.HasValue) images = images.Where(item => item.ModerationStatus == query.Status.Value.ToString());
        if (query.ProductId.HasValue) images = images.Where(item => item.ProductId == query.ProductId.Value);
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var search = query.Search.Trim();
            images = images.Where(item => item.ProductName.Contains(search) ||
                item.SupplierBusinessName.Contains(search));
        }

        var totalCount = await images.CountAsync(cancellationToken);
        var items = await images.OrderBy(item => item.ModerationStatus)
            .ThenBy(item => item.ProductName).ThenBy(item => item.ImageId)
            .Skip(checked((query.Page - 1) * query.PageSize))
            .Take(query.PageSize)
            .ToListAsync(cancellationToken);

        return new AdminProductImagePageResponse
        {
            Items = items,
            Page = query.Page,
            PageSize = query.PageSize,
            TotalCount = totalCount,
            TotalPages = totalCount == 0 ? 0 : (int)Math.Ceiling(totalCount / (double)query.PageSize)
        };
    }

    public async Task<ProductImageModerationReadResult> GetPreviewAsync(
        int imageId, int? productId, CancellationToken cancellationToken)
    {
        var image = await dbContext.Set<ProductImage>().AsNoTracking()
            .Where(candidate => candidate.Id == imageId &&
                (!productId.HasValue || candidate.ProductId == productId.Value))
            .Select(candidate => candidate.StorageKey)
            .SingleOrDefaultAsync(cancellationToken);
        return image is null
            ? new(ProductImageModerationReadStatus.NotFound)
            : new(ProductImageModerationReadStatus.Found, image);
    }

    public async Task<ProductImageModerationMutationResult> ModerateAsync(
        int imageId, int? productId, Guid adminUserId,
        ProductImageModerationStatus status, string? rejectionReason,
        CancellationToken cancellationToken)
    {
        await using var transaction = await dbContext.Database.BeginTransactionAsync(
            IsolationLevel.Serializable, cancellationToken);

        var image = await dbContext.Set<ProductImage>()
            .SingleOrDefaultAsync(candidate => candidate.Id == imageId &&
                (!productId.HasValue || candidate.ProductId == productId.Value), cancellationToken);
        if (image is null)
        {
            await transaction.RollbackAsync(cancellationToken);
            return new(ProductImageModerationMutationStatus.NotFound);
        }

        var previousStatus = image.ModerationStatus;
        if (previousStatus != ProductImageModerationStatus.Pending)
        {
            await transaction.RollbackAsync(cancellationToken);
            return new(ProductImageModerationMutationStatus.InvalidTransition);
        }

        var normalizedReason = status == ProductImageModerationStatus.Rejected
            ? rejectionReason?.Trim()
            : null;
        var product = await dbContext.Set<Domain.Entities.Product.Product>()
            .Include(candidate => candidate.Images)
            .SingleAsync(candidate => candidate.Id == image.ProductId, cancellationToken);

        var changed = status == ProductImageModerationStatus.Approved
            ? product.TryApproveImage(image.Id)
            : product.TryRejectImage(image.Id, normalizedReason);
        if (!changed)
        {
            await transaction.RollbackAsync(cancellationToken);
            return new(ProductImageModerationMutationStatus.InvalidTransition);
        }

        dbContext.ProductImageModerationAudits.Add(new ProductImageModerationAudit
        {
            Id = Guid.NewGuid(),
            ProductImageId = image.Id,
            AdminUserId = adminUserId,
            PreviousStatus = previousStatus,
            NewStatus = status,
            Reason = normalizedReason,
            OccurredAtUtc = DateTimeOffset.UtcNow
        });
        await dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return new(ProductImageModerationMutationStatus.Updated, MapMutation(image));
    }

    public async Task<IReadOnlyList<ProductImageModerationHistoryResponse>?> GetHistoryAsync(
        int imageId, CancellationToken cancellationToken)
    {
        var exists = await dbContext.Set<ProductImage>().AnyAsync(image => image.Id == imageId, cancellationToken);
        if (!exists) return null;

        return await dbContext.ProductImageModerationAudits.AsNoTracking()
            .Where(audit => audit.ProductImageId == imageId)
            .OrderByDescending(audit => audit.OccurredAtUtc)
            .ThenByDescending(audit => audit.Id)
            .Select(audit => new ProductImageModerationHistoryResponse
            {
                Id = audit.Id,
                ImageId = audit.ProductImageId,
                AdminUserId = audit.AdminUserId,
                PreviousStatus = audit.PreviousStatus.ToString(),
                NewStatus = audit.NewStatus.ToString(),
                Reason = audit.Reason,
                OccurredAtUtc = audit.OccurredAtUtc
            })
            .ToListAsync(cancellationToken);
    }

    private static AdminProductImageModerationResponse MapMutation(ProductImage image) => new()
    {
        ProductId = image.ProductId,
        ImageId = image.Id,
        ModerationStatus = image.ModerationStatus.ToString(),
        RejectionReason = image.ModerationStatus == ProductImageModerationStatus.Rejected
            ? image.RejectionReason : null,
        DisplayOrder = image.DisplayOrder,
        IsPrimary = image.IsPrimary,
        PreviewUrl = $"/api/admin/product-images/{image.Id}"
    };
}
