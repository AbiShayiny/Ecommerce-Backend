using Ecommerce_Backend.Application.DTOs.Admin;
using Ecommerce_Backend.Application.Repositories.Implementations.Admin;
using Ecommerce_Backend.Domain.Constants;
using Ecommerce_Backend.Domain.Enums.Order;
using Ecommerce_Backend.Domain.Enums.Payment;
using Ecommerce_Backend.Controllers.Admin;
using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Xunit;

namespace Ecommerce.Backend.Supplier.Tests.Unit;

public sealed class AdminReportTests
{
    [Fact]
    public void FinancialsIncludeOnlyUniquePaidCodOrders()
    {
        var eligible = Row(Guid.NewGuid(), 100.01m, PaymentMethod.PayOnCollection,
            OrderPaymentState.PaymentConfirmed, PaymentStatus.Paid);
        var online = Row(Guid.NewGuid(), 200m, PaymentMethod.OnlinePaymentAndCollect,
            OrderPaymentState.PaymentConfirmed, PaymentStatus.Paid);
        var unpaid = Row(Guid.NewGuid(), 300m, PaymentMethod.PayOnCollection,
            OrderPaymentState.AwaitingPayment, PaymentStatus.Unpaid);

        var financials = AdminReportRepository.CalculateFinancials([eligible, eligible, online, unpaid]);

        Assert.Equal(100.01m, financials.TotalRevenue);
        Assert.Equal(5.00m, financials.CommissionAmount);
        Assert.Equal(95.01m, financials.SupplierNetAmount);
    }

    [Fact]
    public void ReportQueryRejectsReversedAndOverlongRanges()
    {
        var reversed = new AdminReportQuery { FromUtc = DateTimeOffset.UtcNow, ToUtc = DateTimeOffset.UtcNow.AddDays(-1) };
        var overlong = new AdminReportQuery { FromUtc = DateTimeOffset.UtcNow.AddDays(-367), ToUtc = DateTimeOffset.UtcNow };

        Assert.Contains(reversed.Validate(new ValidationContext(reversed)), error => error.ErrorMessage!.Contains("earlier"));
        Assert.Contains(overlong.Validate(new ValidationContext(overlong)), error => error.ErrorMessage!.Contains("366"));
    }

    [Fact]
    public void ReportsEndpointIsAdminOnly()
    {
        var authorize = Assert.Single(typeof(AdminReportsController).GetCustomAttributes(typeof(AuthorizeAttribute), false).Cast<AuthorizeAttribute>());
        Assert.Equal(UserRoles.Admin, authorize.Roles);
    }

    private static AdminReportRepository.ReportOrderRow Row(
        Guid id, decimal total, PaymentMethod method, OrderPaymentState state, PaymentStatus status) =>
        new(id, Guid.NewGuid(), 1, total, DateTimeOffset.UtcNow, state, method, status);
}
