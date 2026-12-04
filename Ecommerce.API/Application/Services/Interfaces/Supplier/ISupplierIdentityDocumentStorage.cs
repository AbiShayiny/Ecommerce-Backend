namespace Ecommerce_Backend.Application.Services.Interfaces.Supplier;

/// <summary>Filesystem observations only; does not establish database completion or ownership.</summary>
public enum SupplierIdentityDocumentStorageState
{
    Absent,
    PartialOnly,
    StagedOnly,
    Both
}

[Flags]
public enum SupplierIdentityDocumentPromotionState
{
    None = 0,
    Staged = 1,
    Partial = 2,
    Final = 4
}

public interface ISupplierIdentityDocumentStorage
{
    /// <summary>
    /// Inspects a key obtained from an authoritative reservation while the caller holds
    /// its operation lock. Does not create directories or alter document files. Missing
    /// storage infrastructure and inaccessible files remain exceptions. The two observations
    /// are not an atomic snapshot against non-cooperating filesystem changes.
    /// </summary>
    Task<SupplierIdentityDocumentStorageState> InspectAsync(string storageKey, CancellationToken cancellationToken);

    /// <summary>Inspects staged, partial and final files without changing them.</summary>
    Task<SupplierIdentityDocumentPromotionState> InspectPromotionStateAsync(
        string storageKey,
        CancellationToken cancellationToken);

    /// <summary>Generates an opaque server-side key without writing to storage.</summary>
    string GenerateStorageKey();
    Task<string> StageAsync(Stream source, CancellationToken cancellationToken);
    /// <summary>
    /// Stages without overwriting. The caller must verify the operation, document type,
    /// reserved key and operation state against durable reservations first.
    /// Key syntax alone does not establish ownership; never pass a client-selected key.
    /// </summary>
    Task StageAsync(string reservedStorageKey, Stream source, CancellationToken cancellationToken);
    Task<Stream> OpenStagedReadAsync(string storageKey, CancellationToken cancellationToken);
    /// <summary>Promotes a staged file after the caller has validated and scanned it.</summary>
    Task PromoteAsync(string storageKey, CancellationToken cancellationToken);
    Task<Stream> OpenReadAsync(string storageKey, CancellationToken cancellationToken);
    Task DeleteStagedAsync(string storageKey, CancellationToken cancellationToken);
    Task DeleteAsync(string storageKey, CancellationToken cancellationToken);
}
