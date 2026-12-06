using Ecommerce_Backend.Domain.Entities.Chatbot;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Ecommerce_Backend.Infrastructure.Configurations.Chatbot;

using BuyerEntity = Ecommerce_Backend.Domain.Entities.Buyer.Buyer;

public sealed class AssistantConversationConfiguration : IEntityTypeConfiguration<AssistantConversation>
{
    public void Configure(EntityTypeBuilder<AssistantConversation> builder)
    {
        builder.ToTable("AssistantConversations", "dbo", table =>
        {
            table.HasCheckConstraint(
                "CK_AssistantConversations_LastMessageSequence",
                "[LastMessageSequence] >= 0");
            table.HasCheckConstraint(
                "CK_AssistantConversations_ProcessingLeasePair",
                "([ProcessingLeaseId] IS NULL AND [ProcessingLeaseExpiresAtUtc] IS NULL) OR " +
                "([ProcessingLeaseId] IS NOT NULL AND [ProcessingLeaseExpiresAtUtc] IS NOT NULL)");
        });
        builder.HasKey(conversation => conversation.Id);
        builder.Property(conversation => conversation.Id).ValueGeneratedNever();
        builder.Property(conversation => conversation.CreatedAtUtc)
            .HasColumnType("datetime2")
            .IsRequired();
        builder.Property(conversation => conversation.LastMessageSequence)
            .HasDefaultValue(0L)
            .IsRequired();
        builder.Property(conversation => conversation.ProcessingLeaseId)
            .IsRequired(false);
        builder.Property(conversation => conversation.ProcessingLeaseExpiresAtUtc)
            .HasColumnType("datetime2")
            .IsRequired(false);

        builder.HasOne<BuyerEntity>()
            .WithMany()
            .HasForeignKey(conversation => conversation.BuyerId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(conversation => conversation.BuyerId)
            .HasDatabaseName("IX_AssistantConversations_BuyerId");
    }
}
