using System;

namespace Ecommerce_Backend.Infrastructure.Data;

public sealed class GoogleSignInChallenge
{
    public required byte[] NonceHash { get; init; }
    public required byte[] BrowserBindingHash { get; init; }
    public required DateTime ExpiresAtUtc { get; init; }
}
