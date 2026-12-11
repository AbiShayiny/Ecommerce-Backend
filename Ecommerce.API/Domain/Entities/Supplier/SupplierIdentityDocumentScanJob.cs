namespace Ecommerce_Backend.Domain.Entities.Supplier;

public sealed class SupplierIdentityDocumentScanJob
{
    public int Id { get; private set; }
    public required int SupplierIdentityDocumentId { get; set; }
    public SupplierIdentityDocument? SupplierIdentityDocument { get; set; }
    public SupplierIdentityDocumentScanJobStatus Status { get; set; } = SupplierIdentityDocumentScanJobStatus.Queued;
    public int AttemptCount { get; set; }
    public required DateTime NextAttemptAtUtc { get; set; }
    public Guid? LeaseId { get; set; }
    public DateTime? LeaseExpiresAtUtc { get; set; }
    public string? LastFailureCode { get; set; }
    public byte[] RowVersion { get; private set; } = Array.Empty<byte>();

    public bool TryClaim(DateTime nowUtc, Guid leaseId, TimeSpan leaseDuration, int maximumAttempts)
    {
        EnsureUtc(nowUtc, nameof(nowUtc));
        if (leaseId == Guid.Empty)
        {
            throw new ArgumentException("A non-empty scan lease ID is required.", nameof(leaseId));
        }

        if (leaseDuration <= TimeSpan.Zero || maximumAttempts < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(leaseDuration));
        }

        if (Status is not (SupplierIdentityDocumentScanJobStatus.Queued
                or SupplierIdentityDocumentScanJobStatus.RetryScheduled)
            || NextAttemptAtUtc > nowUtc
            || AttemptCount >= maximumAttempts)
        {
            return false;
        }

        Status = SupplierIdentityDocumentScanJobStatus.Leased;
        AttemptCount++;
        LeaseId = leaseId;
        LeaseExpiresAtUtc = nowUtc.Add(leaseDuration);
        return true;
    }

    public bool TryComplete(Guid leaseId, DateTime nowUtc)
    {
        EnsureUtc(nowUtc, nameof(nowUtc));
        if (!OwnsActiveLease(leaseId, nowUtc))
        {
            return false;
        }

        Status = SupplierIdentityDocumentScanJobStatus.Completed;
        LastFailureCode = null;
        ClearLease();
        return true;
    }

    public bool TryRenewLease(Guid leaseId, DateTime nowUtc, TimeSpan leaseDuration)
    {
        EnsureUtc(nowUtc, nameof(nowUtc));
        if (leaseDuration <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(leaseDuration));
        }

        if (!OwnsActiveLease(leaseId, nowUtc))
        {
            return false;
        }

        LeaseExpiresAtUtc = nowUtc.Add(leaseDuration);
        return true;
    }

    public bool TryMoveToManualReview(
        Guid leaseId,
        DateTime nowUtc,
        SupplierIdentityDocumentScanJobFailureCode failureCode)
    {
        EnsureUtc(nowUtc, nameof(nowUtc));
        EnsureFailureCode(failureCode);
        if (!OwnsActiveLease(leaseId, nowUtc))
        {
            return false;
        }

        Status = SupplierIdentityDocumentScanJobStatus.ManualReview;
        LastFailureCode = failureCode.ToString();
        ClearLease();
        return true;
    }

    public bool TryRecordFailure(
        Guid leaseId,
        DateTime nowUtc,
        SupplierIdentityDocumentScanJobFailureCode failureCode,
        bool transient,
        int maximumAttempts,
        DateTime retryAtUtc)
    {
        EnsureUtc(nowUtc, nameof(nowUtc));
        EnsureUtc(retryAtUtc, nameof(retryAtUtc));
        EnsureFailureCode(failureCode);
        if (maximumAttempts < 1 || retryAtUtc < nowUtc)
        {
            throw new ArgumentOutOfRangeException(nameof(maximumAttempts));
        }

        if (!OwnsActiveLease(leaseId, nowUtc))
        {
            return false;
        }

        LastFailureCode = failureCode.ToString();
        if (transient && AttemptCount < maximumAttempts)
        {
            Status = SupplierIdentityDocumentScanJobStatus.RetryScheduled;
            NextAttemptAtUtc = retryAtUtc;
        }
        else
        {
            Status = SupplierIdentityDocumentScanJobStatus.ManualReview;
        }

        ClearLease();
        return true;
    }

    public bool TryRecoverExpiredLease(
        DateTime nowUtc,
        int maximumAttempts,
        DateTime retryAtUtc)
    {
        EnsureUtc(nowUtc, nameof(nowUtc));
        EnsureUtc(retryAtUtc, nameof(retryAtUtc));
        if (maximumAttempts < 1 || retryAtUtc < nowUtc)
        {
            throw new ArgumentOutOfRangeException(nameof(maximumAttempts));
        }

        if (Status != SupplierIdentityDocumentScanJobStatus.Leased
            || LeaseExpiresAtUtc is not DateTime leaseExpiresAtUtc
            || leaseExpiresAtUtc > nowUtc)
        {
            return false;
        }

        LastFailureCode = SupplierIdentityDocumentScanJobFailureCode.LeaseExpired.ToString();
        if (AttemptCount < maximumAttempts)
        {
            Status = SupplierIdentityDocumentScanJobStatus.RetryScheduled;
            NextAttemptAtUtc = retryAtUtc;
        }
        else
        {
            Status = SupplierIdentityDocumentScanJobStatus.ManualReview;
        }

        ClearLease();
        return true;
    }

    /// <summary>
    /// Invalidates every worker lease for the superseded document bytes and schedules
    /// the replacement content from the beginning. Caller must hold the SQL row lock.
    /// </summary>
    public void ResetForReplacement(DateTime nowUtc)
    {
        EnsureUtc(nowUtc, nameof(nowUtc));
        Status = SupplierIdentityDocumentScanJobStatus.Queued;
        AttemptCount = 0;
        NextAttemptAtUtc = nowUtc;
        LeaseId = null;
        LeaseExpiresAtUtc = null;
        LastFailureCode = null;
    }

    private bool OwnsActiveLease(Guid leaseId, DateTime nowUtc)
        => leaseId != Guid.Empty
            && Status == SupplierIdentityDocumentScanJobStatus.Leased
            && LeaseId == leaseId
            && LeaseExpiresAtUtc is DateTime leaseExpiresAtUtc
            && leaseExpiresAtUtc > nowUtc;

    private void ClearLease()
    {
        LeaseId = null;
        LeaseExpiresAtUtc = null;
    }

    private static void EnsureUtc(DateTime value, string parameterName)
    {
        if (value.Kind != DateTimeKind.Utc)
        {
            throw new ArgumentException("Scan job timestamps must be UTC.", parameterName);
        }
    }

    private static void EnsureFailureCode(SupplierIdentityDocumentScanJobFailureCode failureCode)
    {
        if (!Enum.IsDefined(failureCode))
        {
            throw new ArgumentOutOfRangeException(nameof(failureCode));
        }
    }
}
