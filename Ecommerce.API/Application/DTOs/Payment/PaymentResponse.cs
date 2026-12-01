using Ecommerce_Backend.Domain.Enums.Payment;

namespace Ecommerce_Backend.Application.DTOs.Payment;

public sealed record PaymentResponse(
    Guid OrderId,
    PaymentMethod Method,
    PaymentStatus Status,
    decimal AmountDue,
    string Currency,
    DateTimeOffset? ConfirmedAtUtc);
