using Ecommerce_Backend.Application.DTOs.Admin;

namespace Ecommerce_Backend.Application.Repositories.Interfaces.Admin;

public interface IAdminReportRepository
{
    Task<AdminReportResponse> GetAsync(AdminReportQuery query, CancellationToken cancellationToken);
}
