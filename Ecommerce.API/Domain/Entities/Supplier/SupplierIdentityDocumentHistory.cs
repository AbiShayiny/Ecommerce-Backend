namespace Ecommerce_Backend.Domain.Entities.Supplier;

/// <summary>
/// Retains metadata for replaced private NIC content. Stored files are not deleted by
/// reapplication; this row records their former storage identity and scan state.
/// </summary>
public sealed class SupplierIdentityDocumentHistory
{
    public long Id { get; private set; }
    public required int SupplierId { get; init; }
    public required int SupplierIdentityDocumentId { get; init; }
    public required Guid ReapplicationOperationId { get; init; }
    public required SupplierIdentityDocumentType DocumentType { get; init; }
    public required string StorageKey { get; init; }
    public required string DetectedContentType { get; init; }
    public required long SizeBytes { get; init; }
    public string? ContentSha256 { get; init; }
    public required DateTime UploadedAtUtc { get; init; }
    public required SupplierIdentityDocumentScanStatus ScanStatus { get; init; }
    public SupplierIdentityDocumentScanJobStatus? ScanJobStatus { get; init; }
    public int? ScanAttemptCount { get; init; }
    public string? ScanFailureCode { get; init; }
    public required DateTime SupersededAtUtc { get; init; }
}
