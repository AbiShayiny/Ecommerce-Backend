
using System;
using Ecommerce_Backend.Domain.Entities.Identity;
using Ecommerce_Backend.Infrastructure.Configurations.Identity;
using Ecommerce_Backend.Infrastructure.Configurations.Product;
using Ecommerce_Backend.Infrastructure.Configurations.Supplier;
using Ecommerce_Backend.Infrastructure.Configurations.Category;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace Ecommerce_Backend.Infrastructure.Data;

public sealed class ApplicationDbContext
    : IdentityDbContext<ApplicationUser, IdentityRole<Guid>, Guid>
{
    public ApplicationDbContext(DbContextOptions<ApplicationDbContext> options)
        : base(options)
    {
    }

    public DbSet<AdminAccountStatusAudit> AdminAccountStatusAudits => Set<AdminAccountStatusAudit>();

    public DbSet<GoogleSignInChallenge> GoogleSignInChallenges => Set<GoogleSignInChallenge>();

    public DbSet<AuthSession> AuthSessions => Set<AuthSession>();

    public DbSet<AuthRefreshToken> AuthRefreshTokens => Set<AuthRefreshToken>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        builder.ApplyConfiguration(new ApplicationUserConfiguration());
        builder.ApplyConfiguration(new AdminAccountStatusAuditConfiguration());
        builder.ApplyConfiguration(new GoogleSignInChallengeConfiguration());

        builder.ApplyConfiguration(new AuthSessionConfiguration());
        builder.ApplyConfiguration(new AuthRefreshTokenConfiguration());
        builder.ApplyConfiguration(new CategoryConfiguration());

        builder.ApplyConfiguration(new ProductConfiguration());
        builder.ApplyConfiguration(new ProductImageConfiguration());
        builder.ApplyConfiguration(new ProductSpecificationConfiguration());
        builder.ApplyConfiguration(new SupplierConfiguration());
    }
}
