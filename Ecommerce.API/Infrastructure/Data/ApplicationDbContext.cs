using System;
using Ecommerce_Backend.Domain.Entities.Bidding;
using Ecommerce_Backend.Domain.Entities.Buyer;
using Ecommerce_Backend.Domain.Entities.Cart;
using Ecommerce_Backend.Domain.Entities.Chatbot;
using Ecommerce_Backend.Domain.Entities.Identity;
using Ecommerce_Backend.Domain.Entities.Product;
using Ecommerce_Backend.Domain.Entities.Review;
using Ecommerce_Backend.Domain.Entities.Supplier;
using Ecommerce_Backend.Domain.Entities.Promotion;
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
    public DbSet<SavedProduct> SavedProducts => Set<SavedProduct>();
    public DbSet<ReverseBiddingSettingsVersion> ReverseBiddingSettingsVersions => Set<ReverseBiddingSettingsVersion>();
    public DbSet<BiddingRequest> BiddingRequests => Set<BiddingRequest>();
    public DbSet<BiddingExtension> BiddingExtensions => Set<BiddingExtension>();
    public DbSet<BiddingRequestItem> BiddingRequestItems => Set<BiddingRequestItem>();
    public DbSet<SupplierBid> SupplierBids => Set<SupplierBid>();
    public DbSet<SupplierBidItem> SupplierBidItems => Set<SupplierBidItem>();
    public DbSet<BidRevision> BidRevisions => Set<BidRevision>();
    public DbSet<BiddingAward> BiddingAwards => Set<BiddingAward>();
    public DbSet<BiddingOperationReceipt> BiddingOperationReceipts => Set<BiddingOperationReceipt>();
    public DbSet<BiddingOrderLink> BiddingOrderLinks => Set<BiddingOrderLink>();
    public DbSet<BiddingLifecycleWork> BiddingLifecycleWork => Set<BiddingLifecycleWork>();
    public DbSet<AssistantConversation> AssistantConversations => Set<AssistantConversation>();
    public DbSet<AssistantMessage> AssistantMessages => Set<AssistantMessage>();
    public DbSet<Supplier> Suppliers => Set<Supplier>();
    public DbSet<SupplierApprovalAudit> SupplierApprovalAudits => Set<SupplierApprovalAudit>();
    public DbSet<SupplierReviewHistory> SupplierReviewHistory => Set<SupplierReviewHistory>();
    public DbSet<ProductModerationAudit> ProductModerationAudits => Set<ProductModerationAudit>();
    public DbSet<OrderEntity> Orders => Set<OrderEntity>();
    public DbSet<PaymentEntity> Payments => Set<PaymentEntity>();
    public DbSet<Review> Reviews => Set<Review>();
    public DbSet<ReviewOperationReceipt> ReviewOperationReceipts => Set<ReviewOperationReceipt>();
    public DbSet<Cart> Carts => Set<Cart>();
    public DbSet<CartItem> CartItems => Set<CartItem>();
    public DbSet<NotificationEntity> Notifications => Set<NotificationEntity>();
    public DbSet<SponsoredPromotion> SponsoredPromotions => Set<SponsoredPromotion>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        builder.ApplyConfigurationsFromAssembly(typeof(ApplicationDbContext).Assembly);
    }
}
