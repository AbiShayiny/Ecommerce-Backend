using Ecommerce_Backend.Domain.Entities.Chatbot;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Ecommerce_Backend.Infrastructure.Configurations.Chatbot;

public sealed class AssistantMessageConfiguration : IEntityTypeConfiguration<AssistantMessage>
{
    public void Configure(EntityTypeBuilder<AssistantMessage> builder)
    {
        builder.ToTable("AssistantMessages", "dbo", table =>
        {
            table.HasCheckConstraint(
                "CK_AssistantMessages_Role",
                "[Role] IN ('Buyer', 'Assistant')");
            table.HasCheckConstraint(
                "CK_AssistantMessages_SequenceNumber",
                "[SequenceNumber] > 0");
            table.HasCheckConstraint(
                "CK_AssistantMessages_Content",
                "LEN(LTRIM(RTRIM([Content]))) > 0");
        });

        builder.HasKey(message => message.Id);
        builder.Property(message => message.Id).ValueGeneratedNever();
        builder.Property(message => message.ConversationId).IsRequired();
        builder.Property(message => message.SequenceNumber).IsRequired();
        builder.Property(message => message.Role)
            .HasConversion<string>()
            .HasMaxLength(16)
            .IsUnicode(false)
            .IsRequired();
        builder.Property(message => message.Content)
            .HasColumnType("nvarchar(4000)")
            .HasMaxLength(AssistantMessage.MaximumContentLength)
            .IsRequired();
        builder.Property(message => message.CreatedAtUtc)
            .HasColumnType("datetime2")
            .IsRequired()
            .HasConversion(value => value, value => DateTime.SpecifyKind(value, DateTimeKind.Utc));

        builder.HasOne<AssistantConversation>()
            .WithMany()
            .HasForeignKey(message => message.ConversationId)
            .IsRequired()
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(message => new { message.ConversationId, message.SequenceNumber })
            .IsUnique()
            .HasDatabaseName("IX_AssistantMessages_ConversationId_SequenceNumber");
    }
}
