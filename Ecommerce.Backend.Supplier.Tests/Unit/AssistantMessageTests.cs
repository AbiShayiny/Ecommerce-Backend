using Ecommerce_Backend.Application.DTOs.Chatbot;
using Ecommerce_Backend.Application.Repositories.Interfaces.Chatbot;
using Ecommerce_Backend.Application.Services.Implementations.Chatbot;
using Ecommerce_Backend.Application.Services.Interfaces.Chatbot;
using Ecommerce_Backend.Domain.Entities.Chatbot;
using Xunit;

namespace Ecommerce.Backend.Supplier.Tests.Unit;

public sealed class AssistantMessageTests
{
    [Fact]
    public void MessageFactoryRequiresServerIdentityBoundedContentKnownRoleAndUtcTime()
    {
        var created = DateTime.SpecifyKind(DateTime.UtcNow, DateTimeKind.Utc);
        var message = AssistantMessage.Create(
            Guid.NewGuid(), Guid.NewGuid(), 1, AssistantMessageRole.Buyer, "  hello  ", created);

        Assert.Equal("hello", message.Content);
        Assert.Equal(DateTimeKind.Utc, message.CreatedAtUtc.Kind);
        Assert.Throws<ArgumentException>(() => AssistantMessage.Create(
            Guid.Empty, message.ConversationId, 1, AssistantMessageRole.Buyer, "hello", created));
        Assert.Throws<ArgumentException>(() => AssistantMessage.Create(
            Guid.NewGuid(), message.ConversationId, 0, AssistantMessageRole.Buyer, "hello", created));
        Assert.Throws<ArgumentException>(() => AssistantMessage.Create(
            Guid.NewGuid(), message.ConversationId, 2, (AssistantMessageRole)9, "hello", created));
        Assert.Throws<ArgumentException>(() => AssistantMessage.Create(
            Guid.NewGuid(), message.ConversationId, 2, AssistantMessageRole.Assistant,
            new string('x', AssistantMessage.MaximumContentLength + 1), created));
        Assert.Throws<ArgumentException>(() => AssistantMessage.Create(
            Guid.NewGuid(), message.ConversationId, 2, AssistantMessageRole.Assistant, "hello",
            DateTime.SpecifyKind(created, DateTimeKind.Unspecified)));
    }

    [Fact]
    public void ConversationLeaseSerializesPairsAndAdvancesPersistedOrdering()
    {
        var conversation = AssistantConversation.Create(Guid.NewGuid(), 8, DateTime.UtcNow);
        var now = DateTime.SpecifyKind(DateTime.UtcNow, DateTimeKind.Utc);
        var firstLease = Guid.NewGuid();
        var secondLease = Guid.NewGuid();

        Assert.True(conversation.TryAcquireProcessingLease(firstLease, now, now.AddSeconds(30)));
        Assert.False(conversation.TryAcquireProcessingLease(secondLease, now, now.AddSeconds(30)));
        Assert.True(conversation.HasActiveProcessingLease(firstLease, now));
        Assert.True(conversation.TryCompleteMessagePair(firstLease, 0, 2, now));
        Assert.Equal(2, conversation.LastMessageSequence);
        Assert.Null(conversation.ProcessingLeaseId);
        Assert.False(conversation.TryReleaseProcessingLease(firstLease));
        Assert.False(conversation.TryCompleteMessagePair(firstLease, 0, 2, now));

        Assert.True(conversation.TryAcquireProcessingLease(secondLease, now, now.AddSeconds(30)));
        Assert.True(conversation.TryCompleteMessagePair(secondLease, 2, 4, now));
        Assert.Equal(4, conversation.LastMessageSequence);
    }

    [Fact]
    public async Task DefaultProviderFailsClosedWithoutStartingCatalogueOrFakeFallback()
    {
        var repository = new FakeMessageRepository();
        var catalogue = new FakeCatalogue();
        var service = new AssistantMessageService(
            repository,
            catalogue,
            new UnconfiguredAssistantAiProvider(),
            new AssistantProviderConcurrencyGate(),
            TimeProvider.System);

        var result = await service.SubmitAsync(
            Guid.NewGuid(), Guid.NewGuid(), 0, Guid.NewGuid(), "help me shop", CancellationToken.None);

        Assert.Equal(AssistantMessageSubmissionStatus.ProviderUnavailable, result.Status);
        Assert.Equal(1, repository.AcquireCount);
        Assert.Equal(1, repository.ReleaseCount);
        Assert.Equal(0, catalogue.SearchCount);
        Assert.False(new UnconfiguredAssistantAiProvider().IsConfigured);
    }

    [Fact]
    public async Task ThrottledProviderReturnsBusyAndReleasesConversationLease()
    {
        var repository = new FakeMessageRepository();
        var catalogue = new FakeCatalogue();
        var service = new AssistantMessageService(
            repository,
            catalogue,
            new ThrottledProvider(),
            new AssistantProviderConcurrencyGate(),
            TimeProvider.System);

        var result = await service.SubmitAsync(
            Guid.NewGuid(), Guid.NewGuid(), 0, Guid.NewGuid(), "help me shop", CancellationToken.None);

        Assert.Equal(AssistantMessageSubmissionStatus.ProviderBusy, result.Status);
        Assert.Equal(1, repository.AcquireCount);
        Assert.Equal(1, repository.ReleaseCount);
        Assert.Equal(1, catalogue.SearchCount);
    }

    [Fact]
    public async Task ProviderConcurrencyGateRejectsOverflowAndReleasesPermit()
    {
        var gate = new AssistantProviderConcurrencyGate();
        var permits = new List<IDisposable>();
        for (var index = 0; index < AssistantProviderConcurrencyGate.MaximumConcurrentRequests; index++)
        {
            permits.Add(Assert.IsAssignableFrom<IDisposable>(
                await gate.TryAcquireAsync(CancellationToken.None)));
        }

        Assert.Null(await gate.TryAcquireAsync(CancellationToken.None));
        permits[0].Dispose();
        permits.RemoveAt(0);
        using var next = Assert.IsAssignableFrom<IDisposable>(
            await gate.TryAcquireAsync(CancellationToken.None));
        foreach (var permit in permits)
        {
            permit.Dispose();
        }
    }

    private sealed class FakeMessageRepository : IAssistantMessageRepository
    {
        public int AcquireCount { get; private set; }
        public int ReleaseCount { get; private set; }

        public Task<AssistantMessagePreparationResult> AcquireProcessingLeaseAsync(
            Guid conversationId, Guid buyerUserId, long tokenVersion, Guid sessionId, Guid leaseId,
            CancellationToken cancellationToken)
        {
            AcquireCount++;
            return Task.FromResult(new AssistantMessagePreparationResult(
                AssistantMessagePreparationStatus.Prepared, 4, 0, Array.Empty<AssistantStoredMessage>()));
        }

        public Task<AssistantMessageCommitStatus> PersistPairAsync(
            Guid conversationId, int buyerId, Guid buyerUserId, long tokenVersion, Guid sessionId,
            Guid leaseId, long expectedLastSequence, AssistantMessage buyerMessage,
            AssistantMessage assistantMessage, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task ReleaseProcessingLeaseAsync(
            Guid conversationId, Guid leaseId, CancellationToken cancellationToken)
        {
            ReleaseCount++;
            return Task.CompletedTask;
        }
    }

    private sealed class FakeCatalogue : IAssistantCatalogueService
    {
        public int SearchCount { get; private set; }

        public Task<AssistantCatalogueLookup> SearchCandidatesAsync(
            string buyerMessage, CancellationToken cancellationToken)
        {
            SearchCount++;
            return Task.FromResult(new AssistantCatalogueLookup(Array.Empty<AssistantAiProductCandidate>()));
        }

        public Task<AssistantCatalogueRecommendationLookup> GetCurrentRecommendationsAsync(
            IReadOnlyCollection<AssistantAiProductCandidate> originalCandidates,
            IReadOnlyCollection<int> productIds,
            CancellationToken cancellationToken) =>
            Task.FromResult(new AssistantCatalogueRecommendationLookup(
                true, Array.Empty<AssistantProductRecommendationResponse>()));
    }

    private sealed class ThrottledProvider : IAssistantAiProvider
    {
        public bool IsConfigured => true;

        public Task<AssistantAiResponse> GenerateAsync(
            AssistantAiRequest request,
            CancellationToken cancellationToken) =>
            throw new AssistantAiProviderThrottledException();
    }
}
