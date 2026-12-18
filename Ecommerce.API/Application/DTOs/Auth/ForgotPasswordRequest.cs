using System.ComponentModel.DataAnnotations;

namespace Ecommerce_Backend.Application.DTOs.Auth;

public sealed class ForgotPasswordRequest
{
    [Required]
    [StringLength(256)]
    [EmailAddress]
    public string Email { get; init; } = string.Empty;
}
