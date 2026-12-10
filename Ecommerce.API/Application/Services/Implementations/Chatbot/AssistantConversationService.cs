using Ecommerce_Backend.Application.DTOs.Chatbot;
using Ecommerce_Backend.Application.Repositories.Interfaces.Chatbot;
using Ecommerce_Backend.Application.Services.Interfaces.Chatbot;

namespace Ecommerce_Backend.Application.Services.Implementations.Chatbot;

public sealed class AssistantConversationService(
    IAssistantConversationRepository repository,
    TimeProvider clock) : IAssistantConversationService
{
    public async Task<AssistantConversationListResult> ListOwnedAsync(
        Guid buyerUserId, long tokenVersion, Guid sessionId,
        AssistantConversationListQuery query, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(query);
        if (query.Page < 1 || query.PageSize is < 1 or > AssistantConversationListQuery.MaximumPageSize ||
            ((long)query.Page - 1) * query.PageSize > int.MaxValue)
            return new(AssistantConversationHistoryReadOutcome.InvalidRequest);
        if (buyerUserId == Guid.Empty || sessionId == Guid.Empty || tokenVersion < 0)
            return new(AssistantConversationHistoryReadOutcome.Unauthorized);

        var result = await repository.ListOwnedAsync(buyerUserId, tokenVersion, sessionId,
            query.Page, query.PageSize, cancellationToken);
        if (result.Outcome != AssistantConversationHistoryReadOutcome.Retrieved || result.Items is null)
            return new(result.Outcome);
        var pages = (int)(((long)result.TotalCount + query.PageSize - 1) / query.PageSize);
        return new(result.Outcome, new AssistantConversationListResponse(
            result.Items, query.Page, query.PageSize, result.TotalCount, pages));
    }

    public async Task<AssistantConversationCreationResult> CreateAsync(
        Guid buyerUserId,
        long tokenVersion,
        Guid sessionId,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (buyerUserId == Guid.Empty || sessionId == Guid.Empty)
        {
            return new(AssistantConversationServiceOutcome.Unauthorized);
        }

        var conversationId = Guid.NewGuid();
        var createdAtUtc = clock.GetUtcNow().UtcDateTime;
        var outcome = await repository.CreateAsync(
            conversationId,
            buyerUserId,
            tokenVersion,
            sessionId,
            createdAtUtc,
            cancellationToken);

        return outcome switch
        {
            AssistantConversationCreationOutcome.Created => new(
                AssistantConversationServiceOutcome.Created,
                new AssistantConversationCreatedResponse(conversationId, createdAtUtc)),
            AssistantConversationCreationOutcome.Unauthorized => new(AssistantConversationServiceOutcome.Unauthorized),
            AssistantConversationCreationOutcome.Forbidden => new(AssistantConversationServiceOutcome.Forbidden),
            _ => throw new InvalidOperationException("Unexpected assistant conversation creation outcome.")
        };
    }

    public async Task<AssistantConversationHistoryResult> GetHistoryAsync(
        Guid conversationId,
        Guid buyerUserId,
        long tokenVersion,
        Guid sessionId,
        AssistantConversationHistoryQuery query,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(query);

        if (query.PageSize is < 1 or > AssistantConversationHistoryQuery.MaximumPageSize ||
            query.BeforeSequence is <= 0)
        {
            return new(AssistantConversationHistoryReadOutcome.InvalidRequest);
        }

        if (conversationId == Guid.Empty)
        {
            return new(AssistantConversationHistoryReadOutcome.NotFound);
        }

        if (buyerUserId == Guid.Empty || sessionId == Guid.Empty || tokenVersion < 0)
        {
            return new(AssistantConversationHistoryReadOutcome.Unauthorized);
        }

        var result = await repository.GetHistoryAsync(
            conversationId,
            buyerUserId,
            tokenVersion,
            sessionId,
            query.PageSize,
            query.BeforeSequence,
            cancellationToken);
        if (result.Outcome != AssistantConversationHistoryReadOutcome.Retrieved || result.Snapshot is null)
        {
            return new(result.Outcome);
        }

        var messages = result.Snapshot.Messages.Select(message => new AssistantMessageMetadataResponse(
            message.MessageId,
            message.SequenceNumber,
            message.Role.ToString(),
            message.Content,
            DateTime.SpecifyKind(message.CreatedAtUtc, DateTimeKind.Utc))).ToArray();
        var history = new AssistantConversationHistoryResponse(
            result.Snapshot.ConversationId,
            DateTime.SpecifyKind(result.Snapshot.CreatedAtUtc, DateTimeKind.Utc),
            messages,
            new AssistantConversationHistoryPaginationResponse(
                query.PageSize,
                result.Snapshot.HasMore,
                result.Snapshot.NextBeforeSequence));
        return new(AssistantConversationHistoryReadOutcome.Retrieved, history);
    }
}
