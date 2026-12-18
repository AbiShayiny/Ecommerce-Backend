using Ecommerce_Backend.Application.DTOs.Admin;
using Ecommerce_Backend.Application.Repositories.Interfaces.Admin;
using Ecommerce_Backend.Domain.Entities.Order;
using Ecommerce_Backend.Domain.Enums.Order;
using Ecommerce_Backend.Domain.Enums.Payment;
using Ecommerce_Backend.Domain.Enums.Product;
using Ecommerce_Backend.Domain.Enums.Supplier;
using Ecommerce_Backend.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using ProductEntity = Ecommerce_Backend.Domain.Entities.Product.Product;
using CategoryEntity = Ecommerce_Backend.Domain.Entities.Category.Category;
using SettlementEntity = Ecommerce_Backend.Domain.Entities.Settlement.Settlement;

namespace Ecommerce_Backend.Application.Repositories.Implementations.Admin;

public sealed class AdminReportRepository(ApplicationDbContext dbContext) : IAdminReportRepository
{
    public async Task<AdminReportResponse> GetAsync(
        AdminReportQuery query, CancellationToken cancellationToken)
    {
        var now = DateTimeOffset.UtcNow;
        var fromUtc = query.FromUtc?.ToUniversalTime() ?? now.AddDays(-30);
        var toUtc = query.ToUtc?.ToUniversalTime() ?? now;

        var orderRows = await dbContext.Orders.AsNoTracking()
            .Where(order => order.CreatedAtUtc >= fromUtc && order.CreatedAtUtc < toUtc)
            .Select(order => new ReportOrderRow(
                order.Id, order.BuyerUserId, order.SupplierId, order.Total, order.CreatedAtUtc!.Value,
                order.PaymentState, order.PaymentMethod,
                order.Payment == null ? null : order.Payment.Status))
            .ToListAsync(cancellationToken);

        var eligibleOrders = orderRows.Where(IsEligiblePaidCod)
            .GroupBy(order => order.OrderId).Select(group => group.First()).ToArray();
        var financials = CalculateFinancials(eligibleOrders);

        var supplierNames = await dbContext.Suppliers.AsNoTracking()
            .Where(supplier => eligibleOrders.Select(order => order.SupplierId).Contains(supplier.Id))
            .ToDictionaryAsync(supplier => supplier.Id, supplier => supplier.BusinessName, cancellationToken);

        var itemRows = await (
                from item in dbContext.Set<OrderItem>().AsNoTracking()
                join order in dbContext.Orders.AsNoTracking()
                    on item.OrderId equals order.Id
                join product in dbContext.Set<ProductEntity>().AsNoTracking()
                    on item.ProductId equals product.Id
                join category in dbContext.Set<CategoryEntity>().AsNoTracking()
                    on product.CategoryId equals category.Id
                where order.CreatedAtUtc >= fromUtc && order.CreatedAtUtc < toUtc &&
                    order.PaymentMethod == PaymentMethod.PayOnCollection &&
                    order.PaymentState == OrderPaymentState.PaymentConfirmed &&
                    order.Payment != null && order.Payment.Status == PaymentStatus.Paid
                select new ReportItemRow(
                    item.ProductId, item.ProductName, item.Quantity, item.LineTotal,
                    category.Id, category.Name))
            .ToListAsync(cancellationToken);

        var totalBuyers = await dbContext.Buyers.AsNoTracking()
            .CountAsync(buyer => buyer.ApplicationUser.IsActive, cancellationToken);
        var totalSuppliers = await dbContext.Suppliers.AsNoTracking()
            .CountAsync(supplier => supplier.ApprovalStatus == SupplierApprovalStatus.Approved &&
                supplier.ApplicationUser.IsActive, cancellationToken);
        var totalProducts = await dbContext.Set<ProductEntity>().AsNoTracking()
            .CountAsync(product => product.Status == ProductStatus.Published &&
                product.ModerationStatus == ProductModerationStatus.Active, cancellationToken);

        var statuses = orderRows
            .GroupBy(order => order.PaymentState.ToString())
            .Select(group => new AdminReportOrderStatus(group.Key, group.Count()))
            .OrderBy(item => item.Status)
            .ToArray();

        var monthlySales = eligibleOrders
            .GroupBy(order => new { order.CreatedAtUtc.Year, order.CreatedAtUtc.Month })
            .OrderBy(group => group.Key.Year).ThenBy(group => group.Key.Month)
            .Select(group => new AdminReportMonthlySales(
                group.Key.Year, group.Key.Month,
                new DateTime(group.Key.Year, group.Key.Month, 1).ToString("MMM yyyy"),
                group.Count(), group.Sum(order => order.Total)))
            .ToArray();

        var supplierPerformance = eligibleOrders
            .GroupBy(order => order.SupplierId)
            .Select(group => new AdminReportSupplierPerformance(
                group.Key,
                supplierNames.TryGetValue(group.Key, out var name) ? name : $"Supplier #{group.Key}",
                group.Count(), group.Sum(order => order.Total)))
            .OrderByDescending(item => item.Revenue).ThenBy(item => item.SupplierBusinessName)
            .ToArray();

        var productPerformance = itemRows
            .GroupBy(item => new { item.ProductId, item.ProductName })
            .Select(group => new AdminReportProductPerformance(
                group.Key.ProductId, group.Key.ProductName,
                group.Sum(item => item.Quantity), group.Sum(item => item.LineTotal)))
            .OrderByDescending(item => item.Revenue).ThenBy(item => item.ProductName)
            .Take(5)
            .ToArray();

        var categoryPerformance = itemRows
            .GroupBy(item => new { item.CategoryId, item.CategoryName })
            .Select(group => new AdminReportCategoryPerformance(
                group.Key.CategoryId, group.Key.CategoryName,
                group.Sum(item => item.Quantity), group.Sum(item => item.LineTotal)))
            .OrderByDescending(item => item.Revenue).ThenBy(item => item.CategoryName)
            .ToArray();

        return new AdminReportResponse(
            fromUtc, toUtc,
            new AdminReportSummary(
                orderRows.Count,
                orderRows.Count(order => order.PaymentState == OrderPaymentState.AwaitingPayment),
                orderRows.Count(order => order.PaymentState == OrderPaymentState.PaymentConfirmed),
                null,
                eligibleOrders.Length, financials.TotalRevenue, financials.CommissionAmount,
                financials.SupplierNetAmount,
                totalBuyers, totalSuppliers, totalProducts),
            statuses, monthlySales, supplierPerformance, productPerformance, categoryPerformance);
    }

    internal static bool IsEligiblePaidCod(ReportOrderRow order) =>
        order.PaymentMethod == PaymentMethod.PayOnCollection &&
        order.PaymentState == OrderPaymentState.PaymentConfirmed &&
        order.PaymentStatus == PaymentStatus.Paid;

    internal static AdminReportFinancials CalculateFinancials(IEnumerable<ReportOrderRow> orders)
    {
        var eligibleOrders = orders.Where(IsEligiblePaidCod)
            .GroupBy(order => order.OrderId).Select(group => group.First());
        var revenue = eligibleOrders.Sum(order => order.Total);
        var commission = eligibleOrders.Sum(order =>
            decimal.Round(order.Total * SettlementEntity.CommissionRate, 2, MidpointRounding.AwayFromZero));
        return new AdminReportFinancials(revenue, commission, revenue - commission);
    }

    internal sealed record ReportOrderRow(
        Guid OrderId,
        Guid BuyerUserId,
        int SupplierId,
        decimal Total,
        DateTimeOffset CreatedAtUtc,
        OrderPaymentState PaymentState,
        PaymentMethod PaymentMethod,
        PaymentStatus? PaymentStatus);

    internal sealed record AdminReportFinancials(
        decimal TotalRevenue, decimal CommissionAmount, decimal SupplierNetAmount);

    private sealed record ReportItemRow(
        int ProductId, string ProductName, int Quantity, decimal LineTotal,
        int CategoryId, string CategoryName);
}
