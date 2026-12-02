using System;
using System.Linq;
using System.Security.Claims;
using System.Threading.Tasks;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Ecommerce_Backend.Configuration;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Authorization;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.Logging;

namespace Ecommerce_Backend.Filters;

/// <summary>
/// Records session activity after a protected user action succeeds.
/// Apply only to actions that represent qualifying user activity.
/// </summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false, Inherited = true)]
public sealed class AuthSessionActivityAttribute : TypeFilterAttribute
{
    public AuthSessionActivityAttribute() : base(typeof(AuthSessionActivityFilter))
    {
        Order = int.MinValue;
        IsReusable = false;
    }
}

internal sealed class AuthSessionActivityFilter : IAsyncActionFilter, IAsyncResultFilter
{
    private readonly IAuthSessionService _sessions;
    private readonly ILogger<AuthSessionActivityFilter> _logger;
    private bool _actionCompleted;

    public AuthSessionActivityFilter(
        IAuthSessionService sessions, ILogger<AuthSessionActivityFilter> logger)
    {
        _sessions = sessions;
        _logger = logger;
    }

    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var executed = await next();
        _actionCompleted = !executed.Canceled && executed.Exception is null;
    }

    public async Task OnResultExecutionAsync(ResultExecutingContext context, ResultExecutionDelegate next)
    {
        var executed = await next();
        var httpContext = context.HttpContext;
        var cancellationToken = httpContext.RequestAborted;

        if (!_actionCompleted || executed.Canceled || executed.Exception is not null ||
            httpContext.Response.StatusCode is < 200 or >= 300 ||
            cancellationToken.IsCancellationRequested ||
            httpContext.GetEndpoint()?.Metadata.GetMetadata<IAllowAnonymous>() is not null ||
            context.Filters.Any(filter => filter is IAllowAnonymousFilter) ||
            !httpContext.User.Identities.Any(identity => identity.IsAuthenticated))
        {
            return;
        }

        try
        {
            var bearer = await httpContext.AuthenticateAsync(JwtBearerDefaults.AuthenticationScheme);
            if (!bearer.Succeeded || bearer.Principal is not { } principal)
            {
                return;
            }

            var identities = principal.Identities.Where(identity => identity.IsAuthenticated).Take(2).ToArray();
            if (identities.Length != 1 ||
                !TryReadGuidClaim(identities[0], JwtOptions.SessionClaimType, out var sessionId) ||
                !TryReadGuidClaim(identities[0], JwtOptions.SubjectClaimType, out var userId))
            {
                return;
            }

            await _sessions.RecordActivityAsync(sessionId, userId, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // The response already completed. Stop the activity write quietly.
        }
        catch (Exception)
        {
            _logger.LogWarning(
                "Authentication session activity could not be recorded. Request ID {RequestId}.",
                httpContext.TraceIdentifier);
        }
    }

    private static bool TryReadGuidClaim(ClaimsIdentity identity, string claimType, out Guid id)
    {
        id = Guid.Empty;
        var claims = identity.FindAll(claimType).Take(2).ToArray();

        return claims.Length == 1 &&
            claims[0].Type == claimType &&
            claims[0].Value.Length == 36 &&
            Guid.TryParseExact(claims[0].Value, "D", out id) &&
            id != Guid.Empty;
    }
}
