using Ecommerce_Backend.Application.DTOs.Chatbot;
using Ecommerce_Backend.Application.Repositories.Interfaces.Chatbot;
using Ecommerce_Backend.Application.Services.Implementations.Chatbot;
using Ecommerce_Backend.Application.Services.Interfaces.Chatbot;
using Ecommerce_Backend.Domain.Entities.Chatbot;
using Xunit;

namespace Ecommerce.Backend.Supplier.Tests.Unit;

public sealed class AssistantConversationServiceTests
{
    [Fact]
    public async Task GetHistoryMapsOnlyPersistedMessagesAndPagination()
    {
        var conversationId = Guid.NewGuid();
        var createdAtUtc = DateTime.SpecifyKind(new DateTime(2026, 12, 6, 10, 0, 0), DateTimeKind.Utc);
        var messageAtUtc = createdAtUtc.AddMinutes(1);
        var repository = new FakeConversationRepository(new AssistantConversationHistoryReadResult(
            AssistantConversationHistoryReadOutcome.Retrieved,
            new AssistantConversationHistorySnapshot(
                conversationId,
                createdAtUtc,
                [new AssistantConversationHistoryMessage(
                    Guid.NewGuid(), 7, AssistantMessageRole.Assistant, "Persisted answer", messageAtUtc)],
                true,
                7)));
        var service = new AssistantConversationService(repository, TimeProvider.System);

        var result = await service.GetHistoryAsync(
            conversationId, Guid.NewGuid(), 4, Guid.NewGuid(),
            new AssistantConversationHistoryQuery { PageSize = 1, BeforeSequence = 8 },
            CancellationToken.None);

        Assert.Equal(AssistantConversationHistoryReadOutcome.Retrieved, result.Outcome);
        var history = Assert.IsType<AssistantConversationHistoryResponse>(result.History);
        Assert.Equal(conversationId, history.ConversationId);
        Assert.Equal(DateTimeKind.Utc, history.CreatedAtUtc.Kind);
        var message = Assert.Single(history.Messages);
        Assert.Equal("Assistant", message.Role);
        Assert.Equal("Persisted answer", message.Content);
        Assert.Equal(DateTimeKind.Utc, message.CreatedAtUtc.Kind);
        Assert.Equal(1, history.Pagination.PageSize);
        Assert.True(history.Pagination.HasMore);
        Assert.Equal(7, history.Pagination.NextBeforeSequence);
        Assert.Equal(1, repository.HistoryReadCount);
    }

    [Theory]
    [InlineData(0, null)]
    [InlineData(101, null)]
    [InlineData(20, 0L)]
    [InlineData(20, -1L)]
    public async Task InvalidPaginationIsRejectedBeforeRepositoryRead(int pageSize, long? beforeSequence)
    {
        var repository = new FakeConversationRepository(new AssistantConversationHistoryReadResult(
            AssistantConversationHistoryReadOutcome.NotFound));
        var service = new AssistantConversationService(repository, TimeProvider.System);

        var result = await service.GetHistoryAsync(
            Guid.NewGuid(), Guid.NewGuid(), 1, Guid.NewGuid(),
            new AssistantConversationHistoryQuery { PageSize = pageSize, BeforeSequence = beforeSequence },
            CancellationToken.None);

        Assert.Equal(AssistantConversationHistoryReadOutcome.InvalidRequest, result.Outcome);
        Assert.Equal(0, repository.HistoryReadCount);
    }

    [Fact]
    public async Task GetHistoryPropagatesRequestCancellationBeforeRepositoryRead()
    {
        var repository = new FakeConversationRepository(new AssistantConversationHistoryReadResult(
            AssistantConversationHistoryReadOutcome.NotFound));
        var service = new AssistantConversationService(repository, TimeProvider.System);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.GetHistoryAsync(
            Guid.NewGuid(), Guid.NewGuid(), 1, Guid.NewGuid(),
            new AssistantConversationHistoryQuery(), cancellation.Token));
        Assert.Equal(0, repository.HistoryReadCount);
    }

    private sealed class FakeConversationRepository(AssistantConversationHistoryReadResult history)
        : IAssistantConversationRepository
    {
        public Task<AssistantConversationListReadResult> ListOwnedAsync(
            Guid buyerUserId, long tokenVersion, Guid sessionId, int page, int pageSize,
            CancellationToken cancellationToken) => throw new NotSupportedException();

        public int HistoryReadCount { get; private set; }

        public Task<AssistantConversationCreationOutcome> CreateAsync(
            Guid conversationId,
            Guid buyerUserId,
            long tokenVersion,
            Guid sessionId,
            DateTime createdAtUtc,
            CancellationToken cancellationToken) =>
            Task.FromResult(AssistantConversationCreationOutcome.Created);

        public Task<AssistantConversationHistoryReadResult> GetHistoryAsync(
            Guid conversationId,
            Guid buyerUserId,
            long tokenVersion,
            Guid sessionId,
            int pageSize,
            long? beforeSequence,
            CancellationToken cancellationToken)
        {
            HistoryReadCount++;
            return Task.FromResult(history);
        }
    }
}
