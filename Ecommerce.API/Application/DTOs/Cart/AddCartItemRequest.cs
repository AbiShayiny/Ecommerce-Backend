using System.Text.Json.Serialization;

namespace Ecommerce_Backend.Application.DTOs.Cart;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record AddCartItemRequest(int ProductId, int Quantity);
