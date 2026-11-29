using System;

namespace Ecommerce_Backend.Application.Services.Interfaces.Auth;

public interface IJwtTokenService
{
    /// <summary>
    /// Issues an access token for an authenticated local user and their single
    /// supported Identity role after any required database transaction has committed.
    /// </summary>
    AccessTokenIssuanceResult IssueAccessToken(Guid userId, string role, long tokenVersion);
}

public sealed class AccessTokenIssuanceResult
{
    public required string AccessToken { get; init; }
    public required int ExpiresInSeconds { get; init; }
}
