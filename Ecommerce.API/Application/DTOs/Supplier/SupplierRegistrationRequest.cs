using System.ComponentModel.DataAnnotations;

namespace Ecommerce_Backend.Application.DTOs.Supplier;

public sealed class SupplierRegistrationRequest
{
    [Required]
    [StringLength(200)]
    public string FullName { get; init; } = string.Empty;

    [Required]
    [StringLength(200)]
    public string BusinessName { get; init; } = string.Empty;

    [Required]
    [StringLength(256)]
    [EmailAddress]
    public string Email { get; init; } = string.Empty;

    [Required]
    [StringLength(32)]
    [Phone]
    public string MobileNumber { get; init; } = string.Empty;

    [Required]
    [StringLength(Ecommerce_Backend.Domain.Constants.PasswordPolicy.MaximumLength, MinimumLength = Ecommerce_Backend.Domain.Constants.PasswordPolicy.MinimumLength)]
    public string Password { get; init; } = string.Empty;

    [Required]
    [Compare(nameof(Password))]
    public string ConfirmPassword { get; init; } = string.Empty;

    [Required]
    [StringLength(500)]
    public string Address { get; init; } = string.Empty;

    [Required]
    [StringLength(100)]
    public string District { get; init; } = string.Empty;
}
