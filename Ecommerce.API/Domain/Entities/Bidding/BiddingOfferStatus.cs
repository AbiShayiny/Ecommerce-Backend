using System.Text.Json.Serialization;

namespace Ecommerce_Backend.Domain.Entities.Bidding;

[JsonConverter(typeof(JsonStringEnumConverter<BiddingOfferStatus>))]
public enum BiddingOfferStatus
{
    Submitted = 1,
    Withdrawn = 2
}