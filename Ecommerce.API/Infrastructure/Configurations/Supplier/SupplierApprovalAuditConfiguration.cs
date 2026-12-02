using Ecommerce_Backend.Domain.Entities.Identity;
using Ecommerce_Backend.Domain.Entities.Supplier;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SupplierEntity = Ecommerce_Backend.Domain.Entities.Supplier.Supplier;

namespace Ecommerce_Backend.Infrastructure.Configurations.Supplier;

public sealed class SupplierApprovalAuditConfiguration : IEntityTypeConfiguration<SupplierApprovalAudit>
{
    public void Configure(EntityTypeBuilder<SupplierApprovalAudit> builder)
    {
        builder.ToTable("SupplierApprovalAudits", "dbo");
        builder.HasKey(audit => audit.Id);
        builder.Property(audit => audit.Id).ValueGeneratedNever();

        builder.HasOne<SupplierEntity>()
            .WithMany()
            .HasForeignKey(audit => audit.SupplierId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(audit => audit.ActorUserId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
