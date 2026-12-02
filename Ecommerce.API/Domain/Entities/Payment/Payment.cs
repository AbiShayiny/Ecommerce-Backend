using Ecommerce_Backend.Domain.Enums.Payment;

namespace Ecommerce_Backend.Domain.Entities.Payment;

public sealed class Payment
{
    private Payment() { }

    // Checkout must supply the authoritative Order total.
    internal Payment(PaymentMethod method, decimal amountDue)
    {
        if (method is not (PaymentMethod.OnlinePaymentAndCollect or PaymentMethod.PayOnCollection))
        {
            throw new ArgumentOutOfRangeException(nameof(method));
        }

        Method = method;
        AmountDue = amountDue;
    }

    public Guid OrderId { get; private set; }
    public PaymentMethod Method { get; private set; }
    public decimal AmountDue { get; private set; }
    public PaymentStatus Status { get; private set; } = PaymentStatus.Unpaid;
    public string? TransactionReference { get; private set; }
    public Guid? ConfirmedBySupplierUserId { get; private set; }
    public DateTimeOffset? ConfirmedAtUtc { get; private set; }

    // The application service must verify the Buyer's Order ownership before calling this.
    internal void SubmitTransactionReference(string transactionReference)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(transactionReference);
        if (!CanSubmitReference)
        {
            throw new InvalidOperationException("This payment cannot accept a transaction reference.");
        }

        TransactionReference = transactionReference.Trim();
        Status = PaymentStatus.PendingSupplierVerification;
    }

    internal bool CanSubmitReference => Method == PaymentMethod.OnlinePaymentAndCollect &&
        Status is PaymentStatus.Unpaid or PaymentStatus.PendingSupplierVerification;

    internal bool CanConfirmReceipt => Method switch
    {
        PaymentMethod.OnlinePaymentAndCollect => Status == PaymentStatus.PendingSupplierVerification,
        PaymentMethod.PayOnCollection => Status == PaymentStatus.Unpaid,
        _ => false
    };

    // The application service verifies Supplier ownership, approval, and amount first.
    internal void ConfirmReceipt(Guid supplierUserId, DateTimeOffset confirmedAtUtc)
    {
        if (!CanConfirmReceipt)
        {
            throw new InvalidOperationException("This payment cannot be confirmed in its current state.");
        }

        ArgumentOutOfRangeException.ThrowIfEqual(supplierUserId, Guid.Empty);
        ConfirmedBySupplierUserId = supplierUserId;
        ConfirmedAtUtc = confirmedAtUtc.ToUniversalTime();
        Status = PaymentStatus.Paid;
    }
}
