using Ecommerce.Backend.Supplier.IntegrationTests.Infrastructure;
using Ecommerce_Backend.Infrastructure.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Ecommerce.Backend.Supplier.IntegrationTests;

public sealed class Phase5MigrationUpgradeTests(SupplierIntegrationFixture fixture) : IClassFixture<SupplierIntegrationFixture>
{
    [Fact]
    public async Task UpgradePreservesReviewAndBuyerReceiptsAndEnforcesOperationUniqueness()
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync("20261209181132_AddReviewOperationReceipts");
        var reviewId = Guid.NewGuid();
        var buyerId = Guid.NewGuid();
        var orderId = Guid.NewGuid();
        var hash = new byte[32];
        await db.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO dbo.ReviewOperationReceipts (OperationId, BuyerUserId, RequestHash, Action, OrderId, ProductId, ReviewId, CompletedAtUtc) VALUES ({reviewId}, {buyerId}, {hash}, {"create"}, {orderId}, {1}, {1L}, {DateTimeOffset.UtcNow})");
        await migrator.MigrateAsync("20261210105400_AddBiddingOperationReceipts");
        var biddingId = Guid.NewGuid();
        await db.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO dbo.BiddingOperationReceipts (OperationId, BuyerUserId, BiddingRequestId, RequestHash, Action, CompletedAtUtc) VALUES ({biddingId}, {buyerId}, {1L}, {hash}, {"publish"}, {DateTimeOffset.UtcNow})");
        await migrator.MigrateAsync();
        Assert.Equal(1, await db.ReviewOperationReceipts.CountAsync(x => x.OperationId == reviewId && x.BuyerUserId == buyerId));
        Assert.Equal(1, await db.BiddingOperationReceipts.CountAsync(x => x.OperationId == biddingId && x.BuyerUserId == buyerId && x.SupplierUserId == null));
        var duplicate = await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO dbo.BiddingOperationReceipts (OperationId, BuyerUserId, BiddingRequestId, RequestHash, Action, CompletedAtUtc) VALUES ({biddingId}, {buyerId}, {1L}, {hash}, {"publish"}, {DateTimeOffset.UtcNow})"));
        Assert.Equal(2627, duplicate.Number);
    }
}
