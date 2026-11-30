
using System;

namespace Ecommerce_Backend.Application.Services.Interfaces.Auth;

public interface IJwtTokenService
{
    AccessTokenIssuanceResult IssueAccessToken(
        Guid userId,
        string role,
        Guid sessionId,
        long tokenVersion);
}

public sealed class AccessTokenIssuanceResult
{
    public required string AccessToken { get; init; }
    public required int ExpiresInSeconds { get; init; }
}
