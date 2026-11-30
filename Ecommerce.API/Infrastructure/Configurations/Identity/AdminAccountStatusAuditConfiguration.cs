using Ecommerce_Backend.Domain.Entities.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Ecommerce_Backend.Infrastructure.Configurations.Identity;

public sealed class AdminAccountStatusAuditConfiguration : IEntityTypeConfiguration<AdminAccountStatusAudit>
{
    public void Configure(EntityTypeBuilder<AdminAccountStatusAudit> builder)
    {
        builder.ToTable("AdminAccountStatusAudits", "dbo");

        builder.HasKey(audit => audit.Id);
        builder.Property(audit => audit.Id).ValueGeneratedNever();
        builder.Property(audit => audit.Reason).HasMaxLength(500);

        builder.HasIndex(audit => new { audit.TargetUserId, audit.OccurredAtUtc });
    }
}
