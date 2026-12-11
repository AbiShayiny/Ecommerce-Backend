namespace Ecommerce_Backend.Application.DTOs.Bidding;

public sealed record UpdateBiddingSettingsRequestV2
{
    public required string ExpectedCurrentVersionId { get; init; }
    public required string ChangeReason { get; init; }
    public required BiddingSettingsResponse Settings { get; init; }
    public bool TryToLegacy(out UpdateBiddingSettingsRequest value)
    {
        if (long.TryParse(ExpectedCurrentVersionId, System.Globalization.NumberStyles.None,
            System.Globalization.CultureInfo.InvariantCulture, out var id) && id > 0)
        {
            value = new() { ExpectedCurrentVersionId = id, ChangeReason = ChangeReason, Settings = Settings };
            return true;
        }
        value = null!;
        return false;
    }
}

public sealed record AdminBiddingSettingsResponseV2(string Id, DateTimeOffset EffectiveAtUtc,
    Guid? ChangedByAdminUserId, string ChangeReason, BiddingSettingsResponse Settings)
{
    public static AdminBiddingSettingsResponseV2 From(AdminBiddingSettingsResponse value) => new(
        value.Id.ToString(System.Globalization.CultureInfo.InvariantCulture), value.EffectiveAtUtc,
        value.ChangedByAdminUserId, value.ChangeReason, value.Settings);
}
public sealed record AdminBiddingRequestSummaryV2(string Id, int BuyerId, string? BuyerName, string Title,
    Ecommerce_Backend.Domain.Entities.Bidding.BiddingRequestStatus EffectiveStatus, DateTimeOffset CreatedAtUtc,
    DateTimeOffset? PublishedAtUtc, DateTimeOffset? StartAtUtc, DateTimeOffset? EndAtUtc,
    int ActiveQuotationCount, int WithdrawnQuotationCount, Guid? AwardId);
public sealed record AdminBiddingRequestPageV2(DateTimeOffset ServerTimeUtc, int Page, int PageSize, long TotalCount,
    IReadOnlyList<AdminBiddingRequestSummaryV2> Requests)
{
    public static AdminBiddingRequestPageV2 From(AdminBiddingRequestPage value) => new(value.ServerTimeUtc,
        value.Page, value.PageSize, value.TotalCount, value.Requests.Select(request => new AdminBiddingRequestSummaryV2(
            request.Id.ToString(System.Globalization.CultureInfo.InvariantCulture), request.BuyerId, request.BuyerName,
            request.Title, request.EffectiveStatus, request.CreatedAtUtc, request.PublishedAtUtc, request.StartAtUtc,
            request.EndAtUtc, request.ActiveQuotationCount, request.WithdrawnQuotationCount, request.AwardId)).ToArray());
}
