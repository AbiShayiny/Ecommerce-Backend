using Ecommerce_Backend.Application.DTOs.Admin;

namespace Ecommerce_Backend.Application.Services.Interfaces.Admin;

public interface IAdminReportService
{
    Task<AdminReportResponse> GetAsync(AdminReportQuery query, CancellationToken cancellationToken);
}
