namespace Ecommerce_Backend.Domain.Entities.Notification;

// Persisted values and public names are part of the inbox contract.
public enum RelatedEntityType : short
{
    Order = 1,
    Supplier = 2,
    Product = 3,
    BiddingRequest = 4
}
