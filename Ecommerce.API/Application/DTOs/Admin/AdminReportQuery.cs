using System.ComponentModel.DataAnnotations;

namespace Ecommerce_Backend.Application.DTOs.Admin;

public sealed class AdminReportQuery : IValidatableObject
{
    public DateTimeOffset? FromUtc { get; init; }
    public DateTimeOffset? ToUtc { get; init; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        var from = FromUtc ?? DateTimeOffset.UtcNow.AddDays(-30);
        var to = ToUtc ?? DateTimeOffset.UtcNow;
        if (from >= to)
        {
            yield return new ValidationResult("FromUtc must be earlier than ToUtc.", [nameof(FromUtc), nameof(ToUtc)]);
        }

        if (to - from > TimeSpan.FromDays(366))
        {
            yield return new ValidationResult("The report range cannot exceed 366 days.", [nameof(FromUtc), nameof(ToUtc)]);
        }
    }
}
