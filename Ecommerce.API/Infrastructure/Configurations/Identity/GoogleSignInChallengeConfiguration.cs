using System;
using Ecommerce_Backend.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Ecommerce_Backend.Infrastructure.Configurations.Identity;

public sealed class GoogleSignInChallengeConfiguration
    : IEntityTypeConfiguration<GoogleSignInChallenge>
{
    public void Configure(EntityTypeBuilder<GoogleSignInChallenge> builder)
    {
        builder.ToTable("GoogleSignInChallenges", "dbo");

        builder.HasKey(challenge => challenge.NonceHash);

        builder.Property(challenge => challenge.NonceHash)
            .HasColumnType("binary(32)")
            .IsRequired()
            .ValueGeneratedNever();

        builder.Property(challenge => challenge.BrowserBindingHash)
            .HasColumnType("binary(32)")
            .IsRequired();

        builder.Property(challenge => challenge.ExpiresAtUtc)
            .HasColumnType("datetime2")
            .IsRequired()
            .HasConversion(
                value => value,
                value => DateTime.SpecifyKind(value, DateTimeKind.Utc));

        builder.HasIndex(challenge => challenge.ExpiresAtUtc)
            .IsUnique(false);
    }
}
