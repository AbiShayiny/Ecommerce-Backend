using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using Ecommerce_Backend.Domain.Entities.Bidding;

namespace Ecommerce_Backend.Application.DTOs.Bidding;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record SubmitBiddingOfferRequest : IValidatableObject
{
    [Required, MinLength(1), MaxLength(BiddingRequest.ItemLimit)]
    public SubmitBiddingOfferItemRequest[] Items { get; init; } = [];

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (Items is null)
        {
            yield return new ValidationResult("At least one item is required.", [nameof(Items)]);
            yield break;
        }

        if (Items.Any(item => item is null))
        {
            yield return new ValidationResult("Each item must be an object.", [nameof(Items)]);
            yield break;
        }

        if (Items.Select(item => item.BiddingRequestItemId).Distinct().Count() != Items.Length)
            yield return new ValidationResult("Request item IDs must be unique.", [nameof(Items)]);

        for (var index = 0; index < Items.Length; index++)
        {
            var item = Items[index];
            if (item.BiddingRequestItemId <= 0)
                yield return new ValidationResult("Request item IDs must be positive.", [$"Items[{index}].{nameof(item.BiddingRequestItemId)}"]);
            if (item.UnitPrice <= 0 || item.UnitPrice > BiddingOffer.MaximumAmount ||
                decimal.Round(item.UnitPrice, 2) != item.UnitPrice)
            {
                yield return new ValidationResult(
                    "Unit price must be positive and fit decimal(18,2).",
                    [$"Items[{index}].{nameof(item.UnitPrice)}"]);
            }
        }
    }
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record SubmitBiddingOfferItemRequest
{
    [Range(1, long.MaxValue)]
    public long BiddingRequestItemId { get; init; }

    [Range(typeof(decimal), "0.01", "9999999999999999.99")]
    public decimal UnitPrice { get; init; }
}