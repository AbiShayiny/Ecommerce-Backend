using System.Text.Json.Serialization;

namespace Ecommerce_Backend.Application.DTOs.Supplier;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record SupplierCollectionInformationRequest(
    string? CollectionAddress,
    string? CollectionDistrict,
    string? CollectionInstructions,
    bool? ConfirmsActualCollectionLocation)
{
    internal SupplierCollectionInformationRequest Normalize() => this with
    {
        CollectionAddress = CollectionAddress?.Trim(),
        CollectionDistrict = CollectionDistrict?.Trim(),
        CollectionInstructions = string.IsNullOrWhiteSpace(CollectionInstructions)
            ? null
            : CollectionInstructions.Trim()
    };
}
