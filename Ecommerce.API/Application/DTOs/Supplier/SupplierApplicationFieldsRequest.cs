namespace Ecommerce_Backend.Application.DTOs.Supplier;

/// <summary>Business and owner application fields shared by initial registration and reapplication.</summary>
public abstract class SupplierApplicationFieldsRequest
{
    public string BusinessName { get; init; } = string.Empty;
    public string BusinessRegistrationNumber { get; init; } = string.Empty;
    public string ContactNumber { get; init; } = string.Empty;
    public string District { get; init; } = string.Empty;
    public string BusinessType { get; init; } = string.Empty;
    public string BusinessOfficialMail { get; init; } = string.Empty;
    public string BusinessAddress { get; init; } = string.Empty;
    public string CityOrTown { get; init; } = string.Empty;
    public string? BusinessDescription { get; init; }
    public string FullName { get; init; } = string.Empty;
    public string ResidentialAddress { get; init; } = string.Empty;
    public string NICNumber { get; init; } = string.Empty;
    public string MobileNumber { get; init; } = string.Empty;
    public required IReadOnlyCollection<int> CategoryIds { get; init; }
}
