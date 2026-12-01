namespace Ecommerce_Backend.Application.DTOs.Payment;

public sealed class SubmitPaymentReferenceRequest
{
    public string? TransactionReference { get; init; }
}
