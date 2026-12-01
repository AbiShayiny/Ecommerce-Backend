using System.Text.Json.Serialization;

namespace Ecommerce_Backend.Application.DTOs.Admin;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ProductModerationRequest(string? ModerationStatus, string? Reason);
