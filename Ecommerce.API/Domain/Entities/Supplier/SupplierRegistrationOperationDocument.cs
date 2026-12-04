namespace Ecommerce_Backend.Domain.Entities.Supplier;

public sealed class SupplierRegistrationOperationDocument
{
    public required Guid OperationId { get; set; }
    public required SupplierIdentityDocumentType DocumentType { get; set; }
    public required string StorageKey { get; set; }
    public long? ContentLengthBytes { get; set; }
    public string? ContentSha256 { get; set; }
    public string? DetectedContentType { get; set; }
    public DateTime? CompletedAtUtc { get; set; }
}
