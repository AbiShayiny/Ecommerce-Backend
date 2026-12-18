using Ecommerce_Backend.Application.DTOs.Admin;
using Ecommerce_Backend.Application.Repositories.Interfaces.Admin;
using Ecommerce_Backend.Application.Services.Interfaces.Admin;

namespace Ecommerce_Backend.Application.Services.Implementations.Admin;

public sealed class AdminReportService(IAdminReportRepository reports) : IAdminReportService
{
    public Task<AdminReportResponse> GetAsync(AdminReportQuery query, CancellationToken cancellationToken) =>
        reports.GetAsync(query, cancellationToken);
}
