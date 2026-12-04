namespace Ecommerce_Backend.Domain.Entities.Supplier;

/// <summary>One immutable record of an Admin retrieving a Supplier identity document.</summary>
public sealed class SupplierIdentityDocumentAccessAudit
{
    public long Id { get; private set; }
    public required int SupplierId { get; init; }
    public required SupplierIdentityDocumentType DocumentType { get; init; }
    public required Guid AccessedByAdminId { get; init; }
    public required DateTime AccessedAtUtc { get; init; }
}
