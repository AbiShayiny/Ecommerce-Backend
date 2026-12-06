using System.Data;
using Ecommerce_Backend.Application.Repositories.Interfaces.Chatbot;
using Ecommerce_Backend.Domain.Constants;
using Ecommerce_Backend.Domain.Entities.Chatbot;
using Ecommerce_Backend.Domain.Entities.Identity;
using Ecommerce_Backend.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Ecommerce_Backend.Application.Repositories.Implementations.Chatbot;

public sealed class AssistantMessageRepository(
    ApplicationDbContext db,
    IServiceScopeFactory scopeFactory) : IAssistantMessageRepository
{
    private static readonly TimeSpan ProcessingLeaseDuration = TimeSpan.FromSeconds(35);
    private static readonly TimeSpan PersistenceVerificationTimeout = TimeSpan.FromSeconds(5);

    public async Task<AssistantMessagePreparationResult> AcquireProcessingLeaseAsync(
        Guid conversationId,
        Guid buyerUserId,
        long tokenVersion,
        Guid sessionId,
        Guid leaseId,
        CancellationToken cancellationToken)
    {
        if (conversationId == Guid.Empty || buyerUserId == Guid.Empty || sessionId == Guid.Empty || leaseId == Guid.Empty)
        {
            return new(AssistantMessagePreparationStatus.Unauthorized);
        }

        await using var transaction = await db.Database.BeginTransactionAsync(
            IsolationLevel.Serializable, cancellationToken);
        var authorization = await LockAndValidateBuyerAsync(
            buyerUserId, tokenVersion, sessionId, cancellationToken);
        if (authorization.Status != BuyerAuthorizationStatus.Authorized)
        {
            return new(MapPreparationAuthorization(authorization.Status));
        }

        var conversation = await LockConversationAsync(conversationId, cancellationToken);
        if (conversation is null || conversation.BuyerId != authorization.BuyerId)
        {
            return new(AssistantMessagePreparationStatus.NotFound);
        }

        var nowUtc = authorization.DatabaseNowUtc;
        if (conversation.ProcessingLeaseId.HasValue &&
            conversation.ProcessingLeaseExpiresAtUtc > nowUtc)
        {
            return new(AssistantMessagePreparationStatus.Busy);
        }

        var history = await db.AssistantMessages.AsNoTracking()
            .Where(message => message.ConversationId == conversationId)
            .OrderByDescending(message => message.SequenceNumber)
            .Take(10)
            .Select(message => new { message.SequenceNumber, message.Role, message.Content })
            .ToListAsync(cancellationToken);
        history.Reverse();

        if (!conversation.TryAcquireProcessingLease(
            leaseId, nowUtc, nowUtc.Add(ProcessingLeaseDuration)))
        {
            return new(AssistantMessagePreparationStatus.Busy);
        }

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return new(
            AssistantMessagePreparationStatus.Prepared,
            authorization.BuyerId,
            conversation.LastMessageSequence,
            history.Select(message => new AssistantStoredMessage(
                message.SequenceNumber, message.Role, message.Content)).ToArray());
    }

    public async Task<AssistantMessageCommitStatus> PersistPairAsync(
        Guid conversationId,
        int buyerId,
        Guid buyerUserId,
        long tokenVersion,
        Guid sessionId,
        Guid leaseId,
        long expectedLastSequence,
        AssistantMessage buyerMessage,
        AssistantMessage assistantMessage,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(buyerMessage);
        ArgumentNullException.ThrowIfNull(assistantMessage);
        if (conversationId == Guid.Empty || buyerId <= 0 || buyerUserId == Guid.Empty || sessionId == Guid.Empty ||
            leaseId == Guid.Empty || expectedLastSequence < 0 || expectedLastSequence > long.MaxValue - 2 ||
            buyerMessage.ConversationId != conversationId || assistantMessage.ConversationId != conversationId ||
            buyerMessage.SequenceNumber != expectedLastSequence + 1 ||
            assistantMessage.SequenceNumber != expectedLastSequence + 2 ||
            buyerMessage.Role != AssistantMessageRole.Buyer || assistantMessage.Role != AssistantMessageRole.Assistant)
        {
            throw new ArgumentException("The Assistant message pair is invalid.");
        }

        await using var transaction = await db.Database.BeginTransactionAsync(
            IsolationLevel.Serializable, cancellationToken);
        var authorization = await LockAndValidateBuyerAsync(
            buyerUserId, tokenVersion, sessionId, cancellationToken);
        if (authorization.Status != BuyerAuthorizationStatus.Authorized)
        {
            return MapCommitAuthorization(authorization.Status);
        }

        if (authorization.BuyerId != buyerId)
        {
            return AssistantMessageCommitStatus.NotFound;
        }

        var conversation = await LockConversationAsync(conversationId, cancellationToken);
        if (conversation is null || conversation.BuyerId != buyerId)
        {
            return AssistantMessageCommitStatus.NotFound;
        }

        if (conversation.LastMessageSequence != expectedLastSequence ||
            !conversation.HasActiveProcessingLease(leaseId, authorization.DatabaseNowUtc))
        {
            if (conversation.TryReleaseProcessingLease(leaseId))
            {
                await db.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
            }

            return AssistantMessageCommitStatus.Conflict;
        }

        if (!conversation.TryCompleteMessagePair(
            leaseId, expectedLastSequence, assistantMessage.SequenceNumber, authorization.DatabaseNowUtc))
        {
            return AssistantMessageCommitStatus.Conflict;
        }

        db.AssistantMessages.Add(buyerMessage);
        db.AssistantMessages.Add(assistantMessage);
        await db.SaveChangesAsync(cancellationToken);

        try
        {
            await transaction.CommitAsync(cancellationToken);
            return AssistantMessageCommitStatus.Persisted;
        }
        catch (Exception)
        {
            // Release the failed commit's connection/locks before independent verification.
            await transaction.DisposeAsync();
            if (await VerifyPersistedPairAsync(
                conversationId, buyerId, buyerUserId, expectedLastSequence,
                buyerMessage, assistantMessage, CancellationToken.None))
            {
                return AssistantMessageCommitStatus.Persisted;
            }

            throw new AssistantMessagePersistenceOutcomeUnknownException();
        }
    }

    public async Task ReleaseProcessingLeaseAsync(
        Guid conversationId,
        Guid leaseId,
        CancellationToken cancellationToken)
    {
        if (conversationId == Guid.Empty || leaseId == Guid.Empty)
        {
            return;
        }

        await db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE [dbo].[AssistantConversations]
            SET [ProcessingLeaseId] = NULL, [ProcessingLeaseExpiresAtUtc] = NULL
            WHERE [Id] = {conversationId} AND [ProcessingLeaseId] = {leaseId}
            """, cancellationToken);
    }

    private async Task<BuyerAuthorizationResult> LockAndValidateBuyerAsync(
        Guid buyerUserId,
        long tokenVersion,
        Guid sessionId,
        CancellationToken cancellationToken)
    {
        // Preserve API15's account, role membership, Buyer profile, session lock order.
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

    private async Task<AssistantConversation?> LockConversationAsync(
        Guid conversationId,
        CancellationToken cancellationToken)
    {
        var conversation = await db.AssistantConversations
            .FromSqlInterpolated($"""
            SELECT * FROM [dbo].[AssistantConversations] WITH (UPDLOCK, HOLDLOCK)
            WHERE [Id] = {conversationId}
            """)
            .AsTracking()
            .SingleOrDefaultAsync(cancellationToken);

        if (conversation is not null)
        {
            // A request's DbContext may already track this row from lease acquisition.
            // Refresh under the transaction's update lock so an expired lease cannot overwrite a newer owner.
            await db.Entry(conversation).ReloadAsync(cancellationToken);
        }

        return conversation;
    }

    private async Task<bool> VerifyPersistedPairAsync(
        Guid conversationId,
        int buyerId,
        Guid buyerUserId,
        long expectedLastSequence,
        AssistantMessage buyerMessage,
        AssistantMessage assistantMessage,
        CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(PersistenceVerificationTimeout);

        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var verifier = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var conversation = await verifier.AssistantConversations.AsNoTracking()
                .Where(row => row.Id == conversationId && row.BuyerId == buyerId &&
                    row.LastMessageSequence == expectedLastSequence + 2)
                .Join(verifier.Buyers.AsNoTracking(), row => row.BuyerId, buyer => buyer.Id,
                    (row, buyer) => new { Conversation = row, buyer.ApplicationUserId })
                .SingleOrDefaultAsync(timeout.Token);
            if (conversation is null || conversation.ApplicationUserId != buyerUserId)
            {
                return false;
            }

            var messages = await verifier.AssistantMessages.AsNoTracking()
                .Where(message => message.ConversationId == conversationId &&
                    (message.Id == buyerMessage.Id || message.Id == assistantMessage.Id))
                .OrderBy(message => message.SequenceNumber)
                .ToListAsync(timeout.Token);
            return messages.Count == 2 &&
                Matches(messages[0], buyerMessage) && Matches(messages[1], assistantMessage);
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

    private static bool Matches(AssistantMessage persisted, AssistantMessage expected) =>
        persisted.Id == expected.Id && persisted.ConversationId == expected.ConversationId &&
        persisted.SequenceNumber == expected.SequenceNumber && persisted.Role == expected.Role &&
        persisted.Content == expected.Content && persisted.CreatedAtUtc == expected.CreatedAtUtc;

    private static AssistantMessagePreparationStatus MapPreparationAuthorization(BuyerAuthorizationStatus status) =>
        status switch
        {
            BuyerAuthorizationStatus.Unauthorized => AssistantMessagePreparationStatus.Unauthorized,
            BuyerAuthorizationStatus.Forbidden => AssistantMessagePreparationStatus.Forbidden,
            _ => AssistantMessagePreparationStatus.Prepared
        };

    private static AssistantMessageCommitStatus MapCommitAuthorization(BuyerAuthorizationStatus status) =>
        status switch
        {
            BuyerAuthorizationStatus.Unauthorized => AssistantMessageCommitStatus.Unauthorized,
            BuyerAuthorizationStatus.Forbidden => AssistantMessageCommitStatus.Forbidden,
            _ => AssistantMessageCommitStatus.Persisted
        };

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
}
