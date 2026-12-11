using System;
using Ecommerce_Backend.Domain.Entities.Buyer;
using Ecommerce_Backend.Domain.Entities.Cart;
using Ecommerce_Backend.Domain.Entities.Identity;
using Ecommerce_Backend.Domain.Entities.Product;
using Ecommerce_Backend.Domain.Entities.Supplier;
using Ecommerce_Backend.Infrastructure.Configurations.Buyer;
using Ecommerce_Backend.Infrastructure.Configurations.Cart;
using Ecommerce_Backend.Infrastructure.Configurations.Category;
using Ecommerce_Backend.Infrastructure.Configurations.Identity;
using Ecommerce_Backend.Infrastructure.Configurations.Notification;
using Ecommerce_Backend.Infrastructure.Configurations.Order;
using Ecommerce_Backend.Infrastructure.Configurations.Payment;
using Ecommerce_Backend.Infrastructure.Configurations.Product;
using Ecommerce_Backend.Infrastructure.Configurations.Supplier;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using NotificationEntity = Ecommerce_Backend.Domain.Entities.Notification.Notification;
using OrderEntity = Ecommerce_Backend.Domain.Entities.Order.Order;
using PaymentEntity = Ecommerce_Backend.Domain.Entities.Payment.Payment;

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
    public DbSet<Buyer> Buyers => Set<Buyer>();
    public DbSet<Supplier> Suppliers => Set<Supplier>();
    public DbSet<SupplierApprovalAudit> SupplierApprovalAudits => Set<SupplierApprovalAudit>();
    public DbSet<ProductModerationAudit> ProductModerationAudits => Set<ProductModerationAudit>();
    public DbSet<OrderEntity> Orders => Set<OrderEntity>();
    public DbSet<PaymentEntity> Payments => Set<PaymentEntity>();
    public DbSet<Cart> Carts => Set<Cart>();
    public DbSet<CartItem> CartItems => Set<CartItem>();
    public DbSet<NotificationEntity> Notifications => Set<NotificationEntity>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        builder.ApplyConfiguration(new ApplicationUserConfiguration());
        builder.ApplyConfiguration(new AdminAccountStatusAuditConfiguration());
        builder.ApplyConfiguration(new BuyerConfiguration());
        builder.ApplyConfiguration(new SupplierConfiguration());
        builder.ApplyConfiguration(new SupplierApprovalAuditConfiguration());
        builder.ApplyConfiguration(new GoogleSignInChallengeConfiguration());
        builder.ApplyConfiguration(new AuthSessionConfiguration());
        builder.ApplyConfiguration(new AuthRefreshTokenConfiguration());
        builder.ApplyConfiguration(new CategoryConfiguration());
        builder.ApplyConfiguration(new ProductConfiguration());
        builder.ApplyConfiguration(new ProductModerationAuditConfiguration());
        builder.ApplyConfiguration(new ProductImageConfiguration());
        builder.ApplyConfiguration(new ProductSpecificationConfiguration());
        builder.ApplyConfiguration(new OrderConfiguration());
        builder.ApplyConfiguration(new PaymentConfiguration());
        builder.ApplyConfiguration<Cart>(new CartConfiguration());
        builder.ApplyConfiguration<CartItem>(new CartConfiguration());
        builder.ApplyConfiguration(new OrderItemConfiguration());
        builder.ApplyConfiguration(new NotificationConfiguration());
    }
}
