using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using Ecommerce_Backend.Application.Validators.Bidding;
using Ecommerce_Backend.Domain.Entities.Bidding;

namespace Ecommerce_Backend.Application.DTOs.Bidding;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record SupplierBidItemInput
{
    [Range(typeof(long), "1", "9223372036854775807")]
    public long BiddingRequestItemId { get; init; }
    [Range(1, int.MaxValue)]
    public int ProductId { get; init; }
    [Range(1, int.MaxValue)]
    public int Quantity { get; init; }
    [BiddingBudget, Required]
    public decimal? UnitPrice { get; init; }
    [Range(0, 120)]
    public int WarrantyMonths { get; init; }
    [Range(1, SupplierBid.MaximumDeliveryDays)]
    public int DeliveryDays { get; init; }
    [StringLength(SupplierBid.TermsLimit)]
    public string? Specifications { get; init; }
    [StringLength(SupplierBid.TermsLimit)]
    public string? Terms { get; init; }
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record SaveSupplierBid : IValidatableObject
{
    [Required] public Guid OperationId { get; init; }
    [Required, MinLength(1), MaxLength(BiddingRequest.ItemLimit)]
    public SupplierBidItemInput[] Items { get; init; } = [];
    [MinLength(8), MaxLength(8)]
    public byte[]? RowVersion { get; init; }
    [StringLength(SupplierBid.TermsLimit)]
    public string? Terms { get; init; }
    [StringLength(SupplierBid.ReasonLimit)]
    public string? RevisionReason { get; init; }

    public IEnumerable<ValidationResult> Validate(ValidationContext context)
    {
        if (Items.Any(item => item is null))
            yield return new ValidationResult("Each offer must be an object.", [nameof(Items)]);
        else if (Items.GroupBy(item => item.BiddingRequestItemId).Any(group => group.Count() > 1))
            yield return new ValidationResult("Each request item may be quoted once.", [nameof(Items)]);
    }
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record SupplierBidItemInputV2 : IValidatableObject
{
    public string BiddingRequestItemId { get; init; } = string.Empty;
    [Range(1, int.MaxValue)] public int ProductId { get; init; }
    [Range(1, int.MaxValue)] public int Quantity { get; init; }
    [BiddingBudget, Required] public decimal? UnitPrice { get; init; }
    [Range(0, 120)] public int WarrantyMonths { get; init; }
    [Range(1, SupplierBid.MaximumDeliveryDays)] public int DeliveryDays { get; init; }
    [StringLength(SupplierBid.TermsLimit)] public string? Specifications { get; init; }
    [StringLength(SupplierBid.TermsLimit)] public string? Terms { get; init; }

    public IEnumerable<ValidationResult> Validate(ValidationContext context)
    {
        if (!long.TryParse(BiddingRequestItemId, System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture, out var id) || id <= 0)
            yield return new ValidationResult("Request item ID must be an exact positive Int64 decimal string.", [nameof(BiddingRequestItemId)]);
    }

    internal SupplierBidItemInput ToLegacy() => new()
    {
        BiddingRequestItemId = long.Parse(BiddingRequestItemId, System.Globalization.NumberStyles.None,
            System.Globalization.CultureInfo.InvariantCulture),
        ProductId = ProductId, Quantity = Quantity, UnitPrice = UnitPrice, WarrantyMonths = WarrantyMonths,
        DeliveryDays = DeliveryDays, Specifications = Specifications, Terms = Terms
    };
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record SaveSupplierBidV2 : IValidatableObject
{
    [Required] public Guid OperationId { get; init; }
    [Required, MinLength(1), MaxLength(BiddingRequest.ItemLimit)] public SupplierBidItemInputV2[] Items { get; init; } = [];
    [MinLength(8), MaxLength(8)] public byte[]? RowVersion { get; init; }
    [StringLength(SupplierBid.TermsLimit)] public string? Terms { get; init; }
    [StringLength(SupplierBid.ReasonLimit)] public string? RevisionReason { get; init; }

    public IEnumerable<ValidationResult> Validate(ValidationContext context)
    {
        if (Items.Any(item => item is null))
            yield return new ValidationResult("Each offer must be an object.", [nameof(Items)]);
        else if (Items.GroupBy(item => item.BiddingRequestItemId, StringComparer.Ordinal).Any(group => group.Count() > 1))
            yield return new ValidationResult("Each request item may be quoted once.", [nameof(Items)]);
    }

    public SaveSupplierBid ToLegacy() => new()
    {
        OperationId = OperationId, Items = Items.Select(item => item.ToLegacy()).ToArray(), RowVersion = RowVersion,
        Terms = Terms, RevisionReason = RevisionReason
    };
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record WithdrawSupplierBid
{
    [Required] public Guid OperationId { get; init; }
    [Required, MinLength(8), MaxLength(8)]
    public byte[]? RowVersion { get; init; }
    [Required, StringLength(SupplierBid.ReasonLimit)]
    public string Reason { get; init; } = string.Empty;
}

public sealed record SupplierBiddingQuery : IValidatableObject
{
    [Range(1, int.MaxValue)]
    public int Page { get; init; } = 1;
    [Range(1, 50)]
    public int PageSize { get; init; } = 25;
    [Range(1, int.MaxValue)]
    public int? CategoryId { get; init; }
    [EnumDataType(typeof(SupplierBidStatus))]
    public SupplierBidStatus? Status { get; init; }

    public IEnumerable<ValidationResult> Validate(ValidationContext context)
    {
        if (((long)Page - 1) * PageSize > int.MaxValue)
            yield return new ValidationResult("The requested page offset is too large.", [nameof(Page)]);
    }
}
