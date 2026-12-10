using System.Data;
using Ecommerce_Backend.Application.DTOs.Chatbot;
using Ecommerce_Backend.Application.Repositories.Interfaces.Chatbot;
using Ecommerce_Backend.Domain.Constants;
using Ecommerce_Backend.Domain.Entities.Chatbot;
using Ecommerce_Backend.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Ecommerce_Backend.Application.Repositories.Implementations.Chatbot;

public sealed class AssistantConversationRepository(
    ApplicationDbContext db,
    IServiceScopeFactory scopeFactory) : IAssistantConversationRepository
{
    public async Task<AssistantConversationListReadResult> ListOwnedAsync(
        Guid buyerUserId, long tokenVersion, Guid sessionId, int page, int pageSize,
        CancellationToken cancellationToken)
    {
        if (page < 1 || pageSize is < 1 or > 100 || ((long)page - 1) * pageSize > int.MaxValue)
            return new(AssistantConversationHistoryReadOutcome.InvalidRequest);
        if (buyerUserId == Guid.Empty || tokenVersion < 0 || sessionId == Guid.Empty)
            return new(AssistantConversationHistoryReadOutcome.Unauthorized);

        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
        var authorization = await LockAndValidateBuyerAsync(buyerUserId, tokenVersion, sessionId, cancellationToken);
        if (authorization.Status != BuyerAuthorizationStatus.Authorized)
            return new(authorization.Status == BuyerAuthorizationStatus.Forbidden
                ? AssistantConversationHistoryReadOutcome.Forbidden
                : AssistantConversationHistoryReadOutcome.Unauthorized);

        var owned = db.AssistantConversations.AsNoTracking().Where(x => x.BuyerId == authorization.BuyerId);
        var count = await owned.CountAsync(cancellationToken);
        var items = await owned.OrderByDescending(x => x.CreatedAtUtc).ThenByDescending(x => x.Id)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .Select(x => new AssistantConversationListItem(x.Id, x.CreatedAtUtc)).ToListAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new(AssistantConversationHistoryReadOutcome.Retrieved, items, count);
    }

    public async Task<AssistantConversationCreationOutcome> CreateAsync(
        Guid conversationId,
        Guid buyerUserId,
        long tokenVersion,
        Guid sessionId,
        DateTime createdAtUtc,
        CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(
            IsolationLevel.Serializable, cancellationToken);

        var authorization = await LockAndValidateBuyerAsync(
            buyerUserId, tokenVersion, sessionId, cancellationToken);
        if (authorization.Status != BuyerAuthorizationStatus.Authorized)
        {
            return authorization.Status == BuyerAuthorizationStatus.Forbidden
                ? AssistantConversationCreationOutcome.Forbidden
                : AssistantConversationCreationOutcome.Unauthorized;
        }

        var conversation = AssistantConversation.Create(
            conversationId, authorization.BuyerId, DateTime.SpecifyKind(createdAtUtc, DateTimeKind.Utc));
        db.Set<AssistantConversation>().Add(conversation);
        await db.SaveChangesAsync(cancellationToken);

        try
        {
            await transaction.CommitAsync(cancellationToken);
            return AssistantConversationCreationOutcome.Created;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            _ = await VerifyPersistedConversationAsync(
                conversationId, buyerUserId, createdAtUtc, CancellationToken.None);
            throw;
        }
        catch (Exception)
        {
            if (await VerifyPersistedConversationAsync(
                conversationId, buyerUserId, createdAtUtc, CancellationToken.None))
            {
                return AssistantConversationCreationOutcome.Created;
            }

            throw new AssistantConversationPersistenceOutcomeUnknownException();
        }
    }

    public async Task<AssistantConversationHistoryReadResult> GetHistoryAsync(
        Guid conversationId,
        Guid buyerUserId,
        long tokenVersion,
        Guid sessionId,
        int pageSize,
        long? beforeSequence,
        CancellationToken cancellationToken)
    {
        if (conversationId == Guid.Empty)
        {
            return new(AssistantConversationHistoryReadOutcome.NotFound);
        }

        if (buyerUserId == Guid.Empty || tokenVersion < 0 || sessionId == Guid.Empty)
        {
            return new(AssistantConversationHistoryReadOutcome.Unauthorized);
        }

        if (pageSize is < 1 or > 100 || beforeSequence is <= 0)
        {
            return new(AssistantConversationHistoryReadOutcome.InvalidRequest);
        }

        await using var transaction = await db.Database.BeginTransactionAsync(
            IsolationLevel.Serializable, cancellationToken);
        var authorization = await LockAndValidateBuyerAsync(
            buyerUserId, tokenVersion, sessionId, cancellationToken);
        if (authorization.Status != BuyerAuthorizationStatus.Authorized)
        {
            return new(authorization.Status == BuyerAuthorizationStatus.Forbidden
                ? AssistantConversationHistoryReadOutcome.Forbidden
                : AssistantConversationHistoryReadOutcome.Unauthorized);
        }

        // Lock the owned conversation before reading messages. API16 uses the same row lock
        // while persisting a pair, so this read sees either side of that commit, never half a turn.
        var conversation = await db.AssistantConversations
            .FromSqlInterpolated($"""
                SELECT * FROM [dbo].[AssistantConversations] WITH (UPDLOCK, HOLDLOCK)
                WHERE [Id] = {conversationId}
                """)
            .AsNoTracking()
            .SingleOrDefaultAsync(cancellationToken);
        if (conversation is null || conversation.BuyerId != authorization.BuyerId)
        {
            return new(AssistantConversationHistoryReadOutcome.NotFound);
        }

        var messagesQuery = db.AssistantMessages.AsNoTracking()
            .Where(message => message.ConversationId == conversationId);
        if (beforeSequence is { } cursor)
        {
            messagesQuery = messagesQuery.Where(message => message.SequenceNumber < cursor);
        }

        var selected = await messagesQuery
            .OrderByDescending(message => message.SequenceNumber)
            .Take(pageSize + 1)
            .Select(message => new AssistantConversationHistoryMessage(
                message.Id,
                message.SequenceNumber,
                message.Role,
                message.Content,
                message.CreatedAtUtc))
            .ToListAsync(cancellationToken);

        var hasMore = selected.Count > pageSize;
        if (hasMore)
        {
            selected.RemoveAt(selected.Count - 1);
        }

        selected.Reverse();
        long? nextBeforeSequence = hasMore && selected.Count > 0
            ? selected[0].SequenceNumber
            : null;
        var snapshot = new AssistantConversationHistorySnapshot(
            conversation.Id,
            conversation.CreatedAtUtc,
            selected,
            hasMore,
            nextBeforeSequence);

        await transaction.CommitAsync(cancellationToken);
        return new(AssistantConversationHistoryReadOutcome.Retrieved, snapshot);
    }

    private async Task<BuyerAuthorizationResult> LockAndValidateBuyerAsync(
        Guid buyerUserId,
        long tokenVersion,
        Guid sessionId,
        CancellationToken cancellationToken)
    {
        // Keep the shared API15/API16 lock order: account, role membership, Buyer profile, session.
        var user = await db.Users.FromSqlInterpolated($"""
            SELECT * FROM [AspNetUsers] WITH (UPDLOCK, HOLDLOCK)
            WHERE [Id] = {buyerUserId}
            """).AsNoTracking().SingleOrDefaultAsync(cancellationToken);
        if (user is null || !user.IsActive || user.TokenVersion != tokenVersion)
        {
            return new(BuyerAuthorizationStatus.Unauthorized);
        }

        var roles = await db.Database.SqlQuery<string>($"""
            SELECT [r].[Name] AS [Value]
            FROM [AspNetUserRoles] AS [ur] WITH (HOLDLOCK)
            INNER JOIN [AspNetRoles] AS [r] WITH (HOLDLOCK) ON [r].[Id] = [ur].[RoleId]
            WHERE [ur].[UserId] = {buyerUserId}
            """).Take(2).ToListAsync(cancellationToken);
        if (roles.Count != 1 || !string.Equals(roles[0], UserRoles.Buyer, StringComparison.Ordinal))
        {
            return new(BuyerAuthorizationStatus.Forbidden);
        }

        var databaseNow = await db.Database.SqlQueryRaw<DateTime>(
            "SELECT SYSUTCDATETIME() AS [Value]").SingleAsync(cancellationToken);
        var nowUtc = DateTime.SpecifyKind(databaseNow, DateTimeKind.Utc);
        var now = new DateTimeOffset(nowUtc);
        if (user.LockoutEnabled && user.LockoutEnd is { } lockoutEnd && lockoutEnd >= now)
        {
            return new(BuyerAuthorizationStatus.Unauthorized);
        }

        var buyers = await db.Buyers.FromSqlInterpolated($"""
            SELECT * FROM [dbo].[Buyers] WITH (UPDLOCK, HOLDLOCK)
            WHERE [ApplicationUserId] = {buyerUserId}
            """).AsNoTracking().Take(2).ToListAsync(cancellationToken);
        if (buyers.Count != 1)
        {
            return new(BuyerAuthorizationStatus.Unauthorized);
        }

        var session = await db.AuthSessions.FromSqlInterpolated($"""
            SELECT * FROM [dbo].[AuthSessions] WITH (UPDLOCK, HOLDLOCK)
            WHERE [Id] = {sessionId} AND [UserId] = {buyerUserId}
            """).AsNoTracking().SingleOrDefaultAsync(cancellationToken);
        if (session is null || session.Role != UserRoles.Buyer || session.RevokedAtUtc.HasValue ||
            session.IdleExpiresAtUtc <= nowUtc || session.AbsoluteExpiresAtUtc <= nowUtc)
        {
            return new(BuyerAuthorizationStatus.Unauthorized);
        }

        return new(BuyerAuthorizationStatus.Authorized, buyers[0].Id, nowUtc);
    }

    private enum BuyerAuthorizationStatus
    {
        Authorized,
        Unauthorized,
        Forbidden
    }

    private sealed record BuyerAuthorizationResult(
        BuyerAuthorizationStatus Status,
        int BuyerId = 0,
        DateTime DatabaseNowUtc = default);

    private async Task<bool> VerifyPersistedConversationAsync(
        Guid conversationId,
        Guid buyerUserId,
        DateTime createdAtUtc,
        CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(5));

        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var verifier = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var persisted = await (
                from conversation in verifier.Set<AssistantConversation>().AsNoTracking()
                join buyer in verifier.Buyers.AsNoTracking()
                    on conversation.BuyerId equals buyer.Id
                where conversation.Id == conversationId
                select new { buyer.ApplicationUserId, conversation.CreatedAtUtc })
                .SingleOrDefaultAsync(timeout.Token);

            return persisted is not null && persisted.ApplicationUserId == buyerUserId &&
                persisted.CreatedAtUtc == createdAtUtc;
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested)
        {
            return false;
        }
        catch (Exception)
        {
            return false;
        }
    }
}
