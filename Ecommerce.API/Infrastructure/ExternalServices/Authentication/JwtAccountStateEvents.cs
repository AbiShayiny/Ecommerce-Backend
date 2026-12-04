using System.Security.Claims;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Ecommerce_Backend.Configuration;
using Ecommerce_Backend.Domain.Constants;
using Ecommerce_Backend.Domain.Enums.Supplier;
using Microsoft.AspNetCore.Authentication.JwtBearer;

namespace Ecommerce_Backend.Infrastructure.ExternalServices.Authentication;

public sealed class JwtAccountStateEvents : JwtBearerEvents
{
    private readonly IJwtAccountStateStore _accountStateStore;

    public JwtAccountStateEvents(IJwtAccountStateStore accountStateStore)
    {
        _accountStateStore = accountStateStore;
        OnTokenValidated = ValidateTokenAccountStateAsync;
    }

    private async Task ValidateTokenAccountStateAsync(TokenValidatedContext context)
    {
        var isCurrentStateValid = await IsCurrentAccountStateValidAsync(
            context.Principal, context.HttpContext.RequestAborted);

        if (!isCurrentStateValid)
        {
            context.Fail("The current account state could not be verified or is not authorized.");
        }
    }

    public async Task<bool> IsCurrentAccountStateValidAsync(
        ClaimsPrincipal? principal, CancellationToken cancellationToken)
    {
        var subject = principal?.FindFirst(JwtOptions.SubjectClaimType)?.Value;
        if (!Guid.TryParse(subject, out var userId) || userId == Guid.Empty)
        {
            return false;
        }

        try
        {
            if (!await _accountStateStore.IsActiveAsync(userId, cancellationToken))
            {
                return false;
            }

            var roles = principal!.FindAll(JwtOptions.RoleClaimType)
                .Select(claim => claim.Value)
                .ToArray();
            var hasSupplierRole = roles.Any(role =>
                string.Equals(role, UserRoles.Supplier, StringComparison.OrdinalIgnoreCase));

            if (!hasSupplierRole)
            {
                // Preserve existing non-Supplier JWT behavior, including Admin tokens.
                return true;
            }

            if (roles.Length != 1 ||
                !string.Equals(roles[0], UserRoles.Supplier, StringComparison.Ordinal) ||
                !await _accountStateStore.HasExactlySupplierRoleAsync(userId, cancellationToken))
            {
                return false;
            }

            return await _accountStateStore.GetSupplierApprovalStatusAsync(userId, cancellationToken)
                == SupplierApprovalStatus.Approved;
        }
        catch (Exception)
        {
            // Account-state lookup failures always invalidate the token.
            return false;
        }
    }
}
