using System.Reflection;
using Ecommerce_Backend.Application.DTOs.Bidding;
using Ecommerce_Backend.Controllers.Supplier;
using Ecommerce_Backend.Domain.Entities.Bidding;
using Ecommerce_Backend.Infrastructure.Data;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Ecommerce.Backend.Supplier.Tests.Unit;

public sealed class SupplierOfferIdempotencyTests
{
    [Fact]
    public void SupplierOutcomeHasItsOwnSupplierScopedUniqueIndex()
    {
        using var db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlServer("Server=localhost;Database=NotAccessed;Integrated Security=true").Options);
        var entity = db.Model.FindEntityType(typeof(SupplierOfferMutationOutcome));
        Assert.NotNull(entity);
        Assert.Equal("SupplierOfferMutationOutcomes", entity.GetTableName());
        Assert.Contains(entity.GetIndexes(), index => index.IsUnique &&
            index.Properties.Select(property => property.Name).SequenceEqual(new[] { "SupplierId", "OperationType", "IdempotencyKey" }));
        Assert.Contains(entity.GetForeignKeys(), key => key.PrincipalEntityType.ClrType == typeof(Ecommerce_Backend.Domain.Entities.Supplier.Supplier));
        Assert.Equal(System.Data.ConnectionState.Closed, db.Database.GetDbConnection().State);
    }

    [Fact]
    public async Task SubmitRequiresOneKeyAndScopesTheServiceCallToAuthenticatedSupplier()
    {
        var service = DispatchProxy.Create<Ecommerce_Backend.Application.Services.Interfaces.Bidding.IBiddingOfferService, OfferServiceProxy>();
        var proxy = (OfferServiceProxy)service;
        var context = new DefaultHttpContext();
        var userId = Guid.NewGuid();
        context.Features.Set(new Ecommerce_Backend.Application.Services.Interfaces.Auth.AuthenticatedJwtAccount(userId, 1));
        var controller = new SupplierBiddingOffersController(service) { ControllerContext = new ControllerContext { HttpContext = context } };
        var input = new SubmitBiddingOfferRequest { Items = [new SubmitBiddingOfferItemRequest { BiddingRequestItemId = 5, UnitPrice = 12.50m }] };
        var missing = await controller.Submit(3, input, null, default);
        Assert.Equal(400, ((ObjectResult)missing.Result!).StatusCode);

        var key = Guid.NewGuid();
        context.Request.Headers["Idempotency-Key"] = key.ToString("D");
        var result = await controller.Submit(3, input, key.ToString("D"), default);
        Assert.Equal(201, ((ObjectResult)result.Result!).StatusCode);
        Assert.Equal(userId, proxy.UserId);
        Assert.Equal(3, proxy.OpportunityId);
        Assert.Equal(key, proxy.IdempotencyKey);
    }

    [Fact]
    public async Task SubmitStatusUsesAuthenticatedSupplierAndReturnsUnknownForAbsentOperation()
    {
        var service = DispatchProxy.Create<Ecommerce_Backend.Application.Services.Interfaces.Bidding.IBiddingOfferService, OfferServiceProxy>();
        var proxy = (OfferServiceProxy)service;
        var userId = Guid.NewGuid(); var key = Guid.NewGuid();
        var context = new DefaultHttpContext();
        context.Features.Set(new Ecommerce_Backend.Application.Services.Interfaces.Auth.AuthenticatedJwtAccount(userId, 1));
        var controller = new SupplierBiddingOffersController(service) { ControllerContext = new ControllerContext { HttpContext = context } };
        var result = await controller.GetSubmitOperation(key, default);
        var response = Assert.IsType<OkObjectResult>(result.Result);
        Assert.Equal("unknown", Assert.IsType<SupplierOfferOperationStatus>(response.Value).State);
        Assert.Equal(userId, proxy.UserId);
        Assert.Equal(key, proxy.IdempotencyKey);
    }

    public class OfferServiceProxy : DispatchProxy
    {
        public Guid UserId { get; private set; }
        public long OpportunityId { get; private set; }
        public Guid IdempotencyKey { get; private set; }

        protected override object? Invoke(MethodInfo? method, object?[]? args)
        {
            UserId = (Guid)args![0]!;
            if (method!.Name == "SubmitAsync")
            {
                OpportunityId = (long)args[1]!;
                IdempotencyKey = (Guid)args[4]!;
                var response = new BiddingOfferResponse(9, OpportunityId, BiddingOfferStatus.Submitted,
                    12.50m, "LKR", DateTimeOffset.UtcNow, new byte[8], []);
                return Task.FromResult(new BiddingOfferSubmissionResult(BiddingOfferSubmissionOutcome.Created, response));
            }
            if (method.Name == "GetSubmitOperationAsync")
            {
                IdempotencyKey = (Guid)args[1]!;
                return Task.FromResult(new SupplierOfferOperationStatus("unknown", "unknown", null, null, null, null));
            }
            throw new NotSupportedException(method.Name);
        }
    }
}
