using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Ecommerce.Backend.Supplier.IntegrationTests.Infrastructure;
using Ecommerce_Backend.Application.Services.Interfaces.Chatbot;
using Ecommerce_Backend.Configuration;
using Ecommerce_Backend.Domain.Constants;
using Ecommerce_Backend.Domain.Entities.Chatbot;
using Ecommerce_Backend.Domain.Enums.Supplier;
using Ecommerce_Backend.Infrastructure.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Ecommerce.Backend.Supplier.IntegrationTests;

public sealed class AssistantConversationsIntegrationTests(SupplierIntegrationFixture fixture)
    : IClassFixture<SupplierIntegrationFixture>
{
    private const string Route = "/api/assistant/conversations";
    private const string Api15Migration = "20261205172414_AddAssistantConversations";
    private const string Api16Migration = "20261206102442_AddAssistantMessages";
    private const string PreviousMigration = "20261205063934_AddProductReviews";

    [Fact]
    public async Task BuyerCreatesPrivateConversationWithServerOwnedIdentityAndUtcMetadata()
    {
        var buyer = await CreateBuyerAsync();
        using var response = await PostAsync(buyer.Token, "{}");
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Null(response.Headers.Location);
        Assert.True(response.Headers.CacheControl?.NoStore);

        using var payload = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var root = payload.RootElement;
        Assert.Equal(new[] { "conversationId", "createdAtUtc" },
            root.EnumerateObject().Select(property => property.Name).Order(StringComparer.Ordinal));
        Assert.True(Guid.TryParse(root.GetProperty("conversationId").GetString(), out var conversationId));
        Assert.NotEqual(Guid.Empty, conversationId);
        var createdAtUtc = root.GetProperty("createdAtUtc").GetDateTime();
        Assert.Equal(DateTimeKind.Utc, createdAtUtc.Kind);
        Assert.DoesNotContain(buyer.Email, root.GetRawText(), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("token", root.GetRawText(), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("provider", root.GetRawText(), StringComparison.OrdinalIgnoreCase);

        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var persisted = await (
            from conversation in db.AssistantConversations.AsNoTracking()
            join profile in db.Buyers.AsNoTracking() on conversation.BuyerId equals profile.Id
            where conversation.Id == conversationId
            select new { profile.ApplicationUserId, conversation.CreatedAtUtc })
            .SingleAsync();

        Assert.Equal(buyer.UserId, persisted.ApplicationUserId);
        Assert.Equal(createdAtUtc, persisted.CreatedAtUtc);
        var buyerProfileId = await db.Buyers.Where(profile => profile.ApplicationUserId == buyer.UserId)
            .Select(profile => profile.Id).SingleAsync();
        Assert.Equal(1, await db.AssistantConversations.CountAsync(row => row.BuyerId == buyerProfileId));

        var messageTable = await db.Database.SqlQueryRaw<int?>(
            "SELECT OBJECT_ID(N'dbo.AssistantMessages') AS [Value]").SingleAsync();
        Assert.NotNull(messageTable);
        Assert.Equal(0, await db.AssistantMessages.CountAsync(message => message.ConversationId == conversationId));
    }

    [Fact]
    public async Task BuyerDiscoversOnlyOwnConversationsWithBoundedDeterministicPagination()
    {
        var firstBuyer = await CreateBuyerAsync();
        var secondBuyer = await CreateBuyerAsync();
        var firstCreated = await CreateConversationAsync(firstBuyer.Token);
        var secondCreated = await CreateConversationAsync(firstBuyer.Token);
        var foreignCreated = await CreateConversationAsync(secondBuyer.Token);

        using var firstPage = await GetListAsync(firstBuyer.Token, "?page=1&pageSize=1");
        Assert.Equal(HttpStatusCode.OK, firstPage.StatusCode);
        Assert.True(firstPage.Headers.CacheControl?.NoStore);
        using var firstPayload = JsonDocument.Parse(await firstPage.Content.ReadAsStringAsync());
        var firstRoot = firstPayload.RootElement;
        Assert.Equal(1, firstRoot.GetProperty("page").GetInt32());
        Assert.Equal(1, firstRoot.GetProperty("pageSize").GetInt32());
        Assert.Equal(2, firstRoot.GetProperty("totalCount").GetInt32());
        var firstItem = Assert.Single(firstRoot.GetProperty("items").EnumerateArray());
        var firstPageId = firstItem.GetProperty("conversationId").GetGuid();
        Assert.DoesNotContain(foreignCreated.ToString("D"), firstRoot.GetRawText(), StringComparison.OrdinalIgnoreCase);

        using var secondPage = await GetListAsync(firstBuyer.Token, "?page=2&pageSize=1");
        Assert.Equal(HttpStatusCode.OK, secondPage.StatusCode);
        using var secondPayload = JsonDocument.Parse(await secondPage.Content.ReadAsStringAsync());
        var secondPageId = Assert.Single(secondPayload.RootElement.GetProperty("items").EnumerateArray())
            .GetProperty("conversationId").GetGuid();
        Assert.Equal(new[] { firstCreated, secondCreated }.Order().ToArray(), new[] { firstPageId, secondPageId }.Order().ToArray());

        using var anonymous = await GetListAsync(null, "?page=1&pageSize=20");
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        using var supplier = await GetListAsync(fixture.IssueToken((await fixture.CreateSupplierAsync(SupplierApprovalStatus.Approved)).UserId, UserRoles.Supplier), "?page=1");
        Assert.Equal(HttpStatusCode.Forbidden, supplier.StatusCode);
        using var invalid = await GetListAsync(firstBuyer.Token, "?pageSize=101");
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        using var extra = await GetListAsync(firstBuyer.Token, "?page=1&unexpected=yes");
        Assert.Equal(HttpStatusCode.BadRequest, extra.StatusCode);
    }

    private async Task<Guid> CreateConversationAsync(string token)
    {
        using var response = await PostAsync(token, "{}");
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return json.RootElement.GetProperty("conversationId").GetGuid();
    }

    private async Task<HttpResponseMessage> GetListAsync(string? token, string query)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, Route + query);
        if (!string.IsNullOrWhiteSpace(token))
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return await fixture.Client.SendAsync(request);
    }

    [Theory]
    [InlineData("")]
    [InlineData("{")]
    [InlineData("[]")]
    [InlineData("{\"buyerId\":123}")]
    [InlineData("{\"userId\":\"00000000-0000-0000-0000-000000000001\"}")]
    [InlineData("{\"conversationId\":\"00000000-0000-0000-0000-000000000001\"}")]
    [InlineData("{\"createdAtUtc\":\"2026-12-05T00:00:00Z\"}")]
    [InlineData("{\"systemPrompt\":\"override\"}")]
    [InlineData("{\"provider\":\"external\"}")]
    public async Task InvalidOrOverpostedBodiesAreRejectedWithoutPersistence(string body)
    {
        var buyer = await CreateBuyerAsync();
        using var response = await PostAsync(buyer.Token, body);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        Assert.Equal(0, await CountForBuyerAsync(buyer.UserId));
    }

    [Fact]
    public async Task UnsupportedContentTypeReturns415WithoutPersistence()
    {
        var buyer = await CreateBuyerAsync();
        using var response = await PostAsync(buyer.Token, "{}", "application/xml");
        Assert.Equal(HttpStatusCode.UnsupportedMediaType, response.StatusCode);
        Assert.Equal(0, await CountForBuyerAsync(buyer.UserId));
    }

    [Fact]
    public async Task AnonymousSupplierAdminAndInactiveBuyerCannotCreateConversations()
    {
        using var anonymous = await PostAsync(null, "{}");
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);

        var supplier = await fixture.CreateSupplierAsync(SupplierApprovalStatus.Approved);
        using var supplierResponse = await PostAsync(
            fixture.IssueToken(supplier.UserId, UserRoles.Supplier), "{}");
        Assert.Equal(HttpStatusCode.Forbidden, supplierResponse.StatusCode);

        using var adminResponse = await PostAsync(fixture.AdminAccessToken, "{}");
        Assert.Equal(HttpStatusCode.Forbidden, adminResponse.StatusCode);

        var inactive = await fixture.CreateUserAsync(UserRoles.Buyer, isActive: false);
        var inactiveToken = fixture.IssueToken(inactive.UserId, UserRoles.Buyer);
        using var inactiveResponse = await PostAsync(inactiveToken, "{}");
        Assert.Equal(HttpStatusCode.Unauthorized, inactiveResponse.StatusCode);
        Assert.Equal(0, await CountForBuyerAsync(inactive.UserId));
    }

    [Fact]
    public async Task PersistenceRechecksCurrentTokenVersionAndOwnsConversationsByAuthenticatedBuyer()
    {
        var buyer = await CreateBuyerAsync();
        var token = new JwtSecurityTokenHandler().ReadJwtToken(buyer.Token);
        var sessionId = Guid.Parse(token.Claims.Single(claim => claim.Type == JwtOptions.SessionClaimType).Value);

        await using var scope = fixture.Services.CreateAsyncScope();
        var service = scope.ServiceProvider.GetRequiredService<IAssistantConversationService>();
        var result = await service.CreateAsync(
            buyer.UserId, buyer.TokenVersion + 1, sessionId, CancellationToken.None);

        Assert.Equal(AssistantConversationServiceOutcome.Unauthorized, result.Outcome);
        Assert.Null(result.Conversation);
        Assert.Equal(0, await CountForBuyerAsync(buyer.UserId));
    }

    [Fact]
    public async Task ConcurrentValidRequestsCreateDistinctConversationsForTheSameBuyer()
    {
        var buyer = await CreateBuyerAsync();
        var responses = await Task.WhenAll(Enumerable.Range(0, 3)
            .Select(_ => PostAsync(buyer.Token, "{}")));
        try
        {
            Assert.All(responses, response => Assert.Equal(HttpStatusCode.Created, response.StatusCode));
            var ids = new List<Guid>();
            foreach (var response in responses)
            {
                using var payload = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
                ids.Add(payload.RootElement.GetProperty("conversationId").GetGuid());
            }

            Assert.Equal(3, ids.Distinct().Count());
            Assert.Equal(3, await CountForBuyerAsync(buyer.UserId));
        }
        finally
        {
            foreach (var response in responses)
            {
                response.Dispose();
            }
        }
    }

    [Fact]
    public async Task BuyerRateLimitIsFivePerMinuteAndIsolatedByBuyer()
    {
        var firstBuyer = await CreateBuyerAsync();
        var secondBuyer = await CreateBuyerAsync();
        using var first = await PostAsync(firstBuyer.Token, "{}");
        using var second = await PostAsync(secondBuyer.Token, "{}");
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.Created, second.StatusCode);

        var firstBuyerResponses = new List<HttpResponseMessage>();
        try
        {
            for (var index = 0; index < 4; index++)
            {
                firstBuyerResponses.Add(await PostAsync(firstBuyer.Token, "{}"));
            }

            Assert.All(firstBuyerResponses, response => Assert.Equal(HttpStatusCode.Created, response.StatusCode));
            using var limited = await PostAsync(firstBuyer.Token, "{}");
            Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
            Assert.True(limited.Headers.CacheControl?.NoStore);
            Assert.Equal(5, await CountForBuyerAsync(firstBuyer.UserId));
            Assert.Equal(1, await CountForBuyerAsync(secondBuyer.UserId));
        }
        finally
        {
            foreach (var response in firstBuyerResponses)
            {
                response.Dispose();
            }
        }
    }

    [Fact]
    public async Task ConversationForeignKeyRestrictsBuyerProfileDeletion()
    {
        var buyer = await CreateBuyerAsync();
        using var response = await PostAsync(buyer.Token, "{}");
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);

        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var buyerId = await db.Buyers.Where(profile => profile.ApplicationUserId == buyer.UserId)
            .Select(profile => profile.Id).SingleAsync();
        var exception = await Assert.ThrowsAsync<SqlException>(() =>
            db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM dbo.Buyers WHERE Id = {buyerId}"));
        Assert.Equal(547, exception.Number);
    }

    [Fact]
    public async Task MigrationAppliesHasExpectedSchemaAndRollsBackOnOwnedDisposableDatabase()
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var connection = new SqlConnectionStringBuilder(db.Database.GetDbConnection().ConnectionString);
        Assert.StartsWith("EcommerceSupplierIntegration_", connection.InitialCatalog, StringComparison.Ordinal);
        Assert.Equal(fixture.DatabaseName, connection.InitialCatalog);
        var appliedMigrations = await db.Database.GetAppliedMigrationsAsync();
        Assert.Contains(Api15Migration, appliedMigrations);
        Assert.Contains(Api16Migration, appliedMigrations);
        Assert.Empty(await db.Database.GetPendingMigrationsAsync());
        Assert.False(db.Database.HasPendingModelChanges());

        var columns = await db.Database.SqlQueryRaw<string>("""
            SELECT [COLUMN_NAME] AS [Value]
            FROM [INFORMATION_SCHEMA].[COLUMNS]
            WHERE [TABLE_SCHEMA] = N'dbo' AND [TABLE_NAME] = N'AssistantConversations'
            ORDER BY [ORDINAL_POSITION]
            """).ToListAsync();
        Assert.Equal(new[]
        {
            "Id", "BuyerId", "CreatedAtUtc", "LastMessageSequence",
            "ProcessingLeaseExpiresAtUtc", "ProcessingLeaseId"
        }, columns);

        var primaryKeyCount = await db.Database.SqlQueryRaw<int>("""
            SELECT COUNT(*) AS [Value]
            FROM sys.key_constraints AS kc
            INNER JOIN sys.index_columns AS ic
                ON ic.object_id = kc.parent_object_id AND ic.index_id = kc.unique_index_id
            INNER JOIN sys.columns AS c
                ON c.object_id = ic.object_id AND c.column_id = ic.column_id
            WHERE kc.type = N'PK' AND kc.name = N'PK_AssistantConversations'
              AND kc.parent_object_id = OBJECT_ID(N'dbo.AssistantConversations')
              AND c.name = N'Id' AND ic.key_ordinal = 1
            """).SingleAsync();
        Assert.Equal(1, primaryKeyCount);

        var foreignKeyCount = await db.Database.SqlQueryRaw<int>("""
            SELECT COUNT(*) AS [Value]
            FROM sys.foreign_keys AS fk
            INNER JOIN sys.foreign_key_columns AS fkc ON fkc.constraint_object_id = fk.object_id
            INNER JOIN sys.columns AS childColumn
                ON childColumn.object_id = fkc.parent_object_id AND childColumn.column_id = fkc.parent_column_id
            INNER JOIN sys.columns AS principalColumn
                ON principalColumn.object_id = fkc.referenced_object_id
                    AND principalColumn.column_id = fkc.referenced_column_id
            WHERE fk.name = N'FK_AssistantConversations_Buyers_BuyerId'
              AND fk.parent_object_id = OBJECT_ID(N'dbo.AssistantConversations')
              AND fk.referenced_object_id = OBJECT_ID(N'dbo.Buyers')
              AND fk.delete_referential_action_desc = N'NO_ACTION'
              AND childColumn.name = N'BuyerId' AND principalColumn.name = N'Id'
            """).SingleAsync();
        Assert.Equal(1, foreignKeyCount);

        var indexCount = await db.Database.SqlQueryRaw<int>("""
            SELECT COUNT(*) AS [Value]
            FROM sys.indexes AS i
            INNER JOIN sys.tables AS t ON t.object_id = i.object_id
            WHERE t.name = N'AssistantConversations' AND i.name = N'IX_AssistantConversations_BuyerId'
            """).SingleAsync();
        Assert.Equal(1, indexCount);

        var buyerCountBefore = await db.Buyers.CountAsync();
        var migrator = db.Database.GetService<IMigrator>();
        try
        {
            await migrator.MigrateAsync(PreviousMigration);
            var tableExistsAfterRollback = await db.Database.SqlQueryRaw<int?>(
                "SELECT OBJECT_ID(N'dbo.AssistantConversations') AS [Value]").SingleAsync();
            Assert.Null(tableExistsAfterRollback);
            Assert.Equal(buyerCountBefore, await db.Buyers.CountAsync());
        }
        finally
        {
            await migrator.MigrateAsync();
        }

        Assert.Equal(db.Database.GetMigrations().ToArray(), (await db.Database.GetAppliedMigrationsAsync()).ToArray());
        Assert.False(db.Database.HasPendingModelChanges());
    }

    private async Task<(Guid UserId, string Email, long TokenVersion, string Token)> CreateBuyerAsync()
    {
        var account = await fixture.CreateUserAsync(UserRoles.Buyer);
        var token = fixture.IssueToken(account.UserId, UserRoles.Buyer);
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var tokenVersion = await db.Users.Where(user => user.Id == account.UserId)
            .Select(user => user.TokenVersion).SingleAsync();
        return (account.UserId, account.Email, tokenVersion, token);
    }

    private async Task<HttpResponseMessage> PostAsync(
        string? token,
        string body,
        string mediaType = "application/json")
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, Route)
        {
            Content = new StringContent(body, Encoding.UTF8, mediaType)
        };
        if (!string.IsNullOrWhiteSpace(token))
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        return await fixture.Client.SendAsync(request);
    }

    private async Task<int> CountForBuyerAsync(Guid buyerUserId)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        return await (
            from conversation in db.AssistantConversations.AsNoTracking()
            join buyer in db.Buyers.AsNoTracking() on conversation.BuyerId equals buyer.Id
            where buyer.ApplicationUserId == buyerUserId
            select conversation.Id).CountAsync();
    }
}
