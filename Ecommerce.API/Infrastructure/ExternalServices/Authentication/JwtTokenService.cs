
using System;
using System.IdentityModel.Tokens.Jwt;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Ecommerce_Backend.Configuration;
using Ecommerce_Backend.Domain.Constants;
using Microsoft.IdentityModel.Tokens;

namespace Ecommerce_Backend.Infrastructure.ExternalServices.Authentication;

public sealed class JwtTokenService : IJwtTokenService
{
    private const int MinimumSigningKeySizeInBits = 256;

    private readonly string _issuer;
    private readonly string _audience;
    private readonly SigningCredentials _signingCredentials;

    public JwtTokenService(
        string issuer,
        string audience,
        SymmetricSecurityKey signingKey)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(issuer);
        ArgumentException.ThrowIfNullOrWhiteSpace(audience);
        ArgumentNullException.ThrowIfNull(signingKey);

        if (signingKey.KeySize < MinimumSigningKeySizeInBits)
        {
            throw new ArgumentException(
                "The HS256 signing key must be at least 256 bits.",
                nameof(signingKey));
        }

        _issuer = issuer;
        _audience = audience;
        _signingCredentials = new SigningCredentials(
            signingKey, JwtOptions.Algorithm);
    }

    public AccessTokenIssuanceResult IssueAccessToken(
        Guid userId,
        string role,
        Guid sessionId,
        long tokenVersion)
    {
        if (userId == Guid.Empty)
        {
            throw new ArgumentException(
                "A non-empty user ID is required.", nameof(userId));
        }

        if (role is not (UserRoles.Buyer or UserRoles.Supplier or UserRoles.Admin))
        {
            throw new ArgumentException(
                "A supported Identity role is required.", nameof(role));
        }

        if (sessionId == Guid.Empty)
        {
            throw new ArgumentException(
                "A non-empty session ID is required.", nameof(sessionId));
        }

        ArgumentOutOfRangeException.ThrowIfNegative(tokenVersion);

        var issuedAtUtc = DateTimeOffset.UtcNow;
        var issuedAt = issuedAtUtc.ToUnixTimeSeconds();
        var expiresAt = issuedAtUtc
            .Add(JwtOptions.AccessTokenLifetime)
            .ToUnixTimeSeconds();

        var payload = new JwtPayload
        {
            { JwtRegisteredClaimNames.Iss, _issuer },
            { JwtRegisteredClaimNames.Aud, _audience },
            { JwtOptions.SubjectClaimType, userId.ToString("D") },
            { JwtOptions.RoleClaimType, role },
            { JwtOptions.TokenVersionClaimType, tokenVersion },
            { JwtRegisteredClaimNames.Iat, issuedAt },
            { JwtRegisteredClaimNames.Exp, expiresAt },
            { JwtOptions.SessionClaimType, sessionId.ToString("D") }
        };

        var token = new JwtSecurityToken(
            new JwtHeader(_signingCredentials), payload);

        var serializedToken =
            new JwtSecurityTokenHandler().WriteToken(token);

        return new AccessTokenIssuanceResult
        {
            AccessToken = serializedToken,
            ExpiresInSeconds = (int)(expiresAt - issuedAt)
        };
    }
}
