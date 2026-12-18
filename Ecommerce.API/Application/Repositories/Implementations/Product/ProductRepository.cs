using Ecommerce_Backend.Application.DTOs.Product;
using Ecommerce_Backend.Application.DTOs.Admin;
using Ecommerce_Backend.Application.Repositories.Interfaces.Product;
using Ecommerce_Backend.Application.Services.Implementations.Product;
using Ecommerce_Backend.Domain.Constants;
using Ecommerce_Backend.Domain.Entities.Product;
using Ecommerce_Backend.Domain.Enums.Product;
using Ecommerce_Backend.Domain.Enums.Supplier;
using Ecommerce_Backend.Domain.Enums.Review;
using Ecommerce_Backend.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using ProductEntity = Ecommerce_Backend.Domain.Entities.Product.Product;
using CategoryEntity = Ecommerce_Backend.Domain.Entities.Category.Category;

namespace Ecommerce_Backend.Application.Repositories.Implementations.Product
{
    public sealed class ProductRepository : IProductRepository, IProductCheckoutInventory, IProductModerationRepository
    {
        public async Task<AdminProductDiscoveryPage> ListForAdminAsync(AdminProductDiscoveryQuery query, CancellationToken cancellationToken)
        {
            var products = _dbContext.Set<ProductEntity>().AsNoTracking().AsQueryable();
            if (query.ProductStatus is { Length: > 0 } lifecycle)
            {
                var status = Enum.Parse<ProductStatus>(lifecycle, true);
                products = products.Where(product => product.Status == status);
            }
            if (query.ModerationStatus is { Length: > 0 } moderation)
            {
                var status = Enum.Parse<ProductModerationStatus>(moderation, true);
                products = products.Where(product => product.ModerationStatus == status);
            }
            if (query.CategoryId is { } categoryId) products = products.Where(product => product.CategoryId == categoryId);
            if (query.SupplierId is { } supplierId) products = products.Where(product => product.SupplierId == supplierId);
            if (!string.IsNullOrWhiteSpace(query.Search))
            {
                var search = query.Search.Trim();
                products = products.Where(product => product.Name.Contains(search));
            }
            var count = await products.CountAsync(cancellationToken);
            var offset = ((long)query.Page - 1) * query.PageSize;
            var rows = await products.OrderByDescending(product => product.CreatedAt)
                .ThenBy(product => product.Id).Skip(offset >= count ? count : (int)offset).Take(query.PageSize)
                .Select(product => new { product.Id, product.Name, product.CategoryId, product.Price,
                    product.StockQuantity, product.Status, product.ModerationStatus, product.SuspensionReason, product.SupplierId })
                .ToListAsync(cancellationToken);
            var items = rows.Select(product => new AdminProductDiscoveryItem(product.Id, product.Name, product.CategoryId,
                product.Price, product.StockQuantity, product.Status.ToString(), product.ModerationStatus.ToString(),
                product.SuspensionReason, product.SupplierId)).ToArray();
            return new(items, query.Page, query.PageSize, count, (int)(((long)count + query.PageSize - 1) / query.PageSize));
        }

        private readonly ApplicationDbContext _dbContext;

        public ProductRepository(ApplicationDbContext dbContext)
        {
            ArgumentNullException.ThrowIfNull(dbContext);
            _dbContext = dbContext;
        }

        public async Task<IReadOnlyList<string>> ListBrandsAsync(int[] eligibleCategoryIds, CancellationToken cancellationToken)
        {
            var values = await PubliclyVisibleProducts(eligibleCategoryIds)
                .Where(product => product.Brand != null && product.Brand != "")
                .Select(product => product.Brand!).Distinct().ToListAsync(cancellationToken);
            return values.Select(value => value.Trim()).Where(value => value.Length > 0)
                .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(value => value, StringComparer.OrdinalIgnoreCase).ToArray();
        }

        public async Task<ProductEntity> AddDraftAsync(
            ProductEntity draft,
            CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(draft);
            cancellationToken.ThrowIfCancellationRequested();

            await _dbContext.Set<ProductEntity>().AddAsync(draft, cancellationToken);
            await _dbContext.SaveChangesAsync(cancellationToken);
            return draft;
        }

        public async Task<(IReadOnlyList<ProductSummaryResponse> Items, int TotalCount)> ListPublishedAsync(
            ProductListQuery query,
            int[] eligibleCategoryIds,
            CancellationToken cancellationToken)
        {
            if (eligibleCategoryIds.Length == 0)
            {
                return (Array.Empty<ProductSummaryResponse>(), 0);
            }

            var products = PubliclyVisibleProducts(eligibleCategoryIds);
            if (query.Search is { } search)
            {
                products = products.Where(product => product.Name.Contains(search) || product.Description.Contains(search));
            }

            if (query.CategoryIds is { } categoryIds)
            {
                products = products.Where(product => categoryIds.Contains(product.CategoryId));
            }
            else if (query.CategoryId is { } categoryId)
            {
                products = products.Where(product => product.CategoryId == categoryId);
            }

            if (!string.IsNullOrWhiteSpace(query.Brand))
            {
                var brand = query.Brand.Trim().ToLowerInvariant();
                products = products.Where(product => product.Brand != null && product.Brand.ToLower() == brand);
            }

            if (query.MinPrice is { } minPrice)
            {
                products = products.Where(product => product.Price >= minPrice);
            }

            if (query.MaxPrice is { } maxPrice)
            {
                products = products.Where(product => product.Price <= maxPrice);
            }

            var totalCount = await products.CountAsync(cancellationToken);
            var offset = ((long)query.Page - 1) * query.PageSize;
            if (offset >= totalCount)
            {
                return (Array.Empty<ProductSummaryResponse>(), totalCount);
            }

            var ordered = query.Sort switch
            {
                ProductListQuery.NewestSort => products.OrderByDescending(product => product.CreatedAt),
                ProductListQuery.PriceAscendingSort => products.OrderBy(product => product.Price),
                ProductListQuery.PriceDescendingSort => products.OrderByDescending(product => product.Price),
                ProductListQuery.NameAscendingSort => products.OrderBy(product => product.Name),
                _ => throw new ArgumentException("Unsupported product sort.", nameof(query))
            };

            var items = await ordered.ThenBy(product => product.Id)
                .Skip((int)offset)
                .Take(query.PageSize)
                .Select(product => new ProductSummaryResponse
                {
                    Id = product.Id,
                    Name = product.Name,
                    ImageUrl = product.Images
                        .Where(image => image.ModerationStatus == ProductImageModerationStatus.Approved)
                        .OrderByDescending(image => image.IsPrimary)
                        .ThenBy(image => image.DisplayOrder)
                        .ThenBy(image => image.Id)
                        .Select(image => $"/api/products/{product.Id}/images/{image.Id}")
                        .FirstOrDefault(),
                    AverageRating = _dbContext.Reviews
                        .Where(review => review.ProductId == product.Id && review.ModerationStatus == ReviewModerationStatus.Approved)
                        .Select(review => (decimal?)review.Rating).Average(),
                    ReviewCount = _dbContext.Reviews.Count(review => review.ProductId == product.Id && review.ModerationStatus == ReviewModerationStatus.Approved),
                    CategoryId = product.CategoryId,
                    Price = product.Price,
                    IsInStock = product.StockQuantity > 0,
                    WarrantyDurationMonths = product.WarrantyDurationMonths,
                    CreatedAt = DateTime.SpecifyKind(product.CreatedAt, DateTimeKind.Utc)
                })
                .ToListAsync(cancellationToken);

            return (items, totalCount);
        }

        public Task<ProductDetailResponse?> GetPublishedDetailAsync(
            int productId,
            int[] eligibleCategoryIds,
            CancellationToken cancellationToken)
        {
            if (eligibleCategoryIds.Length == 0)
            {
                return Task.FromResult<ProductDetailResponse?>(null);
            }

            return PublicProductDetailMapper.Project(
                    PubliclyVisibleProducts(eligibleCategoryIds).Where(product => product.Id == productId),
                    _dbContext.Suppliers,
                    _dbContext.Set<CategoryEntity>(),
                    _dbContext.Reviews)
                .AsSingleQuery()
                .SingleOrDefaultAsync(cancellationToken);
        }

        public Task<Dictionary<int, int>> GetPublishedReferenceCategoriesAsync(
            int[] productIds, int[] eligibleCategoryIds, CancellationToken cancellationToken) =>
            PubliclyVisibleProducts(eligibleCategoryIds)
                .Where(product => EF.Constant(productIds).Contains(product.Id))
                .Select(product => new { product.Id, product.CategoryId })
                .ToDictionaryAsync(product => product.Id, product => product.CategoryId, cancellationToken);

        public Task<ProductImage?> GetPublishedImageAsync(
            int productId,
            int imageId,
            int[] eligibleCategoryIds,
            CancellationToken cancellationToken)
        {
            if (eligibleCategoryIds.Length == 0)
            {
                return Task.FromResult<ProductImage?>(null);
            }

            return PubliclyVisibleProducts(eligibleCategoryIds)
                .Where(product => product.Id == productId)
                .SelectMany(product => product.Images)
                .Where(image => image.Id == imageId &&
                    image.ModerationStatus == ProductImageModerationStatus.Approved)
                .SingleOrDefaultAsync(cancellationToken);
        }

        public Task<ProductEntity?> GetOwnedDetailProductAsync(
            int productId,
            int supplierId,
            CancellationToken cancellationToken)
        {
            return _dbContext.Set<ProductEntity>()
                .AsNoTracking()
                .Include(product => product.Specifications)
                .Include(product => product.Images)
                .AsSingleQuery()
                .SingleOrDefaultAsync(product => product.Id == productId && product.SupplierId == supplierId, cancellationToken);
        }

        public Task<ProductEntity?> LockOwnedProductAsync(
            int productId, int supplierId, CancellationToken cancellationToken) =>
            ProductsWithUpdateLock(productId).AsTracking().SingleOrDefaultAsync(
                product => product.Id == productId && product.SupplierId == supplierId, cancellationToken);

        public async Task<ProductEntity?> GetOwnedProductForUpdateAsync(
            int productId,
            int supplierId,
            CancellationToken cancellationToken)
        {
            var product = await LockOwnedProductAsync(productId, supplierId, cancellationToken);
            if (product is null)
            {
                return null;
            }

            // The Product lock serializes specification replacement. Keep the existing
            // specification rows stable without scanning or locking adjacent Products' rows.
            await _dbContext.Set<ProductSpecification>().FromSqlInterpolated($"""
                SELECT * FROM [dbo].[ProductSpecification]
                WITH (REPEATABLEREAD, FORCESEEK (IX_ProductSpecification_ProductId ([ProductId])))
                WHERE [ProductId] = {productId}
                """).AsTracking().LoadAsync(cancellationToken);
            await _dbContext.Entry(product).Collection(item => item.Images).LoadAsync(cancellationToken);
            return product;
        }

        public Task<ProductEntity?> GetOwnedProductForImageManagementAsync(
            int productId,
            int supplierId,
            CancellationToken cancellationToken)
        {
            return _dbContext.Set<ProductEntity>()
                .AsTracking()
                .Include(product => product.Images)
                .SingleOrDefaultAsync(product => product.Id == productId && product.SupplierId == supplierId, cancellationToken);
        }

        public Task<ProductEntity?> GetProductForImageModerationAsync(
            int productId,
            CancellationToken cancellationToken)
        {
            return _dbContext.Set<ProductEntity>()
                .AsTracking()
                .Include(product => product.Images)
                .SingleOrDefaultAsync(product => product.Id == productId, cancellationToken);
        }

        public Task<ProductEntity?> GetProductForAdminModerationAsync(
            int productId,
            CancellationToken cancellationToken)
        {
            return _dbContext.Set<ProductEntity>()
                .AsTracking()
                .SingleOrDefaultAsync(product => product.Id == productId, cancellationToken);
        }

        public async Task<(IReadOnlyList<SupplierProductListItemResponse> Items, int TotalCount)> ListOwnedProductsAsync(
            int supplierId,
            SupplierProductListQuery query,
            CancellationToken cancellationToken)
        {
            var products = _dbContext.Set<ProductEntity>()
                .AsNoTracking()
                .Where(product => product.SupplierId == supplierId);

            if (query.Search is { } search)
            {
                products = products.Where(product => product.Name.Contains(search) || product.Description.Contains(search));
            }

            if (query.CategoryId is { } categoryId)
            {
                products = products.Where(product => product.CategoryId == categoryId);
            }

            if (query.MinPrice is { } minPrice)
            {
                products = products.Where(product => product.Price >= minPrice);
            }

            if (query.MaxPrice is { } maxPrice)
            {
                products = products.Where(product => product.Price <= maxPrice);
            }

            if (query.Status is { } status)
            {
                products = products.Where(product => product.Status == status);
            }

            if (query.ModerationStatus is { } moderationStatus)
            {
                products = products.Where(product => product.ModerationStatus == moderationStatus);
            }

            products = (query.InStock, query.Availability) switch
            {
                (true, _) or (_, SupplierProductListQuery.InStockAvailability) =>
                    products.Where(product => product.StockQuantity > 0),
                (false, _) or (_, SupplierProductListQuery.OutOfStockAvailability) =>
                    products.Where(product => product.StockQuantity == 0),
                _ => products
            };

            var (lowerUtc, upperUtc) = GetCreationDateBounds(query.CreatedFrom, query.CreatedTo);
            if (lowerUtc is { } lower)
            {
                products = products.Where(product => product.CreatedAt >= lower);
            }

            if (upperUtc is { } upper)
            {
                products = products.Where(product => product.CreatedAt < upper);
            }

            var totalCount = await products.CountAsync(cancellationToken);
            var offset = ((long)query.Page - 1) * query.PageSize;
            if (offset >= totalCount)
            {
                return (Array.Empty<SupplierProductListItemResponse>(), totalCount);
            }

            var ordered = query.Sort switch
            {
                ProductListQuery.NewestSort => products.OrderByDescending(product => product.CreatedAt),
                ProductListQuery.PriceAscendingSort => products.OrderBy(product => product.Price),
                ProductListQuery.PriceDescendingSort => products.OrderByDescending(product => product.Price),
                ProductListQuery.NameAscendingSort => products.OrderBy(product => product.Name),
                _ => throw new ArgumentException("Unsupported product sort.", nameof(query))
            };

            var items = await ordered.ThenBy(product => product.Id)
                .Skip((int)offset)
                .Take(query.PageSize)
                .Select(product => new SupplierProductListItemResponse(
                    product.Id,
                    product.CategoryId,
                    product.Name,
                    product.Price,
                    product.StockQuantity,
                    product.Status,
                    product.ModerationStatus,
                    DateTime.SpecifyKind(product.CreatedAt, DateTimeKind.Utc)))
                .ToListAsync(cancellationToken);

            return (items, totalCount);
        }

        private static (DateTime? LowerUtc, DateTime? UpperUtc) GetCreationDateBounds(
            DateOnly? createdFrom,
            DateOnly? createdTo)
        {
            if (createdFrom is null && createdTo is null)
            {
                return (null, null);
            }

            var colombo = TimeZoneInfo.FindSystemTimeZoneById("Asia/Colombo");
            DateTime MidnightUtc(DateOnly date) =>
                TimeZoneInfo.ConvertTimeToUtc(date.ToDateTime(TimeOnly.MinValue), colombo);

            DateTime? lower = createdFrom switch
            {
                null => null,
                var date when date == DateOnly.MinValue => DateTime.SpecifyKind(DateTime.MinValue, DateTimeKind.Utc),
                { } date => MidnightUtc(date)
            };

            // The next local midnight after MaxValue is unrepresentable, but its UTC instant
            // is representable because Colombo is ahead of UTC at that boundary.
            DateTime? upper = createdTo switch
            {
                null => null,
                var date when date == DateOnly.MaxValue => MidnightUtc(DateOnly.MaxValue).AddDays(1),
                { } date => MidnightUtc(date.AddDays(1))
            };

            return (lower, upper);
        }

        public async Task<ProductModerationStatus?> ModerateAsync(
            int productId, Func<ProductEntity, ProductModerationAudit?> decide, CancellationToken cancellationToken)
        {
            await using var transaction = await _dbContext.Database.BeginTransactionAsync(cancellationToken);
            var product = await ProductsWithUpdateLock(productId).AsTracking().SingleOrDefaultAsync(cancellationToken);
            if (product is null)
            {
                return null;
            }

            var audit = decide(product);
            if (audit is not null)
            {
                _dbContext.ProductModerationAudits.Add(audit);
                await _dbContext.SaveChangesAsync(cancellationToken);
            }

            await transaction.CommitAsync(cancellationToken);
            return product.ModerationStatus;
        }

        public Task<ProductEntity?> LockForCheckoutAsync(int productId, CancellationToken cancellationToken) =>
            ProductsWithUpdateLock(productId).AsNoTracking().SingleOrDefaultAsync(cancellationToken);

        private IQueryable<ProductEntity> ProductsWithUpdateLock(int productId) =>
            _dbContext.Set<ProductEntity>().FromSqlInterpolated($"""
                SELECT * FROM [dbo].[Product] WITH (UPDLOCK, HOLDLOCK) WHERE [Id] = {productId}
                """);

        public async Task<bool> TryConsumeCheckoutStockAsync(
            int productId, int quantity, CancellationToken cancellationToken)
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(quantity);
            return await _dbContext.Set<ProductEntity>()
                .Where(product => product.Id == productId && product.StockQuantity >= quantity &&
                    product.Status == ProductStatus.Published &&
                    product.ModerationStatus == ProductModerationStatus.Active)
                .ExecuteUpdateAsync(update => update.SetProperty(
                    product => product.StockQuantity, product => product.StockQuantity - quantity), cancellationToken) == 1;
        }

        private IQueryable<ProductEntity> PublicProducts() => _dbContext.Set<ProductEntity>()
            .AsNoTracking()
            .Where(product => product.Status == ProductStatus.Published
                && product.ModerationStatus == ProductModerationStatus.Active);

        private IQueryable<ProductEntity> PubliclyVisibleProducts(int[] eligibleCategoryIds)
        {
            var now = DateTimeOffset.UtcNow;
            return PublicProducts().Where(product =>
                EF.Constant(eligibleCategoryIds).Contains(product.CategoryId) &&
                _dbContext.Suppliers.Any(supplier =>
                    supplier.Id == product.SupplierId &&
                    supplier.ApprovalStatus == SupplierApprovalStatus.Approved &&
                    supplier.ApplicationUser.IsActive &&
                    (!supplier.ApplicationUser.LockoutEnabled ||
                     supplier.ApplicationUser.LockoutEnd == null || supplier.ApplicationUser.LockoutEnd < now) &&
                    _dbContext.UserRoles.Count(membership => membership.UserId == supplier.ApplicationUserId) == 1 &&
                    (from membership in _dbContext.UserRoles
                     join role in _dbContext.Roles on membership.RoleId equals role.Id
                     where membership.UserId == supplier.ApplicationUserId &&
                           EF.Functions.Collate(role.Name!, "Latin1_General_100_BIN2") == UserRoles.Supplier
                     select membership).Any()));
        }
    }
}
