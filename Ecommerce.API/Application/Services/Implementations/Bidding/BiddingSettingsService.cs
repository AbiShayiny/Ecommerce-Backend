using Ecommerce_Backend.Application.DTOs.Bidding;
using Ecommerce_Backend.Application.Repositories.Interfaces.Bidding;
using Ecommerce_Backend.Application.Services.Interfaces.Bidding;
using Ecommerce_Backend.Domain.Entities.Bidding;

namespace Ecommerce_Backend.Application.Services.Implementations.Bidding;

public sealed class BiddingSettingsService(IBiddingSettingsRepository repository, TimeProvider clock)
    : IBiddingSettingsService
{
    public Task<ReverseBiddingSettingsVersion> GetCurrentVersionAsync(CancellationToken cancellationToken) =>
        repository.GetCurrentAsync(cancellationToken);

    public Task<ReverseBiddingSettingsVersion?> GetVersionAsync(long versionId, CancellationToken cancellationToken) =>
        repository.GetVersionAsync(versionId, cancellationToken);

    public async Task<AdminBiddingSettingsResponse> GetAdminSettingsAsync(CancellationToken cancellationToken) =>
        ToAdminResponse(await GetCurrentVersionAsync(cancellationToken));

    public async Task<BiddingSettingsResponse> GetBuyerSettingsAsync(CancellationToken cancellationToken) =>
        ToBuyerResponse(await GetCurrentVersionAsync(cancellationToken));

    public async Task<AdminBiddingSettingsResponse?> UpdateAsync(
        Guid adminUserId, UpdateBiddingSettingsRequest request, CancellationToken cancellationToken)
    {
        var current = await GetCurrentVersionAsync(cancellationToken);
        if (current.Id != request.ExpectedCurrentVersionId)
        {
            return null;
        }

        var settings = request.Settings;
        var version = ReverseBiddingSettingsVersion.CreateSuccessor(
            current.Id, settings.MinimumDurationMinutes, settings.MaximumDurationMinutes,
            settings.DefaultDurationMinutes, settings.AwardWindowMinutes, settings.AllowScheduledBidding,
            settings.AllowExtensions, settings.MaximumExtensions, settings.MaximumExtensionMinutes,
            settings.EnableDeadlineReminders, settings.ReminderBeforeMinutes, clock.GetUtcNow().ToUniversalTime(),
            adminUserId, request.ChangeReason.Trim());

        return await repository.TryAppendAsync(version, cancellationToken) ? ToAdminResponse(version) : null;
    }

    private static AdminBiddingSettingsResponse ToAdminResponse(ReverseBiddingSettingsVersion version) =>
        new(version.Id, version.EffectiveAtUtc, version.ChangedByAdminUserId, version.ChangeReason,
            ToBuyerResponse(version));

    private static BiddingSettingsResponse ToBuyerResponse(ReverseBiddingSettingsVersion version) => new()
    {
        MinimumDurationMinutes = version.MinimumDurationMinutes,
        MaximumDurationMinutes = version.MaximumDurationMinutes,
        DefaultDurationMinutes = version.DefaultDurationMinutes,
        AwardWindowMinutes = version.AwardWindowMinutes,
        AllowScheduledBidding = version.AllowScheduledBidding,
        AllowExtensions = version.AllowExtensions,
        MaximumExtensions = version.MaximumExtensions,
        MaximumExtensionMinutes = version.MaximumExtensionMinutes,
        EnableDeadlineReminders = version.EnableDeadlineReminders,
        ReminderBeforeMinutes = version.ReminderBeforeMinutes
    };
}
