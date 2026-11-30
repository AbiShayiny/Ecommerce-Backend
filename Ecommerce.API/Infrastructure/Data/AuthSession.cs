using System;

namespace Ecommerce_Backend.Infrastructure.Data;

public sealed class AuthSession
{
    public Guid Id { get; init; }
    public Guid UserId { get; init; }
    public required string Role { get; init; }
    public DateTime CreatedAtUtc { get; init; }
    public DateTime LastActivityAtUtc { get; set; }
    public DateTime IdleExpiresAtUtc { get; set; }
    public DateTime AbsoluteExpiresAtUtc { get; init; }
    public DateTime? RevokedAtUtc { get; set; }
    public byte? RevocationReason { get; set; }
}
