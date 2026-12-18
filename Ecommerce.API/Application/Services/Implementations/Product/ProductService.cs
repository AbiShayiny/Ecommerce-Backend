using System.Data;
using Ecommerce_Backend.Application.DTOs.Product;
using Ecommerce_Backend.Application.Repositories.Interfaces.Product;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Ecommerce_Backend.Application.Services.Interfaces.Category;
using Ecommerce_Backend.Application.Services.Interfaces.Product;
using Ecommerce_Backend.Domain.Constants;
using Ecommerce_Backend.Domain.Enums.Product;
using Ecommerce_Backend.Domain.Enums.Supplier;
using Ecommerce_Backend.Infrastructure.Data;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using CategoryEntity = Ecommerce_Backend.Domain.Entities.Category.Category;

namespace Ecommerce_Backend.Application.Services.Implementations.Product
{
    public sealed class ProductService(
        IProductRepository repository,
        ApplicationDbContext dbContext,
        ICategoryService categories,
        IValidator<CreateProductRequest> productValidator) : IProductService
    {
        public async Task<IReadOnlyList<string>> ListBrandsAsync(int? categoryId, CancellationToken cancellationToken)
        {
            var eligible = await categories.ListPublicAsync(cancellationToken);
            var ids = categoryId is null ? eligible.Select(category => category.Id).ToHashSet() : new HashSet<int>();
            if (categoryId is int selected && eligible.Any(category => category.Id == selected)) ids.Add(selected);
            bool changed;
            do
            {
                changed = false;
                foreach (var category in eligible)
                    if (category.ParentId is int parent && ids.Contains(parent) && ids.Add(category.Id)) changed = true;
            } while (changed);
            return await repository.ListBrandsAsync(ids.ToArray(), cancellationToken);
        }
        public async Task<PublishProductResult> PublishOwnedAsync(
            int productId, AuthenticatedJwtAccount account, CancellationToken cancellationToken)
        {
            var supplierId = await ResolveEligibleSupplierAsync(account, cancellationToken);
            if (supplierId is null)
            {
                return new(PublishProductStatus.Forbidden);
            }

            await using var transaction = await dbContext.Database.BeginTransactionAsync(
                IsolationLevel.Serializable, cancellationToken);

            // The Product lock precedes eligibility reads, as it does in Checkout.
            // The serializable image read keeps approval stable until commit.
            var product = await repository.GetOwnedProductForUpdateAsync(productId, supplierId.Value, cancellationToken);
            if (await ResolveEligibleSupplierAsync(account, cancellationToken) != supplierId)
            {
                return new(PublishProductStatus.Forbidden);
            }

            if (product is null)
            {
                return new(PublishProductStatus.NotFound);
            }

            if (product.ModerationStatus == ProductModerationStatus.Suspended)
            {
                return new(PublishProductStatus.ProductSuspended);
            }

            if (product.Status is not (ProductStatus.Draft or ProductStatus.Deactivated or ProductStatus.Published))
            {
                return new(PublishProductStatus.InvalidPublicationTransition);
            }

            var persistedFields = new CreateProductRequest
            {
                Name = product.Name,
                Description = product.Description,
                CategoryId = product.CategoryId,
                Price = product.Price,
                StockQuantity = product.StockQuantity,
                WarrantyDurationMonths = product.WarrantyDurationMonths,
                Specifications = product.Specifications.Select(ProductSpecificationMapper.ToDto).ToArray()
            };
            if (product.ModerationStatus != ProductModerationStatus.Active ||
                !product.Images.Any(image => image.ModerationStatus == ProductImageModerationStatus.Approved) ||
                !(await productValidator.ValidateAsync(persistedFields, cancellationToken)).IsValid ||
                !await categories.IsElectronicsEligibleAsync(product.CategoryId, cancellationToken))
            {
                return new(PublishProductStatus.PublicationRequirementsNotMet);
            }

            if (product.Status != ProductStatus.Published)
            {
                if ((product.Status == ProductStatus.Deactivated && !product.TryReactivate()) || !product.TryPublish())
                {
                    return new(PublishProductStatus.InvalidPublicationTransition);
                }

                product.UpdatedAt = DateTime.UtcNow;
                await dbContext.SaveChangesAsync(cancellationToken);
            }

            await transaction.CommitAsync(cancellationToken);
            return new(PublishProductStatus.Published, new(product.Id, product.Status, product.ModerationStatus));
        }

        public async Task<DeactivateProductResult> DeactivateOwnedAsync(
            int productId, AuthenticatedJwtAccount account, CancellationToken cancellationToken)
        {
            var supplierId = await ResolveEligibleSupplierAsync(account, cancellationToken);
            if (supplierId is null)
            {
                return new(DeactivateProductStatus.Forbidden);
            }

            await using var transaction = await dbContext.Database.BeginTransactionAsync(
                IsolationLevel.Serializable, cancellationToken);

            // Checkout locks the Product before reading Supplier eligibility.
            var product = await repository.LockOwnedProductAsync(productId, supplierId.Value, cancellationToken);
            if (await ResolveEligibleSupplierAsync(account, cancellationToken) != supplierId)
            {
                return new(DeactivateProductStatus.Forbidden);
            }

            if (product is null)
            {
                return new(DeactivateProductStatus.NotFound);
            }

            if (product.Status != ProductStatus.Deactivated)
            {
                if (!product.TryDeactivate())
                {
                    return new(DeactivateProductStatus.InvalidPublicationTransition);
                }

                product.UpdatedAt = DateTime.UtcNow;
                await dbContext.SaveChangesAsync(cancellationToken);
            }

            await transaction.CommitAsync(cancellationToken);
            return new(DeactivateProductStatus.Deactivated, new(product.Id, product.Status, product.ModerationStatus));
        }

        public async Task<UpdateProductResult> UpdateOwnedAsync(
            int productId, AuthenticatedJwtAccount account, UpdateProductRequest request,
            CancellationToken cancellationToken)
        {
            var supplierId = await ResolveEligibleSupplierAsync(account, cancellationToken);
            if (supplierId is null)
            {
                return new(UpdateProductStatus.Forbidden);
            }

            try
            {
                await using var transaction = await dbContext.Database.BeginTransactionAsync(
                    IsolationLevel.Serializable, cancellationToken);

                // Checkout takes the Product lock before reading Supplier eligibility.
                var product = await repository.GetOwnedProductForUpdateAsync(productId, supplierId.Value, cancellationToken);
                if (await ResolveEligibleSupplierAsync(account, cancellationToken) != supplierId)
                {
                    return new(UpdateProductStatus.Forbidden);
                }

                if (product is null)
                {
                    return new(UpdateProductStatus.NotFound);
                }

                if (product.ModerationStatus == ProductModerationStatus.Suspended)
                {
                    return new(UpdateProductStatus.ProductSuspended);
                }

                if (product.StockQuantity != request.ExpectedStockQuantity)
                {
                    return new(UpdateProductStatus.StockChanged);
                }

                var category = (await categories.ListPublicAsync(cancellationToken))
                    .SingleOrDefault(candidate => candidate.Id == request.CategoryId);
                if (category is null)
                {
                    return new(UpdateProductStatus.InvalidCategory);
                }

                if (product.Status == ProductStatus.Published &&
                    !product.Images.Any(image => image.ModerationStatus == ProductImageModerationStatus.Approved))
                {
                    return new(UpdateProductStatus.PublicationRequirementsNotMet);
                }

                var previousSpecifications = product.Specifications.ToArray();
                if (ProductUpdateMapper.Apply(product, request, DateTime.UtcNow))
                {
                    // The specification relationship uses Restrict, so remove replaced rows explicitly.
                    dbContext.RemoveRange(previousSpecifications.Except(product.Specifications));
                    await dbContext.SaveChangesAsync(cancellationToken);
                }

                var response = SupplierProductDetailMapper.Map(product, new(category.Id, category.Code, category.Name));
                await transaction.CommitAsync(cancellationToken);
                return new(UpdateProductStatus.Updated, response);
            }
            catch (DbUpdateConcurrencyException)
            {
                return new(UpdateProductStatus.StockChanged);
            }
        }

        public async Task<CreateProductDraftResult> CreateDraftAsync(
            AuthenticatedJwtAccount account, CreateProductRequest request, CancellationToken cancellationToken)
        {
            // Keep eligibility reads locked until the draft and specifications commit.
            await using var transaction = await dbContext.Database.BeginTransactionAsync(
                IsolationLevel.Serializable, cancellationToken);

            var supplierId = await ResolveEligibleSupplierAsync(account, cancellationToken);
            if (supplierId is null)
            {
                return new(CreateProductDraftStatus.Forbidden);
            }

            var category = (await categories.ListPublicAsync(cancellationToken))
                .SingleOrDefault(candidate => candidate.Id == request.CategoryId);
            if (category is null)
            {
                return new(CreateProductDraftStatus.InvalidCategory);
            }

            var draft = ProductDraftMapper.Map(request, supplierId.Value, DateTime.UtcNow);
            var persisted = await repository.AddDraftAsync(draft, cancellationToken);
            var response = SupplierProductDetailMapper.Map(persisted, new(category.Id, category.Code, category.Name));
            await transaction.CommitAsync(cancellationToken);
            return new(CreateProductDraftStatus.Created, response);
        }

        private async Task<int?> ResolveEligibleSupplierAsync(
            AuthenticatedJwtAccount account, CancellationToken cancellationToken)
        {
            var accountEligible = await dbContext.Users.AnyAsync(user =>
                user.Id == account.UserId && user.IsActive && user.TokenVersion == account.TokenVersion &&
                (!user.LockoutEnabled || user.LockoutEnd == null || user.LockoutEnd < DateTimeOffset.UtcNow),
                cancellationToken);
            if (!accountEligible)
            {
                return null;
            }

            var roles = await (from membership in dbContext.UserRoles
                               join role in dbContext.Roles on membership.RoleId equals role.Id
                               where membership.UserId == account.UserId
                               select role.Name).ToListAsync(cancellationToken);
            if (roles.Count != 1 || roles[0] != UserRoles.Supplier)
            {
                return null;
            }

            return await dbContext.Suppliers
                .Where(supplier => supplier.ApplicationUserId == account.UserId &&
                    supplier.ApprovalStatus == SupplierApprovalStatus.Approved)
                .Select(supplier => (int?)supplier.Id)
                .SingleOrDefaultAsync(cancellationToken);
        }

        public async Task<ProductPageResponse> ListPublishedAsync(
            ProductListQuery query,
            CancellationToken cancellationToken)
        {
            var eligibleCategories = await categories.ListPublicAsync(cancellationToken);
            if (query.CategoryId is { } selectedId)
            {
                var ids = new HashSet<int>();
                if (eligibleCategories.Any(category => category.Id == selectedId)) ids.Add(selectedId);
                bool changed;
                do
                {
                    changed = false;
                    foreach (var category in eligibleCategories)
                        if (category.ParentId is int parent && ids.Contains(parent) && ids.Add(category.Id)) changed = true;
                } while (changed);
                query.CategoryIds = ids.ToArray();
            }
            var (items, totalCount) = await repository.ListPublishedAsync(
                query, eligibleCategories.Select(category => category.Id).ToArray(), cancellationToken);
            var pageSize = query.PageSize;
            var totalPages = (int)(((long)totalCount + pageSize - 1) / pageSize);

            return new ProductPageResponse
            {
                Items = items,
                Page = query.Page,
                PageSize = pageSize,
                TotalCount = totalCount,
                TotalPages = totalPages
            };
        }

        public async Task<ProductDetailResponse?> GetPublicDetailAsync(
            int productId,
            CancellationToken cancellationToken)
        {
            var eligibleCategories = await categories.ListPublicAsync(cancellationToken);
            return await repository.GetPublishedDetailAsync(
                productId, eligibleCategories.Select(category => category.Id).ToArray(), cancellationToken);
        }

        public async Task<SupplierProductDetailResult> GetOwnedDetailAsync(
            int productId,
            AuthenticatedJwtAccount account,
            CancellationToken cancellationToken)
        {
            var supplierId = await ResolveEligibleSupplierAsync(account, cancellationToken);
            if (supplierId is null)
            {
                return new(SupplierProductDetailStatus.Forbidden);
            }

            var product = await repository.GetOwnedDetailProductAsync(productId, supplierId.Value, cancellationToken);
            if (product is null)
            {
                return new(SupplierProductDetailStatus.NotFound);
            }

            var category = await dbContext.Set<CategoryEntity>().AsNoTracking()
                .Where(category => category.Id == product.CategoryId)
                .Select(category => new ProductCategorySummary(category.Id, category.Code, category.Name))
                .SingleOrDefaultAsync(cancellationToken);
            return new(SupplierProductDetailStatus.Found, SupplierProductDetailMapper.Map(product, category));
        }

        public async Task<SupplierProductPageResponse?> ListOwnedProductsAsync(
            AuthenticatedJwtAccount account,
            SupplierProductListQuery query,
            CancellationToken cancellationToken)
        {
            var supplierId = await ResolveEligibleSupplierAsync(account, cancellationToken);
            if (supplierId is null)
            {
                return null;
            }

            var (items, totalCount) = await repository.ListOwnedProductsAsync(supplierId.Value, query, cancellationToken);
            var pageSize = query.PageSize;
            var totalPages = (int)(((long)totalCount + pageSize - 1) / pageSize);

            return new SupplierProductPageResponse
            {
                Items = items,
                Page = query.Page,
                PageSize = pageSize,
                TotalCount = totalCount,
                TotalPages = totalPages
            };
        }
    }
}
