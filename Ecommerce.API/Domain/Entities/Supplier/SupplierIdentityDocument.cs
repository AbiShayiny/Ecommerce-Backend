namespace Ecommerce_Backend.Domain.Entities.Supplier;

public sealed class SupplierIdentityDocument
{
    public int Id { get; private set; }
    public required int SupplierId { get; set; }
    public required SupplierIdentityDocumentType DocumentType { get; set; }
    public required string StorageKey { get; set; }
    public required string DetectedContentType { get; set; }
    public required long SizeBytes { get; set; }
    public required DateTime UploadedAtUtc { get; set; }
    public string? ContentSha256 { get; set; }
    public SupplierIdentityDocumentScanStatus ScanStatus { get; set; } = SupplierIdentityDocumentScanStatus.Pending;
    public SupplierIdentityDocumentScanJob? ScanJob { get; set; }
}
