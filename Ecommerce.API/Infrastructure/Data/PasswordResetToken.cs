namespace Ecommerce_Backend.Infrastructure.Data;

public sealed class PasswordResetToken
{
    public required byte[] TokenHash { get; init; }
    public Guid UserId { get; init; }
    public DateTime CreatedAtUtc { get; init; }
    public DateTime ExpiresAtUtc { get; init; }
    public DateTime? ConsumedAtUtc { get; set; }
}
