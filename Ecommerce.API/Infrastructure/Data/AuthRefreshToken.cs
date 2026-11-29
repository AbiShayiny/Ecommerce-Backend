using System;

namespace Ecommerce_Backend.Infrastructure.Data;

public sealed class AuthRefreshToken
{
    public required byte[] TokenHash { get; init; }
    public Guid SessionId { get; init; }
    public DateTime IssuedAtUtc { get; init; }
    public DateTime? ConsumedAtUtc { get; set; }
}
