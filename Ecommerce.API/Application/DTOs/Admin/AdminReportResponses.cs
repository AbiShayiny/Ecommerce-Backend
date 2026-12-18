namespace Ecommerce_Backend.Application.DTOs.Admin;

public sealed record AdminReportResponse(
    DateTimeOffset FromUtc,
    DateTimeOffset ToUtc,
    AdminReportSummary Summary,
    IReadOnlyList<AdminReportOrderStatus> OrderStatusBreakdown,
    IReadOnlyList<AdminReportMonthlySales> MonthlySales,
    IReadOnlyList<AdminReportSupplierPerformance> SupplierPerformance,
    IReadOnlyList<AdminReportProductPerformance> ProductPerformance,
    IReadOnlyList<AdminReportCategoryPerformance> CategoryPerformance);

public sealed record AdminReportSummary(
    int TotalOrders,
    int PendingOrders,
    int CompletedOrders,
    int? CancelledOrders,
    int EligiblePaidCodOrders,
    decimal TotalRevenue,
    decimal CommissionAmount,
    decimal SupplierNetAmount,
    int TotalBuyers,
    int TotalSuppliers,
    int TotalProducts);

public sealed record AdminReportOrderStatus(string Status, int OrderCount);

public sealed record AdminReportMonthlySales(
    int Year,
    int Month,
    string Label,
    int OrderCount,
    decimal Revenue);

public sealed record AdminReportSupplierPerformance(
    int SupplierId,
    string SupplierBusinessName,
    int OrderCount,
    decimal Revenue);

public sealed record AdminReportProductPerformance(
    int ProductId,
    string ProductName,
    int UnitsSold,
    decimal Revenue);

public sealed record AdminReportCategoryPerformance(
    int CategoryId,
    string CategoryName,
    int UnitsSold,
    decimal Revenue);
