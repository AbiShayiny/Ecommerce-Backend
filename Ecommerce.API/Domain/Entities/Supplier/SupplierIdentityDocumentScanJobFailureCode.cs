namespace Ecommerce_Backend.Domain.Entities.Supplier;

public enum SupplierIdentityDocumentScanJobFailureCode
{
    MalwareDetected = 1,
    ScannerDisabled = 2,
    ScannerUnavailable = 3,
    ScannerTimeout = 4,
    ScanTimeout = 5,
    ScannerHealthCheckFailed = 6,
    SignatureDatabaseStale = 7,
    ScannerVersionInvalid = 8,
    ScannerProtocolInvalid = 9,
    ScannerResponseInvalid = 10,
    ScannerResultAmbiguous = 11,
    DocumentUnreadable = 12,
    DocumentEmpty = 13,
    DocumentTooLarge = 14,
    LeaseExpired = 15,
    OtherTransientFailure = 16,
    OtherPermanentFailure = 17,
    DocumentIntegrityMismatch = 18,
    StorageStateAmbiguous = 19,
    StoragePromotionFailed = 20
}
