using System;
using Ecommerce_Backend.Domain.Entities.Identity;
using Ecommerce_Backend.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Ecommerce_Backend.Infrastructure.Configurations.Identity;

public sealed class AuthSessionConfiguration : IEntityTypeConfiguration<AuthSession>
{
    public void Configure(EntityTypeBuilder<AuthSession> builder)
    {
        builder.ToTable("AuthSessions", "dbo");

        builder.HasKey(session => session.Id);

        builder.Property(session => session.Id)
            .ValueGeneratedNever();

        builder.HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(session => session.UserId)
            .IsRequired()
            .OnDelete(DeleteBehavior.Restrict);

        builder.Property(session => session.Role)
            .HasMaxLength(16)
            .IsRequired();

        builder.Property(session => session.CreatedAtUtc)
            .HasColumnType("datetime2")
            .IsRequired()
            .HasConversion(
                value => value,
                value => DateTime.SpecifyKind(value, DateTimeKind.Utc));

        builder.Property(session => session.LastActivityAtUtc)
            .HasColumnType("datetime2")
            .IsRequired()
            .HasConversion(
                value => value,
                value => DateTime.SpecifyKind(value, DateTimeKind.Utc));

        builder.Property(session => session.IdleExpiresAtUtc)
            .HasColumnType("datetime2")
            .IsRequired()
            .HasConversion(
                value => value,
                value => DateTime.SpecifyKind(value, DateTimeKind.Utc));

        builder.Property(session => session.AbsoluteExpiresAtUtc)
            .HasColumnType("datetime2")
            .IsRequired()
            .HasConversion(
                value => value,
                value => DateTime.SpecifyKind(value, DateTimeKind.Utc));

        builder.Property(session => session.RevokedAtUtc)
            .HasColumnType("datetime2")
            .IsRequired(false)
            .HasConversion(
                value => value,
                value => value.HasValue
                    ? DateTime.SpecifyKind(value.Value, DateTimeKind.Utc)
                    : (DateTime?)null);

        builder.Property(session => session.RevocationReason)
            .HasColumnType("tinyint")
            .IsRequired(false);

        builder.HasIndex(session => session.UserId).IsUnique(false);
        builder.HasIndex(session => session.IdleExpiresAtUtc).IsUnique(false);
        builder.HasIndex(session => session.AbsoluteExpiresAtUtc).IsUnique(false);
        builder.HasIndex(session => session.RevokedAtUtc).IsUnique(false);
    }
}
