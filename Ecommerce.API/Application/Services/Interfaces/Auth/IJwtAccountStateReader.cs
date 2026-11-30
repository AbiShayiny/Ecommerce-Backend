namespace Ecommerce_Backend.Application.Services.Interfaces.Auth;

public interface IJwtAccountStateReader
{
    Task<JwtAccountState> CheckAsync(
        Guid userId, long tokenVersion, CancellationToken cancellationToken);
}

public enum JwtAccountState
{
    Rejected,
    Current,
    DatabaseUnavailable
}

public sealed record AuthenticatedJwtAccount(Guid UserId, long TokenVersion);
