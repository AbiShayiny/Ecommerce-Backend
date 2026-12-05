using Ecommerce_Backend.Application.DTOs.Admin;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;

namespace Ecommerce_Backend.Application.Services.Interfaces.Admin;

public interface IAdminPendingProductImagesService
{
    Task<AdminPendingProductImagesResponse?> ListAsync(
        AuthenticatedJwtAccount admin,
        AdminPendingProductImagesQuery query,
        CancellationToken cancellationToken);
}
