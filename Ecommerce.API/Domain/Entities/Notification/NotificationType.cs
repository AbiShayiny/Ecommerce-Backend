namespace Ecommerce_Backend.Domain.Entities.Notification;

// Persisted values and public names are part of the inbox contract.
public enum NotificationType : short
{
    NewOrderReceived = 1,
    OrderPlaced = 2,
    PaymentVerificationRequested = 3,
    PaymentConfirmed = 4,
    SupplierApproved = 5,
    SupplierRejected = 6,
    ProductSuspended = 7,
    ProductReinstated = 8,
    BiddingUpdate = 9
}
