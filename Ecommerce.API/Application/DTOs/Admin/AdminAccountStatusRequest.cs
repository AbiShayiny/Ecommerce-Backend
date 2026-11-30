using System.ComponentModel.DataAnnotations;

namespace Ecommerce_Backend.Application.DTOs.Admin;

public sealed class AdminAccountStatusRequest : IValidatableObject
{
    public const int MaximumReasonLength = 500;

    private string? _reason;

    [Required]
    public bool? IsActive { get; init; }

    public string? Reason
    {
        get => _reason;
        init => _reason = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (Reason is null)
        {
            yield break;
        }

        if (Reason.Length > MaximumReasonLength)
        {
            yield return new ValidationResult(
                "The deactivation reason must be at most 500 characters.", [nameof(Reason)]);
        }

        if (IsActive is true)
        {
            yield return new ValidationResult(
                "A reason can only be supplied when deactivating an account.", [nameof(Reason)]);
        }
    }
}
