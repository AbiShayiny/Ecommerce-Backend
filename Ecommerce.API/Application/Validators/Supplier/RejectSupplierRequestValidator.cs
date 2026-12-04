using Ecommerce_Backend.Application.DTOs.Supplier;
using FluentValidation;
using SupplierEntity = Ecommerce_Backend.Domain.Entities.Supplier.Supplier;

namespace Ecommerce_Backend.Application.Validators.Supplier;

public sealed class RejectSupplierRequestValidator : AbstractValidator<RejectSupplierRequest>
{
    public RejectSupplierRequestValidator()
    {
        RuleFor(request => request.RejectionReason)
            .Cascade(CascadeMode.Stop)
            .Must(reason => !string.IsNullOrWhiteSpace(reason))
            .WithMessage("A rejection reason is required.")
            .MaximumLength(SupplierEntity.MaximumRejectionReasonLength);
    }
}
