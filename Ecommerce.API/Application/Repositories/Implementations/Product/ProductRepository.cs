using Ecommerce_Backend.Application.DTOs.Product;
using Ecommerce_Backend.Application.DTOs.Review;
using Ecommerce_Backend.Application.Repositories.Interfaces.Product;
using Ecommerce_Backend.Application.Repositories.Interfaces.Review;
using Ecommerce_Backend.Application.Services.Implementations.Product;
using Ecommerce_Backend.Domain.Constants;
using Ecommerce_Backend.Domain.Entities.Product;
using Ecommerce_Backend.Domain.Enums.Product;
using Ecommerce_Backend.Domain.Enums.Supplier;
using Ecommerce_Backend.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using ProductEntity = Ecommerce_Backend.Domain.Entities.Product.Product;
using CategoryEntity = Ecommerce_Backend.Domain.Entities.Category.Category;

namespace Ecommerce_Backend.Application.Repositories.Implementations.Product
{
    public sealed class ProductRepository : IProductRepository, IProductCheckoutInventory, IProductModerationRepository,
        IProductReviewRepository
    {
        private readonly ApplicationDbContext _dbContext;

        public ProductRepository(ApplicationDbContext dbContext)
        {
            ArgumentNullException.ThrowIfNull(dbContext);
            _dbContext = dbContext;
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

            if (query.Brand is { } brand)
            {
                products = products.Where(product => product.Brand == brand);
            }

            if (query.MinimumRating is { } minimumRating)
            {
                products = products.Where(product =>
                    _dbContext.Reviews.Where(review => review.ProductId == product.Id)
                        .Select(review => (double?)review.Rating).Average() >= (double)minimumRating);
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
                    Brand = product.Brand,
                    CategoryId = product.CategoryId,
                    Price = product.Price,
                    IsInStock = product.StockQuantity > 0,
                    WarrantyDurationMonths = product.WarrantyDurationMonths,
                    CreatedAt = DateTime.SpecifyKind(product.CreatedAt, DateTimeKind.Utc),
                    ImageUrl = product.Images
                        .Where(image => image.ModerationStatus == ProductImageModerationStatus.Approved)
                        .OrderByDescending(image => image.IsPrimary)
                        .ThenBy(image => image.DisplayOrder)
                        .ThenBy(image => image.Id)
                        .Select(image => "/api/products/" + product.Id + "/images/" + image.Id)
                        .FirstOrDefault(),
                    AverageRating = _dbContext.Reviews.Where(review => review.ProductId == product.Id)
                        .Select(review => (double?)review.Rating).Average(),
                    ReviewCount = _dbContext.Reviews.Count(review => review.ProductId == product.Id)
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

        public Task<string?> GetPublicImageStorageKeyAsync(
            int productId,
            int imageId,
            int[] eligibleCategoryIds,
            CancellationToken cancellationToken)
        {
            if (productId <= 0 || imageId <= 0 || eligibleCategoryIds.Length == 0)
            {
                return Task.FromResult<string?>(null);
            }

            return PubliclyVisibleProducts(eligibleCategoryIds)
                .Where(product => product.Id == productId)
                .SelectMany(product => product.Images)
                .Where(image => image.Id == imageId && image.ProductId == productId &&
                    image.ModerationStatus == ProductImageModerationStatus.Approved)
                .Select(image => image.StorageKey)
                .SingleOrDefaultAsync(cancellationToken);
        }

        public Task<string?> GetAdminImageStorageKeyAsync(
            int productId,
            int imageId,
            CancellationToken cancellationToken)
        {
            if (productId <= 0 || imageId <= 0)
            {
                return Task.FromResult<string?>(null);
            }

            return _dbContext.Set<ProductEntity>()
                .AsNoTracking()
                .TagWith("AdminProductImagePreviewKey")
                .Where(product => product.Id == productId)
                .SelectMany(product => product.Images)
                .Where(image => image.Id == imageId && image.ProductId == productId)
                .Select(image => image.StorageKey)
                .SingleOrDefaultAsync(cancellationToken);
        }

        public async Task<ProductReviewsResponse?> GetPublicReviewsAsync(
            int productId, ProductReviewsQuery query, int[] eligibleCategoryIds, CancellationToken cancellationToken)
        {
            if (eligibleCategoryIds.Length == 0)
            {
                return null;
            }

            var offset = ((long)query.Page - 1) * query.PageSize;
            var skip = (int)Math.Min(offset, int.MaxValue);
            // SQL Server's ROW_NUMBER pagination adds Skip and Take as integers.
            var take = Math.Min(query.PageSize, int.MaxValue - skip);
            var reviews = _dbContext.Reviews.AsNoTracking();
            var result = await PubliclyVisibleProducts(eligibleCategoryIds)
                .Where(product => product.Id == productId)
                .Select(product => new
                {
                    Count = reviews.Count(review => review.ProductId == product.Id),
                    Average = reviews.Where(review => review.ProductId == product.Id)
                        .Average(review => (double?)review.Rating),
                    Items = reviews.Where(review => review.ProductId == product.Id)
                        .OrderByDescending(review => review.CreatedAtUtc)
                        .ThenByDescending(review => review.Id)
                        .Skip(skip)
                        .Take(take)
                        .Select(review => new ProductReviewResponse(
                            review.Id.ToString(System.Globalization.CultureInfo.InvariantCulture), review.Rating, review.Comment, review.CreatedAtUtc, "Anonymous"))
                        .ToList()
                })
                .AsSingleQuery()
                .SingleOrDefaultAsync(cancellationToken);

            return result is null ? null : new ProductReviewsResponse(
                result.Items, query.Page, query.PageSize, result.Count,
                (int)(((long)result.Count + query.PageSize - 1) / query.PageSize), result.Average);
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

        public Task<ProductEntity?> GetOwnedProductImageUploadPreflightAsync(
            int productId,
            int supplierId,
            CancellationToken cancellationToken) =>
            _dbContext.Set<ProductEntity>()
                .AsNoTracking()
                .Include(product => product.Images)
                .Where(product => product.Id == productId && product.SupplierId == supplierId)
                .SingleOrDefaultAsync(cancellationToken);

        public async Task<ProductEntity?> LockOwnedProductForImageUploadAsync(
            int productId,
            int supplierId,
            CancellationToken cancellationToken)
        {
            var product = await ProductsWithUpdateLock(productId).AsTracking()
                .SingleOrDefaultAsync(
                    candidate => candidate.Id == productId && candidate.SupplierId == supplierId,
                    cancellationToken);
            if (product is null)
            {
                return null;
            }

            await _dbContext.Entry(product).Collection(candidate => candidate.Images).LoadAsync(cancellationToken);
            return product;
        }

        public async Task<ProductEntity?> LockOwnedProductForImageReorderingAsync(
            int productId,
            int supplierId,
            CancellationToken cancellationToken)
        {
            var product = await ProductsWithUpdateLock(productId)
                .TagWith("ProductImageReorderProductLock")
                .AsTracking()
                .SingleOrDefaultAsync(
                    candidate => candidate.Id == productId && candidate.SupplierId == supplierId,
                    cancellationToken);
            if (product is null)
            {
                return null;
            }

            await _dbContext.Entry(product).Collection(candidate => candidate.Images).LoadAsync(cancellationToken);
            return product;
        }

        public async Task<ProductEntity?> LockProductForImageModerationAsync(
            int productId,
            CancellationToken cancellationToken)
        {
            var product = await ProductsWithUpdateLock(productId)
                .TagWith("ProductImageModerationProductLock")
                .AsTracking()
                .SingleOrDefaultAsync(candidate => candidate.Id == productId, cancellationToken);
            if (product is null)
            {
                return null;
            }

            await _dbContext.Entry(product).Collection(candidate => candidate.Images).LoadAsync(cancellationToken);
            return product;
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

        public IQueryable<ProductEntity> SupplierBiddingProducts(int supplierId, int[] eligibleCategoryIds)
        {
            var suppliers = MarketplaceSupplierIds(DateTimeOffset.UtcNow);
            return BiddingCatalogue(eligibleCategoryIds).Where(product => product.SupplierId == supplierId &&
                product.StockQuantity > 0 && suppliers.Contains(product.SupplierId));
        }

        public IQueryable<ProductEntity> BiddingCatalogue(int[] eligibleCategoryIds) =>
            PublicProducts().Where(product => EF.Constant(eligibleCategoryIds).Contains(product.CategoryId) &&
                _dbContext.Set<Ecommerce_Backend.Domain.Entities.Supplier.SupplierCategory>().Any(category =>
                    category.SupplierId == product.SupplierId && category.CategoryId == product.CategoryId));

        private IQueryable<ProductEntity> PublicProducts() => _dbContext.Set<ProductEntity>()
            .AsNoTracking()
            .Where(product => product.Status == ProductStatus.Published
                && product.ModerationStatus == ProductModerationStatus.Active);

        private IQueryable<ProductEntity> PubliclyVisibleProducts(int[] eligibleCategoryIds)
        {
            var suppliers = MarketplaceSupplierIds(DateTimeOffset.UtcNow);
            return PublicProducts().Where(product =>
                EF.Constant(eligibleCategoryIds).Contains(product.CategoryId) && suppliers.Contains(product.SupplierId));
        }

        public IQueryable<int> MarketplaceSupplierIds(DateTimeOffset now) =>
            _dbContext.Suppliers.Where(supplier =>
                    supplier.ApprovalStatus == SupplierApprovalStatus.Approved &&
                    supplier.ApplicationUser.IsActive &&
                    (!supplier.ApplicationUser.LockoutEnabled ||
                     supplier.ApplicationUser.LockoutEnd == null || supplier.ApplicationUser.LockoutEnd < now) &&
                    _dbContext.UserRoles.Count(membership => membership.UserId == supplier.ApplicationUserId) == 1 &&
                    (from membership in _dbContext.UserRoles
                     join role in _dbContext.Roles on membership.RoleId equals role.Id
                     where membership.UserId == supplier.ApplicationUserId &&
                           EF.Functions.Collate(role.Name!, "Latin1_General_100_BIN2") == UserRoles.Supplier
                     select membership).Any()).Select(supplier => supplier.Id);
    }
}
