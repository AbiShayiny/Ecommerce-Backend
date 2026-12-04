using System.Security.Cryptography;
using System.Text;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;

namespace Ecommerce_Backend.Application.Services.Implementations.Auth;

public sealed class PasswordResetRequestThrottle(TimeProvider timeProvider) : IPasswordResetRequestThrottle
{
    internal static readonly TimeSpan ResendWindow = TimeSpan.FromMinutes(5);
    private const int MaximumTrackedEmails = 8192;
    private readonly object _gate = new();
    private readonly Dictionary<string, DateTimeOffset> _lastRequests = new(StringComparer.Ordinal);
    private int _callsSinceCleanup;

    public bool TryAcquire(string normalizedEmail)
    {
        if (string.IsNullOrWhiteSpace(normalizedEmail))
        {
            return false;
        }

        var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(normalizedEmail)));
        var now = timeProvider.GetUtcNow();

        lock (_gate)
        {
            if (_lastRequests.TryGetValue(key, out var lastRequest))
            {
                if (now - lastRequest < ResendWindow)
                {
                    return false;
                }

                _lastRequests[key] = now;
                return true;
            }

            if (_lastRequests.Count >= MaximumTrackedEmails || ++_callsSinceCleanup >= 128)
            {
                RemoveExpiredEntries(now);
                _callsSinceCleanup = 0;
            }

            if (_lastRequests.Count >= MaximumTrackedEmails)
            {
                return false;
            }

            _lastRequests.Add(key, now);
            return true;
        }
    }

    private void RemoveExpiredEntries(DateTimeOffset now)
    {
        foreach (var key in _lastRequests
            .Where(entry => now - entry.Value >= ResendWindow)
            .Select(entry => entry.Key)
            .ToArray())
        {
            _lastRequests.Remove(key);
        }
    }
}
