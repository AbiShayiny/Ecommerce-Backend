using Ecommerce_Backend.Domain.Entities.Identity;
using Ecommerce_Backend.Domain.Entities.Review;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using ReviewEntity = Ecommerce_Backend.Domain.Entities.Review.Review;

namespace Ecommerce_Backend.Infrastructure.Configurations.Review;

public sealed class ReviewModerationAuditConfiguration : IEntityTypeConfiguration<ReviewModerationAudit>
{
    public void Configure(EntityTypeBuilder<ReviewModerationAudit> builder)
    {
        builder.ToTable("ReviewModerationAudits", "dbo");
        builder.HasKey(audit => audit.Id);
        builder.Property(audit => audit.Id).ValueGeneratedOnAdd();
        builder.Property(audit => audit.PreviousStatus).HasConversion<int>().IsRequired();
        builder.Property(audit => audit.NewStatus).HasConversion<int>().IsRequired();
        builder.Property(audit => audit.Reason).HasMaxLength(1000);
        builder.Property(audit => audit.CreatedAtUtc).HasPrecision(7).IsRequired();
        builder.HasIndex(audit => new { audit.ReviewId, audit.CreatedAtUtc });
        builder.HasOne<ReviewEntity>().WithMany().HasForeignKey(audit => audit.ReviewId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(audit => audit.AdminUserId).OnDelete(DeleteBehavior.Restrict);
    }
}
