using System.Data;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Ecommerce.Backend.Supplier.IntegrationTests.Infrastructure;
using Ecommerce_Backend.Application.Services.Interfaces.Chatbot;
using Ecommerce_Backend.Domain.Constants;
using Ecommerce_Backend.Domain.Entities.Chatbot;
using Ecommerce_Backend.Domain.Entities.Identity;
using Ecommerce_Backend.Domain.Enums.Supplier;
using Ecommerce_Backend.Infrastructure.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Ecommerce.Backend.Supplier.IntegrationTests;

public sealed class AssistantConversationHistoryIntegrationTests(SupplierIntegrationFixture fixture)
    : IClassFixture<SupplierIntegrationFixture>
{
    private const string RoutePrefix = "/api/assistant/conversations/";

    [Fact]
    public async Task BuyerReadsOwnedEmptyConversationWithDefaultPageAndNoStoreWithoutProviderUse()
    {
        fixture.AssistantAiProvider.Reset();
        var buyer = await CreateBuyerAsync();
        var conversationId = await CreateConversationAsync(buyer.Token);

        using var response = await GetAsync(buyer.Token, conversationId);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var root = json.RootElement;
        Assert.Equal(conversationId, root.GetProperty("conversationId").GetGuid());
        Assert.Equal(DateTimeKind.Utc, root.GetProperty("createdAtUtc").GetDateTime().Kind);
        Assert.Empty(root.GetProperty("messages").EnumerateArray());
        var pagination = root.GetProperty("pagination");
        Assert.Equal(20, pagination.GetProperty("pageSize").GetInt32());
        Assert.False(pagination.GetProperty("hasMore").GetBoolean());
        Assert.Equal(JsonValueKind.Null, pagination.GetProperty("nextBeforeSequence").ValueKind);
        Assert.Equal(0, fixture.AssistantAiProvider.CallCount);
    }

    [Fact]
    public async Task BuyerReadsPersistedMessagePairInAscendingOrderWithoutProviderRegeneration()
    {
        fixture.AssistantAiProvider.Reset();
        fixture.AssistantAiProvider.SetResponse(new AssistantAiResponse("Persisted historical answer.", []));
        var buyer = await CreateBuyerAsync();
        var conversationId = await CreateConversationAsync(buyer.Token);
        using var submitted = await SubmitAsync(buyer.Token, conversationId, "Please help me shop.");
        Assert.Equal(HttpStatusCode.Created, submitted.StatusCode);
        Assert.Equal(1, fixture.AssistantAiProvider.CallCount);

        using var response = await GetAsync(buyer.Token, conversationId);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var root = json.RootElement;
        var messages = root.GetProperty("messages").EnumerateArray().ToArray();
        Assert.Equal(2, messages.Length);
        Assert.Equal(new[] { 1L, 2L }, messages.Select(message => message.GetProperty("sequenceNumber").GetInt64()));
        Assert.Equal(new[] { "Buyer", "Assistant" }, messages.Select(message => message.GetProperty("role").GetString()));
        Assert.Equal("Please help me shop.", messages[0].GetProperty("content").GetString());
        Assert.Equal("Persisted historical answer.", messages[1].GetProperty("content").GetString());
        Assert.NotEqual(messages[0].GetProperty("messageId").GetGuid(), messages[1].GetProperty("messageId").GetGuid());
        Assert.All(messages, message => Assert.Equal(DateTimeKind.Utc,
            message.GetProperty("createdAtUtc").GetDateTime().Kind));
        Assert.True(response.Headers.CacheControl?.NoStore);
        Assert.Equal(1, fixture.AssistantAiProvider.CallCount);

        var raw = root.GetRawText();
        foreach (var forbidden in new[]
                 {
                     "BuyerId", "ApplicationUserId", "TokenVersion", "SessionId", "ProcessingLeaseId",
                     "ProcessingLeaseExpiresAtUtc", "ApiKey", "SystemPrompt", "recommendations"
                 })
        {
            Assert.DoesNotContain(forbidden, raw, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public async Task MissingAndForeignConversationsReturnTheSameGenericNotFoundWithoutForeignContent()
    {
        fixture.AssistantAiProvider.Reset();
        var owner = await CreateBuyerAsync();
        var otherBuyer = await CreateBuyerAsync();
        var foreignConversationId = await CreateConversationAsync(owner.Token);
        await SeedMessagesAsync(foreignConversationId, 2, "private foreign Buyer text", "private foreign Assistant text");
        var missingConversationId = Guid.NewGuid();

        using var foreign = await GetAsync(otherBuyer.Token, foreignConversationId);
        using var missing = await GetAsync(otherBuyer.Token, missingConversationId);

        Assert.Equal(HttpStatusCode.NotFound, foreign.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        Assert.True(foreign.Headers.CacheControl?.NoStore);
        Assert.True(missing.Headers.CacheControl?.NoStore);
        using var foreignJson = JsonDocument.Parse(await foreign.Content.ReadAsStringAsync());
        using var missingJson = JsonDocument.Parse(await missing.Content.ReadAsStringAsync());
        Assert.Equal(foreignJson.RootElement.GetProperty("title").GetString(),
            missingJson.RootElement.GetProperty("title").GetString());
        Assert.Equal("Conversation not found.", foreignJson.RootElement.GetProperty("title").GetString());
        Assert.DoesNotContain("private foreign", foreignJson.RootElement.GetRawText(), StringComparison.Ordinal);
        Assert.Equal(0, fixture.AssistantAiProvider.CallCount);
    }

    [Fact]
    public async Task AnonymousNonBuyerInvalidAndExpiredTokensAreRejectedWithoutCaching()
    {
        fixture.AssistantAiProvider.Reset();
        var buyer = await CreateBuyerAsync();
        var conversationId = await CreateConversationAsync(buyer.Token);
        var supplier = await fixture.CreateSupplierAsync(SupplierApprovalStatus.Approved);
        var supplierToken = fixture.IssueToken(supplier.UserId, UserRoles.Supplier);
        var expired = await fixture.CreateUserAsync(UserRoles.Buyer);
        var expiredToken = fixture.IssueExpiredToken(expired.UserId, UserRoles.Buyer);
        var inactive = await fixture.CreateUserAsync(UserRoles.Buyer, isActive: false);
        var inactiveToken = fixture.IssueToken(inactive.UserId, UserRoles.Buyer);

        using var anonymousResponse = await GetAsync(null, conversationId);
        using var invalidResponse = await GetAsync("not-a-valid-token", conversationId);
        using var supplierResponse = await GetAsync(supplierToken, conversationId);
        using var adminResponse = await GetAsync(fixture.AdminAccessToken, conversationId);
        using var expiredResponse = await GetAsync(expiredToken, conversationId);
        using var inactiveResponse = await GetAsync(inactiveToken, conversationId);

        Assert.Equal(HttpStatusCode.Unauthorized, anonymousResponse.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, invalidResponse.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, supplierResponse.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, adminResponse.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, expiredResponse.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, inactiveResponse.StatusCode);
        Assert.All(new[] { anonymousResponse, invalidResponse, supplierResponse, adminResponse, expiredResponse, inactiveResponse },
            response => Assert.True(response.Headers.CacheControl?.NoStore));
        Assert.Equal(0, fixture.AssistantAiProvider.CallCount);
    }

    [Fact]
    public async Task CurrentTokenVersionSessionRoleBuyerProfileAndLockoutAreRechecked()
    {
        fixture.AssistantAiProvider.Reset();
        var stale = await CreateBuyerAsync();
        var staleConversation = await CreateConversationAsync(stale.Token);
        await UpdateUserAsync(stale.UserId, user => user.TokenVersion++);
        using var staleResponse = await GetAsync(stale.Token, staleConversation);
        Assert.Equal(HttpStatusCode.Unauthorized, staleResponse.StatusCode);

        var revoked = await CreateBuyerAsync();
        var revokedConversation = await CreateConversationAsync(revoked.Token);
        await UpdateSessionAsync(ReadSessionId(revoked.Token), session => session.RevokedAtUtc = DateTime.UtcNow);
        using var revokedResponse = await GetAsync(revoked.Token, revokedConversation);
        Assert.Equal(HttpStatusCode.Unauthorized, revokedResponse.StatusCode);

        var expiredSession = await CreateBuyerAsync();
        var expiredSessionConversation = await CreateConversationAsync(expiredSession.Token);
        await UpdateSessionAsync(ReadSessionId(expiredSession.Token), session =>
            session.IdleExpiresAtUtc = DateTime.UtcNow.AddMinutes(-1));
        using var expiredSessionResponse = await GetAsync(expiredSession.Token, expiredSessionConversation);
        Assert.Equal(HttpStatusCode.Unauthorized, expiredSessionResponse.StatusCode);

        var removedRole = await CreateBuyerAsync();
        var removedRoleConversation = await CreateConversationAsync(removedRole.Token);
        await using (var scope = fixture.Services.CreateAsyncScope())
        {
            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var user = await userManager.FindByIdAsync(removedRole.UserId.ToString("D"));
            Assert.NotNull(user);
            Assert.True((await userManager.RemoveFromRoleAsync(user, UserRoles.Buyer)).Succeeded);
        }
        using var removedRoleResponse = await GetAsync(removedRole.Token, removedRoleConversation);
        Assert.Equal(HttpStatusCode.Unauthorized, removedRoleResponse.StatusCode);

        var missingProfile = await CreateBuyerAsync();
        await using (var scope = fixture.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var profile = await db.Buyers.SingleAsync(item => item.ApplicationUserId == missingProfile.UserId);
            db.Buyers.Remove(profile);
            await db.SaveChangesAsync();
        }
        using var missingProfileResponse = await GetAsync(missingProfile.Token, Guid.NewGuid());
        Assert.Equal(HttpStatusCode.Unauthorized, missingProfileResponse.StatusCode);

        var locked = await CreateBuyerAsync();
        await UpdateUserAsync(locked.UserId, user =>
        {
            user.LockoutEnabled = true;
            user.LockoutEnd = DateTimeOffset.UtcNow.AddMinutes(5);
        });
        using var lockedResponse = await GetAsync(locked.Token, Guid.NewGuid());
        Assert.Equal(HttpStatusCode.Unauthorized, lockedResponse.StatusCode);
        Assert.Equal(0, fixture.AssistantAiProvider.CallCount);
    }

    [Theory]
    [InlineData("?pageSize=0")]
    [InlineData("?pageSize=-1")]
    [InlineData("?pageSize=101")]
    [InlineData("?pageSize=not-an-integer")]
    [InlineData("?pageSize=2147483648")]
    [InlineData("?pageSize=")]
    [InlineData("?pageSize=1&pageSize=2")]
    [InlineData("?beforeSequence=0")]
    [InlineData("?beforeSequence=-1")]
    [InlineData("?beforeSequence=not-an-integer")]
    [InlineData("?beforeSequence=9223372036854775808")]
    [InlineData("?beforeSequence=1&beforeSequence=2")]
    [InlineData("?BuyerId=1")]
    [InlineData("?UserId=00000000-0000-0000-0000-000000000001")]
    [InlineData("?OwnerId=1")]
    public async Task InvalidPaginationAndOwnershipQueryParametersReturnNoStore400(string query)
    {
        var buyer = await CreateBuyerAsync();
        var conversationId = await CreateConversationAsync(buyer.Token);

        using var response = await GetAsync(buyer.Token, conversationId, query);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        Assert.Empty(await ReadMessagesAsync(conversationId));
    }

    [Fact]
    public async Task MalformedGuidDoesNotMatchRouteAndEmptyGuidIsGenericNotFound()
    {
        var buyer = await CreateBuyerAsync();
        using var malformed = await GetPathAsync(buyer.Token, RoutePrefix + "not-a-guid");
        using var empty = await GetAsync(buyer.Token, Guid.Empty);

        Assert.Equal(HttpStatusCode.NotFound, malformed.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, empty.StatusCode);
        Assert.True(malformed.Headers.CacheControl?.NoStore);
        Assert.True(empty.Headers.CacheControl?.NoStore);
    }

    [Fact]
    public async Task CursorTraversalIsExclusiveAscendingAndHasNoGapsOrDuplicates()
    {
        var buyer = await CreateBuyerAsync();
        var conversationId = await CreateConversationAsync(buyer.Token);
        await SeedMessagesAsync(conversationId, 5);

        using var first = await GetAsync(buyer.Token, conversationId, "?pageSize=2");
        using var firstJson = JsonDocument.Parse(await first.Content.ReadAsStringAsync());
        Assert.Equal(new long[] { 4, 5 }, ReadSequences(firstJson.RootElement));
        AssertPagination(firstJson.RootElement, pageSize: 2, hasMore: true, nextBeforeSequence: 4);

        using var second = await GetAsync(buyer.Token, conversationId, "?pageSize=2&beforeSequence=4");
        using var secondJson = JsonDocument.Parse(await second.Content.ReadAsStringAsync());
        Assert.Equal(new long[] { 2, 3 }, ReadSequences(secondJson.RootElement));
        AssertPagination(secondJson.RootElement, pageSize: 2, hasMore: true, nextBeforeSequence: 2);

        using var third = await GetAsync(buyer.Token, conversationId, "?pageSize=2&beforeSequence=2");
        using var thirdJson = JsonDocument.Parse(await third.Content.ReadAsStringAsync());
        Assert.Equal(new long[] { 1 }, ReadSequences(thirdJson.RootElement));
        AssertPagination(thirdJson.RootElement, pageSize: 2, hasMore: false, nextBeforeSequence: null);

        var traversed = ReadSequences(thirdJson.RootElement)
            .Concat(ReadSequences(secondJson.RootElement))
            .Concat(ReadSequences(firstJson.RootElement))
            .ToArray();
        Assert.Equal(new long[] { 1, 2, 3, 4, 5 }, traversed);

        using var empty = await GetAsync(buyer.Token, conversationId, "?beforeSequence=1");
        using var emptyJson = JsonDocument.Parse(await empty.Content.ReadAsStringAsync());
        Assert.Empty(ReadSequences(emptyJson.RootElement));
        AssertPagination(emptyJson.RootElement, pageSize: 20, hasMore: false, nextBeforeSequence: null);
    }

    [Fact]
    public async Task MinimumMaximumAndOddPageSizesUseMessageRatherThanTurnBoundaries()
    {
        var buyer = await CreateBuyerAsync();
        var conversationId = await CreateConversationAsync(buyer.Token);
        await SeedMessagesAsync(conversationId, 4);

        using var minimum = await GetAsync(buyer.Token, conversationId, "?pageSize=1");
        using var minimumJson = JsonDocument.Parse(await minimum.Content.ReadAsStringAsync());
        Assert.Equal(new long[] { 4 }, ReadSequences(minimumJson.RootElement));
        Assert.Equal("Assistant", minimumJson.RootElement.GetProperty("messages")[0].GetProperty("role").GetString());
        AssertPagination(minimumJson.RootElement, pageSize: 1, hasMore: true, nextBeforeSequence: 4);

        using var splitTurn = await GetAsync(buyer.Token, conversationId, "?pageSize=1&beforeSequence=4");
        using var splitTurnJson = JsonDocument.Parse(await splitTurn.Content.ReadAsStringAsync());
        Assert.Equal(new long[] { 3 }, ReadSequences(splitTurnJson.RootElement));
        Assert.Equal("Buyer", splitTurnJson.RootElement.GetProperty("messages")[0].GetProperty("role").GetString());

        using var maximum = await GetAsync(buyer.Token, conversationId, "?pageSize=100");
        using var maximumJson = JsonDocument.Parse(await maximum.Content.ReadAsStringAsync());
        Assert.Equal(new long[] { 1, 2, 3, 4 }, ReadSequences(maximumJson.RootElement));
        AssertPagination(maximumJson.RootElement, pageSize: 100, hasMore: false, nextBeforeSequence: null);
    }

    [Fact]
    public async Task AppendingNewerMessagesBetweenPagesDoesNotShiftExclusiveOlderCursor()
    {
        var buyer = await CreateBuyerAsync();
        var conversationId = await CreateConversationAsync(buyer.Token);
        await SeedMessagesAsync(conversationId, 6);

        using var latest = await GetAsync(buyer.Token, conversationId, "?pageSize=2");
        using var latestJson = JsonDocument.Parse(await latest.Content.ReadAsStringAsync());
        Assert.Equal(new long[] { 5, 6 }, ReadSequences(latestJson.RootElement));
        AssertPagination(latestJson.RootElement, pageSize: 2, hasMore: true, nextBeforeSequence: 5);

        await SeedMessagesAsync(conversationId, 2);
        using var older = await GetAsync(buyer.Token, conversationId, "?pageSize=2&beforeSequence=5");
        using var olderJson = JsonDocument.Parse(await older.Content.ReadAsStringAsync());
        Assert.Equal(new long[] { 3, 4 }, ReadSequences(olderJson.RootElement));
        Assert.DoesNotContain(7L, ReadSequences(olderJson.RootElement));
        Assert.DoesNotContain(8L, ReadSequences(olderJson.RootElement));
    }

    [Fact]
    public async Task ActiveApi16LeaseDoesNotBlockReadAndApi17DoesNotChangeConversationOrMessages()
    {
        fixture.AssistantAiProvider.Reset();
        var buyer = await CreateBuyerAsync();
        var conversationId = await CreateConversationAsync(buyer.Token);
        await SeedMessagesAsync(conversationId, 2);
        var leaseId = Guid.NewGuid();
        DateTime leaseExpiresAtUtc;
        long lastSequence;
        await using (var scope = fixture.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var conversation = await db.AssistantConversations.SingleAsync(item => item.Id == conversationId);
            var now = DateTime.SpecifyKind(DateTime.UtcNow, DateTimeKind.Utc);
            leaseExpiresAtUtc = now.AddSeconds(30);
            Assert.True(conversation.TryAcquireProcessingLease(leaseId, now, leaseExpiresAtUtc));
            await db.SaveChangesAsync();
            lastSequence = conversation.LastMessageSequence;
        }

        using var response = await GetAsync(buyer.Token, conversationId);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(0, fixture.AssistantAiProvider.CallCount);

        await using (var scope = fixture.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var conversation = await db.AssistantConversations.AsNoTracking()
                .SingleAsync(item => item.Id == conversationId);
            Assert.Equal(lastSequence, conversation.LastMessageSequence);
            Assert.Equal(leaseId, conversation.ProcessingLeaseId);
            Assert.Equal(leaseExpiresAtUtc, conversation.ProcessingLeaseExpiresAtUtc);
            Assert.Equal(2, await db.AssistantMessages.CountAsync(message => message.ConversationId == conversationId));
        }
    }

    [Fact]
    public async Task UncommittedApi16PairIsNotReturnedAsPersistedHistory()
    {
        fixture.AssistantAiProvider.Reset();
        var buyer = await CreateBuyerAsync();
        var conversationId = await CreateConversationAsync(buyer.Token);
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        var conversation = await db.AssistantConversations.SingleAsync(item => item.Id == conversationId);
        var now = DateTime.SpecifyKind(DateTime.UtcNow, DateTimeKind.Utc);
        db.Entry(conversation).Property(item => item.LastMessageSequence).CurrentValue = 2;
        db.AssistantMessages.Add(AssistantMessage.Create(
            Guid.NewGuid(), conversationId, 1, AssistantMessageRole.Buyer, "uncommitted buyer turn", now));
        db.AssistantMessages.Add(AssistantMessage.Create(
            Guid.NewGuid(), conversationId, 2, AssistantMessageRole.Assistant, "uncommitted assistant turn", now));
        await db.SaveChangesAsync();

        var historyRequest = GetAsync(buyer.Token, conversationId);
        await Task.Delay(TimeSpan.FromMilliseconds(150));
        Assert.False(historyRequest.IsCompleted);

        await transaction.RollbackAsync();
        using var response = await historyRequest.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Empty(json.RootElement.GetProperty("messages").EnumerateArray());
        Assert.Equal(0, fixture.AssistantAiProvider.CallCount);
    }

    private async Task<BuyerAccount> CreateBuyerAsync()
    {
        var account = await fixture.CreateUserAsync(UserRoles.Buyer);
        return new BuyerAccount(account.UserId, fixture.IssueToken(account.UserId, UserRoles.Buyer));
    }

    private async Task<Guid> CreateConversationAsync(string token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/assistant/conversations")
        {
            Content = new StringContent("{}", Encoding.UTF8, "application/json")
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await fixture.Client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return json.RootElement.GetProperty("conversationId").GetGuid();
    }

    private async Task<HttpResponseMessage> SubmitAsync(string token, Guid conversationId, string message)
    {
        using var request = new HttpRequestMessage(
            HttpMethod.Post, $"/api/assistant/conversations/{conversationId:D}/messages")
        {
            Content = new StringContent(JsonSerializer.Serialize(new { message }), Encoding.UTF8, "application/json")
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return await fixture.Client.SendAsync(request);
    }

    private Task<HttpResponseMessage> GetAsync(string? token, Guid conversationId, string query = "") =>
        GetPathAsync(token, $"{RoutePrefix}{conversationId:D}{query}");

    private async Task<HttpResponseMessage> GetPathAsync(string? token, string path)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        return await fixture.Client.SendAsync(request);
    }

    private async Task SeedMessagesAsync(Guid conversationId, int numberOfMessages, params string[] contentOverrides)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var conversation = await db.AssistantConversations.SingleAsync(item => item.Id == conversationId);
        var firstSequence = conversation.LastMessageSequence + 1;
        var createdAtUtc = DateTime.SpecifyKind(DateTime.UtcNow, DateTimeKind.Utc);
        for (var index = 0; index < numberOfMessages; index++)
        {
            var sequence = firstSequence + index;
            var content = index < contentOverrides.Length ? contentOverrides[index] : $"Persisted message {sequence}";
            db.AssistantMessages.Add(AssistantMessage.Create(
                Guid.NewGuid(), conversationId, sequence,
                sequence % 2 == 1 ? AssistantMessageRole.Buyer : AssistantMessageRole.Assistant,
                content, createdAtUtc.AddSeconds(index)));
        }

        db.Entry(conversation).Property(item => item.LastMessageSequence).CurrentValue =
            conversation.LastMessageSequence + numberOfMessages;
        await db.SaveChangesAsync();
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

    private async Task UpdateUserAsync(Guid userId, Action<ApplicationUser> update)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var user = await db.Users.SingleAsync(item => item.Id == userId);
        update(user);
        await db.SaveChangesAsync();
    }

    private async Task UpdateSessionAsync(Guid sessionId, Action<AuthSession> update)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var session = await db.AuthSessions.SingleAsync(item => item.Id == sessionId);
        update(session);
        await db.SaveChangesAsync();
    }

    private static Guid ReadSessionId(string token)
    {
        var jwt = new System.IdentityModel.Tokens.Jwt.JwtSecurityTokenHandler().ReadJwtToken(token);
        return Guid.Parse(jwt.Claims.Single(claim => claim.Type ==
            Ecommerce_Backend.Configuration.JwtOptions.SessionClaimType).Value);
    }

    private static long[] ReadSequences(JsonElement root) => root.GetProperty("messages")
        .EnumerateArray()
        .Select(message => message.GetProperty("sequenceNumber").GetInt64())
        .ToArray();

    private static void AssertPagination(
        JsonElement root,
        int pageSize,
        bool hasMore,
        long? nextBeforeSequence)
    {
        var pagination = root.GetProperty("pagination");
        Assert.Equal(pageSize, pagination.GetProperty("pageSize").GetInt32());
        Assert.Equal(hasMore, pagination.GetProperty("hasMore").GetBoolean());
        if (nextBeforeSequence.HasValue)
        {
            Assert.Equal(nextBeforeSequence.Value, pagination.GetProperty("nextBeforeSequence").GetInt64());
        }
        else
        {
            Assert.Equal(JsonValueKind.Null, pagination.GetProperty("nextBeforeSequence").ValueKind);
        }
    }

    private sealed record BuyerAccount(Guid UserId, string Token);
}
