namespace Ecommerce_Backend.Application.DTOs.Supplier;

public enum SupplierIdentityDocumentReviewOutcome
{
    Success = 1,
    NotFound = 2,
    NotPassed = 3,
    Unsafe = 4,
    AuditFailure = 5
}

/// <summary>Internal service result. It contains only verified bytes and a validated media type.</summary>
public sealed record SupplierIdentityDocumentReviewResult(
    SupplierIdentityDocumentReviewOutcome Outcome,
    byte[]? VerifiedContent = null,
    string? ContentType = null,
    string? FileName = null);
