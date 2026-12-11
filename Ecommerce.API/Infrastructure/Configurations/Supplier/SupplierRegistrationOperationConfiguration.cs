using Ecommerce_Backend.Domain.Entities.Supplier;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SupplierEntity = Ecommerce_Backend.Domain.Entities.Supplier.Supplier;

namespace Ecommerce_Backend.Infrastructure.Configurations.Supplier;

public sealed class SupplierRegistrationOperationConfiguration : IEntityTypeConfiguration<SupplierRegistrationOperation>
{
    public void Configure(EntityTypeBuilder<SupplierRegistrationOperation> builder)
    {
        builder.HasKey(operation => operation.Id);
        builder.Property(operation => operation.Id).ValueGeneratedNever();
        builder.Property(operation => operation.CreatedAtUtc)
            .HasColumnType("datetime2")
            .IsRequired()
            .HasConversion(value => value, value => DateTime.SpecifyKind(value, DateTimeKind.Utc));
        builder.Property(operation => operation.LastActivityAtUtc)
            .HasColumnType("datetime2")
            .IsRequired()
            .HasConversion(value => value, value => DateTime.SpecifyKind(value, DateTimeKind.Utc));
        builder.Property(operation => operation.Status).HasConversion<int>().IsRequired();
        builder.Property(operation => operation.SupplierId).IsRequired(false);
        builder.Property(operation => operation.RowVersion).IsRowVersion().IsRequired();

        builder.HasOne<SupplierEntity>()
            .WithMany()
            .HasForeignKey(operation => operation.SupplierId)
            .IsRequired(false)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(operation => new { operation.Status, operation.LastActivityAtUtc });
    }
}
