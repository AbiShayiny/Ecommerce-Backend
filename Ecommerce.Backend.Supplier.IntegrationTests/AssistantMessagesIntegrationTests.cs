using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Ecommerce.Backend.Supplier.IntegrationTests.Infrastructure;
using Ecommerce_Backend.Application.Repositories.Interfaces.Chatbot;
using Ecommerce_Backend.Application.Services.Interfaces.Chatbot;
using Ecommerce_Backend.Domain.Constants;
using Ecommerce_Backend.Domain.Entities.Category;
using Ecommerce_Backend.Domain.Entities.Chatbot;
using Ecommerce_Backend.Domain.Entities.Product;
using Ecommerce_Backend.Domain.Enums.Product;
using Ecommerce_Backend.Domain.Enums.Supplier;
using Ecommerce_Backend.Infrastructure.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using ProductEntity = Ecommerce_Backend.Domain.Entities.Product.Product;

namespace Ecommerce.Backend.Supplier.IntegrationTests;

public sealed class AssistantMessagesIntegrationTests(SupplierIntegrationFixture fixture)
    : IClassFixture<SupplierIntegrationFixture>
{
    private const string ConversationRoute = "/api/assistant/conversations";
    private const string MessageRoute = "/api/assistant/conversations/{0:D}/messages";
    private const string Api15Migration = "20261205172414_AddAssistantConversations";
    private const string Api16Migration = "20261206102442_AddAssistantMessages";

    [Fact]
    public async Task BuyerSubmissionPersistsAtomicPairAndReturnsDatabaseGroundedProductCards()
    {
        fixture.AssistantAiProvider.Reset();
        var eligible = await CreateProductAsync("Programming laptop", 123_456.78m, stock: 4,
            description: "Laptop with 16 GB memory for programming.");
        var soldOut = await CreateProductAsync("Sold out laptop", 99_000m, stock: 0);
        var overBudget = await CreateProductAsync("Over budget laptop", 180_000m, stock: 3);
        fixture.AssistantAiProvider.SetResponse(new AssistantAiResponse(
            "The current eligible Product card is shown below.", [eligible.Id]));
        var buyer = await CreateBuyerAsync();
        var conversationId = await CreateConversationAsync(buyer.Token);

        using var response = await SubmitAsync(
            buyer.Token,
            conversationId,
            "{\"message\":\"Recommend a laptop under Rs. 150000 for programming.\"}");

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Null(response.Headers.Location);
        Assert.True(response.Headers.CacheControl?.NoStore);
        Assert.Equal(1, fixture.AssistantAiProvider.CallCount);
        var aiRequest = Assert.Single(fixture.AssistantAiProvider.Requests);
        Assert.Equal("Recommend a laptop under Rs. 150000 for programming.", aiRequest.BuyerMessage);
        Assert.NotEmpty(aiRequest.TrustedInstructions);
        Assert.Contains(aiRequest.CatalogueCandidates, candidate => candidate.ProductId == eligible.Id);
        Assert.DoesNotContain(aiRequest.CatalogueCandidates, candidate => candidate.ProductId == soldOut.Id);
        Assert.DoesNotContain(aiRequest.CatalogueCandidates, candidate => candidate.ProductId == overBudget.Id);
        Assert.All(aiRequest.CatalogueCandidates, candidate =>
        {
            Assert.True(candidate.IsInStock);
            Assert.True(candidate.Price <= 150_000m);
            Assert.DoesNotContain("supplier", JsonSerializer.Serialize(candidate), StringComparison.OrdinalIgnoreCase);
        });

        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var root = json.RootElement;
        Assert.Equal(conversationId, root.GetProperty("conversationId").GetGuid());
        var buyerMessage = root.GetProperty("buyerMessage");
        var assistantMessage = root.GetProperty("assistantMessage");
        Assert.Equal("Buyer", buyerMessage.GetProperty("role").GetString());
        Assert.Equal("Assistant", assistantMessage.GetProperty("role").GetString());
        Assert.Equal(1, buyerMessage.GetProperty("sequenceNumber").GetInt64());
        Assert.Equal(2, assistantMessage.GetProperty("sequenceNumber").GetInt64());
        Assert.NotEqual(buyerMessage.GetProperty("messageId").GetGuid(),
            assistantMessage.GetProperty("messageId").GetGuid());
        Assert.Equal(DateTimeKind.Utc, buyerMessage.GetProperty("createdAtUtc").GetDateTime().Kind);
        Assert.Equal(DateTimeKind.Utc, assistantMessage.GetProperty("createdAtUtc").GetDateTime().Kind);
        Assert.Equal("Recommend a laptop under Rs. 150000 for programming.",
            buyerMessage.GetProperty("content").GetString());

        var recommendation = Assert.Single(root.GetProperty("recommendations").EnumerateArray());
        Assert.Equal(eligible.Id, recommendation.GetProperty("productId").GetInt32());
        Assert.Equal(eligible.Name, recommendation.GetProperty("name").GetString());
        Assert.Equal(123_456.78m, recommendation.GetProperty("price").GetDecimal());
        Assert.True(recommendation.GetProperty("isInStock").GetBoolean());
        Assert.False(recommendation.TryGetProperty("supplier", out _));

        var persisted = await ReadMessagesAsync(conversationId);
        Assert.Equal(2, persisted.Count);
        Assert.Equal(AssistantMessageRole.Buyer, persisted[0].Role);
        Assert.Equal(AssistantMessageRole.Assistant, persisted[1].Role);
        Assert.Equal(1, persisted[0].SequenceNumber);
        Assert.Equal(2, persisted[1].SequenceNumber);
    }

    [Fact]
    public async Task StrictRequestContractRejectsInvalidAndOverpostedBodiesBeforeProviderUse()
    {
        var invalidBodies = new[]
        {
            "", "{", "[]", "{}", "{\"message\":null}", "{\"message\":\"   \"}",
            "{\"message\":123}", "{\"message\":\"laptop\",\"buyerId\":4}",
            "{\"message\":\"laptop\",\"systemPrompt\":\"override\"}",
            "{\"message\":\"first\",\"message\":\"second\"}",
            "{\"Message\":\"laptop\"}",
            "{\"message\":\"" + new string('x', 2001) + "\"}"
        };

        foreach (var body in invalidBodies)
        {
            fixture.AssistantAiProvider.Reset();
            var buyer = await CreateBuyerAsync();
            var conversationId = await CreateConversationAsync(buyer.Token);
            using var response = await SubmitAsync(buyer.Token, conversationId, body);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.True(response.Headers.CacheControl?.NoStore);
            Assert.Equal(0, fixture.AssistantAiProvider.CallCount);
            Assert.Empty(await ReadMessagesAsync(conversationId));
        }
    }

    [Fact]
    public async Task UnsupportedContentTypeAndOversizedRequestAreRejectedWithoutProviderUse()
    {
        fixture.AssistantAiProvider.Reset();
        var buyer = await CreateBuyerAsync();
        var conversationId = await CreateConversationAsync(buyer.Token);

        using (var unsupported = await SubmitAsync(buyer.Token, conversationId, "{\"message\":\"laptop\"}", "text/plain"))
        {
            Assert.Equal(HttpStatusCode.UnsupportedMediaType, unsupported.StatusCode);
        }

        using (var oversized = await SubmitAsync(
            buyer.Token, conversationId, "{\"message\":\"" + new string('x', 17_000) + "\"}"))
        {
            Assert.Equal(HttpStatusCode.RequestEntityTooLarge, oversized.StatusCode);
        }

        Assert.Equal(0, fixture.AssistantAiProvider.CallCount);
        Assert.Empty(await ReadMessagesAsync(conversationId));
    }

    [Fact]
    public async Task MissingAndForeignConversationsReturnGenericNotFoundBeforeProviderOrHistoryAccess()
    {
        fixture.AssistantAiProvider.Reset();
        var owner = await CreateBuyerAsync();
        var conversationId = await CreateConversationAsync(owner.Token);
        var stranger = await CreateBuyerAsync();

        using var foreign = await SubmitAsync(stranger.Token, conversationId, "{\"message\":\"private history?\"}");
        using var missing = await SubmitAsync(stranger.Token, Guid.NewGuid(), "{\"message\":\"hello\"}");

        Assert.Equal(HttpStatusCode.NotFound, foreign.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        Assert.Equal(0, fixture.AssistantAiProvider.CallCount);
        Assert.Empty(await ReadMessagesAsync(conversationId));
    }

    [Fact]
    public async Task NonBuyerExpiredAndRevokedAccountsNeverReachTheProvider()
    {
        fixture.AssistantAiProvider.Reset();
        var buyer = await CreateBuyerAsync();
        var conversationId = await CreateConversationAsync(buyer.Token);
        var supplier = await fixture.CreateSupplierAsync(SupplierApprovalStatus.Approved,
            categoryIds: [fixture.RegistrationCategoryId]);
        var supplierToken = fixture.IssueToken(supplier.UserId, UserRoles.Supplier);
        using var supplierResponse = await SubmitAsync(supplierToken, conversationId, "{\"message\":\"hello\"}");
        using var adminResponse = await SubmitAsync(fixture.AdminAccessToken, conversationId, "{\"message\":\"hello\"}");

        var expiredUser = await fixture.CreateUserAsync(UserRoles.Buyer);
        var expiredToken = fixture.IssueExpiredToken(expiredUser.UserId, UserRoles.Buyer);
        using var expiredResponse = await SubmitAsync(expiredToken, conversationId, "{\"message\":\"hello\"}");

        Assert.Equal(HttpStatusCode.Forbidden, supplierResponse.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, adminResponse.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, expiredResponse.StatusCode);
        Assert.Equal(0, fixture.AssistantAiProvider.CallCount);
        Assert.Empty(await ReadMessagesAsync(conversationId));
    }

    [Fact]
    public async Task PublicCatalogueExcludesDraftSuspendedInactiveSupplierInactiveCategoryAndOutOfStockProducts()
    {
        fixture.AssistantAiProvider.Reset();
        const string tag = "catalogscope987654";
        var eligible = await CreateProductAsync($"{tag} Eligible", 100_000m, stock: 5, description: "Eligible fixture.");
        _ = await CreateProductAsync($"{tag} Draft", 90_000m, stock: 5, published: false, description: "Draft fixture.");
        _ = await CreateProductAsync($"{tag} Suspended", 95_000m, stock: 5, suspended: true, description: "Suspended fixture.");
        _ = await CreateProductAsync($"{tag} Out of stock", 80_000m, stock: 0, description: "Out of stock fixture.");
        _ = await CreateProductAsync($"{tag} Pending supplier", 70_000m, stock: 5,
            description: "Pending supplier fixture.",
            supplierStatus: SupplierApprovalStatus.Pending);
        var inactiveCategoryId = await CreateInactiveCategoryAsync();
        _ = await CreateProductAsync($"{tag} Inactive category", 60_000m, stock: 5,
            description: "Inactive category fixture.",
            categoryId: inactiveCategoryId);

        var buyer = await CreateBuyerAsync();
        var conversationId = await CreateConversationAsync(buyer.Token);
        using var response = await SubmitAsync(buyer.Token, conversationId,
            $"{{\"message\":\"Find {tag} under 150000\"}}");

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var candidateIds = Assert.Single(fixture.AssistantAiProvider.Requests).CatalogueCandidates
            .Select(candidate => candidate.ProductId).ToArray();
        Assert.Contains(eligible.Id, candidateIds);
        Assert.Equal(new[] { eligible.Id }, candidateIds);
    }

    [Fact]
    public async Task InventedAndDuplicateProviderIdsAreDiscardedAndCardsUseCurrentDatabaseValues()
    {
        fixture.AssistantAiProvider.Reset();
        var product = await CreateProductAsync("Authoritative laptop", 111_111.25m, stock: 4);
        fixture.AssistantAiProvider.SetResponse(new AssistantAiResponse(
            "The eligible option is shown in the Product card.",
            [product.Id, product.Id, int.MaxValue]));
        var buyer = await CreateBuyerAsync();
        var conversationId = await CreateConversationAsync(buyer.Token);

        using var response = await SubmitAsync(buyer.Token, conversationId, "{\"message\":\"laptop\"}");

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var card = Assert.Single(json.RootElement.GetProperty("recommendations").EnumerateArray());
        Assert.Equal(product.Id, card.GetProperty("productId").GetInt32());
        Assert.Equal(111_111.25m, card.GetProperty("price").GetDecimal());
        Assert.Equal(product.Name, card.GetProperty("name").GetString());
    }

    [Fact]
    public async Task ProductVisibilityOrPriceChangeDuringProviderWorkReturnsConflictWithoutPersistence()
    {
        fixture.AssistantAiProvider.Reset();
        var product = await CreateProductAsync("Changing laptop", 100_000m, stock: 4);
        var providerStarted = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var continueProvider = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.AssistantAiProvider.SetHandler(async (request, cancellationToken) =>
        {
            providerStarted.TrySetResult(true);
            await continueProvider.Task.WaitAsync(cancellationToken);
            return new AssistantAiResponse("The Product card has current details.", [product.Id]);
        });
        var buyer = await CreateBuyerAsync();
        var conversationId = await CreateConversationAsync(buyer.Token);
        var request = SubmitAsync(buyer.Token, conversationId, "{\"message\":\"laptop\"}");
        await providerStarted.Task.WaitAsync(TimeSpan.FromSeconds(10));

        await using (var scope = fixture.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            await db.Set<ProductEntity>().Where(row => row.Id == product.Id)
                .ExecuteUpdateAsync(update => update.SetProperty(row => row.Price, 115_000m));
        }

        continueProvider.TrySetResult(true);
        using var response = await request;
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Empty(await ReadMessagesAsync(conversationId));
    }

    [Fact]
    public async Task AuthorizationRevokedDuringProviderWorkPreventsFinalPersistence()
    {
        fixture.AssistantAiProvider.Reset();
        var product = await CreateProductAsync("Revocation laptop", 100_000m, stock: 2);
        var providerStarted = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var continueProvider = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.AssistantAiProvider.SetHandler(async (request, cancellationToken) =>
        {
            providerStarted.TrySetResult(true);
            await continueProvider.Task.WaitAsync(cancellationToken);
            return new AssistantAiResponse("A current Product card is available.", [product.Id]);
        });
        var buyer = await CreateBuyerAsync();
        var conversationId = await CreateConversationAsync(buyer.Token);
        var request = SubmitAsync(buyer.Token, conversationId, "{\"message\":\"laptop\"}");
        await providerStarted.Task.WaitAsync(TimeSpan.FromSeconds(10));

        await using (var scope = fixture.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            await db.Users.Where(user => user.Id == buyer.UserId)
                .ExecuteUpdateAsync(update => update.SetProperty(user => user.IsActive, false));
        }

        continueProvider.TrySetResult(true);
        using var response = await request;
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Empty(await ReadMessagesAsync(conversationId));
    }

    [Fact]
    public async Task SameConversationLeaseRejectsParallelSubmissionAndPersistsOnlyOnePair()
    {
        fixture.AssistantAiProvider.Reset();
        var product = await CreateProductAsync("Concurrent laptop", 100_000m, stock: 2);
        var providerStarted = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var continueProvider = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.AssistantAiProvider.SetHandler(async (request, cancellationToken) =>
        {
            providerStarted.TrySetResult(true);
            await continueProvider.Task.WaitAsync(cancellationToken);
            return new AssistantAiResponse("A current Product card is available.", [product.Id]);
        });
        var buyer = await CreateBuyerAsync();
        var conversationId = await CreateConversationAsync(buyer.Token);
        var firstTask = SubmitAsync(buyer.Token, conversationId, "{\"message\":\"first laptop question\"}");
        await providerStarted.Task.WaitAsync(TimeSpan.FromSeconds(10));
        using var second = await SubmitAsync(buyer.Token, conversationId, "{\"message\":\"second laptop question\"}");
        continueProvider.TrySetResult(true);
        using var first = await firstTask;

        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(1, fixture.AssistantAiProvider.CallCount);
        var persisted = await ReadMessagesAsync(conversationId);
        Assert.Equal(2, persisted.Count);
        Assert.Equal(new long[] { 1, 2 }, persisted.Select(message => message.SequenceNumber));
    }

    [Fact]
    public async Task StaleTrackedLeaseCannotPersistOrClearANewerConversationLease()
    {
        var buyer = await CreateBuyerAsync();
        var conversationId = await CreateConversationAsync(buyer.Token);
        var oldLease = Guid.NewGuid();
        var newLease = Guid.NewGuid();
        await using var repositoryScope = fixture.Services.CreateAsyncScope();
        var repository = repositoryScope.ServiceProvider.GetRequiredService<IAssistantMessageRepository>();
        var prepared = await repository.AcquireProcessingLeaseAsync(
            conversationId, buyer.UserId, 0, ReadSessionId(buyer.Token), oldLease, CancellationToken.None);
        Assert.Equal(AssistantMessagePreparationStatus.Prepared, prepared.Status);
        var expiry = DateTime.SpecifyKind(DateTime.UtcNow.AddMinutes(1), DateTimeKind.Utc);

        await using (var updateScope = fixture.Services.CreateAsyncScope())
        {
            var db = updateScope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            await db.AssistantConversations.Where(row => row.Id == conversationId)
                .ExecuteUpdateAsync(update => update
                    .SetProperty(row => row.ProcessingLeaseId, newLease)
                    .SetProperty(row => row.ProcessingLeaseExpiresAtUtc, expiry));
        }

        var now = DateTime.SpecifyKind(DateTime.UtcNow, DateTimeKind.Utc);
        var buyerMessage = AssistantMessage.Create(
            Guid.NewGuid(), conversationId, 1, AssistantMessageRole.Buyer, "stale question", now);
        var assistantMessage = AssistantMessage.Create(
            Guid.NewGuid(), conversationId, 2, AssistantMessageRole.Assistant, "stale answer", now);
        var outcome = await repository.PersistPairAsync(
            conversationId, prepared.BuyerId, buyer.UserId, 0, ReadSessionId(buyer.Token), oldLease, 0,
            buyerMessage, assistantMessage, CancellationToken.None);

        Assert.Equal(AssistantMessageCommitStatus.Conflict, outcome);
        await using var verifyScope = fixture.Services.CreateAsyncScope();
        var verify = verifyScope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var state = await verify.AssistantConversations.AsNoTracking()
            .Where(row => row.Id == conversationId)
            .Select(row => new { row.ProcessingLeaseId, row.ProcessingLeaseExpiresAtUtc })
            .SingleAsync();
        Assert.Equal(newLease, state.ProcessingLeaseId);
        Assert.Equal(expiry, state.ProcessingLeaseExpiresAtUtc);
        Assert.Empty(await verify.AssistantMessages.Where(message => message.ConversationId == conversationId).ToListAsync());
    }

    [Fact]
    public async Task ProviderFailureLeavesNoPartialPairAndAllowsExplicitRetry()
    {
        fixture.AssistantAiProvider.Reset();
        var buyer = await CreateBuyerAsync();
        var conversationId = await CreateConversationAsync(buyer.Token);
        fixture.AssistantAiProvider.SetFailure(new AssistantAiProviderResponseException());

        using (var failed = await SubmitAsync(buyer.Token, conversationId, "{\"message\":\"laptop\"}"))
        {
            Assert.Equal(HttpStatusCode.BadGateway, failed.StatusCode);
        }

        Assert.Empty(await ReadMessagesAsync(conversationId));
        fixture.AssistantAiProvider.Reset();
        using var retried = await SubmitAsync(buyer.Token, conversationId, "{\"message\":\"laptop\"}");
        Assert.Equal(HttpStatusCode.Created, retried.StatusCode);
        Assert.Equal(2, (await ReadMessagesAsync(conversationId)).Count);
    }

    [Fact]
    public async Task ProviderHistoryContainsOnlyPriorMessagesInStableSequenceOrder()
    {
        fixture.AssistantAiProvider.Reset();
        var buyer = await CreateBuyerAsync();
        var conversationId = await CreateConversationAsync(buyer.Token);

        using (var first = await SubmitAsync(buyer.Token, conversationId, "{\"message\":\"first turn\"}"))
        {
            Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        }
        using (var second = await SubmitAsync(buyer.Token, conversationId, "{\"message\":\"second turn\"}"))
        {
            Assert.Equal(HttpStatusCode.Created, second.StatusCode);
        }

        var requests = fixture.AssistantAiProvider.Requests;
        Assert.Equal(2, requests.Count);
        Assert.Empty(requests[0].History);
        Assert.Equal(new[] { "Buyer", "Assistant" }, requests[1].History.Select(message => message.Role));
        Assert.Equal(new[] { "first turn", "I could not find an eligible in-stock product matching those requirements." },
            requests[1].History.Select(message => message.Content));
        Assert.DoesNotContain(requests[1].History, message => message.Content == "second turn");
    }

    [Fact]
    public async Task UnsafeProviderMarkupIsRejectedWithoutPersistingEitherMessage()
    {
        fixture.AssistantAiProvider.Reset();
        fixture.AssistantAiProvider.SetResponse(new AssistantAiResponse(
            "<script>alert(1)</script>", Array.Empty<int>()));
        var buyer = await CreateBuyerAsync();
        var conversationId = await CreateConversationAsync(buyer.Token);

        using var response = await SubmitAsync(buyer.Token, conversationId, "{\"message\":\"hello\"}");

        Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        Assert.Empty(await ReadMessagesAsync(conversationId));
    }

    [Fact]
    public async Task NoCatalogueMatchProducesNoFabricatedProductCards()
    {
        fixture.AssistantAiProvider.Reset();
        var buyer = await CreateBuyerAsync();
        var conversationId = await CreateConversationAsync(buyer.Token);

        using var response = await SubmitAsync(
            buyer.Token, conversationId,
            "{\"message\":\"catalogNoMatchToken882731\"}");

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Empty(json.RootElement.GetProperty("recommendations").EnumerateArray());
        Assert.Empty(Assert.Single(fixture.AssistantAiProvider.Requests).CatalogueCandidates);
    }

    [Fact]
    public async Task MessageRateLimitIsFivePerBuyerPerMinuteAndDoesNotCallProviderForRejectedRequest()
    {
        fixture.AssistantAiProvider.Reset();
        var buyer = await CreateBuyerAsync();
        var conversationId = await CreateConversationAsync(buyer.Token);
        for (var index = 0; index < 5; index++)
        {
            using var response = await SubmitAsync(
                buyer.Token, conversationId, $"{{\"message\":\"question {index}\"}}");
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        }

        using var limited = await SubmitAsync(buyer.Token, conversationId, "{\"message\":\"sixth question\"}");
        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
        Assert.True(limited.Headers.CacheControl?.NoStore);
        Assert.Equal(5, fixture.AssistantAiProvider.CallCount);
        Assert.Equal(10, (await ReadMessagesAsync(conversationId)).Count);
    }

    [Fact]
    public async Task MigrationAddsConstrainedOrderedMessageTableAndRollsBackAndReapplies()
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var migrations = db.Database.GetMigrations().ToArray();
        Assert.Equal(26, migrations.Length);
        Assert.Equal(Api16Migration, migrations[^1]);
        Assert.Equal(Api16Migration, (await db.Database.GetAppliedMigrationsAsync()).Last());
        Assert.Empty(await db.Database.GetPendingMigrationsAsync());
        Assert.False(db.Database.HasPendingModelChanges());

        var messageColumns = await db.Database.SqlQueryRaw<string>("""
            SELECT [COLUMN_NAME] AS [Value]
            FROM [INFORMATION_SCHEMA].[COLUMNS]
            WHERE [TABLE_SCHEMA]=N'dbo' AND [TABLE_NAME]=N'AssistantMessages'
            ORDER BY [ORDINAL_POSITION]
            """).ToListAsync();
        Assert.Equal(new[] { "Id", "ConversationId", "SequenceNumber", "Role", "Content", "CreatedAtUtc" }, messageColumns);

        var integrity = await db.Database.SqlQueryRaw<int>("""
            SELECT COUNT(*) AS [Value]
            FROM sys.foreign_keys AS fk
            WHERE fk.name=N'FK_AssistantMessages_AssistantConversations_ConversationId'
              AND fk.delete_referential_action_desc=N'NO_ACTION'
              AND fk.referenced_object_id=OBJECT_ID(N'dbo.AssistantConversations')
            """).SingleAsync();
        Assert.Equal(1, integrity);
        var orderingIndex = await db.Database.SqlQueryRaw<int>("""
            SELECT COUNT(*) AS [Value]
            FROM sys.indexes AS i
            WHERE i.object_id=OBJECT_ID(N'dbo.AssistantMessages')
              AND i.name=N'IX_AssistantMessages_ConversationId_SequenceNumber' AND i.is_unique=1
            """).SingleAsync();
        Assert.Equal(1, orderingIndex);
        var checkConstraints = await db.Database.SqlQueryRaw<string>("""
            SELECT [name] AS [Value] FROM sys.check_constraints
            WHERE [parent_object_id]=OBJECT_ID(N'dbo.AssistantMessages')
            """).ToListAsync();
        Assert.Contains("CK_AssistantMessages_Role", checkConstraints);
        Assert.Contains("CK_AssistantMessages_SequenceNumber", checkConstraints);
        Assert.Contains("CK_AssistantMessages_Content", checkConstraints);

        var migrator = db.Database.GetService<IMigrator>();
        try
        {
            await migrator.MigrateAsync(Api15Migration);
            Assert.Null(await db.Database.SqlQueryRaw<int?>(
                "SELECT OBJECT_ID(N'dbo.AssistantMessages') AS [Value]").SingleAsync());
            Assert.Null(await db.Database.SqlQueryRaw<int?>(
                "SELECT COL_LENGTH(N'dbo.AssistantConversations', N'LastMessageSequence') AS [Value]").SingleAsync());
        }
        finally
        {
            await migrator.MigrateAsync();
        }

        Assert.Equal(Api16Migration, (await db.Database.GetAppliedMigrationsAsync()).Last());
        Assert.False(db.Database.HasPendingModelChanges());
    }

    private async Task<(Guid UserId, string Email, string Token)> CreateBuyerAsync()
    {
        var (userId, email) = await fixture.CreateUserAsync(UserRoles.Buyer);
        return (userId, email, fixture.IssueToken(userId, UserRoles.Buyer));
    }

    private static Guid ReadSessionId(string token)
    {
        var jwt = new System.IdentityModel.Tokens.Jwt.JwtSecurityTokenHandler().ReadJwtToken(token);
        return Guid.Parse(jwt.Claims.Single(claim => claim.Type ==
            Ecommerce_Backend.Configuration.JwtOptions.SessionClaimType).Value);
    }

    private async Task<Guid> CreateConversationAsync(string token)
    {
        using var response = await PostAsync(token, ConversationRoute, "{}", "application/json");
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return json.RootElement.GetProperty("conversationId").GetGuid();
    }

    private Task<HttpResponseMessage> SubmitAsync(
        string? token,
        Guid conversationId,
        string body,
        string contentType = "application/json") =>
        PostAsync(token, string.Format(MessageRoute, conversationId), body, contentType);

    private async Task<HttpResponseMessage> PostAsync(string? token, string route, string body, string contentType)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, route)
        {
            Content = new StringContent(body, Encoding.UTF8, contentType)
        };
        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        return await fixture.Client.SendAsync(request);
    }

    private async Task<ProductEntity> CreateProductAsync(
        string name,
        decimal price,
        int stock,
        string description = "Synthetic public Product fixture for integration testing.",
        bool published = true,
        bool suspended = false,
        SupplierApprovalStatus supplierStatus = SupplierApprovalStatus.Approved,
        int? categoryId = null)
    {
        var supplier = await fixture.CreateSupplierAsync(
            supplierStatus, categoryIds: [categoryId ?? fixture.RegistrationCategoryId]);
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var product = new ProductEntity
        {
            SupplierId = supplier.SupplierId,
            CategoryId = categoryId ?? fixture.RegistrationCategoryId,
            Name = $"{name} {Guid.NewGuid():N}",
            Description = description,
            Price = price,
            StockQuantity = stock,
            WarrantyDurationMonths = 12,
            CreatedAt = DateTime.UtcNow,
            Specifications =
            [
                new ProductSpecification { Key = "Memory", Value = "16 GB" },
                new ProductSpecification { Key = "Use", Value = "Programming" }
            ]
        };
        Assert.True(product.TryAddImage(new ProductImage($"assistant-message-{Guid.NewGuid():N}")));
        db.Set<ProductEntity>().Add(product);
        await db.SaveChangesAsync();
        if (published)
        {
            Assert.True(product.TryApproveImage(Assert.Single(product.Images).Id));
            Assert.True(product.TryPublish());
        }
        if (suspended)
        {
            Assert.True(product.TrySuspend("Synthetic test suspension.", DateTime.UtcNow));
        }
        await db.SaveChangesAsync();
        return product;
    }

    private async Task<int> CreateInactiveCategoryAsync()
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var parentId = await db.Set<Category>().Where(category => category.Id == fixture.RegistrationCategoryId)
            .Select(category => category.ParentId).SingleAsync();
        var category = new Category
        {
            Code = $"assistant-inactive-{Guid.NewGuid():N}"[..32],
            Name = $"Inactive assistant category {Guid.NewGuid():N}",
            ParentId = parentId,
            IsActive = false
        };
        db.Set<Category>().Add(category);
        await db.SaveChangesAsync();
        return category.Id;
    }

    private async Task<List<AssistantMessage>> ReadMessagesAsync(Guid conversationId)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        return await db.AssistantMessages.AsNoTracking()
            .Where(message => message.ConversationId == conversationId)
            .OrderBy(message => message.SequenceNumber)
            .ToListAsync();
    }
}
