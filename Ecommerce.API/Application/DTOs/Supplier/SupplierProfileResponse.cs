namespace Ecommerce_Backend.Application.DTOs.Supplier;

public sealed class SupplierProfileResponse
{
    public string BusinessName { get; init; } = string.Empty;
    public string OwnerContactName { get; init; } = string.Empty;
    public string Phone { get; init; } = string.Empty;
    public string District { get; init; } = string.Empty;
    public string? CompanyDescription { get; init; }
    public string BusinessOfficialMail { get; init; } = string.Empty;
    public string BusinessAddress { get; init; } = string.Empty;
    public string CityOrTown { get; init; } = string.Empty;
    public string OwnerResidentialAddress { get; init; } = string.Empty;
}
