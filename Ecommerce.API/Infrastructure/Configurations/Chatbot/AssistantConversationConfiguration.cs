using Ecommerce_Backend.Domain.Entities.Chatbot;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Ecommerce_Backend.Infrastructure.Configurations.Chatbot;

using BuyerEntity = Ecommerce_Backend.Domain.Entities.Buyer.Buyer;

public sealed class AssistantConversationConfiguration : IEntityTypeConfiguration<AssistantConversation>
{
    public void Configure(EntityTypeBuilder<AssistantConversation> builder)
    {
        builder.ToTable("AssistantConversations", "dbo");
        builder.HasKey(conversation => conversation.Id);
        builder.Property(conversation => conversation.Id).ValueGeneratedNever();
        builder.Property(conversation => conversation.CreatedAtUtc)
            .HasColumnType("datetime2")
            .IsRequired();

        builder.HasOne<BuyerEntity>()
            .WithMany()
            .HasForeignKey(conversation => conversation.BuyerId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(conversation => conversation.BuyerId)
            .HasDatabaseName("IX_AssistantConversations_BuyerId");
    }
}
