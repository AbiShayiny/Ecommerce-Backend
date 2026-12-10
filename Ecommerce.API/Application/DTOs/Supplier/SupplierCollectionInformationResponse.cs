namespace Ecommerce_Backend.Application.DTOs.Supplier;

public sealed record SupplierCollectionInformationResponse(
    string CollectionAddress,
    string CollectionDistrict,
    string? CollectionInstructions,
    DateTime? CollectionDetailsAttestedAtUtc,
    byte[] RowVersion);
