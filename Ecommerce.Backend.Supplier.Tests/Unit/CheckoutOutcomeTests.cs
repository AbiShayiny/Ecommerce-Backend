using System.Reflection;
using Ecommerce_Backend.Application.DTOs.Cart;
using Ecommerce_Backend.Application.Services.Implementations.Cart;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Ecommerce_Backend.Application.Services.Interfaces.Cart;
using Ecommerce_Backend.Controllers.Cart;
using Ecommerce_Backend.Domain.Enums.Payment;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Xunit;

namespace Ecommerce.Backend.Supplier.Tests.Unit;

public sealed class CheckoutOutcomeTests
{
    private static readonly Guid Buyer = Guid.NewGuid();
    private static readonly Guid Key = Guid.NewGuid();
    private static CheckoutResponse Example() => new(30, "LKR", PaymentMethod.PayOnCollection,
        [new(Guid.NewGuid(), 1, 10, "LKR", PaymentMethod.PayOnCollection, PaymentStatus.Unpaid),
         new(Guid.NewGuid(), 2, 20, "LKR", PaymentMethod.PayOnCollection, PaymentStatus.Unpaid)]);

    [Fact]
    public void SnapshotPreservesMultipleOrdersAndOriginalUnpaidStatus()
    {
        var response = Example();
        var snapshot = CheckoutOutcomeSnapshot.Create(Buyer, Key, response);
        var restored = CheckoutOutcomeSnapshot.Read(snapshot);
        Assert.NotNull(restored);
        Assert.Equal(response.Total, restored.Total);
        Assert.Equal(response.Orders, restored.Orders);
        Assert.All(restored.Orders, order => Assert.Equal(PaymentStatus.Unpaid, order.PaymentStatus));
        Assert.NotEqual(CheckoutOutcomeSnapshot.Fingerprint(PaymentMethod.OnlinePaymentAndCollect), snapshot.RequestFingerprint);
    }

    [Fact]
    public void InvalidOrIncompleteSnapshotIsNotCommitted()
    {
        var response = Example() with { Total = 99 };
        Assert.Null(CheckoutOutcomeSnapshot.Read(CheckoutOutcomeSnapshot.Create(Buyer, Key, response)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void MissingTotalIsRejectedEvenWhenItsDefaultWouldMatch(bool checkoutTotal)
    {
        var zero = new CheckoutResponse(0, "LKR", PaymentMethod.PayOnCollection,
            [new(Guid.NewGuid(), 1, 0, "LKR", PaymentMethod.PayOnCollection, PaymentStatus.Unpaid)]);
        var snapshot = CheckoutOutcomeSnapshot.Create(Buyer, Key, zero);
        var json = System.Text.Json.Nodes.JsonNode.Parse(snapshot.ResponseJson)!.AsObject();
        if (checkoutTotal) json.Remove("Total");
        else json["Orders"]![0]!.AsObject().Remove("Total");
        var incomplete = new Ecommerce_Backend.Domain.Entities.Cart.CheckoutOutcome(
            Buyer, Key, snapshot.RequestFingerprint, json.ToJsonString(), snapshot.CreatedAtUtc);
        Assert.Null(CheckoutOutcomeSnapshot.Read(incomplete));
    }

    [Fact]
    public void RetryWithDifferentPaymentMethodRemainsUnresolved()
    {
        var response = Example();
        var snapshot = CheckoutOutcomeSnapshot.Create(Buyer, Key, response);
        Assert.Equal(CheckoutStatus.Succeeded, CheckoutOutcomeSnapshot.ResolveRetry(snapshot, response, PaymentMethod.PayOnCollection).Status);
        Assert.Equal(CheckoutStatus.OutcomeUnresolved, CheckoutOutcomeSnapshot.ResolveRetry(snapshot, response, PaymentMethod.OnlinePaymentAndCollect).Status);
        Assert.Equal(CheckoutStatus.OutcomeUnresolved, CheckoutOutcomeSnapshot.ResolveRetry(snapshot, null, PaymentMethod.PayOnCollection).Status);
    }

    [Fact]
    public void ControllerRequiresBuyerAndNoStore()
    {
        Assert.Equal("Buyer", typeof(CheckoutController).GetCustomAttribute<AuthorizeAttribute>()!.Roles);
        Assert.True(typeof(CheckoutController).GetCustomAttribute<ResponseCacheAttribute>()!.NoStore);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("invalid")]
    [InlineData("00000000-0000-0000-0000-000000000000")]
    public async Task MissingOrInvalidKeyReturnsBadRequest(string? key)
    {
        var service = new FakeService(); var controller = Controller(service);
        if (key is not null) controller.Request.Headers["Idempotency-Key"] = key;
        var response = await controller.Outcome(key, default);
        Assert.Equal(400, Assert.IsType<ObjectResult>(response.Result).StatusCode);
        Assert.Equal(0, service.Calls);
    }

    [Fact]
    public async Task OutcomeUsesAuthenticatedBuyerAndReturnsServiceEnvelope()
    {
        var service = new FakeService(); var controller = Controller(service);
        controller.Request.Headers["Idempotency-Key"] = Key.ToString("D");
        var response = await controller.Outcome(Key.ToString("D"), default);
        var result = Assert.IsType<CheckoutOutcomeResponse>(Assert.IsType<OkObjectResult>(response.Result).Value);
        Assert.Equal("unresolved", result.Status);
        Assert.Null(result.Checkout);
        Assert.Equal(Buyer, service.Buyer);
        Assert.Equal(Key, service.Key);
    }

    [Fact]
    public async Task CommittedEnvelopeIsReturnedUnchanged()
    {
        var checkout = Example();
        var service = new FakeService { Response = new("committed", checkout) };
        var controller = Controller(service);
        controller.Request.Headers["Idempotency-Key"] = Key.ToString("D");
        var response = await controller.Outcome(Key.ToString("D"), default);
        var result = Assert.IsType<CheckoutOutcomeResponse>(Assert.IsType<OkObjectResult>(response.Result).Value);
        Assert.Equal("committed", result.Status);
        Assert.Same(checkout, result.Checkout);
    }

    [Fact]
    public async Task DuplicateHeadersAreRejected()
    {
        var service = new FakeService();
        var controller = Controller(service);
        controller.Request.Headers["Idempotency-Key"] = new Microsoft.Extensions.Primitives.StringValues([Key.ToString("D"), Key.ToString("D")]);
        var response = await controller.Outcome(Key.ToString("D"), default);
        Assert.Equal(400, Assert.IsType<ObjectResult>(response.Result).StatusCode);
        Assert.Equal(0, service.Calls);
    }

    private static CheckoutController Controller(FakeService service)
    {
        var context = new DefaultHttpContext();
        context.Features.Set(new AuthenticatedJwtAccount(Buyer, 0));
        return new CheckoutController(service) { ControllerContext = new ControllerContext { HttpContext = context } };
    }

    private sealed class FakeService : ICheckoutService
    {
        public int Calls { get; private set; }
        public Guid Buyer { get; private set; }
        public Guid Key { get; private set; }
        public CheckoutOutcomeResponse Response { get; set; } = new("unresolved", null);
        public Task<CheckoutOutcomeResponse> GetOutcomeAsync(Guid buyerUserId, Guid idempotencyKey, CancellationToken cancellationToken)
        {
            Calls++; Buyer = buyerUserId; Key = idempotencyKey;
            return Task.FromResult(Response);
        }
        public Task<CheckoutResult> CheckoutAsync(Guid buyerUserId, Guid idempotencyKey, CheckoutRequest request, CancellationToken cancellationToken) => throw new NotSupportedException();
    }
}
