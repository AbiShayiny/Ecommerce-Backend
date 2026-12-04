using Ecommerce_Backend.Application.DTOs.Admin;
using Ecommerce_Backend.Domain.Enums.Supplier;
using FluentValidation;

namespace Ecommerce_Backend.Application.Validators.Supplier;

public sealed class SupplierApprovalRequestValidator : AbstractValidator<SupplierApprovalRequest>
{
    public SupplierApprovalRequestValidator()
    {
        RuleFor(request => request.ApprovalStatus)
            .Must(status =>
                string.Equals(status, nameof(SupplierApprovalStatus.Approved), StringComparison.OrdinalIgnoreCase) ||
                string.Equals(status, nameof(SupplierApprovalStatus.Rejected), StringComparison.OrdinalIgnoreCase))
            .WithMessage("Approval status must be Approved or Rejected.");

        When(request => string.Equals(
                request.ApprovalStatus, nameof(SupplierApprovalStatus.Rejected), StringComparison.OrdinalIgnoreCase),
            () => RuleFor(request => request.RejectionReason)
                .NotEmpty()
                .MaximumLength(1000));

        When(request => string.Equals(
                request.ApprovalStatus, nameof(SupplierApprovalStatus.Approved), StringComparison.OrdinalIgnoreCase),
            () => RuleFor(request => request.RejectionReason)
                .Must(string.IsNullOrWhiteSpace)
                .WithMessage("A rejection reason is valid only for a rejection decision."));
    }
}
