namespace Ecommerce_Backend.Application.Services.Interfaces.Auth;

public interface IPasswordResetRequestService
{
    Task RequestAsync(string email, CancellationToken cancellationToken = default);
}

public interface IPasswordResetRequestThrottle
{
    bool TryAcquire(string normalizedEmail);
}
