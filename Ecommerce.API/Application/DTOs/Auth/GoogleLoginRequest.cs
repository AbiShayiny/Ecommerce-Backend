using System.Text.Json.Serialization;

namespace Ecommerce_Backend.Application.DTOs.Auth;

public sealed class GoogleLoginRequest
{
    [JsonPropertyName("credential")]
    public string? Credential { get; init; }
}
