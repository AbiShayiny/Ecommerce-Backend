using System.Text.Json;
using System.Text.Json.Serialization;

namespace Ecommerce_Backend.Application.DTOs.Supplier;

public sealed class UpdateSupplierProfileRequest
{
    public string Phone { get; init; } = string.Empty;
    public string District { get; init; } = string.Empty;
    public string? CompanyDescription { get; init; }
    public string BusinessOfficialMail { get; init; } = string.Empty;
    public string BusinessAddress { get; init; } = string.Empty;
    public string CityOrTown { get; init; } = string.Empty;
    public string OwnerResidentialAddress { get; init; } = string.Empty;

    [JsonExtensionData]
    public IDictionary<string, JsonElement>? AdditionalProperties { get; init; }
}
