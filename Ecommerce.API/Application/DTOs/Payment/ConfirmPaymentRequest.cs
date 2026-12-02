namespace Ecommerce_Backend.Application.DTOs.Payment;

public sealed class ConfirmPaymentRequest
{
    public bool FundsReceived { get; init; }
    public decimal? ReceivedAmount { get; init; }
}
