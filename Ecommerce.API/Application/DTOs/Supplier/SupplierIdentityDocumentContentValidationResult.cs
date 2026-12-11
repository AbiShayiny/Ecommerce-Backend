namespace Ecommerce_Backend.Application.DTOs.Supplier;

public enum SupplierIdentityDocumentContentValidationOutcome
{
    ValidDocument,
    InvalidDocumentContent,
    UnsupportedFormat
}

public sealed class SupplierIdentityDocumentContentValidationResult
{
    public required SupplierIdentityDocumentContentValidationOutcome Outcome { get; init; }
    public string? DetectedContentType { get; init; }
    public string? ContentSha256 { get; init; }
    /// <summary>Bytes observed; for an oversized non-seekable stream, this is a bounded rejected prefix.</summary>
    public long ActualByteCount { get; init; }
    public string? SafeFailureCode { get; init; }
}
