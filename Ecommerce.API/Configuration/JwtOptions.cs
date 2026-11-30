
using System;

namespace Ecommerce_Backend.Configuration;

public sealed class JwtOptions
{
    public const string SectionName = "Jwt";
    public const string Algorithm = "HS256";
    public const string SubjectClaimType = "sub";
    public const string RoleClaimType = "role";
    public const string SessionClaimType = "sid";
    public const string TokenVersionClaimType = "token_version";

    public static readonly TimeSpan AccessTokenLifetime =
        TimeSpan.FromMinutes(15);

    public static readonly TimeSpan ClockSkew =
        TimeSpan.FromSeconds(30);

    public string Issuer { get; set; } = string.Empty;
    public string Audience { get; set; } = string.Empty;
    public string SigningKey { get; set; } = string.Empty;
}
