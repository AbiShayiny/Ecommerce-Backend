using Ecommerce_Backend.Application.DTOs.Admin;

namespace Ecommerce_Backend.Application.Services.Interfaces.Admin;

public interface IAdminOrderReadService
{
    Task<AdminOrderListResponse> ListAsync(AdminOrderListQuery query, CancellationToken cancellationToken);
}
