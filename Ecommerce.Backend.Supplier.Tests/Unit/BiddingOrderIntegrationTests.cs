using Ecommerce_Backend.Application.DTOs.Bidding;
using Ecommerce_Backend.Application.DTOs.Order;
using Ecommerce_Backend.Application.Repositories.Implementations.Bidding;
using Ecommerce_Backend.Domain.Entities.Order;
using Ecommerce_Backend.Domain.Enums.Order;
using Ecommerce_Backend.Domain.Enums.Payment;
using Ecommerce_Backend.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Ecommerce.Backend.Supplier.Tests.Unit;

public sealed class BiddingOrderIntegrationTests
{
    private static ApplicationDbContext Context() => new(new DbContextOptionsBuilder<ApplicationDbContext>()
        .UseSqlServer("Server=localhost;Database=NotAccessed;Integrated Security=true")
        .Options);

    [Fact]
    public void ModelLinksBiddingLinesToOrdersAndAwardItems()
    {
        using var db = Context();
        var line = db.Model.FindEntityType(typeof(BiddingOrderItem));
        Assert.NotNull(line);
        Assert.Equal(new[] { "OrderId", "BiddingAwardItemId" }, line.FindPrimaryKey()!.Properties.Select(p => p.Name));
        Assert.Contains(line.GetForeignKeys(), key => key.PrincipalEntityType.ClrType == typeof(Order));
        Assert.Contains(line.GetForeignKeys(), key => key.PrincipalEntityType.ClrType == typeof(Ecommerce_Backend.Domain.Entities.Bidding.BiddingAwardItem));
    }

    [Fact]
    public void ConversionOutcomeIsBuyerScopedAndUniquelyKeyed()
    {
        using var db = Context();
        var outcome = db.Model.FindEntityType(typeof(Ecommerce_Backend.Domain.Entities.Bidding.BiddingConversionOutcome));
        Assert.NotNull(outcome);
        Assert.Equal(new[] { "BuyerUserId", "IdempotencyKey" }, outcome.FindPrimaryKey()!.Properties.Select(p => p.Name));
        Assert.Contains(outcome.GetForeignKeys(), key => key.PrincipalEntityType.ClrType == typeof(Ecommerce_Backend.Domain.Entities.Identity.ApplicationUser));
        Assert.Equal("BiddingConversionOutcomes", outcome.GetTableName());
    }

    [Fact]
    public void RequestCreationOutcomeHasDatabaseUniquenessAndBuyerOwnership()
    {
        using var db = Context();
        var entity = db.Model.FindEntityType(typeof(Ecommerce_Backend.Domain.Entities.Bidding.BiddingRequestMutationOutcome));
        Assert.NotNull(entity);
        Assert.Contains(entity.GetIndexes(), index => index.IsUnique &&
            index.Properties.Select(property => property.Name).SequenceEqual(new[] { "BuyerId", "OperationType", "IdempotencyKey" }));
        Assert.Contains(entity.GetForeignKeys(), key => key.PrincipalEntityType.ClrType == typeof(Ecommerce_Backend.Domain.Entities.Buyer.Buyer));
    }

    [Fact]
    public async Task ConversionRejectsInvalidIdentityOrPaymentBeforeOpeningConnection()
    {
        await using var db = Context();
        var repository = new BiddingOrderConversionRepository(db, TimeProvider.System);
        var invalidBuyer = await repository.ConvertAsync(Guid.Empty, 1,
            new ConvertBiddingAwardToOrdersRequest { PaymentMethod = PaymentMethod.PayOnCollection }, default);
        var invalidMethod = await repository.ConvertAsync(Guid.NewGuid(), 1,
            new ConvertBiddingAwardToOrdersRequest { PaymentMethod = (PaymentMethod)999 }, default);
        var invalidKey = await repository.ConvertAsync(Guid.NewGuid(), Guid.Empty, 1,
            new ConvertBiddingAwardToOrdersRequest { PaymentMethod = PaymentMethod.PayOnCollection }, default);
        Assert.Equal(BiddingOrderConversionOutcome.Invalid, invalidBuyer.Outcome);
        Assert.Equal(BiddingOrderConversionOutcome.Invalid, invalidMethod.Outcome);
        Assert.Equal(BiddingOrderConversionOutcome.Invalid, invalidKey.Outcome);
        Assert.Equal(System.Data.ConnectionState.Closed, db.Database.GetDbConnection().State);
    }

    [Fact]
    public void OrdinaryOrderResponsesDefaultToEmptyBiddingItems()
    {
        var buyer = new OrderDetailsResponse(Guid.NewGuid(), 1, "Supplier", OrderPaymentState.AwaitingPayment,
            10m, "LKR", null, [], null, "Unknown", null, null, null);
        var supplier = new SupplierOrderSummary(Guid.NewGuid(), 10m, "LKR", OrderPaymentState.AwaitingPayment,
            PaymentMethod.PayOnCollection, null, null, "Unknown", null, null, null);
        Assert.Empty(buyer.BiddingItems);
        Assert.Empty(supplier.BiddingItems);
    }
}
