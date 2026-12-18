using Ecommerce_Backend.Domain.Entities.Bidding;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SupplierEntity = Ecommerce_Backend.Domain.Entities.Supplier.Supplier;

namespace Ecommerce_Backend.Infrastructure.Configurations.Bidding;

public sealed class SupplierOfferMutationOutcomeConfiguration : IEntityTypeConfiguration<SupplierOfferMutationOutcome>
{
    public void Configure(EntityTypeBuilder<SupplierOfferMutationOutcome> builder)
    {
        builder.ToTable("SupplierOfferMutationOutcomes", "dbo");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.OperationType).HasMaxLength(40).IsUnicode(false).IsRequired();
        builder.Property(x => x.ResourceScope).HasMaxLength(64).IsUnicode(false).IsRequired();
        builder.Property(x => x.RequestFingerprint).HasMaxLength(64).IsUnicode(false).IsRequired();
        builder.Property(x => x.ResultPayload).IsRequired();
        builder.HasIndex(x => new { x.SupplierId, x.OperationType, x.IdempotencyKey }).IsUnique()
            .HasDatabaseName("UX_SupplierOfferMutationOutcomes_Supplier_Operation_Key");
        builder.HasOne<SupplierEntity>().WithMany().HasForeignKey(x => x.SupplierId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
