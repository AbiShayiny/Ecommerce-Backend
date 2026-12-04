using Ecommerce_Backend.Application.DTOs.Supplier;
using Ecommerce_Backend.Domain.Enums.Supplier;
using FluentValidation;

namespace Ecommerce_Backend.Application.Validators.Supplier;

public sealed class AdminSupplierListQueryValidator : AbstractValidator<AdminSupplierListQuery>
{
    public const int DefaultPage = 1;
    public const int DefaultPageSize = 20;
    public const int MaximumPageSize = 100;
    public const int MaximumSearchLength = 100;

    public AdminSupplierListQueryValidator()
    {
        RuleFor(query => query.Page).GreaterThan(0);
        RuleFor(query => query.PageSize).InclusiveBetween(1, MaximumPageSize);
        RuleFor(query => query.BusinessName)
            .Must(value => value is null || value.Trim().Length <= MaximumSearchLength)
            .WithMessage($"Business name search must not exceed {MaximumSearchLength} characters.");
        RuleFor(query => query.AccountEmail)
            .Must(value => value is null || value.Trim().Length <= MaximumSearchLength)
            .WithMessage($"Account email search must not exceed {MaximumSearchLength} characters.");
        RuleFor(query => query.ApprovalStatus)
            .Must(value => value is null || Enum.IsDefined(value.Value))
            .WithMessage("Approval status must be Pending, Approved, or Rejected.");
        RuleFor(query => query)
            .Must(HasValidPaginationOffset)
            .WithName(nameof(AdminSupplierListQuery.Page))
            .WithMessage("The requested page offset exceeds the supported range.");
    }

    public static bool HasValidPaginationOffset(AdminSupplierListQuery query)
    {
        ArgumentNullException.ThrowIfNull(query);
        return query.Page <= 0 || query.PageSize <= 0 ||
            ((long)query.Page - 1) * query.PageSize <= int.MaxValue;
    }
}
