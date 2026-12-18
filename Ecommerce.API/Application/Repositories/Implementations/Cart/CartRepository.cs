using System.Data;
using Ecommerce_Backend.Application.DTOs.Cart;
using Ecommerce_Backend.Application.DTOs.Product;
using Ecommerce_Backend.Application.Repositories.Interfaces.Cart;
using Ecommerce_Backend.Application.Repositories.Interfaces.Product;
using Ecommerce_Backend.Application.Services.Interfaces.Cart;
using Ecommerce_Backend.Domain.Constants;
using Ecommerce_Backend.Domain.Entities.Cart;
using Ecommerce_Backend.Domain.Enums.Product;
using Ecommerce_Backend.Domain.Enums.Supplier;
using Ecommerce_Backend.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using CartEntity = Ecommerce_Backend.Domain.Entities.Cart.Cart;
using ProductEntity = Ecommerce_Backend.Domain.Entities.Product.Product;

namespace Ecommerce_Backend.Application.Repositories.Implementations.Cart;

public sealed class CartRepository(
    ApplicationDbContext dbContext, IProductCheckoutInventory productInventory) : ICartRepository
{
    public async Task<IReadOnlyList<CartItem>> LoadActiveItemsAsync(Guid buyerUserId, CancellationToken cancellationToken) =>
        await dbContext.CartItems.Where(item => item.BuyerUserId == buyerUserId)
            .OrderBy(item => item.ProductId).ToListAsync(cancellationToken);

    public void Consume(IReadOnlyList<CartItem> items) => dbContext.CartItems.RemoveRange(items);

    public async Task<IReadOnlyList<CartViewItemResponse>> ViewItemsAsync(
        Guid buyerUserId, CancellationToken cancellationToken) =>
        await ViewItemsQuery(buyerUserId).ToListAsync(cancellationToken);

    internal IQueryable<CartViewItemResponse> ViewItemsQuery(Guid buyerUserId) =>
        from item in dbContext.CartItems.AsNoTracking()
        where item.BuyerUserId == buyerUserId
        join product in dbContext.Set<ProductEntity>() on item.ProductId equals product.Id
        join supplier in dbContext.Suppliers on product.SupplierId equals supplier.Id into suppliers
        from supplier in suppliers.DefaultIfEmpty()
        orderby item.ProductId
        select new CartViewItemResponse(
            product.Id,
            product.Name,
            product.Images
                .Where(image => image.ModerationStatus == ProductImageModerationStatus.Approved)
                .OrderByDescending(image => image.IsPrimary)
                .ThenBy(image => image.DisplayOrder)
                .ThenBy(image => image.Id)
                .Select(image => new PublicProductImageResponse
                {
                    Id = image.Id,
                    ImageUrl = $"/api/products/{product.Id}/images/{image.Id}",
                    DisplayOrder = image.DisplayOrder,
                    IsCoverImage = true
                })
                .FirstOrDefault(),
            product.Price,
            item.Quantity,
            product.StockQuantity,
            product.Status == ProductStatus.Published &&
                product.ModerationStatus == ProductModerationStatus.Active &&
                product.StockQuantity >= item.Quantity &&
                supplier != null && supplier.ApprovalStatus == SupplierApprovalStatus.Approved &&
                supplier.ApplicationUser.IsActive,
            product.SupplierId,
            supplier == null ? null : supplier.BusinessName);

    public Task<AddCartItemResult> AddItemAsync(
        Guid buyerUserId, AddCartItemRequest request, CancellationToken cancellationToken) =>
        ChangeItemAsync(buyerUserId, request.ProductId, request.Quantity, replaceQuantity: false, cancellationToken);

    public Task<AddCartItemResult> UpdateItemAsync(
        Guid buyerUserId, int productId, int quantity, CancellationToken cancellationToken) =>
        ChangeItemAsync(buyerUserId, productId, quantity, replaceQuantity: true, cancellationToken);

    public async Task<RemoveCartItemStatus> RemoveItemAsync(
        Guid buyerUserId, int productId, CancellationToken cancellationToken)
    {
        await using var transaction = await dbContext.Database.BeginTransactionAsync(
            IsolationLevel.Serializable, cancellationToken);
        if (!await LockEligibleBuyerAsync(buyerUserId, cancellationToken))
        {
            return RemoveCartItemStatus.IneligibleBuyer;
        }

        var item = await LockItemAsync(buyerUserId, productId, cancellationToken);
        if (item is null)
        {
            return RemoveCartItemStatus.CartItemNotFound;
        }

        dbContext.CartItems.Remove(item);
        await dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return RemoveCartItemStatus.Succeeded;
    }

    private async Task<AddCartItemResult> ChangeItemAsync(
        Guid buyerUserId, int productId, int quantity, bool replaceQuantity, CancellationToken cancellationToken)
    {
        await using var transaction = await dbContext.Database.BeginTransactionAsync(
            IsolationLevel.Serializable, cancellationToken);

        if (!await LockEligibleBuyerAsync(buyerUserId, cancellationToken))
        {
            return new(AddCartItemStatus.IneligibleBuyer);
        }

        var item = await LockItemAsync(buyerUserId, productId, cancellationToken);
        if (replaceQuantity && item is null)
        {
            return new(AddCartItemStatus.CartItemNotFound);
        }

        var product = await productInventory.LockForCheckoutAsync(productId, cancellationToken);
        if (product is null)
        {
            return new(AddCartItemStatus.ProductNotFound);
        }

        var supplierEligible = await dbContext.Suppliers.AnyAsync(supplier => supplier.Id == product.SupplierId &&
            supplier.ApprovalStatus == SupplierApprovalStatus.Approved && supplier.ApplicationUser.IsActive,
            cancellationToken);
        var result = EvaluateItem(product, supplierEligible, replaceQuantity ? 0 : item?.Quantity ?? 0, quantity);
        if (result.Item is not { } added)
        {
            return result;
        }

        if (item?.Quantity != added.Quantity)
        {
            if (item is null)
            {
                if (!await dbContext.Carts.AnyAsync(cart => cart.BuyerUserId == buyerUserId, cancellationToken))
                {
                    dbContext.Carts.Add(new CartEntity(buyerUserId));
                }

                dbContext.CartItems.Add(new CartItem(buyerUserId, added.ProductId, added.Quantity));
            }
            else
            {
                item.SetQuantity(added.Quantity);
            }

            await dbContext.SaveChangesAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return result;
    }

    // Cart writers share Checkout's Buyer-first lock order.
    private async Task<bool> LockEligibleBuyerAsync(Guid buyerUserId, CancellationToken cancellationToken)
    {
        var buyer = await dbContext.Users.FromSqlInterpolated($"""
            SELECT * FROM [dbo].[AspNetUsers] WITH (UPDLOCK, HOLDLOCK) WHERE [Id] = {buyerUserId}
            """).AsNoTracking().SingleOrDefaultAsync(cancellationToken);
        if (buyer is null || !buyer.IsActive ||
            (buyer.LockoutEnabled && buyer.LockoutEnd >= DateTimeOffset.UtcNow) ||
            !await dbContext.Buyers.AnyAsync(profile => profile.ApplicationUserId == buyerUserId, cancellationToken))
        {
            return false;
        }

        var roles = await (from membership in dbContext.UserRoles
                           join role in dbContext.Roles on membership.RoleId equals role.Id
                           where membership.UserId == buyerUserId
                           select role.Name).ToListAsync(cancellationToken);
        return roles.Count == 1 && roles[0] == UserRoles.Buyer;
    }

    private Task<CartItem?> LockItemAsync(Guid buyerUserId, int productId, CancellationToken cancellationToken) =>
        dbContext.CartItems.FromSqlInterpolated($"""
            SELECT * FROM [dbo].[CartItems] WITH (UPDLOCK, HOLDLOCK)
            WHERE [BuyerUserId] = {buyerUserId} AND [ProductId] = {productId}
            """).SingleOrDefaultAsync(cancellationToken);

    internal static AddCartItemResult EvaluateItem(
        ProductEntity product, bool supplierEligible, int currentQuantity, int requestedQuantity)
    {
        if (product.Status != ProductStatus.Published ||
            product.ModerationStatus != ProductModerationStatus.Active || !supplierEligible)
        {
            return new(AddCartItemStatus.ProductUnavailable);
        }

        var quantity = (long)currentQuantity + requestedQuantity;
        if (quantity > product.StockQuantity)
        {
            return new(AddCartItemStatus.InsufficientStock);
        }

        return new(AddCartItemStatus.Succeeded,
            new CartItemResponse(product.Id, (int)quantity, product.Price, product.Price * quantity));
    }
}
