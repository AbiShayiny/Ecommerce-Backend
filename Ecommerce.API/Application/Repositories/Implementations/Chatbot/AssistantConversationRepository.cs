using System.Data;
using Ecommerce_Backend.Application.Repositories.Interfaces.Chatbot;
using Ecommerce_Backend.Domain.Constants;
using Ecommerce_Backend.Domain.Entities.Chatbot;
using Ecommerce_Backend.Domain.Entities.Identity;
using Ecommerce_Backend.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Ecommerce_Backend.Application.Repositories.Implementations.Chatbot;

public sealed class AssistantConversationRepository(
    ApplicationDbContext db,
    IServiceScopeFactory scopeFactory) : IAssistantConversationRepository
{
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

        // Keep the authentication lock order: account, role membership, Buyer profile, session.
        var user = await db.Users.FromSqlInterpolated($"""
            SELECT * FROM [AspNetUsers] WITH (UPDLOCK, HOLDLOCK)
            WHERE [Id] = {buyerUserId}
            """).AsNoTracking().SingleOrDefaultAsync(cancellationToken);

        if (user is null || !user.IsActive || user.TokenVersion != tokenVersion)
        {
            return AssistantConversationCreationOutcome.Unauthorized;
        }

        var roles = await db.Database.SqlQuery<string>($"""
            SELECT [r].[Name] AS [Value]
            FROM [AspNetUserRoles] AS [ur] WITH (HOLDLOCK)
            INNER JOIN [AspNetRoles] AS [r] WITH (HOLDLOCK) ON [r].[Id] = [ur].[RoleId]
            WHERE [ur].[UserId] = {buyerUserId}
            """).Take(2).ToListAsync(cancellationToken);
        if (roles.Count != 1 || !string.Equals(roles[0], UserRoles.Buyer, StringComparison.Ordinal))
        {
            return AssistantConversationCreationOutcome.Forbidden;
        }

        var databaseNow = await db.Database.SqlQueryRaw<DateTime>(
            "SELECT SYSUTCDATETIME() AS [Value]").SingleAsync(cancellationToken);
        var nowUtc = DateTime.SpecifyKind(databaseNow, DateTimeKind.Utc);
        var now = new DateTimeOffset(nowUtc);
        if (user.LockoutEnabled && user.LockoutEnd is { } lockoutEnd && lockoutEnd >= now)
        {
            return AssistantConversationCreationOutcome.Unauthorized;
        }

        var buyers = await db.Buyers.FromSqlInterpolated($"""
            SELECT * FROM [dbo].[Buyers] WITH (UPDLOCK, HOLDLOCK)
            WHERE [ApplicationUserId] = {buyerUserId}
            """).AsNoTracking().Take(2).ToListAsync(cancellationToken);
        if (buyers.Count != 1)
        {
            return AssistantConversationCreationOutcome.Unauthorized;
        }

        var session = await db.AuthSessions.FromSqlInterpolated($"""
            SELECT * FROM [dbo].[AuthSessions] WITH (UPDLOCK, HOLDLOCK)
            WHERE [Id] = {sessionId} AND [UserId] = {buyerUserId}
            """).AsNoTracking().SingleOrDefaultAsync(cancellationToken);
        if (session is null || session.Role != UserRoles.Buyer || session.RevokedAtUtc.HasValue ||
            session.IdleExpiresAtUtc <= nowUtc || session.AbsoluteExpiresAtUtc <= nowUtc)
        {
            return AssistantConversationCreationOutcome.Unauthorized;
        }

        var conversation = AssistantConversation.Create(
            conversationId, buyers[0].Id, DateTime.SpecifyKind(createdAtUtc, DateTimeKind.Utc));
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
