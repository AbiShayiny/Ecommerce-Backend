using System;
using System.Text.Json.Serialization;

namespace Ecommerce_Backend.Application.DTOs.Auth;

public sealed class GoogleChallengeResponse
{
    [JsonPropertyName("nonce")]
    public required string Nonce { get; init; }

    [JsonPropertyName("expiresAtUtc")]
    public required DateTimeOffset ExpiresAtUtc { get; init; }
}
