using System.Data.Common;
using System.Net.Http.Json;
using System.Runtime.ExceptionServices;
using System.Security.Cryptography;
using System.IdentityModel.Tokens.Jwt;
using Ecommerce_Backend;
using Ecommerce_Backend.Application.DTOs.Auth;
using Ecommerce_Backend.Application.DTOs.Supplier;
using Ecommerce_Backend.Application.Repositories.Interfaces.Supplier;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Ecommerce_Backend.Application.Services.Interfaces.Chatbot;
using Ecommerce_Backend.Application.Services.Interfaces.Email;
using Ecommerce_Backend.Application.Services.Interfaces.Supplier;
using Ecommerce_Backend.Application.Services.Interfaces.Product;
using Ecommerce_Backend.Domain.Constants;
using Ecommerce_Backend.Configuration;
using Ecommerce_Backend.Domain.Entities.Buyer;
using Ecommerce_Backend.Domain.Entities.Category;
using Ecommerce_Backend.Domain.Entities.Identity;
using Ecommerce_Backend.Domain.Entities.Supplier;
using Ecommerce_Backend.Domain.Enums.Supplier;
using Ecommerce_Backend.Infrastructure.Data;
using Ecommerce_Backend.Infrastructure.ExternalServices.FileStorage;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using SkiaSharp;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.IdentityModel.Tokens;
using Xunit;
using SupplierEntity = Ecommerce_Backend.Domain.Entities.Supplier.Supplier;

namespace Ecommerce.Backend.Supplier.IntegrationTests.Infrastructure;

public sealed class SupplierIntegrationFixture : IAsyncLifetime
{
    private const string LocalDbDataSource = @"(localdb)\MSSQLLocalDB";
private readonly Guid _ownerToken = Guid.NewGuid();
    private readonly string _databaseName = $"EcommerceSupplierIntegration_{Guid.NewGuid():N}";
    private readonly string _storageName = $"EcommerceSupplierIntegration_{Guid.NewGuid():N}";
    private readonly string _productImageStorageName = $"EcommerceSupplierIntegrationProductImages_{Guid.NewGuid():N}";
    private readonly string _storageRoot;
    private readonly string _productImageStorageRoot;
    private readonly string _testSigningKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(64));
    private readonly IntegrationDbCommandInterceptor _commandInterceptor = new();
    private readonly IntegrationProductImageCommitInterceptor _productImageCommitInterceptor = new();
    private readonly IntegrationProductImageVerificationInterceptor _productImageVerificationInterceptor = new();
    private readonly IntegrationReviewConcurrencyInterceptor _reviewConcurrencyInterceptor = new();
    private readonly IntegrationSupplierProfileConcurrencyInterceptor _supplierProfileConcurrencyInterceptor = new();
    private readonly IntegrationAdminProfileConcurrencyInterceptor _adminProfileConcurrencyInterceptor = new();
    private readonly IntegrationSupplierReapplicationReviewConcurrencyInterceptor _reapplicationReviewConcurrencyInterceptor = new();
    private readonly FakePasswordResetEmailSender _passwordResetEmailSender = new();
    private readonly RecordingProductImageMalwareScanner _productImageMalwareScanner = new();
    private string? _testConnectionString;
    private bool _databaseCreated;
    private bool _ownershipMarkerCreated;
    private bool _storageCreated;
    private bool _productImageStorageCreated;
    private SupplierIntegrationWebApplicationFactory? _factory;
    private HttpClient? _client;

    public SupplierIntegrationFixture()
    {
        _storageRoot = Path.GetFullPath(Path.Combine(Path.GetTempPath(), _storageName));
        _productImageStorageRoot = Path.GetFullPath(Path.Combine(Path.GetTempPath(), _productImageStorageName));
        Console.WriteLine($"Synthetic integration fixture database: {_databaseName}; ownership token is held privately by the fixture.");
    }

    public string DatabaseName => _databaseName;
    // Test-only configuration; the production origin policy is unchanged.
    public string FrontendOrigin { get; set; } = "https://integration.test";
    public bool UseDisabledSmtp { get; set; }
    public bool EnableSyntheticPaymentReceiptLookup { get; set; }
    public bool EnableSyntheticAssistantReceiptLookup { get; set; }
    public bool EnableSyntheticDurablePaymentRecovery { get; set; }
    public string StorageRoot => _storageRoot;
    public string ProductImageStorageRoot => _productImageStorageRoot;
    public int RegistrationCategoryId { get; private set; }
    public Guid AdminUserId { get; private set; }
    public string AdminEmail { get; private set; } = string.Empty;
    public string AdminPassword { get; } = "AdminIntegrationPassword-LocalDB-2026!";
    public FakePasswordResetEmailSender PasswordResetEmailSender => _passwordResetEmailSender;
    public RecordingProductImageMalwareScanner ProductImageMalwareScanner => _productImageMalwareScanner;
    public IntegrationAssistantAiProvider AssistantAiProvider =>
        _factory?.Services.GetRequiredService<IntegrationAssistantAiProvider>() ??
        throw new InvalidOperationException("Fixture is not initialized.");
    public string AdminAccessToken { get; private set; } = string.Empty;
    public HttpClient Client => _client ?? throw new InvalidOperationException("Fixture is not initialized.");
    public IServiceProvider Services => _factory?.Services ?? throw new InvalidOperationException("Fixture is not initialized.");
    internal IntegrationDbCommandInterceptor CommandInterceptor => _commandInterceptor;
    internal IntegrationProductImageCommitInterceptor ProductImageCommitInterceptor => _productImageCommitInterceptor;
    internal IntegrationProductImageVerificationInterceptor ProductImageVerificationInterceptor => _productImageVerificationInterceptor;
    internal IntegrationReviewConcurrencyInterceptor ReviewConcurrencyInterceptor => _reviewConcurrencyInterceptor;
    internal IntegrationSupplierProfileConcurrencyInterceptor SupplierProfileConcurrencyInterceptor => _supplierProfileConcurrencyInterceptor;
    internal IntegrationAdminProfileConcurrencyInterceptor AdminProfileConcurrencyInterceptor => _adminProfileConcurrencyInterceptor;
    internal IntegrationSupplierReapplicationReviewConcurrencyInterceptor ReapplicationReviewConcurrencyInterceptor =>
        _reapplicationReviewConcurrencyInterceptor;

    public async Task InitializeAsync()
    {
        try
        {
            await CreateAndVerifyDatabaseAsync();
            await ApplyExpectedMigrationsAsync();
            if (EnableSyntheticDurablePaymentRecovery)
            {
                await EnsureSyntheticRecoverySchemaAsync();
            }
            await SeedRegistrationCategoryAsync();
            CreatePrivateStorageRoot();
            CreatePrivateProductImageStorageRoot();

            _factory = new SupplierIntegrationWebApplicationFactory(
                GetTestConnectionString(), _storageRoot, _productImageStorageRoot, _testSigningKey,
                _productImageMalwareScanner, _commandInterceptor, _productImageCommitInterceptor,
                _productImageVerificationInterceptor,
                _reviewConcurrencyInterceptor, _supplierProfileConcurrencyInterceptor,
                _adminProfileConcurrencyInterceptor, _reapplicationReviewConcurrencyInterceptor, _passwordResetEmailSender, FrontendOrigin, UseDisabledSmtp, EnableSyntheticPaymentReceiptLookup, EnableSyntheticAssistantReceiptLookup, EnableSyntheticDurablePaymentRecovery);
            using (_factory.OverrideProcessEnvironmentForStartup())
            {
                _client = _factory.CreateClient(new WebApplicationFactoryClientOptions
                {
                    BaseAddress = new Uri("https://localhost"),
                    AllowAutoRedirect = false,
                    HandleCookies = false
                });
            }

            await VerifyApplicationIsolationAsync();
            await EnsureRoleAsync(UserRoles.Supplier);
            (AdminUserId, AdminEmail) = await CreateUserAsync(UserRoles.Admin, password: AdminPassword);
            AdminAccessToken = await LoginAsync(AdminEmail, AdminPassword);
        }
        catch (Exception initializationFailure)
        {
            try
            {
                await CleanupAllOwnedResourcesAsync();
            }
            catch (Exception cleanupFailure)
            {
                throw new AggregateException(
                    "Integration fixture initialization failed and owned-resource cleanup was incomplete.",
                    initializationFailure,
                    cleanupFailure);
            }

            throw;
        }
    }

    public Task DisposeAsync() => CleanupAllOwnedResourcesAsync();

    public async Task<TestSupplierAccount> CreateSupplierAsync(
        SupplierApprovalStatus status = SupplierApprovalStatus.Pending,
        bool isActive = true,
        string? rejectionReason = null,
        IReadOnlyCollection<int>? categoryIds = null)
    {
        var (userId, email) = await CreateUserAsync(UserRoles.Supplier, isActive);
        await using var scope = _factory!.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var supplier = CreateSupplierProfile(userId, status, rejectionReason);
        await db.Set<SupplierEntity>().AddAsync(supplier);
        await db.SaveChangesAsync();

        if (categoryIds is { Count: > 0 })
        {
            await db.Set<SupplierCategory>().AddRangeAsync(categoryIds.Select(id => new SupplierCategory
            {
                SupplierId = supplier.Id,
                CategoryId = id
            }));
            await db.SaveChangesAsync();
        }

        return new TestSupplierAccount(userId, supplier.Id, email, "SupplierIntegrationPassword-LocalDB-2026!");
    }

    public async Task EnsureCurrentDocumentsPassedBySyntheticScanAsync(int supplierId)
    {
        if (supplierId <= 0) throw new ArgumentOutOfRangeException(nameof(supplierId));
        await using var scope = _factory!.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var db = services.GetRequiredService<ApplicationDbContext>();
        var storage = services.GetRequiredService<ISupplierIdentityDocumentStorage>();
        var documents = await db.Set<SupplierIdentityDocument>().Where(document => document.SupplierId == supplierId).ToListAsync();

        foreach (var (type, format, color, contentType) in new[]
        {
            (SupplierIdentityDocumentType.NicFront, SKEncodedImageFormat.Jpeg, new SKColor(40, 80, 120), "image/jpeg"),
            (SupplierIdentityDocumentType.NicBack, SKEncodedImageFormat.Png, new SKColor(120, 80, 40), "image/png")
        })
        {
            if (documents.Any(document => document.DocumentType == type)) continue;
            var content = CreateSyntheticImage(format, color);
            var key = storage.GenerateStorageKey();
            try
            {
                await using var input = new MemoryStream(content, writable: false);
                await storage.StageAsync(key, input, default);
                var document = new SupplierIdentityDocument
                {
                    SupplierId = supplierId,
                    DocumentType = type,
                    StorageKey = key,
                    DetectedContentType = contentType,
                    SizeBytes = content.Length,
                    ContentSha256 = Convert.ToHexString(SHA256.HashData(content)).ToLowerInvariant(),
                    UploadedAtUtc = DateTime.UtcNow,
                    ScanStatus = SupplierIdentityDocumentScanStatus.Pending
                };
                db.Set<SupplierIdentityDocument>().Add(document);
                await db.SaveChangesAsync();
                var job = new SupplierIdentityDocumentScanJob
                {
                    SupplierIdentityDocument = document,
                    SupplierIdentityDocumentId = document.Id,
                    NextAttemptAtUtc = DateTime.UtcNow.AddSeconds(-1)
                };
                db.Set<SupplierIdentityDocumentScanJob>().Add(job);
                await db.SaveChangesAsync();
                documents.Add(document);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(content);
            }
        }

        var scanJobs = services.GetRequiredService<ISupplierIdentityDocumentScanJobRepository>();
        var coordinator = services.GetRequiredService<ISupplierIdentityDocumentScanCoordinator>();
        var pendingDocumentIds = documents
            .Where(document => document.ScanStatus == SupplierIdentityDocumentScanStatus.Pending)
            .Select(document => document.Id).ToArray();
        var jobIds = await db.Set<SupplierIdentityDocumentScanJob>()
            .Where(job => pendingDocumentIds.Contains(job.SupplierIdentityDocumentId))
            .Select(job => job.Id).ToArrayAsync();
        await scanJobs.RecoverExpiredLeasesAsync(DateTime.UtcNow, default);
        foreach (var jobId in jobIds)
        {
            var claim = await scanJobs.TryClaimDueJobAsync(jobId, DateTime.UtcNow, default);
            if (claim.Status != SupplierIdentityDocumentScanJobClaimStatus.Claimed || claim.Lease is null)
            {
                throw new InvalidOperationException("Synthetic document scan job could not be claimed.");
            }
            var result = await coordinator.ProcessAsync(claim.Lease, default);
            if (result.Outcome != SupplierIdentityDocumentScanCoordinatorOutcome.Completed)
            {
                throw new InvalidOperationException("Synthetic document scan did not complete successfully.");
            }
        }
    }

    private static byte[] CreateSyntheticImage(SKEncodedImageFormat format, SKColor color)
    {
        using var bitmap = new SKBitmap(16, 16);
        bitmap.Erase(color);
        using var image = SKImage.FromBitmap(bitmap);
        using var encoded = image.Encode(format, 90);
        return encoded.ToArray();
    }
    public async Task<(Guid UserId, string Email)> CreateUserAsync(
        string role, bool isActive = true, string? password = null)
    {
        password ??= "SupplierIntegrationPassword-LocalDB-2026!";
        var email = $"{role.ToLowerInvariant()}-{Guid.NewGuid():N}@integration.test";
        await using var scope = _factory!.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var roleManager = services.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
        if (!await roleManager.RoleExistsAsync(role))
        {
            var createdRole = await roleManager.CreateAsync(new IdentityRole<Guid>(role));
            EnsureIdentitySuccess(createdRole, "create role");
        }

        var userManager = services.GetRequiredService<UserManager<ApplicationUser>>();
        var user = new ApplicationUser
        {
            Id = Guid.NewGuid(),
            UserName = email,
            Email = email,
            PhoneNumber = "0770000000",
            EmailConfirmed = true,
            IsActive = isActive
        };
        EnsureIdentitySuccess(await userManager.CreateAsync(user, password), "create user");
        EnsureIdentitySuccess(await userManager.AddToRoleAsync(user, role), "assign role");
        return (user.Id, email);
    }

    private async Task EnsureRoleAsync(string role)
    {
        await using var scope = _factory!.Services.CreateAsyncScope();
        var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
        if (await roleManager.RoleExistsAsync(role))
        {
            return;
        }

        EnsureIdentitySuccess(await roleManager.CreateAsync(new IdentityRole<Guid>(role)), "create role");
    }

    public string IssueToken(Guid userId, string role)
    {
        using var scope = _factory!.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var user = db.Users.Single(candidate => candidate.Id == userId);
        var now = DateTime.UtcNow;
        var sessionId = Guid.NewGuid();
        db.AuthSessions.Add(new AuthSession
        {
            Id = sessionId,
            UserId = userId,
            Role = role,
            CreatedAtUtc = now,
            LastActivityAtUtc = now,
            IdleExpiresAtUtc = now.AddHours(1),
            AbsoluteExpiresAtUtc = now.AddHours(1)
        });
        if (role == UserRoles.Buyer && !db.Buyers.Any(buyer => buyer.ApplicationUserId == userId))
        {
            db.Buyers.Add(new Buyer { ApplicationUserId = userId, FullName = "Synthetic Integration Buyer" });
        }
        db.SaveChanges();
        return scope.ServiceProvider.GetRequiredService<IJwtTokenService>()
            .IssueAccessToken(userId, role, sessionId, user.TokenVersion).AccessToken;
    }

    public string IssueExpiredToken(Guid userId, string role)
    {
        using var scope = _factory!.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var user = db.Users.Single(candidate => candidate.Id == userId);
        var now = DateTimeOffset.UtcNow;
        var sessionId = Guid.NewGuid();
        db.AuthSessions.Add(new AuthSession
        {
            Id = sessionId,
            UserId = userId,
            Role = role,
            CreatedAtUtc = now.UtcDateTime,
            LastActivityAtUtc = now.UtcDateTime,
            IdleExpiresAtUtc = now.UtcDateTime.AddHours(1),
            AbsoluteExpiresAtUtc = now.UtcDateTime.AddHours(1)
        });
        db.SaveChanges();

        var payload = new JwtPayload
        {
            { JwtRegisteredClaimNames.Iss, "ecommerce-supplier-integration-tests" },
            { JwtRegisteredClaimNames.Aud, "ecommerce-supplier-integration-client" },
            { JwtOptions.SubjectClaimType, userId.ToString("D") },
            { JwtOptions.RoleClaimType, role },
            { JwtOptions.TokenVersionClaimType, user.TokenVersion },
            { JwtRegisteredClaimNames.Iat, now.AddMinutes(-30).ToUnixTimeSeconds() },
            { JwtRegisteredClaimNames.Exp, now.AddMinutes(-20).ToUnixTimeSeconds() },
            { JwtOptions.SessionClaimType, sessionId.ToString("D") }
        };
        var key = new SymmetricSecurityKey(Convert.FromBase64String(_testSigningKey));
        var header = new JwtHeader(new SigningCredentials(key, SecurityAlgorithms.HmacSha256));
        return new JwtSecurityTokenHandler().WriteToken(new JwtSecurityToken(header, payload));
    }

    public async Task<string> LoginAsync(string email, string password)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login");
        request.Headers.Add("Origin", FrontendOrigin);
        request.Headers.Add("X-CSRF-Protection", "1");
        request.Content = JsonContent.Create(new LoginRequest
        {
            Email = email,
            Password = password
        });
        using var response = await Client.SendAsync(request);
        response.EnsureSuccessStatusCode();
        var login = await response.Content.ReadFromJsonAsync<LoginResponse>();
        return login?.AccessToken ?? throw new InvalidOperationException("Admin login response did not contain an access token.");
    }
    public async Task<IReadOnlyList<string>> GetAppliedMigrationsAsync()
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlServer(GetTestConnectionString())
            .Options;
        await using var db = new ApplicationDbContext(options);
        return (await db.Database.GetAppliedMigrationsAsync()).ToArray();
    }

    internal string GetTestConnectionString()
    {
        if (_testConnectionString is not null)
        {
            VerifyTestConnectionString(_testConnectionString, _databaseName);
            return _testConnectionString;
        }

        VerifyDatabaseName(_databaseName);
        var builder = new SqlConnectionStringBuilder
        {
            DataSource = LocalDbDataSource,
            InitialCatalog = _databaseName,
            IntegratedSecurity = true,
            Encrypt = true,
            TrustServerCertificate = true,
            ConnectTimeout = 20,
            ApplicationName = "EcommerceBackend.SupplierIntegrationTests"
        };
        _testConnectionString = builder.ConnectionString;
        VerifyTestConnectionString(_testConnectionString, _databaseName);
        return _testConnectionString;
    }

    public async Task EnableReadCommittedSnapshotAsync()
        => await SetReadCommittedSnapshotAsync(enabled: true);

    public async Task DisableReadCommittedSnapshotAsync()
        => await SetReadCommittedSnapshotAsync(enabled: false);

    private async Task SetReadCommittedSnapshotAsync(bool enabled)
    {
        var connectionString = GetTestConnectionString();
        VerifyTestConnectionString(connectionString, _databaseName);

        await using (var target = new SqlConnection(connectionString))
        {
            await target.OpenAsync();
            await VerifyConnectedDatabaseAsync(target, _databaseName);
            await VerifyOwnershipMarkerAsync(target);
        }

        var masterBuilder = new SqlConnectionStringBuilder(connectionString)
        {
            InitialCatalog = "master"
        };
        await using (var master = new SqlConnection(masterBuilder.ConnectionString))
        {
            await master.OpenAsync();
            await VerifyConnectedDatabaseAsync(master, "master");
            await using var alter = master.CreateCommand();
            var setting = enabled ? "ON" : "OFF";
            alter.CommandText = $"ALTER DATABASE {QuoteIdentifier(_databaseName)} SET READ_COMMITTED_SNAPSHOT {setting} WITH ROLLBACK IMMEDIATE;";
            await alter.ExecuteNonQueryAsync();
        }

        await using var verify = new SqlConnection(connectionString);
        await verify.OpenAsync();
        await VerifyConnectedDatabaseAsync(verify, _databaseName);
        await VerifyOwnershipMarkerAsync(verify);
        await using var state = verify.CreateCommand();
        state.CommandText = "SELECT is_read_committed_snapshot_on FROM sys.databases WHERE database_id = DB_ID();";
        if (Convert.ToInt32(await state.ExecuteScalarAsync()) != (enabled ? 1 : 0))
        {
            throw new InvalidOperationException($"READ_COMMITTED_SNAPSHOT did not match the requested state on the owned disposable integration database (enabled: {enabled}).");
        }
    }

    private async Task CreateAndVerifyDatabaseAsync()
    {
        var testConnectionString = GetTestConnectionString();
        var masterBuilder = new SqlConnectionStringBuilder(testConnectionString)
        {
            InitialCatalog = "master"
        };

        await using (var master = new SqlConnection(masterBuilder.ConnectionString))
        {
            await master.OpenAsync();
            await VerifyConnectedDatabaseAsync(master, "master");

            await using var exists = master.CreateCommand();
            exists.CommandText = "SELECT DB_ID(@DatabaseName)";
            exists.Parameters.AddWithValue("@DatabaseName", _databaseName);
            if (await exists.ExecuteScalarAsync() is not DBNull and not null)
            {
                throw new InvalidOperationException("The generated integration database name already exists; refusing to use it.");
            }

            await using var create = master.CreateCommand();
            create.CommandText = $"CREATE DATABASE {QuoteIdentifier(_databaseName)}";
            await create.ExecuteNonQueryAsync();
            _databaseCreated = true;
        }

        await using var target = new SqlConnection(testConnectionString);
        await target.OpenAsync();
        await VerifyConnectedDatabaseAsync(target, _databaseName);
        await using var marker = target.CreateCommand();
        marker.CommandText = """
            CREATE TABLE dbo.__SupplierIntegrationOwnership
            (
                OwnerToken uniqueidentifier NOT NULL PRIMARY KEY,
                DatabaseName nvarchar(128) NOT NULL,
                CreatedAtUtc datetime2 NOT NULL
            );
            INSERT dbo.__SupplierIntegrationOwnership (OwnerToken, DatabaseName, CreatedAtUtc)
            VALUES (@OwnerToken, @DatabaseName, SYSUTCDATETIME());
            """;
        marker.Parameters.AddWithValue("@OwnerToken", _ownerToken);
        marker.Parameters.AddWithValue("@DatabaseName", _databaseName);
        await marker.ExecuteNonQueryAsync();
        _ownershipMarkerCreated = true;
    }

    private async Task ApplyExpectedMigrationsAsync()
    {
        var connectionString = GetTestConnectionString();
        VerifyTestConnectionString(connectionString, _databaseName);
        await using (var connection = new SqlConnection(connectionString))
        {
            await connection.OpenAsync();
            await VerifyConnectedDatabaseAsync(connection, _databaseName);
            await VerifyOwnershipMarkerAsync(connection);
        }

        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlServer(connectionString)
            .Options;
        await using var db = new ApplicationDbContext(options);
        await db.Database.MigrateAsync();

        var applied = (await db.Database.GetAppliedMigrationsAsync()).ToArray();
        var expected = db.Database.GetMigrations().ToArray();
        if (!expected.SequenceEqual(applied, StringComparer.Ordinal))
        {
            throw new InvalidOperationException(
                $"Unexpected migrations applied to disposable database '{_databaseName}'.");
        }
    }

    private async Task EnsureSyntheticRecoverySchemaAsync()
    {
        var connectionString = GetTestConnectionString();
        VerifyTestConnectionString(connectionString, _databaseName);
        await using (var connection = new SqlConnection(connectionString))
        {
            await connection.OpenAsync();
            await VerifyConnectedDatabaseAsync(connection, _databaseName);
            await VerifyOwnershipMarkerAsync(connection);
        }

        await SyntheticRecoveryDbContext.EnsureFixtureSchemaAsync(connectionString);
    }

    private async Task SeedRegistrationCategoryAsync()
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlServer(GetTestConnectionString())
            .Options;
        await using var db = new ApplicationDbContext(options);
        var root = await db.Set<Category>().SingleAsync(category => category.Code == Category.ElectronicsCode && category.ParentId == null);
        var parent = new Category
        {
            Code = $"integration-parent-{_ownerToken:N}",
            Name = $"Integration parent {_ownerToken:N}",
            Description = "Synthetic integration-test category",
            ParentId = root.Id,
            IsActive = true
        };
        await db.Set<Category>().AddAsync(parent);
        await db.SaveChangesAsync();

        var subcategory = new Category
        {
            Code = $"integration-subcategory-{_ownerToken:N}",
            Name = $"Integration subcategory {_ownerToken:N}",
            Description = "Synthetic registration category",
            ParentCategoryId = parent.Id,
            IsActive = true
        };
        await db.Set<Category>().AddAsync(subcategory);
        await db.SaveChangesAsync();
        RegistrationCategoryId = subcategory.Id;
    }

    private void CreatePrivateStorageRoot()
    {
        EnsureSafeStoragePath(_storageRoot);
        if (Directory.Exists(_storageRoot) || File.Exists(_storageRoot))
        {
            throw new IOException("The generated private storage path already exists; refusing to adopt it.");
        }

        Directory.CreateDirectory(_storageRoot);
        try
        {
            var markerPath = Path.Combine(_storageRoot, "__integration-owner");
            using var marker = new FileStream(markerPath, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            using var writer = new StreamWriter(marker);
            writer.Write(_ownerToken.ToString("N"));
            writer.Flush();
            _storageCreated = true;
        }
        catch
        {
            if (Directory.Exists(_storageRoot))
            {
                Directory.Delete(_storageRoot, recursive: true);
            }

            throw;
        }
    }

    private void CreatePrivateProductImageStorageRoot()
    {
        EnsureSafeProductImageStoragePath(_productImageStorageRoot);
        if (Directory.Exists(_productImageStorageRoot) || File.Exists(_productImageStorageRoot))
        {
            throw new IOException("The generated Product Image storage path already exists; refusing to adopt it.");
        }

        Directory.CreateDirectory(_productImageStorageRoot);
        try
        {
            var markerPath = Path.Combine(_productImageStorageRoot, "__integration-owner");
            using var marker = new FileStream(markerPath, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            using var writer = new StreamWriter(marker);
            writer.Write(_ownerToken.ToString("N"));
            writer.Flush();
            _productImageStorageCreated = true;
        }
        catch
        {
            if (Directory.Exists(_productImageStorageRoot))
            {
                Directory.Delete(_productImageStorageRoot, recursive: true);
            }

            throw;
        }
    }

    private async Task VerifyApplicationIsolationAsync()
    {
        var services = _factory!.Services;
        var configuration = services.GetRequiredService<IConfiguration>();
        var configuredConnection = configuration.GetConnectionString("EcommerceDatabase");
        if (!string.Equals(configuredConnection, GetTestConnectionString(), StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Application configuration did not resolve to the disposable integration database.");
        }

        VerifyTestConnectionString(configuredConnection!, _databaseName);
        var storageOptions = services.GetRequiredService<Microsoft.Extensions.Options.IOptions<SupplierIdentityDocumentStorageOptions>>().Value;
        if (!string.Equals(Path.GetFullPath(storageOptions.RootPath), _storageRoot, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Application document storage did not resolve to the private integration directory.");
        }

        var productImageStorageOptions = services.GetRequiredService<Microsoft.Extensions.Options.IOptions<ProductImageStorageOptions>>().Value;
        if (!string.Equals(Path.GetFullPath(productImageStorageOptions.RootPath), _productImageStorageRoot, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(_storageRoot, _productImageStorageRoot, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(Path.GetDirectoryName(_storageRoot), Path.GetDirectoryName(_productImageStorageRoot), StringComparison.OrdinalIgnoreCase) ||
            string.IsNullOrWhiteSpace(Path.GetFileName(_storageRoot)) ||
            string.IsNullOrWhiteSpace(Path.GetFileName(_productImageStorageRoot)))
        {
            throw new InvalidOperationException("Application Product Image storage did not resolve to its separate private integration directory.");
        }

        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var contextConnection = new SqlConnectionStringBuilder(db.Database.GetDbConnection().ConnectionString);
        if (!string.Equals(contextConnection.DataSource, LocalDbDataSource, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(contextConnection.InitialCatalog, _databaseName, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("ApplicationDbContext is not isolated to the disposable integration database.");
        }

        await using var target = new SqlConnection(GetTestConnectionString());
        await target.OpenAsync();
        await VerifyConnectedDatabaseAsync(target, _databaseName);
        await VerifyOwnershipMarkerAsync(target);
    }

    private async Task VerifyConnectedDatabaseAsync(DbConnection connection, string expectedDatabase)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT DB_NAME()";
        var actualDatabase = Convert.ToString(await command.ExecuteScalarAsync());
        if (!string.Equals(actualDatabase, expectedDatabase, StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"Database isolation check failed: expected '{expectedDatabase}', connected to '{actualDatabase}'.");
        }
    }

    private async Task VerifyOwnershipMarkerAsync(DbConnection connection)
    {
        await using var marker = connection.CreateCommand();
        marker.CommandText = """
            SELECT COUNT_BIG(*)
            FROM dbo.__SupplierIntegrationOwnership
            WHERE OwnerToken = @OwnerToken AND DatabaseName = @DatabaseName;
            """;
        var owner = marker.CreateParameter();
        owner.ParameterName = "@OwnerToken";
        owner.Value = _ownerToken;
        marker.Parameters.Add(owner);
        var database = marker.CreateParameter();
        database.ParameterName = "@DatabaseName";
        database.Value = _databaseName;
        marker.Parameters.Add(database);
        if (Convert.ToInt64(await marker.ExecuteScalarAsync()) != 1)
        {
            throw new InvalidOperationException("Disposable database ownership marker did not match this fixture.");
        }
    }

    private async Task DisposeApplicationAsync()
    {
        if (_client is not null)
        {
            _client.Dispose();
            _client = null;
        }

        if (_factory is not null)
        {
            await _factory.DisposeAsync();
            _factory = null;
        }
    }

    private async Task CleanupOwnedDatabaseAsync()
    {
        if (!_databaseCreated)
        {
            return;
        }

        VerifyDatabaseName(_databaseName);
        var testConnectionString = GetTestConnectionString();
        await using (var target = new SqlConnection(testConnectionString))
        {
            await target.OpenAsync();
            await VerifyConnectedDatabaseAsync(target, _databaseName);
            if (_ownershipMarkerCreated)
            {
                await VerifyOwnershipMarkerAsync(target);
            }
        }

        var masterBuilder = new SqlConnectionStringBuilder(testConnectionString)
        {
            InitialCatalog = "master"
        };
        await using var master = new SqlConnection(masterBuilder.ConnectionString);
        await master.OpenAsync();
        await VerifyConnectedDatabaseAsync(master, "master");
        await using var drop = master.CreateCommand();
        drop.CommandText = $"ALTER DATABASE {QuoteIdentifier(_databaseName)} SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE {QuoteIdentifier(_databaseName)};";
        await drop.ExecuteNonQueryAsync();
        await using var verifyDrop = master.CreateCommand();
        verifyDrop.CommandText = "SELECT DB_ID(@DatabaseName)";
        verifyDrop.Parameters.AddWithValue("@DatabaseName", _databaseName);
        if (await verifyDrop.ExecuteScalarAsync() is not DBNull and not null)
        {
            throw new InvalidOperationException("The owned integration database still exists after cleanup.");
        }

        _databaseCreated = false;
        Console.WriteLine($"Synthetic integration fixture database cleanup verified: {_databaseName}.");
    }

    private Task CleanupOwnedStorageAsync()
    {
        if (!_storageCreated)
        {
            return Task.CompletedTask;
        }

        EnsureSafeStoragePath(_storageRoot);
        var marker = Path.Combine(_storageRoot, "__integration-owner");
        if (!File.Exists(marker) ||
            !string.Equals(File.ReadAllText(marker), _ownerToken.ToString("N"), StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Private integration storage ownership marker did not match; refusing cleanup.");
        }

        Directory.Delete(_storageRoot, recursive: true);
        if (Directory.Exists(_storageRoot))
        {
            throw new IOException("Private integration storage still exists after cleanup.");
        }

        _storageCreated = false;
        return Task.CompletedTask;
    }

    private Task CleanupOwnedProductImageStorageAsync()
    {
        if (!_productImageStorageCreated)
        {
            return Task.CompletedTask;
        }

        EnsureSafeProductImageStoragePath(_productImageStorageRoot);
        var marker = Path.Combine(_productImageStorageRoot, "__integration-owner");
        if (!File.Exists(marker) ||
            !string.Equals(File.ReadAllText(marker), _ownerToken.ToString("N"), StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Private Product Image storage ownership marker did not match; refusing cleanup.");
        }

        Directory.Delete(_productImageStorageRoot, recursive: true);
        if (Directory.Exists(_productImageStorageRoot))
        {
            throw new IOException("Private Product Image integration storage still exists after cleanup.");
        }

        _productImageStorageCreated = false;
        return Task.CompletedTask;
    }

    private async Task CleanupAllOwnedResourcesAsync()
    {
        List<Exception>? failures = null;
        try
        {
            await DisposeApplicationAsync();
        }
        catch (Exception failure)
        {
            (failures ??= []).Add(failure);
        }

        try
        {
            await CleanupOwnedDatabaseAsync();
        }
        catch (Exception failure)
        {
            (failures ??= []).Add(failure);
        }

        try
        {
            await CleanupOwnedStorageAsync();
        }
        catch (Exception failure)
        {
            (failures ??= []).Add(failure);
        }

        try
        {
            await CleanupOwnedProductImageStorageAsync();
        }
        catch (Exception failure)
        {
            (failures ??= []).Add(failure);
        }

        if (failures is { Count: 1 })
        {
            ExceptionDispatchInfo.Capture(failures[0]).Throw();
        }

        if (failures is { Count: > 1 })
        {
            throw new AggregateException("One or more fixture-owned resources could not be cleaned up.", failures);
        }
    }

    private static SupplierEntity CreateSupplierProfile(
        Guid userId, SupplierApprovalStatus status, string? rejectionReason)
    {
        var suffix = Guid.NewGuid().ToString("N");
        var supplier = new SupplierEntity
        {
            ApplicationUserId = userId,
            BusinessName = $"Synthetic Business {suffix[..12]}",
            OwnerContactName = "Synthetic Test Owner",
            Phone = "0110000000",
            District = "Colombo",
            CompanyDescription = "Synthetic integration test data",
            BusinessRegistrationNumber = $"IT-{suffix[..20]}",
            BusinessType = "Retail",
            BusinessOfficialMail = $"business-{suffix}@integration.test",
            BusinessAddress = "1 Synthetic Test Street",
            CityOrTown = "Colombo",
            OwnerResidentialAddress = "2 Synthetic Test Street",
            OwnerNicNumber = "199001234567",
            OwnerMobileNumber = "0770000000"
        };

        switch (status)
        {
            case SupplierApprovalStatus.Pending:
                break;
            case SupplierApprovalStatus.Approved:
                supplier.Approve();
                break;
            case SupplierApprovalStatus.Rejected:
                supplier.Reject(rejectionReason ?? "Synthetic rejection reason.");
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(status));
        }

        return supplier;
    }

    private static void EnsureIdentitySuccess(IdentityResult result, string operation)
    {
        if (!result.Succeeded)
        {
            throw new InvalidOperationException(
                $"Unable to {operation}: {string.Join(", ", result.Errors.Select(error => error.Code))}");
        }
    }

    private static void VerifyTestConnectionString(string connectionString, string expectedDatabase)
    {
        var builder = new SqlConnectionStringBuilder(connectionString);
        if (!string.Equals(builder.DataSource, LocalDbDataSource, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(builder.InitialCatalog, expectedDatabase, StringComparison.Ordinal) ||
            !builder.IntegratedSecurity ||
            !string.IsNullOrEmpty(builder.AttachDBFilename) ||
            !string.Equals(builder.ApplicationName, "EcommerceBackend.SupplierIntegrationTests", StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Refusing an integration connection that is not the uniquely named LocalDB test database.");
        }

        VerifyDatabaseName(builder.InitialCatalog);
    }

    private static void VerifyDatabaseName(string databaseName)
    {
        if (!databaseName.StartsWith("EcommerceSupplierIntegration_", StringComparison.Ordinal) ||
            databaseName.Length != "EcommerceSupplierIntegration_".Length + 32 ||
            !Guid.TryParseExact(databaseName["EcommerceSupplierIntegration_".Length..], "N", out _))
        {
            throw new InvalidOperationException("Refusing a database name outside the integration-test ownership namespace.");
        }
    }

    private void EnsureSafeStoragePath(string path)
    {
        var fullPath = Path.GetFullPath(path);
        var tempRoot = Path.GetFullPath(Path.GetTempPath());
        if (!string.Equals(fullPath, _storageRoot, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(Path.GetDirectoryName(fullPath), tempRoot.TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(Path.GetFileName(fullPath), _storageName, StringComparison.Ordinal) ||
            !_storageName.StartsWith("EcommerceSupplierIntegration_", StringComparison.Ordinal) ||
            !Guid.TryParseExact(_storageName["EcommerceSupplierIntegration_".Length..], "N", out _))
        {
            throw new InvalidOperationException("Refusing to create or delete a path outside this fixture's private temporary storage root.");
        }
    }

    private void EnsureSafeProductImageStoragePath(string path)
    {
        var fullPath = Path.GetFullPath(path);
        var tempRoot = Path.GetFullPath(Path.GetTempPath());
        if (!string.Equals(fullPath, _productImageStorageRoot, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(Path.GetDirectoryName(fullPath), tempRoot.TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(Path.GetFileName(fullPath), _productImageStorageName, StringComparison.Ordinal) ||
            !_productImageStorageName.StartsWith("EcommerceSupplierIntegrationProductImages_", StringComparison.Ordinal) ||
            !Guid.TryParseExact(_productImageStorageName["EcommerceSupplierIntegrationProductImages_".Length..], "N", out _))
        {
            throw new InvalidOperationException("Refusing to create or delete a path outside this fixture's Product Image storage root.");
        }
    }

    private static string QuoteIdentifier(string identifier)
    {
        if (identifier.Any(character => !char.IsAsciiLetterOrDigit(character) && character != '_'))
        {
            throw new InvalidOperationException("Unsafe SQL identifier.");
        }

        return $"[{identifier}]";
    }

    private sealed class SupplierIntegrationWebApplicationFactory(
        string connectionString,
        string storageRoot,
        string productImageStorageRoot,
        string signingKey,
        RecordingProductImageMalwareScanner productImageMalwareScanner,
        IntegrationDbCommandInterceptor commandInterceptor,
        IntegrationProductImageCommitInterceptor productImageCommitInterceptor,
        IntegrationProductImageVerificationInterceptor productImageVerificationInterceptor,
        IntegrationReviewConcurrencyInterceptor reviewConcurrencyInterceptor,
        IntegrationSupplierProfileConcurrencyInterceptor supplierProfileConcurrencyInterceptor,
        IntegrationAdminProfileConcurrencyInterceptor adminProfileConcurrencyInterceptor,
        IntegrationSupplierReapplicationReviewConcurrencyInterceptor reapplicationReviewConcurrencyInterceptor,
        FakePasswordResetEmailSender passwordResetEmailSender, string frontendOrigin, bool useDisabledSmtp, bool enableSyntheticPaymentReceiptLookup, bool enableSyntheticAssistantReceiptLookup, bool enableSyntheticDurablePaymentRecovery) : WebApplicationFactory<Program>
    {
        private readonly Dictionary<string, string?> _settings = new(StringComparer.Ordinal)
        {
            ["ConnectionStrings:EcommerceDatabase"] = connectionString,
            ["Jwt:Issuer"] = "ecommerce-supplier-integration-tests",
            ["Jwt:Audience"] = "ecommerce-supplier-integration-client",
            ["Jwt:SigningKey"] = signingKey,
            ["SupplierIdentityDocumentStorage:RootPath"] = storageRoot,
            ["ProductImageStorage:RootPath"] = productImageStorageRoot,
            ["GoogleAuth:AllowedOrigin"] = frontendOrigin,
            ["AuthSession:AllowedOrigin"] = frontendOrigin,
            ["PasswordReset:FrontendResetUrl"] = frontendOrigin + "/reset-password",
            ["Email:Smtp:Enabled"] = "false",
            ["Checkout:Currency"] = "LKR",
            ["Cors:AllowedOrigins:0"] = frontendOrigin
        };

        internal IDisposable OverrideProcessEnvironmentForStartup()
        {
            var variables = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
            {
                ["DOTNET_ENVIRONMENT"] = "IntegrationTesting",
                ["ASPNETCORE_ENVIRONMENT"] = "IntegrationTesting",
                ["ConnectionStrings__EcommerceDatabase"] = connectionString,
                ["Jwt__Issuer"] = _settings["Jwt:Issuer"],
                ["Jwt__Audience"] = _settings["Jwt:Audience"],
                ["Jwt__SigningKey"] = signingKey,
                ["SupplierIdentityDocumentStorage__RootPath"] = storageRoot,
                ["ProductImageStorage__RootPath"] = productImageStorageRoot,
                ["GoogleAuth__AllowedOrigin"] = _settings["GoogleAuth:AllowedOrigin"],
                ["AuthSession__AllowedOrigin"] = _settings["AuthSession:AllowedOrigin"],
                ["Cors__AllowedOrigins__0"] = _settings["Cors:AllowedOrigins:0"]
            };
            return new ProcessEnvironmentScope(variables);
        }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            VerifyTestConnectionString(connectionString,
                new SqlConnectionStringBuilder(connectionString).InitialCatalog);
            builder.UseEnvironment("IntegrationTesting");
            builder.ConfigureAppConfiguration((_, configuration) =>
            {
                configuration.Sources.Clear();
                configuration.AddInMemoryCollection(_settings);
            });

            builder.ConfigureTestServices(services =>
            {
                if (enableSyntheticPaymentReceiptLookup || enableSyntheticAssistantReceiptLookup || enableSyntheticDurablePaymentRecovery)
                {
                    if (enableSyntheticPaymentReceiptLookup) services.AddSingleton<SyntheticPaymentReferenceReceiptStore>();
                    if (enableSyntheticAssistantReceiptLookup) services.AddSingleton<SyntheticAssistantReceiptStore>();
                    if (enableSyntheticDurablePaymentRecovery) services.AddDbContext<SyntheticRecoveryDbContext>(options => options.UseSqlServer(connectionString));
                    services.AddControllers().AddApplicationPart(typeof(SyntheticPaymentReferenceReceiptsController).Assembly);
                }
                services.RemoveAll<IHostedService>();
                services.RemoveAll<ISupplierDocumentMalwareScanner>();
                services.AddSingleton<ISupplierDocumentMalwareScanner, SyntheticCleanScanner>();
                services.RemoveAll<IProductImageMalwareScanner>();
                services.AddSingleton<IProductImageMalwareScanner>(productImageMalwareScanner);
                if (!useDisabledSmtp)
                {
                    services.RemoveAll<IEmailSender>();
                    services.AddSingleton<IEmailSender>(passwordResetEmailSender);
                }
                services.RemoveAll<IGoogleIdTokenValidator>();
                services.AddSingleton<IGoogleIdTokenValidator, SyntheticGoogleIdTokenValidator>();
                services.RemoveAll<IAssistantAiProvider>();
                services.AddSingleton<IntegrationAssistantAiProvider>();
                services.AddSingleton<IAssistantAiProvider>(provider =>
                    provider.GetRequiredService<IntegrationAssistantAiProvider>());
                services.RemoveAll<ApplicationDbContext>();
                services.RemoveAll<DbContextOptions<ApplicationDbContext>>();
                services.RemoveAll<IDbContextOptionsConfiguration<ApplicationDbContext>>();
                services.AddSingleton(commandInterceptor);
                services.AddSingleton(productImageCommitInterceptor);
                services.AddSingleton(productImageVerificationInterceptor);
                services.AddSingleton(reviewConcurrencyInterceptor);
                services.AddSingleton(supplierProfileConcurrencyInterceptor);
                services.AddSingleton(adminProfileConcurrencyInterceptor);
                services.AddSingleton(reapplicationReviewConcurrencyInterceptor);
                services.AddDbContext<ApplicationDbContext>((provider, options) =>
                    options.UseSqlServer(connectionString)
                        .AddInterceptors(
                            provider.GetRequiredService<IntegrationDbCommandInterceptor>(),
                            provider.GetRequiredService<IntegrationProductImageCommitInterceptor>(),
                            provider.GetRequiredService<IntegrationProductImageVerificationInterceptor>(),
                            provider.GetRequiredService<IntegrationReviewConcurrencyInterceptor>(),
                            provider.GetRequiredService<IntegrationSupplierProfileConcurrencyInterceptor>(),
                            provider.GetRequiredService<IntegrationAdminProfileConcurrencyInterceptor>(),
                            provider.GetRequiredService<IntegrationSupplierReapplicationReviewConcurrencyInterceptor>()));
            });
        }

        private sealed class ProcessEnvironmentScope : IDisposable
        {
            private readonly Dictionary<string, string?> _previous;
            private bool _disposed;

            internal ProcessEnvironmentScope(IReadOnlyDictionary<string, string?> replacements)
            {
                _previous = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
                foreach (var (name, value) in replacements)
                {
                    _previous[name] = Environment.GetEnvironmentVariable(name);
                    Environment.SetEnvironmentVariable(name, value);
                }
            }

            public void Dispose()
            {
                if (_disposed)
                {
                    return;
                }

                foreach (var (name, value) in _previous)
                {
                    Environment.SetEnvironmentVariable(name, value);
                }

                _disposed = true;
            }
        }
    }

    private sealed class SyntheticCleanScanner : ISupplierDocumentMalwareScanner
    {
        public Task<SupplierDocumentMalwareScanResult> ScanAsync(
            Stream documentContent, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(SupplierDocumentMalwareScanResult.Clean());
        }
    }
}

public sealed class RecordingProductImageMalwareScanner : IProductImageMalwareScanner
{
    private readonly object _gate = new();
    private readonly List<byte[]> _scanned = [];
    private ProductImageScannerPause? _pauseNextScan;

    public ProductImageMalwareVerdict Verdict { get; set; } = ProductImageMalwareVerdict.Clean;

    public IReadOnlyList<byte[]> ScannedContents
    {
        get
        {
            lock (_gate)
            {
                return _scanned.Select(bytes => bytes.ToArray()).ToArray();
            }
        }
    }

    public void Reset(ProductImageMalwareVerdict verdict = ProductImageMalwareVerdict.Clean)
    {
        lock (_gate)
        {
            foreach (var bytes in _scanned)
            {
                Array.Clear(bytes);
            }

            _scanned.Clear();
            Verdict = verdict;
        }
    }

    public ProductImageScannerPause PauseNextScan()
        => PauseNextScans(1);

    public ProductImageScannerPause PauseNextScans(int scanCount)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(scanCount);
        lock (_gate)
        {
            var pause = new ProductImageScannerPause(scanCount);
            _pauseNextScan = pause;
            return pause;
        }
    }

    public async Task<ProductImageMalwareScanResult> ScanAsync(Stream image, CancellationToken cancellationToken)
    {
        await using var copy = new MemoryStream();
        await image.CopyToAsync(copy, cancellationToken);
        ProductImageScannerPause? pause;
        ProductImageMalwareVerdict verdict;
        lock (_gate)
        {
            _scanned.Add(copy.ToArray());
            pause = _pauseNextScan;
            if (pause?.Arrive() == true)
            {
                _pauseNextScan = null;
            }
            verdict = Verdict;
        }

        if (pause is not null)
        {
            pause.ReachedSource.TrySetResult(true);
            await pause.Continue.WaitAsync(cancellationToken);
        }

        return new ProductImageMalwareScanResult(verdict);
    }
}

public sealed class ProductImageScannerPause(int expectedScans)
{
    internal TaskCompletionSource<bool> ReachedSource { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    internal TaskCompletionSource<bool> ContinueSource { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _arrivals;
    public Task Reached => ReachedSource.Task;
    internal Task Continue => ContinueSource.Task;
    public void Resume() => ContinueSource.TrySetResult(true);

    internal bool Arrive()
    {
        _arrivals++;
        if (_arrivals == expectedScans)
        {
            ReachedSource.TrySetResult(true);
            return true;
        }

        return false;
    }
}

public sealed record TestSupplierAccount(Guid UserId, int SupplierId, string Email, string Password);
