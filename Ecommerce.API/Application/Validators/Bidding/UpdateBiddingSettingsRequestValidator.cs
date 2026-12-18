using Ecommerce_Backend.Application.DTOs.Bidding;
using Ecommerce_Backend.Domain.Entities.Bidding;
using FluentValidation;

namespace Ecommerce_Backend.Application.Validators.Bidding;

public sealed class UpdateBiddingSettingsRequestValidator : AbstractValidator<UpdateBiddingSettingsRequest>
{
    public UpdateBiddingSettingsRequestValidator()
    {
        RuleFor(request => request.ExpectedCurrentVersionId).GreaterThan(0L);
        RuleFor(request => request.ChangeReason).NotEmpty()
            .MaximumLength(ReverseBiddingSettingsVersion.ChangeReasonMaxLength);
        RuleFor(request => request.Settings).NotNull().ChildRules(settings =>
        {
            const int maxMinutes = ReverseBiddingSettingsVersion.MaximumAllowedMinutes;
            settings.RuleFor(value => value.MinimumDurationMinutes).InclusiveBetween(1, maxMinutes)
                .LessThanOrEqualTo(value => value.DefaultDurationMinutes);
            settings.RuleFor(value => value.DefaultDurationMinutes).InclusiveBetween(1, maxMinutes)
                .LessThanOrEqualTo(value => value.MaximumDurationMinutes);
            settings.RuleFor(value => value.MaximumDurationMinutes).InclusiveBetween(1, maxMinutes);
            settings.RuleFor(value => value.AwardWindowMinutes).InclusiveBetween(1, maxMinutes);
            settings.RuleFor(value => value.MaximumExtensions)
                .InclusiveBetween(0, ReverseBiddingSettingsVersion.MaximumAllowedExtensions);
            settings.RuleFor(value => value.MaximumExtensionMinutes).GreaterThanOrEqualTo(0)
                .LessThanOrEqualTo(value => value.MaximumDurationMinutes);
            settings.RuleFor(value => value.ReminderBeforeMinutes).InclusiveBetween(0, maxMinutes);

            settings.When(value => value.AllowExtensions, () =>
            {
                settings.RuleFor(value => value.MaximumExtensions).GreaterThan(0);
                settings.RuleFor(value => value.MaximumExtensionMinutes).GreaterThan(0);
            });
            settings.When(value => value.EnableDeadlineReminders, () =>
            {
                settings.RuleFor(value => value.ReminderBeforeMinutes).GreaterThan(0)
                    .LessThan(value => value.MinimumDurationMinutes);
            });
        });
    }
}
