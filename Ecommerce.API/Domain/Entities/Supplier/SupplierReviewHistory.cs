using Ecommerce_Backend.Domain.Enums.Supplier;

namespace Ecommerce_Backend.Domain.Entities.Supplier;

public sealed class SupplierReviewHistory
{
    public const int MaximumRejectionReasonLength = Supplier.MaximumRejectionReasonLength;

    public long Id { get; private set; }
    public required int SupplierId { get; init; }
    public required SupplierApprovalStatus PreviousApprovalStatus { get; init; }
    public required SupplierApprovalStatus ResultingApprovalStatus { get; init; }
    public string? RejectionReason { get; init; }
    public required Guid ReviewedByAdminId { get; init; }
    public required DateTime ReviewedAtUtc { get; init; }

    public static SupplierReviewHistory Create(
        int supplierId,
        SupplierApprovalStatus previousApprovalStatus,
        SupplierApprovalStatus resultingApprovalStatus,
        string? rejectionReason,
        Guid reviewedByAdminId,
        DateTime reviewedAtUtc)
    {
        if (supplierId <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(supplierId));
        }

        if (reviewedByAdminId == Guid.Empty)
        {
            throw new ArgumentException("A reviewer identity is required.", nameof(reviewedByAdminId));
        }

        if (reviewedAtUtc.Kind != DateTimeKind.Utc)
        {
            throw new ArgumentException("Review time must be UTC.", nameof(reviewedAtUtc));
        }

        var isValidTransition = (previousApprovalStatus, resultingApprovalStatus) switch
        {
            (SupplierApprovalStatus.Pending, SupplierApprovalStatus.Approved) =>
                string.IsNullOrWhiteSpace(rejectionReason),
            (SupplierApprovalStatus.Pending, SupplierApprovalStatus.Rejected) =>
                !string.IsNullOrWhiteSpace(rejectionReason),
            (SupplierApprovalStatus.Rejected, SupplierApprovalStatus.Approved) =>
                string.IsNullOrWhiteSpace(rejectionReason),
            _ => false
        };

        if (!isValidTransition)
        {
            throw new InvalidOperationException("The Supplier review history transition is invalid.");
        }

        var normalizedReason = resultingApprovalStatus == SupplierApprovalStatus.Rejected
            ? rejectionReason!.Trim()
            : null;
        if (normalizedReason?.Length > MaximumRejectionReasonLength)
        {
            throw new ArgumentException(
                $"Rejection reason must not exceed {MaximumRejectionReasonLength} characters.",
                nameof(rejectionReason));
        }

        return new SupplierReviewHistory
        {
            SupplierId = supplierId,
            PreviousApprovalStatus = previousApprovalStatus,
            ResultingApprovalStatus = resultingApprovalStatus,
            RejectionReason = normalizedReason,
            ReviewedByAdminId = reviewedByAdminId,
            ReviewedAtUtc = reviewedAtUtc
        };
    }
}
