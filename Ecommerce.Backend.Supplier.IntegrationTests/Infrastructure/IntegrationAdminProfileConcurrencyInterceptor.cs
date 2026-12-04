using Ecommerce_Backend.Domain.Entities.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Ecommerce.Backend.Supplier.IntegrationTests.Infrastructure;

internal sealed class IntegrationAdminProfileConcurrencyInterceptor : SaveChangesInterceptor
{
    private static readonly TimeSpan MaximumWait = TimeSpan.FromSeconds(30);
    private ProfileUpdateGate? _gate;

    internal int Arrivals => Volatile.Read(ref _gate)?.ArrivalCount ?? 0;

    internal void ArmConcurrentProfileUpdates(Guid userId) => Arm(userId, GateMode.ConcurrentProfileUpdates);

    internal void ArmProfileVsDeactivation(Guid userId) => Arm(userId, GateMode.ProfileVsDeactivation);

    internal void ArmProfileSaveFailure(Guid userId, Exception failure) =>
        Arm(userId, GateMode.ProfileSaveFailure, failure);

    internal Task WaitForProfileSaveAsync() =>
        Volatile.Read(ref _gate)?.ProfileSaveReached.Task ?? Task.CompletedTask;

    internal Task WaitForDeactivationSaveAsync() =>
        Volatile.Read(ref _gate)?.DeactivationSaveReached.Task ?? Task.CompletedTask;

    internal void Disarm() => Interlocked.Exchange(ref _gate, null);

    internal async Task WaitForConcurrentProfileRequestsAsync(
        Guid userId, CancellationToken cancellationToken)
    {
        var gate = Volatile.Read(ref _gate);
        if (gate is null || gate.UserId != userId || gate.Mode != GateMode.ConcurrentProfileUpdates)
        {
            return;
        }

        var arrival = Interlocked.Increment(ref gate.RequestArrivalCount);
        if (arrival == 2)
        {
            gate.BothRequestsArrived.TrySetResult();
        }
        else if (arrival > 2)
        {
            throw new InvalidOperationException("Unexpected extra profile request reached the concurrency gate.");
        }

        await gate.BothRequestsArrived.Task.WaitAsync(MaximumWait, cancellationToken);
    }

    private void Arm(Guid userId, GateMode mode, Exception? failure = null)
    {
        if (userId == Guid.Empty)
        {
            throw new ArgumentOutOfRangeException(nameof(userId));
        }

        if (mode == GateMode.ProfileSaveFailure && failure is null)
        {
            throw new ArgumentNullException(nameof(failure));
        }

        if (Interlocked.CompareExchange(ref _gate, new ProfileUpdateGate(userId, mode, failure), null) is not null)
        {
            throw new InvalidOperationException("An Admin profile concurrency gate is already armed.");
        }
    }

    public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        var gate = Volatile.Read(ref _gate);
        var context = eventData.Context;
        if (gate is null || context is null)
        {
            return await base.SavingChangesAsync(eventData, result, cancellationToken);
        }

        var entries = context.ChangeTracker.Entries<ApplicationUser>()
            .Where(entry => entry.State == EntityState.Modified && entry.Entity.Id == gate.UserId)
            .ToArray();
        var isPhoneUpdate = entries.Any(entry => IsChanged(
            entry.Property(user => user.PhoneNumber).OriginalValue,
            entry.Property(user => user.PhoneNumber).CurrentValue));
        var isDeactivation = entries.Any(entry =>
            entry.Property(user => user.IsActive).OriginalValue && !entry.Property(user => user.IsActive).CurrentValue);

        if (gate.Mode == GateMode.ProfileSaveFailure && isPhoneUpdate)
        {
            throw gate.Failure!;
        }
        else if (gate.Mode == GateMode.ConcurrentProfileUpdates && isPhoneUpdate)
        {
            var arrival = Interlocked.Increment(ref gate.ArrivalCount);
            if (arrival == 2)
            {
                gate.BothProfileSavesArrived.TrySetResult();
            }
            else if (arrival > 2)
            {
                throw new InvalidOperationException("Unexpected extra profile update reached the concurrency gate.");
            }

            await gate.BothProfileSavesArrived.Task.WaitAsync(MaximumWait, cancellationToken);
        }
        else if (gate.Mode == GateMode.ProfileVsDeactivation && isPhoneUpdate)
        {
            gate.ProfileSaveReached.TrySetResult();
            await gate.DeactivationSaveReached.Task.WaitAsync(MaximumWait, cancellationToken);
        }
        else if (gate.Mode == GateMode.ProfileVsDeactivation && isDeactivation)
        {
            gate.DeactivationSaveReached.TrySetResult();
        }

        return await base.SavingChangesAsync(eventData, result, cancellationToken);
    }

    private static bool IsChanged<T>(T original, T current) =>
        !EqualityComparer<T>.Default.Equals(original, current);

    private enum GateMode
    {
        ConcurrentProfileUpdates,
        ProfileVsDeactivation,
        ProfileSaveFailure
    }

    private sealed class ProfileUpdateGate(Guid userId, GateMode mode, Exception? failure)
    {
        internal Guid UserId { get; } = userId;
        internal GateMode Mode { get; } = mode;
        internal Exception? Failure { get; } = failure;
        internal int ArrivalCount;
        internal int RequestArrivalCount;
        internal TaskCompletionSource BothRequestsArrived { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource BothProfileSavesArrived { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource ProfileSaveReached { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource DeactivationSaveReached { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
}

internal sealed class SynchronizedAdminProfileUpdateService(
    Ecommerce_Backend.Application.Services.Interfaces.Admin.IAdminProfileUpdateService inner,
    IntegrationAdminProfileConcurrencyInterceptor concurrencyInterceptor)
    : Ecommerce_Backend.Application.Services.Interfaces.Admin.IAdminProfileUpdateService
{
    public async Task<Ecommerce_Backend.Application.Services.Interfaces.Admin.AdminProfileUpdateResult>
        UpdateOwnProfileAsync(
            Ecommerce_Backend.Application.Services.Interfaces.Auth.AuthenticatedJwtAccount account,
            Guid sessionId,
            Ecommerce_Backend.Application.DTOs.Admin.UpdateAdminProfileRequest request,
            CancellationToken cancellationToken)
    {
        await concurrencyInterceptor.WaitForConcurrentProfileRequestsAsync(account.UserId, cancellationToken);
        return await inner.UpdateOwnProfileAsync(account, sessionId, request, cancellationToken);
    }
}
