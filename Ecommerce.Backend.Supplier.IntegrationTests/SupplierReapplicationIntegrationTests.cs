using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using Ecommerce.Backend.Supplier.IntegrationTests.Infrastructure;
using Ecommerce_Backend.Application.DTOs.Auth;
using Ecommerce_Backend.Application.DTOs.Supplier;
using Ecommerce_Backend.Domain.Constants;
using Ecommerce_Backend.Domain.Entities.Identity;
using Ecommerce_Backend.Domain.Entities.Supplier;
using Ecommerce_Backend.Domain.Enums.Supplier;
using Ecommerce_Backend.Application.Services.Interfaces.Supplier;
using Ecommerce_Backend.Infrastructure.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SkiaSharp;
using Xunit;
using SupplierEntity = Ecommerce_Backend.Domain.Entities.Supplier.Supplier;

namespace Ecommerce.Backend.Supplier.IntegrationTests;

public sealed class SupplierReapplicationIntegrationTests(SupplierIntegrationFixture fixture)
    : IClassFixture<SupplierIntegrationFixture>
{
    private const string Password = "SupplierIntegrationPassword-LocalDB-2026!";

    [Fact]
    public async Task ReapplicationReusesAccountAndPreservesHistoryWhileReplacingOnlySubmittedDocument()
    {
        var account = await CreateRejectedRegisteredSupplierAsync("reapply-success");
        var replacementCategoryId = await CreateEligibleSubcategoryAsync();
        byte[] replacementFront = CreateImage(SKEncodedImageFormat.Png);
        string oldFrontKey;
        string backKey;
        byte[] oldPasswordHash;
        string? identityPhone;
        long priorReviewCount;
        Guid supersededLeaseId;
        await using (var scope = fixture.Services.CreateAsyncScope())
        {
            var services = scope.ServiceProvider;
            var db = services.GetRequiredService<ApplicationDbContext>();
            var user = await db.Users.SingleAsync(candidate => candidate.Id == account.UserId);
            var supplier = await db.Set<SupplierEntity>().SingleAsync(candidate => candidate.Id == account.SupplierId);
            oldPasswordHash = Convert.FromBase64String(user.PasswordHash!);
            identityPhone = user.PhoneNumber;
            priorReviewCount = await db.Set<SupplierReviewHistory>()
                .LongCountAsync(history => history.SupplierId == supplier.Id);
            var documents = await db.Set<SupplierIdentityDocument>()
                .Where(document => document.SupplierId == supplier.Id).ToArrayAsync();
            oldFrontKey = documents.Single(document => document.DocumentType == SupplierIdentityDocumentType.NicFront).StorageKey;
            backKey = documents.Single(document => document.DocumentType == SupplierIdentityDocumentType.NicBack).StorageKey;
            var frontId = documents.Single(document => document.DocumentType == SupplierIdentityDocumentType.NicFront).Id;
            var scanJob = await db.Set<SupplierIdentityDocumentScanJob>()
                .SingleAsync(job => job.SupplierIdentityDocumentId == frontId);
            supersededLeaseId = Guid.NewGuid();
            Assert.True(scanJob.TryClaim(DateTime.UtcNow.AddSeconds(1), supersededLeaseId,
                TimeSpan.FromMinutes(2), maximumAttempts: 3));
            await db.SaveChangesAsync();
        }

        using var response = await fixture.Client.PostAsync(
            "/api/supplier/reapply", CreateReapplicationForm(account.Email, account.SupplierId,
                replacementCategoryId, replacementFront, includeBack: false));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var result = await response.Content.ReadFromJsonAsync<SupplierReapplicationResponse>();
        Assert.NotNull(result);
        Assert.Equal(SupplierApprovalStatus.Pending, result.ApprovalStatus);
        Assert.Equal(DateTimeKind.Utc, result.ReappliedAtUtc.Kind);
        var responseBody = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("accessToken", responseBody, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("storage", responseBody, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("199001234567", responseBody, StringComparison.Ordinal);

        await using (var scope = fixture.Services.CreateAsyncScope())
        {
            var services = scope.ServiceProvider;
            var db = services.GetRequiredService<ApplicationDbContext>();
            var user = await db.Users.SingleAsync(candidate => candidate.Id == account.UserId);
            var supplier = await db.Set<SupplierEntity>().SingleAsync(candidate => candidate.Id == account.SupplierId);
            Assert.Equal(account.Email, user.Email);
            Assert.Equal(identityPhone, user.PhoneNumber);
            Assert.Equal(oldPasswordHash, Convert.FromBase64String(user.PasswordHash!));
            Assert.Equal([UserRoles.Supplier], await services.GetRequiredService<UserManager<ApplicationUser>>().GetRolesAsync(user));
            Assert.True(user.IsActive);
            Assert.Equal(SupplierApprovalStatus.Pending, supplier.ApprovalStatus);
            Assert.Null(supplier.RejectionReason);
            Assert.Equal("Reapplied Synthetic Supplier Business", supplier.BusinessName);
            Assert.Equal("REAPPLY-" + account.SupplierId, supplier.BusinessRegistrationNumber);
            Assert.Equal([replacementCategoryId], await db.Set<SupplierCategory>()
                .Where(category => category.SupplierId == supplier.Id)
                .Select(category => category.CategoryId).ToArrayAsync());

            var currentDocuments = await db.Set<SupplierIdentityDocument>()
                .Where(document => document.SupplierId == supplier.Id).ToArrayAsync();
            Assert.Equal(2, currentDocuments.Length);
            var front = currentDocuments.Single(document => document.DocumentType == SupplierIdentityDocumentType.NicFront);
            var back = currentDocuments.Single(document => document.DocumentType == SupplierIdentityDocumentType.NicBack);
            Assert.NotEqual(oldFrontKey, front.StorageKey);
            Assert.Equal(backKey, back.StorageKey);
            Assert.Equal(Convert.ToHexString(SHA256.HashData(replacementFront)).ToLowerInvariant(), front.ContentSha256);
            Assert.Equal(SupplierIdentityDocumentScanStatus.Pending, front.ScanStatus);
            Assert.Equal(SupplierIdentityDocumentScanStatus.Pending, back.ScanStatus);

            var jobs = await db.Set<SupplierIdentityDocumentScanJob>()
                .Where(job => currentDocuments.Select(document => document.Id).Contains(job.SupplierIdentityDocumentId))
                .ToArrayAsync();
            Assert.Equal(2, jobs.Length);
            Assert.All(jobs, job => Assert.Equal(SupplierIdentityDocumentScanJobStatus.Queued, job.Status));
            var replacementJob = jobs.Single(job => job.SupplierIdentityDocumentId == front.Id);
            Assert.Equal(0, replacementJob.AttemptCount);
            Assert.Null(replacementJob.LeaseId);
            Assert.Null(replacementJob.LeaseExpiresAtUtc);
            Assert.NotEqual(supersededLeaseId, replacementJob.LeaseId);

            var documentHistory = await db.Set<SupplierIdentityDocumentHistory>()
                .Where(history => history.SupplierId == supplier.Id).ToArrayAsync();
            var archivedFront = Assert.Single(documentHistory);
            Assert.Equal(SupplierIdentityDocumentType.NicFront, archivedFront.DocumentType);
            Assert.Equal(oldFrontKey, archivedFront.StorageKey);
            Assert.Equal(SupplierIdentityDocumentScanStatus.Pending, archivedFront.ScanStatus);

            var applicationHistory = await db.Set<SupplierReapplicationHistory>()
                .Where(history => history.SupplierId == supplier.Id).ToArrayAsync();
            var audit = Assert.Single(applicationHistory);
            Assert.Equal(SupplierApprovalStatus.Rejected, audit.PreviousApprovalStatus);
            Assert.Equal(SupplierApprovalStatus.Pending, audit.ResultingApprovalStatus);
            Assert.Equal("Synthetic prior rejection reason.", audit.PreviousRejectionReason);
            Assert.Equal(DateTimeKind.Utc, audit.ReappliedAtUtc.Kind);
            Assert.Equal(priorReviewCount, await db.Set<SupplierReviewHistory>()
                .LongCountAsync(history => history.SupplierId == supplier.Id));
        }

        await using (var scope = fixture.Services.CreateAsyncScope())
        {
            var storage = scope.ServiceProvider.GetRequiredService<ISupplierIdentityDocumentStorage>();
            Assert.Equal(SupplierIdentityDocumentStorageState.StagedOnly,
                await storage.InspectAsync(oldFrontKey, default));
        }

        using var loginRequest = new HttpRequestMessage(HttpMethod.Post, "/api/supplier/login");
        loginRequest.Headers.Add("Origin", "https://integration.test");
        loginRequest.Headers.Add("X-CSRF-Protection", "1");
        loginRequest.Content = JsonContent.Create(new LoginRequest { Email = account.Email, Password = account.Password });
        using var login = await fixture.Client.SendAsync(loginRequest);
        Assert.Equal(HttpStatusCode.Forbidden, login.StatusCode);
        var loginBody = await login.Content.ReadAsStringAsync();
        Assert.Contains("pending", loginBody, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("accessToken", loginBody, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Synthetic prior rejection reason.", loginBody, StringComparison.Ordinal);
    }

    [Fact]
    public async Task InvalidCredentialsDoNotDiscloseRejectionReasonOrCreateReapplicationRecords()
    {
        var account = await fixture.CreateSupplierAsync(
            SupplierApprovalStatus.Rejected, rejectionReason: "Secret synthetic rejection reason.");
        var operationCount = await CountAsync<SupplierRegistrationOperation>();
        var auditCount = await CountAsync<SupplierReapplicationHistory>();

        using var response = await fixture.Client.PostAsync(
            "/api/supplier/reapply", CreateReapplicationForm(account.Email, Guid.NewGuid().GetHashCode(),
                fixture.RegistrationCategoryId, wrongPassword: "incorrect"));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("Secret synthetic rejection reason.", body, StringComparison.Ordinal);
        Assert.DoesNotContain("accessToken", body, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(operationCount, await CountAsync<SupplierRegistrationOperation>());
        Assert.Equal(auditCount, await CountAsync<SupplierReapplicationHistory>());
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var persisted = await db.Set<SupplierEntity>().SingleAsync(row => row.Id == account.SupplierId);
        Assert.Equal(SupplierApprovalStatus.Rejected, persisted.ApprovalStatus);
        Assert.Equal("Secret synthetic rejection reason.", persisted.RejectionReason);
    }

    [Fact]
    public async Task OnlyActiveSupplierAccountsInRejectedStatusCanReapply()
    {
        var inactive = await fixture.CreateSupplierAsync(
            SupplierApprovalStatus.Rejected, isActive: false, rejectionReason: "Synthetic inactive reason.");
        using (var inactiveResponse = await fixture.Client.PostAsync(
            "/api/supplier/reapply", CreateReapplicationForm(inactive.Email, inactive.SupplierId,
                fixture.RegistrationCategoryId)))
        {
            Assert.Equal(HttpStatusCode.Forbidden, inactiveResponse.StatusCode);
        }

        var pending = await fixture.CreateSupplierAsync();
        using (var pendingResponse = await fixture.Client.PostAsync(
            "/api/supplier/reapply", CreateReapplicationForm(pending.Email, pending.SupplierId,
                fixture.RegistrationCategoryId)))
        {
            Assert.Equal(HttpStatusCode.Conflict, pendingResponse.StatusCode);
        }

        var buyer = await fixture.CreateUserAsync(UserRoles.Buyer);
        using (var buyerResponse = await fixture.Client.PostAsync(
            "/api/supplier/reapply", CreateReapplicationForm(buyer.Email, Guid.NewGuid().GetHashCode(),
                fixture.RegistrationCategoryId)))
        {
            Assert.Equal(HttpStatusCode.Forbidden, buyerResponse.StatusCode);
        }
    }

    [Fact]
    public async Task ReapplicationAuditFailureRollsBackStatusProfileDocumentAndHistoryChanges()
    {
        var account = await CreateRejectedRegisteredSupplierAsync("reapply-rollback");
        string originalFrontKey;
        string originalBusinessName;
        await using (var scope = fixture.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var supplier = await db.Set<SupplierEntity>().SingleAsync(row => row.Id == account.SupplierId);
            originalBusinessName = supplier.BusinessName;
            originalFrontKey = await db.Set<SupplierIdentityDocument>()
                .Where(document => document.SupplierId == account.SupplierId
                    && document.DocumentType == SupplierIdentityDocumentType.NicFront)
                .Select(document => document.StorageKey).SingleAsync();
        }
        fixture.CommandInterceptor.FailAfterReapplicationHistoryInsert();

        using var response = await fixture.Client.PostAsync(
            "/api/supplier/reapply", CreateReapplicationForm(account.Email, account.SupplierId,
                fixture.RegistrationCategoryId, CreateImage(SKEncodedImageFormat.Png), includeBack: false));

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal(1, fixture.CommandInterceptor.ReapplicationFailureCount);
        await using (var scope = fixture.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var supplier = await db.Set<SupplierEntity>().SingleAsync(row => row.Id == account.SupplierId);
            Assert.Equal(SupplierApprovalStatus.Rejected, supplier.ApprovalStatus);
            Assert.Equal("Synthetic prior rejection reason.", supplier.RejectionReason);
            Assert.Equal(originalBusinessName, supplier.BusinessName);
            Assert.Equal(originalFrontKey, await db.Set<SupplierIdentityDocument>()
                .Where(document => document.SupplierId == account.SupplierId
                    && document.DocumentType == SupplierIdentityDocumentType.NicFront)
                .Select(document => document.StorageKey).SingleAsync());
            Assert.Empty(await db.Set<SupplierIdentityDocumentHistory>()
                .Where(history => history.SupplierId == account.SupplierId).ToArrayAsync());
            Assert.Empty(await db.Set<SupplierReapplicationHistory>()
                .Where(history => history.SupplierId == account.SupplierId).ToArrayAsync());
            Assert.Equal(2, await db.Set<SupplierIdentityDocumentScanJob>()
                .Where(job => db.Set<SupplierIdentityDocument>().Any(document =>
                    document.Id == job.SupplierIdentityDocumentId && document.SupplierId == account.SupplierId))
                .CountAsync());
        }
    }

    [Fact]
    public async Task ConcurrentReapplicationsHaveOneWinnerAndOneConflictWithoutDuplicateAudit()
    {
        var account = await CreateRejectedRegisteredSupplierAsync("reapply-concurrent");
        using var firstContent = CreateReapplicationForm(account.Email, account.SupplierId,
            fixture.RegistrationCategoryId, CreateImage(SKEncodedImageFormat.Png), includeBack: false);
        using var secondContent = CreateReapplicationForm(account.Email, account.SupplierId,
            fixture.RegistrationCategoryId, CreateImage(SKEncodedImageFormat.Jpeg), includeBack: false);
        var first = fixture.Client.PostAsync("/api/supplier/reapply", firstContent);
        var second = fixture.Client.PostAsync("/api/supplier/reapply", secondContent);
        var responses = await Task.WhenAll(first, second);
        using var firstResponse = responses[0];
        using var secondResponse = responses[1];
        var statuses = new[] { firstResponse.StatusCode, secondResponse.StatusCode };
        Assert.Single(statuses, status => status == HttpStatusCode.OK);
        Assert.Single(statuses, status => status == HttpStatusCode.Conflict);

        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.Equal(SupplierApprovalStatus.Pending,
            (await db.Set<SupplierEntity>().SingleAsync(row => row.Id == account.SupplierId)).ApprovalStatus);
        Assert.Single(await db.Set<SupplierReapplicationHistory>()
            .Where(history => history.SupplierId == account.SupplierId).ToArrayAsync());
    }

    [Fact]
    public async Task RejectedSupplierMustReapplyAndRescanBeforeApproval()
    {
        var account = await CreateRejectedRegisteredSupplierAsync("reapply-before-approval");
        using (var directApproval = new HttpRequestMessage(HttpMethod.Post,
                   $"/api/admin/suppliers/{account.SupplierId}/approve")
               {
                   Content = new StringContent(string.Empty)
               })
        {
            directApproval.Headers.Authorization = new AuthenticationHeaderValue("Bearer", fixture.AdminAccessToken);
            using var denied = await fixture.Client.SendAsync(directApproval);
            Assert.Equal(HttpStatusCode.Conflict, denied.StatusCode);
        }

        using (var reapply = await fixture.Client.PostAsync("/api/supplier/reapply",
                   CreateReapplicationForm(account.Email, account.SupplierId,
                       fixture.RegistrationCategoryId, CreateImage(SKEncodedImageFormat.Jpeg), includeBack: false)))
        {
            Assert.Equal(HttpStatusCode.OK, reapply.StatusCode);
        }

        await fixture.EnsureCurrentDocumentsPassedBySyntheticScanAsync(account.SupplierId);
        using (var approve = new HttpRequestMessage(HttpMethod.Post,
                   $"/api/admin/suppliers/{account.SupplierId}/approve")
               {
                   Content = new StringContent(string.Empty)
               })
        {
            approve.Headers.Authorization = new AuthenticationHeaderValue("Bearer", fixture.AdminAccessToken);
            using var response = await fixture.Client.SendAsync(approve);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }

        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var supplier = await db.Set<SupplierEntity>().SingleAsync(row => row.Id == account.SupplierId);
        Assert.Equal(SupplierApprovalStatus.Approved, supplier.ApprovalStatus);
        var reviews = await db.Set<SupplierReviewHistory>().Where(row => row.SupplierId == account.SupplierId)
            .OrderBy(row => row.Id).ToArrayAsync();
        Assert.Equal(2, reviews.Length);
        Assert.Equal(SupplierApprovalStatus.Pending, reviews[0].PreviousApprovalStatus);
        Assert.Equal(SupplierApprovalStatus.Rejected, reviews[0].ResultingApprovalStatus);
        Assert.Equal("Synthetic prior rejection reason.", reviews[0].RejectionReason);
        Assert.Equal(SupplierApprovalStatus.Pending, reviews[1].PreviousApprovalStatus);
        Assert.Equal(SupplierApprovalStatus.Approved, reviews[1].ResultingApprovalStatus);
        Assert.Null(reviews[1].RejectionReason);
        Assert.Single(await db.Set<SupplierReapplicationHistory>().Where(row => row.SupplierId == account.SupplierId).ToArrayAsync());
        Assert.All(await db.Set<SupplierIdentityDocument>().Where(row => row.SupplierId == account.SupplierId).ToArrayAsync(),
            document => Assert.Equal(SupplierIdentityDocumentScanStatus.Passed, document.ScanStatus));
    }
    private async Task<TestSupplierAccount> CreateRejectedRegisteredSupplierAsync(string label)
    {
        var email = $"{label}-{Guid.NewGuid():N}@integration.test";
        var businessNumber = $"IT-{Guid.NewGuid():N}";
        using (var registration = CreateRegistrationForm(email, businessNumber))
        using (var response = await fixture.Client.PostAsync("/api/supplier/register", registration))
        {
            Assert.True(response.StatusCode == HttpStatusCode.Created,
                await response.Content.ReadAsStringAsync());
        }

        Guid userId;
        int supplierId;
        await using (var scope = fixture.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var user = await db.Users.SingleAsync(candidate => candidate.Email == email);
            userId = user.Id;
            supplierId = await db.Set<SupplierEntity>().Where(row => row.ApplicationUserId == userId)
                .Select(row => row.Id).SingleAsync();
        }

        using (var reject = new HttpRequestMessage(HttpMethod.Post,
                   $"/api/admin/suppliers/{supplierId}/reject")
               {
                   Content = JsonContent.Create(new RejectSupplierRequest
                   {
                       RejectionReason = "Synthetic prior rejection reason."
                   })
               })
        {
            reject.Headers.Authorization = new AuthenticationHeaderValue("Bearer", fixture.AdminAccessToken);
            using var response = await fixture.Client.SendAsync(reject);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }

        return new TestSupplierAccount(userId, supplierId, email, Password);
    }

    private async Task<int> CreateEligibleSubcategoryAsync()
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var electronics = await db.Set<Ecommerce_Backend.Domain.Entities.Category.Category>()
            .SingleAsync(category => category.Code == Ecommerce_Backend.Domain.Entities.Category.Category.ElectronicsCode && category.ParentId == null);
        var parent = new Ecommerce_Backend.Domain.Entities.Category.Category
        {
            Code = $"reapplication-parent-{Guid.NewGuid():N}",
            Name = $"Synthetic reapplication parent {Guid.NewGuid():N}",
            Description = "Synthetic reapplication test category parent",
            ParentId = electronics.Id,
            IsActive = true
        };
        await db.Set<Ecommerce_Backend.Domain.Entities.Category.Category>().AddAsync(parent);
        await db.SaveChangesAsync();
        var subcategory = new Ecommerce_Backend.Domain.Entities.Category.Category
        {
            Code = $"reapplication-subcategory-{Guid.NewGuid():N}",
            Name = $"Synthetic reapplication subcategory {Guid.NewGuid():N}",
            Description = "Synthetic reapplication selection",
            ParentCategoryId = parent.Id,
            IsActive = true
        };
        await db.Set<Ecommerce_Backend.Domain.Entities.Category.Category>().AddAsync(subcategory);
        await db.SaveChangesAsync();
        return subcategory.Id;
    }

    private MultipartFormDataContent CreateRegistrationForm(string email, string businessNumber)
    {
        var content = new MultipartFormDataContent();
        Add(content, "BusinessName", "Synthetic Supplier Business");
        Add(content, "BusinessRegistrationNumber", businessNumber);
        Add(content, "ContactNumber", "0110000000");
        Add(content, "District", "Colombo");
        Add(content, "BusinessType", "Retail");
        Add(content, "BusinessOfficialMail", "business@integration.test");
        Add(content, "BusinessAddress", "1 Synthetic Test Street");
        Add(content, "CityOrTown", "Colombo");
        Add(content, "BusinessDescription", "Synthetic registration for reapplication testing");
        Add(content, "FullName", "Synthetic Test Owner");
        Add(content, "Email", email);
        Add(content, "ResidentialAddress", "2 Synthetic Test Street");
        Add(content, "NICNumber", "199001234567");
        Add(content, "MobileNumber", "0770000000");
        Add(content, "Password", Password);
        Add(content, "ConfirmPassword", Password);
        Add(content, "CategoryIds", fixture.RegistrationCategoryId.ToString(System.Globalization.CultureInfo.InvariantCulture));
        AddFile(content, "NicFrontDocument", CreateImage(SKEncodedImageFormat.Jpeg), "front.jpg", "image/jpeg");
        AddFile(content, "NicBackDocument", CreateImage(SKEncodedImageFormat.Png), "back.png", "image/png");
        return content;
    }

    private static MultipartFormDataContent CreateReapplicationForm(
        string email,
        int supplierId,
        int categoryId,
        byte[]? front = null,
        bool includeBack = true,
        string? wrongPassword = null)
    {
        var content = new MultipartFormDataContent();
        Add(content, "AccountEmail", email);
        Add(content, "Password", wrongPassword ?? Password);
        Add(content, "BusinessName", "Reapplied Synthetic Supplier Business");
        Add(content, "BusinessRegistrationNumber", "REAPPLY-" + supplierId);
        Add(content, "ContactNumber", "0111111111");
        Add(content, "District", "Kandy");
        Add(content, "BusinessType", "Retail");
        Add(content, "BusinessOfficialMail", "reapplied-business@integration.test");
        Add(content, "BusinessAddress", "10 Reapplication Test Street");
        Add(content, "CityOrTown", "Kandy");
        Add(content, "BusinessDescription", "Synthetic reapplication update");
        Add(content, "FullName", "Synthetic Reapplying Owner");
        Add(content, "ResidentialAddress", "20 Reapplication Test Street");
        Add(content, "NICNumber", "199001234567");
        Add(content, "MobileNumber", "0771111111");
        Add(content, "CategoryIds", categoryId.ToString(System.Globalization.CultureInfo.InvariantCulture));
        if (front is not null)
        {
            AddFile(content, "NicFrontDocument", front,
                front.AsSpan().StartsWith(new byte[] { 0x89, 0x50, 0x4e, 0x47 }) ? "front.png" : "front.jpg",
                front.AsSpan().StartsWith(new byte[] { 0x89, 0x50, 0x4e, 0x47 }) ? "image/png" : "image/jpeg");
        }

        if (includeBack)
        {
            AddFile(content, "NicBackDocument", CreateImage(SKEncodedImageFormat.Png), "back.png", "image/png");
        }

        return content;
    }

    private static void Add(MultipartFormDataContent content, string name, string value) =>
        content.Add(new StringContent(value), name);

    private static void AddFile(MultipartFormDataContent content, string name, byte[] bytes, string fileName, string contentType)
    {
        var file = new ByteArrayContent(bytes);
        file.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        content.Add(file, name, fileName);
    }

    private static byte[] CreateImage(SKEncodedImageFormat format)
    {
        using var bitmap = new SKBitmap(48, 32);
        for (var y = 0; y < bitmap.Height; y++)
        for (var x = 0; x < bitmap.Width; x++)
            bitmap.SetPixel(x, y, new SKColor((byte)(x * 5), (byte)(y * 7), (byte)(x + y), 255));
        using var image = SKImage.FromBitmap(bitmap);
        using var encoded = image.Encode(format, 90);
        return encoded.ToArray();
    }

    private async Task<int> CountAsync<TEntity>() where TEntity : class
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().Set<TEntity>().CountAsync();
    }
}
