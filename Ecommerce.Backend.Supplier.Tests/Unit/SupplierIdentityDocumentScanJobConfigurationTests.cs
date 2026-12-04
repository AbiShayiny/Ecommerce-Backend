using Ecommerce_Backend.Domain.Entities.Supplier;
using Ecommerce_Backend.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Xunit;

namespace Ecommerce.Backend.Supplier.Tests.Unit;

public sealed class SupplierIdentityDocumentScanJobConfigurationTests
{
    [Fact]
    public void ScanJob_StartsQueuedWithNoAttemptsOrLease()
    {
        var job = new SupplierIdentityDocumentScanJob
        {
            SupplierIdentityDocumentId = 12,
            NextAttemptAtUtc = new DateTime(2026, 12, 3, 10, 0, 0, DateTimeKind.Utc)
        };

        Assert.Equal(SupplierIdentityDocumentScanJobStatus.Queued, job.Status);
        Assert.Equal(0, job.AttemptCount);
        Assert.Null(job.LeaseId);
        Assert.Null(job.LeaseExpiresAtUtc);
        Assert.Null(job.LastFailureCode);
        Assert.Empty(job.RowVersion);
    }

    [Fact]
    public void IdentityDocument_HashIsOptionalForExistingDocuments()
    {
        var document = new SupplierIdentityDocument
        {
            SupplierId = 5,
            DocumentType = SupplierIdentityDocumentType.NicFront,
            StorageKey = "private/synthetic/front.png",
            DetectedContentType = "image/png",
            SizeBytes = 128,
            UploadedAtUtc = new DateTime(2026, 12, 3, 10, 0, 0, DateTimeKind.Utc)
        };

        Assert.Null(document.ContentSha256);
        Assert.Null(document.ScanJob);
    }

    [Fact]
    public void IdentityDocumentConfiguration_MapsNullableBoundedSha256()
    {
        using var dbContext = CreateModelOnlyContext();
        var documentType = dbContext.GetService<IDesignTimeModel>()
            .Model.FindEntityType(typeof(SupplierIdentityDocument))!;
        var hash = documentType.FindProperty(nameof(SupplierIdentityDocument.ContentSha256))!;
        var constraint = Assert.Single(documentType.GetCheckConstraints());

        Assert.True(hash.IsNullable);
        Assert.Equal(64, hash.GetMaxLength());
        Assert.Equal("nvarchar(64)", hash.GetColumnType());
        Assert.Equal("CK_SupplierIdentityDocument_ContentSha256", constraint.Name);
        Assert.Contains("IS NULL", constraint.Sql);
        Assert.Contains("DATALENGTH", constraint.Sql);
    }

    [Fact]
    public void ScanJobConfiguration_MapsRetryLeaseFailureAndRowVersion()
    {
        using var dbContext = CreateModelOnlyContext();
        var jobType = dbContext.GetService<IDesignTimeModel>()
            .Model.FindEntityType(typeof(SupplierIdentityDocumentScanJob))!;

        var status = jobType.FindProperty(nameof(SupplierIdentityDocumentScanJob.Status))!;
        var attempts = jobType.FindProperty(nameof(SupplierIdentityDocumentScanJob.AttemptCount))!;
        var dueAt = jobType.FindProperty(nameof(SupplierIdentityDocumentScanJob.NextAttemptAtUtc))!;
        var leaseId = jobType.FindProperty(nameof(SupplierIdentityDocumentScanJob.LeaseId))!;
        var leaseExpiry = jobType.FindProperty(nameof(SupplierIdentityDocumentScanJob.LeaseExpiresAtUtc))!;
        var failureCode = jobType.FindProperty(nameof(SupplierIdentityDocumentScanJob.LastFailureCode))!;
        var rowVersion = jobType.FindProperty(nameof(SupplierIdentityDocumentScanJob.RowVersion))!;

        Assert.Equal(typeof(int), status.GetProviderClrType());
        Assert.Equal(SupplierIdentityDocumentScanJobStatus.Queued, status.GetDefaultValue());
        Assert.Equal(0, attempts.GetDefaultValue());
        Assert.False(dueAt.IsNullable);
        Assert.True(leaseId.IsNullable);
        Assert.True(leaseExpiry.IsNullable);
        Assert.Equal("datetime2", dueAt.GetColumnType());
        Assert.Equal("datetime2", leaseExpiry.GetColumnType());
        Assert.True(failureCode.IsNullable);
        Assert.Equal(64, failureCode.GetMaxLength());
        Assert.True(rowVersion.IsConcurrencyToken);
        Assert.Equal(ValueGenerated.OnAddOrUpdate, rowVersion.ValueGenerated);
        Assert.Equal("rowversion", rowVersion.GetColumnType());
        Assert.Equal("CK_SupplierIdentityDocumentScanJob_AttemptCount", Assert.Single(jobType.GetCheckConstraints()).Name);
    }

    [Fact]
    public void ScanJobConfiguration_UsesRestrictiveOneToOneAndDueIndexes()
    {
        using var dbContext = CreateModelOnlyContext();
        var model = dbContext.GetService<IDesignTimeModel>().Model;
        var jobType = model.FindEntityType(typeof(SupplierIdentityDocumentScanJob))!;
        var relationship = Assert.Single(jobType.GetForeignKeys(), foreignKey =>
            foreignKey.PrincipalEntityType.ClrType == typeof(SupplierIdentityDocument));
        var documentIdIndex = Assert.Single(jobType.GetIndexes(), index =>
            index.Properties.Select(property => property.Name)
                .SequenceEqual(new[] { nameof(SupplierIdentityDocumentScanJob.SupplierIdentityDocumentId) }));
        var retryIndex = Assert.Single(jobType.GetIndexes(), index =>
            index.Properties.Select(property => property.Name)
                .SequenceEqual(new[]
                {
                    nameof(SupplierIdentityDocumentScanJob.Status),
                    nameof(SupplierIdentityDocumentScanJob.NextAttemptAtUtc)
                }));
        var leaseIndex = Assert.Single(jobType.GetIndexes(), index =>
            index.Properties.Select(property => property.Name)
                .SequenceEqual(new[]
                {
                    nameof(SupplierIdentityDocumentScanJob.Status),
                    nameof(SupplierIdentityDocumentScanJob.LeaseExpiresAtUtc)
                }));

        Assert.Equal(DeleteBehavior.Restrict, relationship.DeleteBehavior);
        Assert.True(relationship.IsUnique);
        Assert.Equal(nameof(SupplierIdentityDocument.ScanJob), relationship.PrincipalToDependent?.Name);
        Assert.True(documentIdIndex.IsUnique);
        Assert.Equal("UX_SupplierIdentityDocumentScanJob_SupplierIdentityDocumentId", documentIdIndex.GetDatabaseName());
        Assert.Equal("IX_SupplierIdentityDocumentScanJob_Status_NextAttemptAtUtc", retryIndex.GetDatabaseName());
        Assert.Equal("IX_SupplierIdentityDocumentScanJob_Status_LeaseExpiresAtUtc", leaseIndex.GetDatabaseName());
    }

    private static ApplicationDbContext CreateModelOnlyContext()
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlServer("Server=localhost;Database=NotAccessed;Integrated Security=true")
            .Options;

        return new ApplicationDbContext(options);
    }
}
