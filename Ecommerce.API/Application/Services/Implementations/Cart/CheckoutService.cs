using System.Data;
using Ecommerce_Backend.Application.DTOs.Cart;
using Ecommerce_Backend.Application.Repositories.Interfaces.Cart;
using Ecommerce_Backend.Application.Repositories.Interfaces.Product;
using Ecommerce_Backend.Application.Services.Interfaces.Cart;
using Ecommerce_Backend.Domain.Constants;
using Ecommerce_Backend.Domain.Entities.Cart;
using Ecommerce_Backend.Domain.Entities.Order;
using Ecommerce_Backend.Domain.Enums.Payment;
using Ecommerce_Backend.Domain.Enums.Product;
using Ecommerce_Backend.Domain.Enums.Supplier;
using Ecommerce_Backend.Infrastructure.Data;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using ProductEntity = Ecommerce_Backend.Domain.Entities.Product.Product;

namespace Ecommerce_Backend.Application.Services.Implementations.Cart;

public sealed class CheckoutService(
    ApplicationDbContext dbContext,
    ICartRepository cartRepository,
    IProductCheckoutInventory productRepository,
    IValidator<CheckoutRequest> validator,
    IConfiguration configuration) : ICheckoutService
{
    private const decimal MaximumOrderTotal = 9_999_999_999_999_999.99m;

    public async Task<CheckoutResponse?> FindCommittedAsync(
        Guid buyerUserId, Guid idempotencyKey, CancellationToken cancellationToken)
    {
        if (buyerUserId == Guid.Empty || idempotencyKey == Guid.Empty)
            return null;

        var orders = await dbContext.Orders.AsNoTracking()
            .Where(order => order.BuyerUserId == buyerUserId && order.CheckoutKey == idempotencyKey)
            .OrderBy(order => order.SupplierId).ToListAsync(cancellationToken);
        return orders.Count == 0 ? null : Success(orders).Checkout;
    }

    public async Task<CheckoutResult> CheckoutAsync(
        Guid buyerUserId, Guid idempotencyKey, CheckoutRequest request, CancellationToken cancellationToken)
    {
        if (buyerUserId == Guid.Empty)
        {
            return new(CheckoutStatus.IneligibleBuyer);
        }

        if (idempotencyKey == Guid.Empty || !(await validator.ValidateAsync(request, cancellationToken)).IsValid)
        {
            return new(CheckoutStatus.InvalidRequest);
        }

        var currency = configuration["Checkout:Currency"];
        if (currency is null || currency.Length != 3 || !currency.All(char.IsAsciiLetterUpper))
        {
            return new(CheckoutStatus.CurrencyUnavailable);
        }

        await using var transaction = await dbContext.Database.BeginTransactionAsync(
            IsolationLevel.Serializable, cancellationToken);
        if (!await LockEligibleBuyerAsync(buyerUserId, cancellationToken))
        {
            return new(CheckoutStatus.IneligibleBuyer);
        }

        var previous = await dbContext.Orders.AsNoTracking()
            .Where(order => order.BuyerUserId == buyerUserId && order.CheckoutKey == idempotencyKey)
            .OrderBy(order => order.SupplierId).ToListAsync(cancellationToken);
        if (previous.Count != 0)
        {
            return previous.All(order => order.PaymentMethod == request.PaymentMethod)
                ? Success(previous)
                : new(CheckoutStatus.Conflict);
        }

        var items = await cartRepository.LoadActiveItemsAsync(buyerUserId, cancellationToken);
        if (items.Count == 0)
        {
            return new(CheckoutStatus.CartUnavailable);
        }

        // All checkouts lock products in ID order. The serializable cart read
        // also holds the Buyer-specific item range through commit.
        var lines = new List<(CartItem Item, ProductEntity Product)>(items.Count);
        foreach (var item in items.OrderBy(item => item.ProductId))
        {
            var product = await productRepository.LockForCheckoutAsync(item.ProductId, cancellationToken);
            if (product is null)
            {
                return new(CheckoutStatus.Conflict);
            }

            lines.Add((item, product));
        }

        var supplierIds = lines.Select(line => line.Product.SupplierId).Distinct().Order().ToArray();
        var suppliers = await dbContext.Suppliers.AsNoTracking()
            .Where(supplier => supplierIds.Contains(supplier.Id) &&
                supplier.ApprovalStatus == SupplierApprovalStatus.Approved && supplier.ApplicationUser.IsActive)
            .Select(supplier => new
            {
                supplier.Id, supplier.CollectionAddress, supplier.CollectionDistrict,
                supplier.CollectionInstructions, supplier.CollectionDetailsAttestedAtUtc
            }).ToListAsync(cancellationToken);
        var pickupBySupplier = suppliers.ToDictionary(supplier => supplier.Id, supplier =>
            supplier.CollectionDetailsAttestedAtUtc.HasValue &&
            !string.IsNullOrWhiteSpace(supplier.CollectionAddress) &&
            !string.IsNullOrWhiteSpace(supplier.CollectionDistrict)
                ? new OrderPickupSnapshot(supplier.CollectionAddress, supplier.CollectionDistrict, supplier.CollectionInstructions)
                : null);
        var orders = PlanOrders(buyerUserId, idempotencyKey, currency, request.PaymentMethod, lines, pickupBySupplier);
        if (orders is null)
        {
            return new(CheckoutStatus.Conflict);
        }

        foreach (var item in items)
        {
            if (!await productRepository.TryConsumeCheckoutStockAsync(item.ProductId, item.Quantity, cancellationToken))
            {
                return new(CheckoutStatus.Conflict);
            }
        }

        dbContext.Orders.AddRange(orders);
        cartRepository.Consume(items);
        await dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Success(orders);
    }

    private async Task<bool> LockEligibleBuyerAsync(Guid buyerUserId, CancellationToken cancellationToken)
    {
        var user = await dbContext.Users.FromSqlInterpolated($"""
            SELECT * FROM [dbo].[AspNetUsers] WITH (UPDLOCK, HOLDLOCK) WHERE [Id] = {buyerUserId}
            """).AsNoTracking().SingleOrDefaultAsync(cancellationToken);
        if (user is null || !user.IsActive ||
            (user.LockoutEnabled && user.LockoutEnd >= DateTimeOffset.UtcNow) ||
            !await dbContext.Buyers.AnyAsync(buyer => buyer.ApplicationUserId == buyerUserId, cancellationToken))
        {
            return false;
        }

        var roles = await (from membership in dbContext.UserRoles
                           join role in dbContext.Roles on membership.RoleId equals role.Id
                           where membership.UserId == buyerUserId
                           select role.Name).ToListAsync(cancellationToken);
        return roles.Count == 1 && roles[0] == UserRoles.Buyer;
    }

    internal static IReadOnlyList<Order>? PlanOrders(
        Guid buyerUserId, Guid checkoutKey, string currency, PaymentMethod method,
        IReadOnlyList<(CartItem Item, ProductEntity Product)> lines,
        IReadOnlyDictionary<int, OrderPickupSnapshot?> pickupBySupplier)
    {
        if (lines.Count == 0 || lines.Select(line => line.Item.ProductId).Distinct().Count() != lines.Count)
        {
            return null;
        }

        foreach (var (item, product) in lines)
        {
            if (item.BuyerUserId != buyerUserId || item.ProductId != product.Id ||
                item.Quantity <= 0 || product.StockQuantity < item.Quantity ||
                product.Status != ProductStatus.Published || product.ModerationStatus != ProductModerationStatus.Active ||
                !pickupBySupplier.ContainsKey(product.SupplierId) || product.Price < 0 ||
                product.Price > MaximumOrderTotal / item.Quantity || decimal.Round(product.Price, 2) != product.Price)
            {
                return null;
            }
        }

        var orders = new List<Order>();
        var placedAt = DateTimeOffset.UtcNow;
        foreach (var group in lines.GroupBy(line => line.Product.SupplierId).OrderBy(group => group.Key))
        {
            var snapshots = group.Select(line => new OrderItem(
                line.Product.Id, line.Product.Name, line.Item.Quantity, line.Product.Price)).ToArray();
            if (snapshots.Sum(item => item.LineTotal) > MaximumOrderTotal)
            {
                return null;
            }

            orders.Add(Order.FromCheckout(
                buyerUserId, group.Key, currency, method, checkoutKey, snapshots, pickupBySupplier[group.Key], placedAt));
        }

        return orders;
    }

    // A retry returns the original checkout result, even if payment has since changed.
    private static CheckoutResult Success(IReadOnlyList<Order> orders) =>
        new(CheckoutStatus.Succeeded, new CheckoutResponse(
            orders.Sum(order => order.Total), orders[0].Currency, orders[0].PaymentMethod,
            orders.Select(order => new CheckoutOrderResponse(order.Id, order.SupplierId, order.Total,
                order.Currency, order.PaymentMethod, PaymentStatus.Unpaid)).ToArray()));
}
