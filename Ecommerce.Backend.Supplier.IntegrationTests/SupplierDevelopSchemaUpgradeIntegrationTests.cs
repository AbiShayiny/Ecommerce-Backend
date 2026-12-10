using Ecommerce.Backend.Supplier.IntegrationTests.Infrastructure;
using Ecommerce_Backend.Infrastructure.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Ecommerce.Backend.Supplier.IntegrationTests;

public sealed class SupplierDevelopSchemaUpgradeIntegrationTests(SupplierIntegrationFixture fixture)
    : IClassFixture<SupplierIntegrationFixture>
{
    private const string LastPreReconciliationMigration = "20261203170112_AddSupplierReapplicationAndDocumentHistory";

    [Fact]
    public async Task ForwardReconciliationPreservesAndMapsSyntheticDevelopAndLegacyRecords()
    {
        await using var ownedDatabase = await OwnedUpgradeDatabase.CreateAsync(
            fixture.GetTestConnectionString(), fixture.DatabaseName);
        Console.WriteLine($"Synthetic migration upgrade database: {ownedDatabase.DatabaseName}; ownership verified by upgrade fixture.");
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlServer(ownedDatabase.ConnectionString)
            .Options;
        await using var db = new ApplicationDbContext(options);

        var migrations = db.Database.GetMigrations().ToArray();
        Assert.Contains(LastPreReconciliationMigration, migrations);
        await db.Database.MigrateAsync(LastPreReconciliationMigration);
        Assert.Equal(LastPreReconciliationMigration, (await db.Database.GetAppliedMigrationsAsync()).Last());

        var legacyUserId = Guid.NewGuid();
        var adminUserId = Guid.NewGuid();
        var operationId = Guid.NewGuid();
        var legacySupplierId = 501;
        var canonicalSupplierId = 25;
        var rejectionReason = "Synthetic migration fixture rejection.";
        var businessName = $"Synthetic legacy supplier {Guid.NewGuid():N}";
        var registrationNumber = $"UP-{Guid.NewGuid():N}";
        var storageKey = $"synthetic-upgrade-{Guid.NewGuid():N}";
        var nowUtc = DateTime.UtcNow;
        await SeedPreReconciliationDataAsync(
            ownedDatabase.ConnectionString, legacyUserId, adminUserId, operationId,
            legacySupplierId, canonicalSupplierId, businessName, registrationNumber,
            rejectionReason, storageKey, nowUtc);

        await db.Database.MigrateAsync();
        var applied = (await db.Database.GetAppliedMigrationsAsync()).ToArray();
        Assert.Equal(migrations, applied);

        await using var connection = new SqlConnection(ownedDatabase.ConnectionString);
        await connection.OpenAsync();
        Assert.Equal(ownedDatabase.DatabaseName, Convert.ToString(await new SqlCommand("SELECT DB_NAME()", connection).ExecuteScalarAsync()));
        Assert.Contains("20261209181132_AddReviewOperationReceipts", migrations);
        Assert.Equal(1, await ScalarIntAsync(connection, "SELECT COUNT(*) FROM sys.indexes WHERE object_id=OBJECT_ID(N'dbo.ReviewOperationReceipts') AND is_primary_key=1;"));
        Assert.Equal(0, await ScalarIntAsync(connection, "SELECT COUNT(*) FROM sys.foreign_keys WHERE parent_object_id=OBJECT_ID(N'dbo.ReviewOperationReceipts');"));
        var receiptId = Guid.NewGuid();
        await using (var insert = connection.CreateCommand())
        {
            insert.CommandText = "INSERT dbo.ReviewOperationReceipts (OperationId,BuyerUserId,RequestHash,Action,OrderId,ProductId,ReviewId,VersionTicks,CompletedAtUtc) VALUES (@Id,@Buyer,@Hash,'delete',@OrderId,1,9223372036854775807,NULL,SYSDATETIMEOFFSET())";
            insert.Parameters.AddWithValue("@Id", receiptId);
            insert.Parameters.AddWithValue("@Buyer", Guid.NewGuid());
            insert.Parameters.AddWithValue("@Hash", new byte[32]);
            insert.Parameters.AddWithValue("@OrderId", Guid.NewGuid());
            Assert.Equal(1, await insert.ExecuteNonQueryAsync());
            var duplicate = await Assert.ThrowsAsync<SqlException>(() => insert.ExecuteNonQueryAsync());
            Assert.Contains(duplicate.Number, new[] { 2601, 2627 });
        }
        Assert.Equal(1, await ScalarIntAsync(connection, "SELECT COUNT(*) FROM dbo.ReviewOperationReceipts WHERE OperationId=@Id AND Action='delete';", ("@Id", receiptId)));
        Assert.Equal(1, await ScalarIntAsync(connection,
            "SELECT COUNT(*) FROM dbo.Suppliers WHERE Id=25 AND ApplicationUserId=@UserId AND BusinessName=@BusinessName AND Address=N'Synthetic shared address' AND BusinessRegistrationNumber=@RegistrationNumber AND ApprovalStatus=3 AND RejectionReason=@Reason;",
            ("@UserId", legacyUserId), ("@BusinessName", businessName), ("@RegistrationNumber", registrationNumber), ("@Reason", rejectionReason)));
        Assert.Equal(1, await ScalarIntAsync(connection,
            "SELECT COUNT(*) FROM SupplierLegacy.Supplier WHERE Id=501 AND ApplicationUserId=@UserId;", ("@UserId", legacyUserId)));
        Assert.Equal(1, await ScalarIntAsync(connection,
            "SELECT COUNT(*) FROM dbo.SupplierCategory association JOIN dbo.Categories category ON category.Id=association.CategoryId WHERE association.SupplierId=25 AND category.Name=N'Synthetic Legacy Selectable';"));
        Assert.Equal(1, await ScalarIntAsync(connection,
            "SELECT COUNT(*) FROM dbo.SupplierIdentityDocument WHERE SupplierId=25 AND DocumentType=1 AND ScanStatus=1 AND ContentSha256 IS NULL AND StorageKey=@StorageKey;",
            ("@StorageKey", storageKey)));
        Assert.Equal(1, await ScalarIntAsync(connection,
            "SELECT COUNT(*) FROM dbo.SupplierIdentityDocumentScanJob job JOIN dbo.SupplierIdentityDocument document ON document.Id=job.SupplierIdentityDocumentId WHERE document.SupplierId=25 AND job.Status=1;"));
        Assert.Equal(1, await ScalarIntAsync(connection,
            "SELECT COUNT(*) FROM dbo.SupplierRegistrationOperation WHERE Id=@OperationId AND SupplierId=25 AND Status=2;",
            ("@OperationId", operationId)));
        Assert.Equal(1, await ScalarIntAsync(connection,
            "SELECT COUNT(*) FROM dbo.SupplierReviewHistory WHERE SupplierId=25 AND PreviousApprovalStatus=1 AND ResultingApprovalStatus=3 AND RejectionReason=@Reason AND ReviewedByAdminId=@AdminId;",
            ("@Reason", rejectionReason), ("@AdminId", adminUserId)));
        Assert.Equal(1, await ScalarIntAsync(connection,
            "SELECT COUNT(*) FROM dbo.SupplierIdentityDocumentAccessAudit WHERE SupplierId=25 AND AccessedByAdminId=@AdminId;",
            ("@AdminId", adminUserId)));
        Assert.Equal(1, await ScalarIntAsync(connection,
            "SELECT COUNT(*) FROM dbo.SupplierReapplicationHistory WHERE SupplierId=25 AND OperationId=@OperationId AND PreviousApprovalStatus=3 AND ResultingApprovalStatus=1;",
            ("@OperationId", operationId)));
        Assert.Equal(1, await ScalarIntAsync(connection,
            "SELECT COUNT(*) FROM dbo.Categories WHERE Code=N'electronics' AND ParentId IS NULL AND IsActive=1;"));
        Assert.Equal(1, await ScalarIntAsync(connection,
            "SELECT COUNT(*) FROM SupplierLegacy.Category WHERE Id=102 AND Name=N'Synthetic Legacy Selectable' AND ParentCategoryId=101;"));
        Assert.Equal(0, await ScalarIntAsync(connection, "SELECT COUNT(*) FROM dbo.SupplierApprovalAudits;"));
        Assert.Equal(0, await ScalarIntAsync(connection,
            "SELECT COUNT(*) FROM dbo.SupplierIdentityDocument WHERE SupplierId=25 AND ScanStatus=2;"));
        await db.Database.MigrateAsync("20261209044025_CompleteReverseBidding");
        Assert.Equal(1, await ScalarIntAsync(connection, "SELECT CASE WHEN OBJECT_ID(N'dbo.ReviewOperationReceipts') IS NULL THEN 1 ELSE 0 END;"));
        Assert.Equal(1, await ScalarIntAsync(connection, "SELECT COUNT(*) FROM SupplierLegacy.Category WHERE Id=102 AND Name=N'Synthetic Legacy Selectable';"));
        await db.Database.MigrateAsync();
        Assert.Equal(0, await ScalarIntAsync(connection, "SELECT COUNT(*) FROM dbo.ReviewOperationReceipts;"));
        var ownedDatabaseName = ownedDatabase.DatabaseName;
        await ownedDatabase.DisposeAsync();
        Assert.True(await OwnedUpgradeDatabase.IsAbsentAsync(ownedDatabaseName));
        Console.WriteLine($"Synthetic migration upgrade database cleanup verified: {ownedDatabaseName}.");
    }

    private static async Task SeedPreReconciliationDataAsync(
        string connectionString,
        Guid legacyUserId,
        Guid adminUserId,
        Guid operationId,
        int legacySupplierId,
        int canonicalSupplierId,
        string businessName,
        string registrationNumber,
        string rejectionReason,
        string storageKey,
        DateTime nowUtc)
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT dbo.AspNetUsers
                (Id,IsActive,TokenVersion,UserName,NormalizedUserName,Email,NormalizedEmail,EmailConfirmed,
                 PhoneNumberConfirmed,TwoFactorEnabled,LockoutEnabled,AccessFailedCount)
            VALUES
                (@LegacyUserId,1,0,N'legacy-upgrade-user',N'LEGACY-UPGRADE-USER',N'legacy-upgrade@integration.test',N'LEGACY-UPGRADE@INTEGRATION.TEST',1,0,0,0,0),
                (@AdminUserId,1,0,N'admin-upgrade-user',N'ADMIN-UPGRADE-USER',N'admin-upgrade@integration.test',N'ADMIN-UPGRADE@INTEGRATION.TEST',1,0,0,0,0);

            SET IDENTITY_INSERT dbo.Suppliers ON;
            INSERT dbo.Suppliers(Id,BusinessName,OwnerContactName,ApplicationUserId,Phone,District,ApprovalStatus,Address)
            VALUES(@CanonicalSupplierId,@BusinessName,N'Synthetic migration owner',@LegacyUserId,N'0111234567',N'Colombo',3,N'Synthetic shared address');
            SET IDENTITY_INSERT dbo.Suppliers OFF;

            INSERT dbo.Categories(Code,Name,ParentId,IsActive) VALUES(N'electronics',N'Electronics',NULL,1);

            SET IDENTITY_INSERT dbo.Supplier ON;
            INSERT dbo.Supplier
                (Id,ApplicationUserId,BusinessName,OwnerContactName,Phone,District,CompanyDescription,
                 BusinessRegistrationNumber,BusinessType,BusinessOfficialMail,BusinessAddress,CityOrTown,
                 OwnerResidentialAddress,OwnerNicNumber,OwnerMobileNumber,ApprovalStatus,RejectionReason)
            VALUES
                (@LegacySupplierId,@LegacyUserId,@BusinessName,N'Synthetic migration owner',N'0111234567',N'Colombo',
                 N'Synthetic legacy description',@RegistrationNumber,N'Retail',N'business-upgrade@integration.test',
                 N'Synthetic shared address',N'Colombo',N'Synthetic private address',N'SYNTHETIC-NIC-ONLY',N'0771234567',3,@RejectionReason);
            SET IDENTITY_INSERT dbo.Supplier OFF;

            SET IDENTITY_INSERT dbo.Category ON;
            INSERT dbo.Category(Id,Name,Description,ParentCategoryId,IsActive)
            VALUES
                (100,N'Electronics',N'Synthetic legacy root',NULL,1),
                (101,N'Synthetic Legacy Parent',N'Synthetic parent',100,1),
                (102,N'Synthetic Legacy Selectable',N'Synthetic selectable leaf',101,1);
            SET IDENTITY_INSERT dbo.Category OFF;

            INSERT dbo.SupplierCategory(SupplierId,CategoryId) VALUES(@LegacySupplierId,102);
            INSERT dbo.SupplierIdentityDocument
                (SupplierId,DocumentType,StorageKey,DetectedContentType,SizeBytes,UploadedAtUtc,ScanStatus,ContentSha256)
            VALUES(@LegacySupplierId,1,@StorageKey,N'image/jpeg',123,@NowUtc,1,NULL);
            INSERT dbo.SupplierIdentityDocumentScanJob
                (SupplierIdentityDocumentId,Status,AttemptCount,NextAttemptAtUtc)
            VALUES(SCOPE_IDENTITY(),1,0,@NowUtc);

            INSERT dbo.SupplierRegistrationOperation(Id,CreatedAtUtc,LastActivityAtUtc,Status,SupplierId)
            VALUES(@OperationId,@NowUtc,@NowUtc,2,@LegacySupplierId);
            INSERT dbo.SupplierReviewHistory
                (SupplierId,PreviousApprovalStatus,ResultingApprovalStatus,RejectionReason,ReviewedByAdminId,ReviewedAtUtc)
            VALUES(@LegacySupplierId,1,3,@RejectionReason,@AdminUserId,@NowUtc);
            INSERT dbo.SupplierIdentityDocumentAccessAudit(SupplierId,DocumentType,AccessedByAdminId,AccessedAtUtc)
            VALUES(@LegacySupplierId,1,@AdminUserId,@NowUtc);
            INSERT dbo.SupplierReapplicationHistory
                (SupplierId,OperationId,PreviousApprovalStatus,ResultingApprovalStatus,PreviousRejectionReason,ReappliedAtUtc)
            VALUES(@LegacySupplierId,@OperationId,3,1,@RejectionReason,@NowUtc);
            """;
        command.Parameters.AddWithValue("@LegacyUserId", legacyUserId);
        command.Parameters.AddWithValue("@AdminUserId", adminUserId);
        command.Parameters.AddWithValue("@LegacySupplierId", legacySupplierId);
        command.Parameters.AddWithValue("@CanonicalSupplierId", canonicalSupplierId);
        command.Parameters.AddWithValue("@BusinessName", businessName);
        command.Parameters.AddWithValue("@RegistrationNumber", registrationNumber);
        command.Parameters.AddWithValue("@RejectionReason", rejectionReason);
        command.Parameters.AddWithValue("@StorageKey", storageKey);
        command.Parameters.AddWithValue("@OperationId", operationId);
        command.Parameters.AddWithValue("@NowUtc", nowUtc);
        await command.ExecuteNonQueryAsync();
    }

    private static async Task<int> ScalarIntAsync(
        SqlConnection connection, string sql, params (string Name, object Value)[] parameters)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        foreach (var (name, value) in parameters) command.Parameters.AddWithValue(name, value);
        return Convert.ToInt32(await command.ExecuteScalarAsync());
    }

    private sealed class OwnedUpgradeDatabase : IAsyncDisposable
    {
        private readonly Guid _ownerToken = Guid.NewGuid();
        private bool _created;
        private bool _markerCreated;

        private OwnedUpgradeDatabase(string connectionString, string databaseName)
        {
            ConnectionString = connectionString;
            DatabaseName = databaseName;
        }

        internal string ConnectionString { get; }
        internal string DatabaseName { get; }

        internal static async Task<bool> IsAbsentAsync(string databaseName)
        {
            var builder = new SqlConnectionStringBuilder { DataSource = @"(localdb)\MSSQLLocalDB", InitialCatalog = "master", IntegratedSecurity = true, Encrypt = true, TrustServerCertificate = true };
            await using var master = new SqlConnection(builder.ConnectionString);
            await master.OpenAsync();
            await using var command = master.CreateCommand();
            command.CommandText = "SELECT DB_ID(@Name)";
            command.Parameters.AddWithValue("@Name", databaseName);
            return await command.ExecuteScalarAsync() is null or DBNull;
        }

        internal static async Task<OwnedUpgradeDatabase> CreateAsync(string fixtureConnection, string fixtureDatabase)
        {
            var source = new SqlConnectionStringBuilder(fixtureConnection);
            if (!string.Equals(source.DataSource, @"(localdb)\MSSQLLocalDB", StringComparison.OrdinalIgnoreCase)
                || !string.Equals(source.InitialCatalog, fixtureDatabase, StringComparison.Ordinal)
                || fixtureDatabase.Contains("EcommerceDB", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("The reconciliation test must derive only from the verified fixture LocalDB connection.");

            var name = $"EcommerceSupplierUpgrade_{Guid.NewGuid():N}";
            var target = new SqlConnectionStringBuilder(source.ConnectionString) { InitialCatalog = name };
            var owned = new OwnedUpgradeDatabase(target.ConnectionString, name);
            var masterBuilder = new SqlConnectionStringBuilder(target.ConnectionString) { InitialCatalog = "master" };
            await using var master = new SqlConnection(masterBuilder.ConnectionString);
            await master.OpenAsync();
            if (!string.Equals(Convert.ToString(await new SqlCommand("SELECT DB_NAME()", master).ExecuteScalarAsync()), "master", StringComparison.Ordinal))
                throw new InvalidOperationException("Unable to verify LocalDB master connection.");
            await using (var exists = master.CreateCommand())
            {
                exists.CommandText = "SELECT DB_ID(@Name)";
                exists.Parameters.AddWithValue("@Name", name);
                if (await exists.ExecuteScalarAsync() is not null and not DBNull)
                    throw new InvalidOperationException("The unique migration-test database name already exists.");
            }
            await using (var create = master.CreateCommand())
            {
                create.CommandText = $"CREATE DATABASE [{name}]";
                await create.ExecuteNonQueryAsync();
                owned._created = true;
            }
            await using var targetConnection = new SqlConnection(owned.ConnectionString);
            await targetConnection.OpenAsync();
            if (!string.Equals(Convert.ToString(await new SqlCommand("SELECT DB_NAME()", targetConnection).ExecuteScalarAsync()), name, StringComparison.Ordinal))
                throw new InvalidOperationException("The migration test connected to a different database.");
            await using var marker = targetConnection.CreateCommand();
            marker.CommandText = "CREATE TABLE dbo.__SupplierUpgradeOwnership(OwnerToken uniqueidentifier NOT NULL PRIMARY KEY, DatabaseName nvarchar(128) NOT NULL); INSERT dbo.__SupplierUpgradeOwnership VALUES(@Owner,@Name);";
            marker.Parameters.AddWithValue("@Owner", owned._ownerToken);
            marker.Parameters.AddWithValue("@Name", name);
            await marker.ExecuteNonQueryAsync();
            owned._markerCreated = true;
            return owned;
        }

        public async ValueTask DisposeAsync()
        {
            if (!_created) return;
            if (!_markerCreated) throw new InvalidOperationException("The upgrade database lacks its ownership marker; it was retained.");
            var masterBuilder = new SqlConnectionStringBuilder(ConnectionString) { InitialCatalog = "master" };
            await using var master = new SqlConnection(masterBuilder.ConnectionString);
            await master.OpenAsync();
            await using (var verify = new SqlConnection(ConnectionString))
            {
                await verify.OpenAsync();
                if (!string.Equals(Convert.ToString(await new SqlCommand("SELECT DB_NAME()", verify).ExecuteScalarAsync()), DatabaseName, StringComparison.Ordinal))
                    throw new InvalidOperationException("Refusing to clean up a different database.");
                await using var ownership = verify.CreateCommand();
                ownership.CommandText = "SELECT COUNT(*) FROM dbo.__SupplierUpgradeOwnership WHERE OwnerToken=@Owner AND DatabaseName=@Name";
                ownership.Parameters.AddWithValue("@Owner", _ownerToken);
                ownership.Parameters.AddWithValue("@Name", DatabaseName);
                if (Convert.ToInt32(await ownership.ExecuteScalarAsync()) != 1)
                    throw new InvalidOperationException("Refusing to clean up a database without this test's ownership marker.");
            }
            await using var cleanup = master.CreateCommand();
            cleanup.CommandText = $"ALTER DATABASE [{DatabaseName}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{DatabaseName}];";
            await cleanup.ExecuteNonQueryAsync();
            _created = false;
        }
    }
}
