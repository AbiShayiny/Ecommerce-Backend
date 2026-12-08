using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Ecommerce.Backend.Supplier.IntegrationTests.Infrastructure;
using Ecommerce_Backend.Application.DTOs.Auth;
using Ecommerce_Backend.Application.DTOs.Category;
using Ecommerce_Backend.Application.DTOs.Supplier;
using Ecommerce_Backend.Domain.Constants;
using Ecommerce_Backend.Domain.Entities.Category;
using Ecommerce_Backend.Domain.Entities.Identity;
using Ecommerce_Backend.Domain.Entities.Supplier;
using Ecommerce_Backend.Domain.Enums.Supplier;
using Ecommerce_Backend.Infrastructure.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SkiaSharp;
using Xunit;
using SupplierEntity = Ecommerce_Backend.Domain.Entities.Supplier.Supplier;

namespace Ecommerce.Backend.Supplier.IntegrationTests;

public sealed class SupplierWorkflowIntegrationTests(SupplierIntegrationFixture fixture)
    : IClassFixture<SupplierIntegrationFixture>
{
    private const string SupplierPassword = "SupplierIntegrationPassword-LocalDB-2026!";

    [Fact]
    public async Task SupplierRegistrationAcceptsEightCharacterPassword()
    {
        var email = NewEmail("password-boundary");
        var password = new string('x', 8);
        using var content = CreateRegistrationForm(email, NewBusinessNumber(), fixture.RegistrationCategoryId, password: password);
        using var response = await fixture.Client.PostAsync("/api/supplier/register", content);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        await using var scope = fixture.Services.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = await users.FindByEmailAsync(email);
        Assert.NotNull(user);
        Assert.True(await users.CheckPasswordAsync(user, password));
    }

    [Fact]
    public async Task DisposableDatabaseHasExpectedMigrationsAndSqlServerSchema()
    {
        Assert.StartsWith("EcommerceSupplierIntegration_", fixture.DatabaseName, StringComparison.Ordinal);
        Assert.DoesNotContain("EcommerceDB", fixture.DatabaseName, StringComparison.OrdinalIgnoreCase);

        var appliedMigrations = await fixture.GetAppliedMigrationsAsync();
        Assert.Contains("20261204053038_SupplierDevelopSchemaReconciliation", appliedMigrations);
        Assert.Equal("20261206102442_AddAssistantMessages", appliedMigrations.Last());

        await using var connection = new SqlConnection(fixture.GetTestConnectionString());
        await connection.OpenAsync();
        Assert.Equal(fixture.DatabaseName, await ScalarTextAsync(connection, "SELECT DB_NAME()"));

        Assert.Equal(1, await ScalarIntAsync(connection, """
            SELECT COUNT(*)
            FROM sys.columns
            WHERE object_id = OBJECT_ID(N'dbo.Suppliers')
              AND name = N'RowVersion'
              AND system_type_id = 189
              AND is_nullable = 0;
            """));
        Assert.Equal(1, await ScalarIntAsync(connection, """
            SELECT CASE WHEN OBJECT_ID(N'dbo.Supplier') IS NULL AND OBJECT_ID(N'dbo.Category') IS NULL
                AND OBJECT_ID(N'SupplierLegacy.Supplier') IS NOT NULL AND OBJECT_ID(N'SupplierLegacy.Category') IS NOT NULL
                THEN 1 ELSE 0 END;
            """));
        Assert.Equal(1, await ScalarIntAsync(connection, """
            SELECT COUNT(*) FROM dbo.Categories WHERE Code=N'electronics' AND ParentId IS NULL AND IsActive=1;
            """));
        Assert.Equal(1, await ScalarIntAsync(connection, """
            SELECT COUNT(*) FROM sys.foreign_keys WHERE name=N'FK_SupplierReviewHistory_SupplierApprovalAudits_SupplierApprovalAuditId';
            """));
        var historyColumns = await ReadStringsAsync(connection, """
            SELECT name FROM sys.columns
            WHERE object_id = OBJECT_ID(N'dbo.SupplierReviewHistory');
            """);
        Assert.Contains("SupplierId", historyColumns);
        Assert.Contains("PreviousApprovalStatus", historyColumns);
        Assert.Contains("ResultingApprovalStatus", historyColumns);
        Assert.Contains("RejectionReason", historyColumns);
        Assert.Contains("ReviewedByAdminId", historyColumns);
        Assert.Contains("ReviewedAtUtc", historyColumns);

        var auditColumns = await ReadStringsAsync(connection, """
            SELECT name FROM sys.columns
            WHERE object_id = OBJECT_ID(N'dbo.SupplierIdentityDocumentAccessAudit');
            """);
        Assert.Contains("SupplierId", auditColumns);
        Assert.Contains("DocumentType", auditColumns);
        Assert.Contains("AccessedByAdminId", auditColumns);
        Assert.Contains("AccessedAtUtc", auditColumns);
        var auditForeignKeys = await ReadStringsAsync(connection, """
            SELECT name FROM sys.foreign_keys
            WHERE parent_object_id = OBJECT_ID(N'dbo.SupplierIdentityDocumentAccessAudit')
              AND delete_referential_action_desc = N'NO_ACTION';
            """);
        Assert.Contains("FK_SupplierIdentityDocumentAccessAudit_Suppliers_SupplierId", auditForeignKeys);
        Assert.Contains("FK_SupplierIdentityDocumentAccessAudit_AspNetUsers_AccessedByAdminId", auditForeignKeys);
        var auditIndexes = await ReadStringsAsync(connection, """
            SELECT name FROM sys.indexes
            WHERE object_id = OBJECT_ID(N'dbo.SupplierIdentityDocumentAccessAudit') AND is_hypothetical = 0;
            """);
        Assert.Contains("IX_SupplierIdentityDocumentAccessAudit_SupplierId_AccessedAtUtc", auditIndexes);
        Assert.Contains("IX_SupplierIdentityDocumentAccessAudit_AccessedByAdminId_AccessedAtUtc", auditIndexes);

        var reapplicationColumns = await ReadStringsAsync(connection, """
            SELECT name FROM sys.columns
            WHERE object_id = OBJECT_ID(N'dbo.SupplierReapplicationHistory');
            """);
        Assert.Contains("SupplierId", reapplicationColumns);
        Assert.Contains("OperationId", reapplicationColumns);
        Assert.Contains("PreviousApprovalStatus", reapplicationColumns);
        Assert.Contains("ResultingApprovalStatus", reapplicationColumns);
        Assert.Contains("PreviousRejectionReason", reapplicationColumns);
        Assert.Contains("ReappliedAtUtc", reapplicationColumns);

        var documentHistoryColumns = await ReadStringsAsync(connection, """
            SELECT name FROM sys.columns
            WHERE object_id = OBJECT_ID(N'dbo.SupplierIdentityDocumentHistory');
            """);
        Assert.Contains("StorageKey", documentHistoryColumns);
        Assert.Contains("ContentSha256", documentHistoryColumns);
        Assert.Contains("ScanStatus", documentHistoryColumns);
        Assert.Contains("ScanJobStatus", documentHistoryColumns);
        Assert.Contains("SupersededAtUtc", documentHistoryColumns);

        var reapplicationConstraintNames = await ReadStringsAsync(connection, """
            SELECT name FROM sys.check_constraints
            WHERE parent_object_id = OBJECT_ID(N'dbo.SupplierReapplicationHistory');
            """);
        Assert.Contains("CK_SupplierReapplicationHistory_RejectedToPending", reapplicationConstraintNames);
        var reapplicationIndexes = await ReadStringsAsync(connection, """
            SELECT name FROM sys.indexes
            WHERE object_id = OBJECT_ID(N'dbo.SupplierReapplicationHistory') AND is_hypothetical = 0;
            """);
        Assert.Contains("IX_SupplierReapplicationHistory_OperationId", reapplicationIndexes);
        Assert.Contains("IX_SupplierReapplicationHistory_SupplierId_ReappliedAtUtc", reapplicationIndexes);
        var documentHistoryIndexes = await ReadStringsAsync(connection, """
            SELECT name FROM sys.indexes
            WHERE object_id = OBJECT_ID(N'dbo.SupplierIdentityDocumentHistory') AND is_hypothetical = 0;
            """);
        Assert.Contains("IX_SupplierIdentityDocumentHistory_ReapplicationOperationId_DocumentType", documentHistoryIndexes);
        Assert.Contains("IX_SupplierIdentityDocumentHistory_SupplierIdentityDocumentId_SupersededAtUtc", documentHistoryIndexes);
        Assert.Equal(1, await ScalarIntAsync(connection, """
            SELECT COUNT(*) FROM sys.indexes
            WHERE object_id = OBJECT_ID(N'dbo.SupplierReapplicationHistory')
              AND name = N'IX_SupplierReapplicationHistory_OperationId' AND is_unique = 1;
            """));
        Assert.Equal(1, await ScalarIntAsync(connection, """
            SELECT COUNT(*) FROM sys.indexes
            WHERE object_id = OBJECT_ID(N'dbo.SupplierIdentityDocumentHistory')
              AND name = N'IX_SupplierIdentityDocumentHistory_ReapplicationOperationId_DocumentType'
              AND is_unique = 1;
            """));
        var reapplicationForeignKeys = await ReadStringsAsync(connection, """
            SELECT name FROM sys.foreign_keys
            WHERE parent_object_id = OBJECT_ID(N'dbo.SupplierReapplicationHistory');
            """);
        Assert.Contains("FK_SupplierReapplicationHistory_Suppliers_SupplierId", reapplicationForeignKeys);
        Assert.Contains("FK_SupplierReapplicationHistory_SupplierRegistrationOperation_OperationId", reapplicationForeignKeys);

        var checkConstraints = await ReadStringsAsync(connection, """
            SELECT name FROM sys.check_constraints
            WHERE parent_object_id IN (OBJECT_ID(N'dbo.Suppliers'), OBJECT_ID(N'dbo.SupplierReviewHistory'));
            """);
        Assert.Contains("CK_Suppliers_RejectionReason_ApprovalStatus", checkConstraints);
        Assert.Contains("CK_SupplierReviewHistory_ValidTransition", checkConstraints);

        var foreignKeys = await ReadStringsAsync(connection, """
            SELECT name FROM sys.foreign_keys
            WHERE parent_object_id = OBJECT_ID(N'dbo.SupplierReviewHistory')
              AND delete_referential_action_desc = N'NO_ACTION';
            """);
        Assert.Contains("FK_SupplierReviewHistory_Suppliers_SupplierId", foreignKeys);
        Assert.Contains("FK_SupplierReviewHistory_AspNetUsers_ReviewedByAdminId", foreignKeys);
        Assert.Contains("FK_SupplierReviewHistory_SupplierApprovalAudits_SupplierApprovalAuditId", foreignKeys);

        var indexes = await ReadStringsAsync(connection, """
            SELECT name FROM sys.indexes
            WHERE object_id = OBJECT_ID(N'dbo.SupplierReviewHistory') AND is_hypothetical = 0;
            """);
        Assert.Contains("IX_SupplierReviewHistory_SupplierId_ReviewedAtUtc", indexes);
        Assert.Contains("IX_SupplierReviewHistory_ReviewedByAdminId", indexes);
    }

    [Fact]
    public async Task ValidRegistrationPersistsPendingIdentityDocumentsAndCategories()
    {
        var email = NewEmail("registered");
        var businessNumber = NewBusinessNumber();
        using var content = CreateRegistrationForm(email, businessNumber, fixture.RegistrationCategoryId);

        using var response = await fixture.Client.PostAsync("/api/supplier/register", content);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.True(Path.IsPathFullyQualified(fixture.StorageRoot));
        Assert.False(IsPathInside(Environment.CurrentDirectory, fixture.StorageRoot));

        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var user = await db.Users.SingleAsync(candidate => candidate.Email == email);
        var supplier = await db.Set<SupplierEntity>().SingleAsync(candidate => candidate.ApplicationUserId == user.Id);
        Assert.True(user.IsActive);
        Assert.Equal(SupplierApprovalStatus.Pending, supplier.ApprovalStatus);
        Assert.Equal(businessNumber, supplier.BusinessRegistrationNumber);
        Assert.Equal("Synthetic Test Owner", supplier.OwnerContactName);

        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        Assert.Equal([UserRoles.Supplier], await userManager.GetRolesAsync(user));

        var identityDocuments = await db.Set<SupplierIdentityDocument>()
            .Where(document => document.SupplierId == supplier.Id)
            .OrderBy(document => document.DocumentType)
            .ToArrayAsync();
        Assert.Equal(2, identityDocuments.Length);
        Assert.All(identityDocuments, document =>
        {
            Assert.True(document.SizeBytes > 0);
            Assert.Equal(SupplierIdentityDocumentScanStatus.Pending, document.ScanStatus);
            Assert.True(document.UploadedAtUtc.Kind == DateTimeKind.Utc);
            Assert.False(Path.IsPathRooted(document.StorageKey));
        });
        Assert.Contains(identityDocuments, document => document.DetectedContentType == "image/jpeg");
        Assert.Contains(identityDocuments, document => document.DetectedContentType == "image/png");

        var categories = await db.Set<SupplierCategory>()
            .Where(category => category.SupplierId == supplier.Id)
            .Select(category => category.CategoryId)
            .ToArrayAsync();
        Assert.Equal([fixture.RegistrationCategoryId], categories);

        var operation = await db.Set<SupplierRegistrationOperation>()
            .SingleAsync(candidate => candidate.SupplierId == supplier.Id);
        Assert.Equal(SupplierRegistrationOperationStatus.Committed, operation.Status);
        var operationDocuments = await db.Set<SupplierRegistrationOperationDocument>()
            .Where(document => document.OperationId == operation.Id)
            .ToArrayAsync();
        Assert.Equal(2, operationDocuments.Length);
        Assert.All(operationDocuments, document => Assert.NotNull(document.ContentSha256));
        var scanJobs = await db.Set<SupplierIdentityDocumentScanJob>()
            .Where(job => identityDocuments.Select(document => document.Id).Contains(job.SupplierIdentityDocumentId))
            .ToArrayAsync();
        Assert.Equal(2, scanJobs.Length);
        Assert.All(scanJobs, job => Assert.Equal(SupplierIdentityDocumentScanJobStatus.Queued, job.Status));
        Assert.All(identityDocuments, document =>
            Assert.Equal(operationDocuments.Single(operationDocument =>
                operationDocument.DocumentType == document.DocumentType).ContentSha256, document.ContentSha256));
    }

    [Fact]
    public async Task InvalidRegistrationDoesNotCreateAnIncompleteAccount()
    {
        var email = NewEmail("invalid");
        var businessNumber = NewBusinessNumber();
        using var content = CreateRegistrationForm(email, businessNumber, fixture.RegistrationCategoryId,
            businessName: " ");
        var operationCount = await CountAsync<SupplierRegistrationOperation>();

        using var response = await fixture.Client.PostAsync("/api/supplier/register", content);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.False(await db.Users.AnyAsync(user => user.Email == email));
        Assert.False(await db.Set<SupplierEntity>().AnyAsync(supplier => supplier.BusinessRegistrationNumber == businessNumber));
        Assert.Equal(operationCount, await db.Set<SupplierRegistrationOperation>().CountAsync());
    }

    [Fact]
    public async Task RegistrationTransactionFailureRollsBackIdentityAndSupplierRecords()
    {
        var email = NewEmail("rollback");
        var businessNumber = NewBusinessNumber();
        var documentCount = await CountAsync<SupplierIdentityDocument>();
        var scanJobCount = await CountAsync<SupplierIdentityDocumentScanJob>();
        fixture.CommandInterceptor.FailAfterUserInsertFor(email);
        using var content = CreateRegistrationForm(email, businessNumber, fixture.RegistrationCategoryId);

        using var response = await fixture.Client.PostAsync("/api/supplier/register", content);

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Equal(1, fixture.CommandInterceptor.RegistrationFailureCount);
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.False(await db.Users.AnyAsync(user => user.Email == email));
        Assert.False(await db.Set<SupplierEntity>().AnyAsync(supplier => supplier.BusinessRegistrationNumber == businessNumber));
        Assert.Equal(documentCount, await db.Set<SupplierIdentityDocument>().CountAsync());
        Assert.Equal(scanJobCount, await db.Set<SupplierIdentityDocumentScanJob>().CountAsync());
    }

    [Fact]
    public async Task SupplierLoginAndIssuedTokensEnforceCurrentEligibility()
    {
        const string rejectionReason = "Synthetic identity document review required.";
        var pending = await fixture.CreateSupplierAsync();
        var approved = await fixture.CreateSupplierAsync(
            SupplierApprovalStatus.Approved, categoryIds: [fixture.RegistrationCategoryId]);
        var rejected = await fixture.CreateSupplierAsync(
            SupplierApprovalStatus.Rejected, rejectionReason: rejectionReason);
        var inactive = await fixture.CreateSupplierAsync(
            SupplierApprovalStatus.Approved, isActive: false);

        using (var pendingResponse = await LoginSupplierAsync(pending.Email, pending.Password))
        {
            Assert.Equal(HttpStatusCode.Forbidden, pendingResponse.StatusCode);
            var pendingBody = await pendingResponse.Content.ReadAsStringAsync();
            Assert.Contains("pending", pendingBody, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("accessToken", pendingBody, StringComparison.OrdinalIgnoreCase);
        }

        using (var pendingTokenResponse = await GetWithBearerAsync(
            "/api/supplier/categories", fixture.IssueToken(pending.UserId, UserRoles.Supplier)))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, pendingTokenResponse.StatusCode);
        }

        using (var approvedResponse = await LoginSupplierAsync(approved.Email, approved.Password))
        {
            Assert.Equal(HttpStatusCode.OK, approvedResponse.StatusCode);
            var login = await approvedResponse.Content.ReadFromJsonAsync<LoginResponse>();
            Assert.NotNull(login);
            Assert.Equal(UserRoles.Supplier, login.Role);
            Assert.False(string.IsNullOrWhiteSpace(login.AccessToken));

            using var categoryResponse = await GetWithBearerAsync("/api/supplier/categories", login.AccessToken);
            Assert.Equal(HttpStatusCode.OK, categoryResponse.StatusCode);
            var categories = await categoryResponse.Content.ReadFromJsonAsync<SupplierCategoryResponse>();
            Assert.Contains(fixture.RegistrationCategoryId, categories!.CategoryIds);

            using var replace = new HttpRequestMessage(HttpMethod.Put, "/api/supplier/categories")
            {
                Content = JsonContent.Create(new ReplaceSupplierCategoriesRequest
                {
                    CategoryIds = [fixture.RegistrationCategoryId]
                })
            };
            replace.Headers.Authorization = new AuthenticationHeaderValue("Bearer", login.AccessToken);
            using var replaceResponse = await fixture.Client.SendAsync(replace);
            Assert.Equal(HttpStatusCode.OK, replaceResponse.StatusCode);

            await SetUserActiveAsync(approved.UserId, isActive: false);
            using var staleTokenResponse = await GetWithBearerAsync("/api/supplier/categories", login.AccessToken);
            Assert.Equal(HttpStatusCode.Unauthorized, staleTokenResponse.StatusCode);
        }

        using (var rejectedResponse = await LoginSupplierAsync(rejected.Email, rejected.Password))
        {
            Assert.Equal(HttpStatusCode.Forbidden, rejectedResponse.StatusCode);
            using var body = await rejectedResponse.Content.ReadFromJsonAsync<JsonDocument>();
            Assert.Equal(rejectionReason, body!.RootElement.GetProperty("rejectionReason").GetString());
            Assert.False(body.RootElement.TryGetProperty("accessToken", out _));
        }

        using (var invalidCredentialResponse = await LoginSupplierAsync(rejected.Email, "wrong password"))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, invalidCredentialResponse.StatusCode);
            var body = await invalidCredentialResponse.Content.ReadAsStringAsync();
            Assert.DoesNotContain(rejectionReason, body, StringComparison.Ordinal);
        }

        using (var rejectedTokenResponse = await GetWithBearerAsync(
            "/api/supplier/categories", fixture.IssueToken(rejected.UserId, UserRoles.Supplier)))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, rejectedTokenResponse.StatusCode);
        }

        using (var inactiveResponse = await LoginSupplierAsync(inactive.Email, inactive.Password))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, inactiveResponse.StatusCode);
        }

        using (var inactiveTokenResponse = await GetWithBearerAsync(
            "/api/supplier/categories", fixture.IssueToken(inactive.UserId, UserRoles.Supplier)))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, inactiveTokenResponse.StatusCode);
        }
    }

    [Fact]
    public async Task AdminReviewValidatesTransitionsAndPreservesAppendOnlyAuditHistory()
    {
        var toApprove = await fixture.CreateSupplierAsync();
        var toRejectThenApprove = await fixture.CreateSupplierAsync();
        await fixture.EnsureCurrentDocumentsPassedBySyntheticScanAsync(toApprove.SupplierId);
        var pendingResponse = await GetWithBearerAsync(
            "/api/admin/suppliers/pending", fixture.AdminAccessToken);
        using (pendingResponse)
        {
            Assert.Equal(HttpStatusCode.OK, pendingResponse.StatusCode);
            var pending = await pendingResponse.Content.ReadFromJsonAsync<SupplierManagementResponse[]>();
            Assert.Contains(pending!, supplier => supplier.Id == toApprove.SupplierId);
            Assert.Contains(pending!, supplier => supplier.Id == toRejectThenApprove.SupplierId);
        }

        using (var approve = await PostWithBearerAsync(
            $"/api/admin/suppliers/{toApprove.SupplierId}/approve", "", fixture.AdminAccessToken))
        {
            Assert.Equal(HttpStatusCode.OK, approve.StatusCode);
        }

        using (var invalidRejection = await PostWithBearerAsync(
            $"/api/admin/suppliers/{toRejectThenApprove.SupplierId}/reject",
            "{\"rejectionReason\":\"   \"}", fixture.AdminAccessToken))
        {
            Assert.Equal(HttpStatusCode.BadRequest, invalidRejection.StatusCode);
        }

        const string reason = "Synthetic registration history must retain this reason.";
        using (var reject = await PostWithBearerAsync(
            $"/api/admin/suppliers/{toRejectThenApprove.SupplierId}/reject",
            JsonSerializer.Serialize(new RejectSupplierRequest { RejectionReason = reason }),
            fixture.AdminAccessToken))
        {
            Assert.Equal(HttpStatusCode.OK, reject.StatusCode);
        }

        using (var approveRejected = await PostWithBearerAsync(
            $"/api/admin/suppliers/{toRejectThenApprove.SupplierId}/approve", "", fixture.AdminAccessToken))
        {
            Assert.Equal(HttpStatusCode.Conflict, approveRejected.StatusCode);
        }

        using (var rejectApproved = await PostWithBearerAsync(
            $"/api/admin/suppliers/{toApprove.SupplierId}/reject",
            JsonSerializer.Serialize(new RejectSupplierRequest { RejectionReason = "No reverse transition." }),
            fixture.AdminAccessToken))
        {
            Assert.Equal(HttpStatusCode.Conflict, rejectApproved.StatusCode);
        }

        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var approved = await db.Set<SupplierEntity>().SingleAsync(supplier => supplier.Id == toApprove.SupplierId);
        Assert.Equal(SupplierApprovalStatus.Approved, approved.ApprovalStatus);
        Assert.Empty(await db.Set<SupplierReviewHistory>()
            .Where(history => history.SupplierId == toApprove.SupplierId)
            .Where(history => history.ResultingApprovalStatus == SupplierApprovalStatus.Rejected)
            .ToArrayAsync());

        var history = await db.Set<SupplierReviewHistory>()
            .Where(record => record.SupplierId == toRejectThenApprove.SupplierId)
            .OrderBy(record => record.Id)
            .ToArrayAsync();
        Assert.Single(history);
        Assert.Equal(SupplierApprovalStatus.Pending, history[0].PreviousApprovalStatus);
        Assert.Equal(SupplierApprovalStatus.Rejected, history[0].ResultingApprovalStatus);
        Assert.Equal(reason, history[0].RejectionReason);
        Assert.All(history, record =>
        {
            Assert.Equal(fixture.AdminUserId, record.ReviewedByAdminId);
            Assert.Equal(DateTimeKind.Utc, record.ReviewedAtUtc.Kind);
        });
    }

    [Fact]
    public async Task AdminLoginAndCategoryEndpointsRemainAvailableOnlyToAdmins()
    {
        var loginToken = await fixture.LoginAsync(fixture.AdminEmail, fixture.AdminPassword);
        using (var list = await GetWithBearerAsync("/api/admin/categories", loginToken))
        {
            Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        }

        var parent = await CreateCategoryAsync("Integration API parent", null, loginToken);
        var child = await CreateCategoryAsync("Integration API child", parent.Id, loginToken);
        using (var get = await GetWithBearerAsync($"/api/admin/categories/{child.Id}", loginToken))
        {
            Assert.Equal(HttpStatusCode.OK, get.StatusCode);
            var category = await get.Content.ReadFromJsonAsync<CategoryResponse>();
            Assert.Equal(parent.Id, category!.ParentCategoryId);
        }

        using (var currentResponse = await GetWithBearerAsync($"/api/admin/categories/{child.Id}", loginToken))
        {
            Assert.Equal(HttpStatusCode.OK, currentResponse.StatusCode);
            var current = await currentResponse.Content.ReadFromJsonAsync<CategoryResponse>();
            Assert.NotNull(current?.RowVersion);
            using var update = new HttpRequestMessage(HttpMethod.Put, $"/api/admin/categories/{child.Id}")
            {
                Content = JsonContent.Create(new UpdateCategoryRequest
                {
                    Name = "Integration API child updated",
                    Description = current.Description,
                    ParentId = current.ParentId,
                    IsActive = current.IsActive,
                    RowVersion = current.RowVersion!
                })
            };
            update.Headers.Authorization = new AuthenticationHeaderValue("Bearer", loginToken);
            using var updated = await fixture.Client.SendAsync(update);
            Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
        }
        using (var deactivate = await PatchWithBearerAsync($"/api/admin/categories/{child.Id}/deactivate", loginToken))
        {
            Assert.Equal(HttpStatusCode.OK, deactivate.StatusCode);
        }

        using (var reactivate = await PatchWithBearerAsync($"/api/admin/categories/{child.Id}/reactivate", loginToken))
        {
            Assert.Equal(HttpStatusCode.OK, reactivate.StatusCode);
        }

        var buyer = await fixture.CreateUserAsync(UserRoles.Buyer);
        var buyerToken = fixture.IssueToken(buyer.UserId, UserRoles.Buyer);
        using (var categoryList = await GetWithBearerAsync("/api/admin/categories", buyerToken))
        {
            Assert.Equal(HttpStatusCode.Forbidden, categoryList.StatusCode);
        }

        using (var supplierList = await GetWithBearerAsync("/api/admin/suppliers/pending", buyerToken))
        {
            Assert.Equal(HttpStatusCode.Forbidden, supplierList.StatusCode);
        }
    }

    [Fact]
    public async Task ConcurrentStaleAdminReviewsReturnConflictAndPersistOnlyOneDecision()
    {
        var supplier = await fixture.CreateSupplierAsync();
        await fixture.EnsureCurrentDocumentsPassedBySyntheticScanAsync(supplier.SupplierId);
        fixture.ReviewConcurrencyInterceptor.Arm(supplier.SupplierId);

        try
        {
            using var approve = AuthorizedRequest(HttpMethod.Post,
                $"/api/admin/suppliers/{supplier.SupplierId}/approve", fixture.AdminAccessToken,
                new StringContent(string.Empty));
            using var reject = AuthorizedRequest(HttpMethod.Post,
                $"/api/admin/suppliers/{supplier.SupplierId}/reject", fixture.AdminAccessToken,
                JsonContent.Create(new RejectSupplierRequest { RejectionReason = "Concurrent synthetic review." }));

            var pendingRequests = new[]
            {
                fixture.Client.SendAsync(approve),
                fixture.Client.SendAsync(reject)
            };
            var responses = await Task.WhenAll(pendingRequests);
            using var first = responses[0];
            using var second = responses[1];
            var statuses = new[] { first.StatusCode, second.StatusCode };
            Assert.Single(statuses, status => status == HttpStatusCode.OK);
            Assert.Single(statuses, status => status == HttpStatusCode.Conflict);
            Assert.Equal(2, fixture.ReviewConcurrencyInterceptor.Arrivals);

            await using var scope = fixture.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var history = await db.Set<SupplierReviewHistory>()
                .Where(record => record.SupplierId == supplier.SupplierId)
                .ToArrayAsync();
            Assert.Single(history);
        }
        finally
        {
            fixture.ReviewConcurrencyInterceptor.Disarm();
        }
    }

    [Fact]
    public async Task AuditInsertFailureRollsBackSupplierStatusUpdate()
    {
        var supplier = await fixture.CreateSupplierAsync();
        await fixture.EnsureCurrentDocumentsPassedBySyntheticScanAsync(supplier.SupplierId);
        fixture.CommandInterceptor.FailAfterReviewInsert();
        Exception? requestFailure = null;
        HttpResponseMessage? response = null;

        try
        {
            response = await PostWithBearerAsync(
                $"/api/admin/suppliers/{supplier.SupplierId}/approve", "", fixture.AdminAccessToken);
        }
        catch (Exception failure)
        {
            requestFailure = failure;
        }
        finally
        {
            response?.Dispose();
        }

        Assert.True(response?.StatusCode == HttpStatusCode.InternalServerError || requestFailure is not null,
            "The injected SQL command failure should fail the review request.");
        Assert.Equal(1, fixture.CommandInterceptor.ReviewFailureCount);
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var persistedSupplier = await db.Set<SupplierEntity>().SingleAsync(row => row.Id == supplier.SupplierId);
        Assert.Equal(SupplierApprovalStatus.Pending, persistedSupplier.ApprovalStatus);
        Assert.Empty(await db.Set<SupplierReviewHistory>()
            .Where(record => record.SupplierId == supplier.SupplierId)
            .ToArrayAsync());
    }

    private async Task<CategoryResponse> CreateCategoryAsync(string name, int? parentId, string token)
    {
        using var request = AuthorizedRequest(HttpMethod.Post, "/api/admin/categories", token,
            JsonContent.Create(new CreateCategoryRequest { Name = name, ParentCategoryId = parentId }));
        using var response = await fixture.Client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<CategoryResponse>())!;
    }

    private async Task<HttpResponseMessage> LoginSupplierAsync(string email, string password)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/supplier/login");
        request.Headers.Add("Origin", "https://integration.test");
        request.Headers.Add("X-CSRF-Protection", "1");
        request.Content = JsonContent.Create(new LoginRequest { Email = email, Password = password });
        return await fixture.Client.SendAsync(request);
    }

    private Task<HttpResponseMessage> GetWithBearerAsync(string path, string token) =>
        SendWithBearerAsync(HttpMethod.Get, path, token);

    private Task<HttpResponseMessage> PostWithBearerAsync(string path, string json, string token) =>
        SendWithBearerAsync(HttpMethod.Post, path, token,
            new StringContent(json, Encoding.UTF8, "application/json"));

    private Task<HttpResponseMessage> PatchWithBearerAsync(string path, string token) =>
        SendWithBearerAsync(HttpMethod.Patch, path, token);

    private Task<HttpResponseMessage> SendWithBearerAsync(
        HttpMethod method, string path, string token, HttpContent? content = null) =>
        fixture.Client.SendAsync(AuthorizedRequest(method, path, token, content));

    private static HttpRequestMessage AuthorizedRequest(
        HttpMethod method, string path, string token, HttpContent? content = null)
    {
        var request = new HttpRequestMessage(method, path) { Content = content };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return request;
    }

    private static MultipartFormDataContent CreateRegistrationForm(
        string email,
        string businessNumber,
        int categoryId,
        string businessName = "Synthetic Supplier Business",
        byte[]? frontImage = null, string? password = null)
    {
        var content = new MultipartFormDataContent();
        Add(content, "BusinessName", businessName);
        Add(content, "BusinessRegistrationNumber", businessNumber);
        Add(content, "ContactNumber", "0110000000");
        Add(content, "District", "Colombo");
        Add(content, "BusinessType", "Retail");
        Add(content, "BusinessOfficialMail", "business@integration.test");
        Add(content, "BusinessAddress", "1 Synthetic Test Street");
        Add(content, "CityOrTown", "Colombo");
        Add(content, "BusinessDescription", "Synthetic test registration");
        Add(content, "FullName", "Synthetic Test Owner");
        Add(content, "Email", email);
        Add(content, "ResidentialAddress", "2 Synthetic Test Street");
        Add(content, "NICNumber", "199001234567");
        Add(content, "MobileNumber", "0770000000");
        Add(content, "Password", password ?? SupplierPassword);
        Add(content, "ConfirmPassword", password ?? SupplierPassword);
        Add(content, "CategoryIds", categoryId.ToString(System.Globalization.CultureInfo.InvariantCulture));
        AddFile(content, "NicFrontDocument", frontImage ?? CreateImage(SKEncodedImageFormat.Jpeg), "front.jpg", "image/jpeg");
        AddFile(content, "NicBackDocument", CreateImage(SKEncodedImageFormat.Png), "back.png", "image/png");
        return content;
    }

    private static void Add(MultipartFormDataContent content, string name, string value) =>
        content.Add(new StringContent(value), name);

    private static void AddFile(
        MultipartFormDataContent content, string name, byte[] bytes, string fileName, string mediaType)
    {
        var file = new ByteArrayContent(bytes);
        file.Headers.ContentType = new MediaTypeHeaderValue(mediaType);
        content.Add(file, name, fileName);
    }

    private static byte[] CreateImage(SKEncodedImageFormat format)
    {
        using var bitmap = new SKBitmap(48, 32);
        for (var y = 0; y < bitmap.Height; y++)
        {
            for (var x = 0; x < bitmap.Width; x++)
            {
                bitmap.SetPixel(x, y, new SKColor((byte)(x * 5), (byte)(y * 7), (byte)(x + y), 255));
            }
        }

        using var image = SKImage.FromBitmap(bitmap);
        using var encoded = image.Encode(format, 90);
        return encoded.ToArray();
    }

    private static string NewEmail(string label) => $"{label}-{Guid.NewGuid():N}@integration.test";

    private static string NewBusinessNumber() => $"IT-{Guid.NewGuid():N}";

    private async Task SetUserActiveAsync(Guid userId, bool isActive)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var user = await db.Users.SingleAsync(candidate => candidate.Id == userId);
        user.IsActive = isActive;
        await db.SaveChangesAsync();
    }

    private async Task<int> CountAsync<TEntity>() where TEntity : class
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        return await db.Set<TEntity>().CountAsync();
    }

    private static bool IsPathInside(string root, string path)
    {
        var fullRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        var fullPath = Path.GetFullPath(path);
        var prefix = Path.EndsInDirectorySeparator(fullRoot) ? fullRoot : fullRoot + Path.DirectorySeparatorChar;
        return fullPath.StartsWith(prefix,
            OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
    }

    private static async Task<string> ScalarTextAsync(SqlConnection connection, string sql)
    {
        await using var command = new SqlCommand(sql, connection);
        return Convert.ToString(await command.ExecuteScalarAsync()) ?? string.Empty;
    }

    private static async Task<int> ScalarIntAsync(SqlConnection connection, string sql)
    {
        await using var command = new SqlCommand(sql, connection);
        return Convert.ToInt32(await command.ExecuteScalarAsync());
    }

    private static async Task<string[]> ReadStringsAsync(SqlConnection connection, string sql)
    {
        await using var command = new SqlCommand(sql, connection);
        await using var reader = await command.ExecuteReaderAsync();
        var values = new List<string>();
        while (await reader.ReadAsync())
        {
            values.Add(reader.GetString(0));
        }

        return values.ToArray();
    }
}
