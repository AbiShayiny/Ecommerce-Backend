using System.ComponentModel.DataAnnotations;

namespace Ecommerce_Backend.Application.DTOs.Auth;

public sealed class ResetPasswordRequest
{
    [Required]
    [StringLength(256)]
    [EmailAddress]
    public string Email { get; init; } = string.Empty;

    [Required]
    [StringLength(4096, MinimumLength = 1)]
    public string Token { get; init; } = string.Empty;

    [Required]
    [StringLength(128, MinimumLength = 15)]
    public string NewPassword { get; init; } = string.Empty;

    [Required]
    [Compare(nameof(NewPassword))]
    public string ConfirmPassword { get; init; } = string.Empty;
}
