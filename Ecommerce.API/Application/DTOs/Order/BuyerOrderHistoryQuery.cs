using System.ComponentModel.DataAnnotations;
using Ecommerce_Backend.Domain.Enums.Order;
using Ecommerce_Backend.Domain.Enums.Payment;

namespace Ecommerce_Backend.Application.DTOs.Order;

public sealed class BuyerOrderHistoryQuery : IValidatableObject
{
    [Range(1, int.MaxValue)]
    public int Page { get; init; } = 1;

    [Range(1, 100)]
    public int PageSize { get; init; } = 25;

    public Guid? OrderId { get; init; }

    [EnumDataType(typeof(OrderPaymentState))]
    public OrderPaymentState? OrderPaymentState { get; init; }

    [EnumDataType(typeof(PaymentMethod))]
    public PaymentMethod? PaymentMethod { get; init; }

    [EnumDataType(typeof(PaymentStatus))]
    public PaymentStatus? PaymentStatus { get; init; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (OrderId == Guid.Empty)
        {
            yield return new ValidationResult("Order ID must be non-empty.", [nameof(OrderId)]);
        }

        if (((long)Page - 1) * PageSize > int.MaxValue)
        {
            yield return new ValidationResult("The requested page offset is too large.", [nameof(Page)]);
        }
    }
}
