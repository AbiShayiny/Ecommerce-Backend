using Ecommerce_Backend.Domain.Entities.Chatbot;
using Xunit;

namespace Ecommerce.Backend.Supplier.Tests.Unit;

public sealed class AssistantConversationTests
{
    [Fact]
    public void CreatePreservesServerIdentifierOwnershipAndUtcTimestamp()
    {
        var id = Guid.NewGuid();
        var createdAtUtc = new DateTime(2026, 12, 5, 12, 30, 0, DateTimeKind.Utc);

        var conversation = AssistantConversation.Create(id, buyerId: 17, createdAtUtc);

        Assert.Equal(id, conversation.Id);
        Assert.Equal(17, conversation.BuyerId);
        Assert.Equal(createdAtUtc, conversation.CreatedAtUtc);
        Assert.Equal(DateTimeKind.Utc, conversation.CreatedAtUtc.Kind);
    }

    [Theory]
    [InlineData(true, 17, true)]
    [InlineData(false, 0, true)]
    [InlineData(false, 17, false)]
    public void CreateRejectsInvalidIdentifierOwnerOrTimestamp(bool emptyId, int buyerId, bool utc)
    {
        var id = emptyId ? Guid.Empty : Guid.NewGuid();
        var timestamp = new DateTime(2026, 12, 5, 12, 30, 0,
            utc ? DateTimeKind.Utc : DateTimeKind.Unspecified);

        Assert.ThrowsAny<ArgumentException>(() => AssistantConversation.Create(id, buyerId, timestamp));
    }
}
