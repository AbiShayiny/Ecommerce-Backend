using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using Ecommerce_Backend.Application.Validators.Bidding;
using Ecommerce_Backend.Domain.Entities.Bidding;

namespace Ecommerce_Backend.Application.DTOs.Bidding;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record BiddingRequestItemInput
{
    [Range(typeof(long), "1", "9223372036854775807")]
    public long? Id { get; init; }

    [Range(1, int.MaxValue)]
    public int CategoryId { get; init; }

    [Range(1, int.MaxValue)]
    public int? ReferenceProductId { get; init; }

    [Required, StringLength(BiddingRequestItem.ProductNameLimit)]
    public string ProductName { get; init; } = string.Empty;

    [Range(1, int.MaxValue)]
    public int Quantity { get; init; }

    [Required, StringLength(BiddingRequestItem.SpecificationsLimit)]
    public string Specifications { get; init; } = string.Empty;

    [BiddingBudget]
    public decimal? TargetBudget { get; init; }
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record SaveBiddingDraft : IValidatableObject
{
    [Required, StringLength(BiddingRequest.TitleLimit)]
    public string Title { get; init; } = string.Empty;

    [Required, StringLength(BiddingRequest.DeliveryLocationLimit)]
    public string DeliveryLocation { get; init; } = string.Empty;

    [BiddingBudget]
    public decimal? TargetBudget { get; init; }

    [Range(1, ReverseBiddingSettingsVersion.MaximumAllowedMinutes)]
    public int? DurationMinutes { get; init; }

    [JsonConverter(typeof(ScheduledStartJsonConverter))]
    public DateTimeOffset? RequestedStartAtUtc { get; init; }

    [Required, MinLength(1), MaxLength(BiddingRequest.ItemLimit)]
    public BiddingRequestItemInput[] Items { get; init; } = [];

    [MinLength(8), MaxLength(8)]
    public byte[]? RowVersion { get; init; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (Items.Any(item => item is null))
            yield return new ValidationResult("Each requirement must be an object.", [nameof(Items)]);
        else if (Items.Where(item => item.Id.HasValue).GroupBy(item => item.Id).Any(group => group.Count() > 1))
            yield return new ValidationResult("Item IDs must be unique.", [nameof(Items)]);
    }
}

// The v2 write contract keeps request and requirement IDs exact in JavaScript clients.
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record BiddingRequestItemInputV2 : IValidatableObject
{
    public string? Id { get; init; }
    [Range(1, int.MaxValue)] public int CategoryId { get; init; }
    [Range(1, int.MaxValue)] public int? ReferenceProductId { get; init; }
    [Required, StringLength(BiddingRequestItem.ProductNameLimit)] public string ProductName { get; init; } = string.Empty;
    [Range(1, int.MaxValue)] public int Quantity { get; init; }
    [Required, StringLength(BiddingRequestItem.SpecificationsLimit)] public string Specifications { get; init; } = string.Empty;
    [BiddingBudget] public decimal? TargetBudget { get; init; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (Id is not null && (!long.TryParse(Id, System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture, out var id) || id <= 0))
            yield return new ValidationResult("Item ID must be an exact positive Int64 decimal string.", [nameof(Id)]);
    }

    internal BiddingRequestItemInput ToLegacy() => new()
    {
        Id = Id is null ? null : long.Parse(Id, System.Globalization.NumberStyles.None,
            System.Globalization.CultureInfo.InvariantCulture),
        CategoryId = CategoryId, ReferenceProductId = ReferenceProductId, ProductName = ProductName,
        Quantity = Quantity, Specifications = Specifications, TargetBudget = TargetBudget
    };
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record SaveBiddingDraftV2 : IValidatableObject
{
    [Required, StringLength(BiddingRequest.TitleLimit)] public string Title { get; init; } = string.Empty;
    [Required, StringLength(BiddingRequest.DeliveryLocationLimit)] public string DeliveryLocation { get; init; } = string.Empty;
    [BiddingBudget] public decimal? TargetBudget { get; init; }
    [Range(1, ReverseBiddingSettingsVersion.MaximumAllowedMinutes)] public int? DurationMinutes { get; init; }
    [JsonConverter(typeof(ScheduledStartJsonConverter))] public DateTimeOffset? RequestedStartAtUtc { get; init; }
    [Required, MinLength(1), MaxLength(BiddingRequest.ItemLimit)] public BiddingRequestItemInputV2[] Items { get; init; } = [];
    [MinLength(8), MaxLength(8)] public byte[]? RowVersion { get; init; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (Items.Any(item => item is null))
            yield return new ValidationResult("Each requirement must be an object.", [nameof(Items)]);
        else if (Items.Where(item => item.Id is not null).GroupBy(item => item.Id, StringComparer.Ordinal).Any(group => group.Count() > 1))
            yield return new ValidationResult("Item IDs must be unique.", [nameof(Items)]);
    }

    public SaveBiddingDraft ToLegacy() => new()
    {
        Title = Title, DeliveryLocation = DeliveryLocation, TargetBudget = TargetBudget,
        DurationMinutes = DurationMinutes, RequestedStartAtUtc = RequestedStartAtUtc,
        RowVersion = RowVersion, Items = Items.Select(item => item.ToLegacy()).ToArray()
    };
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record PublishBiddingDraft
{
    [Required] public Guid OperationId { get; init; }
    [Required, MinLength(8), MaxLength(8)]
    public byte[]? RowVersion { get; init; }
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record CancelBiddingRequest
{
    [Required] public Guid OperationId { get; init; }
    [Required, MinLength(8), MaxLength(8)]
    public byte[]? RowVersion { get; init; }

    [Required, StringLength(ReverseBiddingSettingsVersion.ChangeReasonMaxLength)]
    public string Reason { get; init; } = string.Empty;
}

public sealed record BiddingRequestQuery : IValidatableObject
{
    [Range(1, int.MaxValue)]
    public int Page { get; init; } = 1;

    [Range(1, 100)]
    public int PageSize { get; init; } = 25;

    [EnumDataType(typeof(BiddingRequestStatus))]
    public BiddingRequestStatus? Status { get; init; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (((long)Page - 1) * PageSize > int.MaxValue)
            yield return new ValidationResult("The requested page offset is too large.", [nameof(Page)]);
    }
}
