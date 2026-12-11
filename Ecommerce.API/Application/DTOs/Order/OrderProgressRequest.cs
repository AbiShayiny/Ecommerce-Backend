using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace Ecommerce_Backend.Application.DTOs.Order;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class OrderProgressRequest
{
    [Required, RegularExpression("Preparing", ErrorMessage = "Progress must be Preparing.")]
    public string? Progress { get; init; }
}

public sealed record OrderProgressResponse(Guid OrderId, string FulfillmentProgress, DateTime PreparingAtUtc);
