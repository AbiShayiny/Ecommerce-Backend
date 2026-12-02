using System.Text.Json.Serialization;
using Ecommerce_Backend.Domain.Enums.Payment;

namespace Ecommerce_Backend.Application.DTOs.Cart;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class CheckoutRequest
{
    public PaymentMethod PaymentMethod { get; init; }
}
