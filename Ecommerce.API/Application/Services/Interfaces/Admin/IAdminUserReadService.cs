using Ecommerce_Backend.Application.DTOs.Admin;

namespace Ecommerce_Backend.Application.Services.Interfaces.Admin;

public interface IAdminUserReadService
{
    Task<AdminUserListResponse> ListAsync(
        AdminUserListQuery query, CancellationToken cancellationToken);

    Task<AdminUserResponse?> GetByIdAsync(Guid userId, CancellationToken cancellationToken);
}
