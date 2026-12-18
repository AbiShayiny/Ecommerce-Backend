using Ecommerce_Backend.Application.DTOs.Payment;
using Ecommerce_Backend.Application.Repositories.Interfaces.Payment;
using Ecommerce_Backend.Application.Repositories.Interfaces.Settlement;
using Ecommerce_Backend.Application.Services.Implementations.Payment;
using Ecommerce_Backend.Application.Services.Interfaces.Payment;
using Ecommerce_Backend.Application.Validators.Payment;
using Ecommerce_Backend.Domain.Entities.Order;
using Ecommerce_Backend.Domain.Entities.Supplier;
using Ecommerce_Backend.Domain.Enums.Payment;
using Microsoft.AspNetCore.Authorization;
using Ecommerce_Backend.Controllers.Payment;
using Xunit;
using SupplierEntity = Ecommerce_Backend.Domain.Entities.Supplier.Supplier;

namespace Ecommerce.Backend.Supplier.Tests.Unit;

public sealed class PaymentServiceTests
{
    [Fact]
    public async Task ApprovedSupplierConfirmsOnlinePaymentAfterReferenceSubmission()
    {
        var supplierUserId = Guid.NewGuid();
        var order = NewOrder(PaymentMethod.OnlinePaymentAndCollect);
        order.Payment!.SubmitTransactionReference("TXN-100");
        var repository = new StubPaymentRepository(order, NewSupplier(supplierUserId, order.SupplierId));
        var service = CreateService(repository);

        var result = await service.ConfirmAsync(
            order.Id, supplierUserId, new ConfirmPaymentRequest { FundsReceived = true, ReceivedAmount = order.Total }, default);

        Assert.Equal(PaymentOperationStatus.Succeeded, result.Status);
        Assert.Equal(PaymentStatus.Paid, order.Payment.Status);
        Assert.Equal(Ecommerce_Backend.Domain.Enums.Order.OrderPaymentState.PaymentConfirmed, order.PaymentState);
        Assert.Equal(supplierUserId, order.Payment.ConfirmedBySupplierUserId);
    }

    [Fact]
    public async Task PayOnCollectionCanBeConfirmedWhenPaymentIsUnpaid()
    {
        var supplierUserId = Guid.NewGuid();
        var order = NewOrder(PaymentMethod.PayOnCollection);
        var repository = new StubPaymentRepository(order, NewSupplier(supplierUserId, order.SupplierId));
        var settlements = new RecordingSettlementWriter();

        var result = await CreateService(repository, settlements).ConfirmAsync(
            order.Id, supplierUserId, new ConfirmPaymentRequest { FundsReceived = true, ReceivedAmount = order.Total }, default);

        Assert.Equal(PaymentOperationStatus.Succeeded, result.Status);
        Assert.Equal(PaymentStatus.Paid, order.Payment!.Status);
        var settlement = Assert.Single(settlements.Items);
        Assert.Equal(order.Id, settlement.OrderId);
        Assert.Equal(5m, settlement.CommissionAmount);
        Assert.Equal(95m, settlement.NetAmount);
    }

    [Fact]
    public async Task SupplierCannotConfirmAnotherSuppliersOrder()
    {
        var supplierUserId = Guid.NewGuid();
        var order = NewOrder(PaymentMethod.PayOnCollection, supplierId: 10);
        var repository = new StubPaymentRepository(order, NewSupplier(supplierUserId, supplierId: 11));

        var result = await CreateService(repository).ConfirmAsync(
            order.Id, supplierUserId, ValidRequest(order), default);

        Assert.Equal(PaymentOperationStatus.NotFound, result.Status);
        Assert.Equal(PaymentStatus.Unpaid, order.Payment!.Status);
    }

    [Fact]
    public async Task SupplierWithDifferentIdentityCannotConfirmTheOrder()
    {
        var supplierUserId = Guid.NewGuid();
        var order = NewOrder(PaymentMethod.PayOnCollection);
        var repository = new StubPaymentRepository(order, NewSupplier(Guid.NewGuid(), order.SupplierId));

        var result = await CreateService(repository).ConfirmAsync(
            order.Id, supplierUserId, ValidRequest(order), default);

        Assert.Equal(PaymentOperationStatus.Forbidden, result.Status);
        Assert.Equal(PaymentStatus.Unpaid, order.Payment!.Status);
    }

    [Fact]
    public async Task DuplicateConfirmationIsRejectedAfterTheFirstConfirmation()
    {
        var supplierUserId = Guid.NewGuid();
        var order = NewOrder(PaymentMethod.PayOnCollection);
        var repository = new StubPaymentRepository(order, NewSupplier(supplierUserId, order.SupplierId));
        var service = CreateService(repository);

        var first = await service.ConfirmAsync(order.Id, supplierUserId, ValidRequest(order), default);
        var duplicate = await service.ConfirmAsync(order.Id, supplierUserId, ValidRequest(order), default);

        Assert.Equal(PaymentOperationStatus.Succeeded, first.Status);
        Assert.Equal(PaymentOperationStatus.Conflict, duplicate.Status);
        Assert.Equal(2, repository.Calls);
    }

    [Fact]
    public async Task InvalidAmountIsRejectedWithoutChangingPayment()
    {
        var supplierUserId = Guid.NewGuid();
        var order = NewOrder(PaymentMethod.PayOnCollection);
        var repository = new StubPaymentRepository(order, NewSupplier(supplierUserId, order.SupplierId));

        var result = await CreateService(repository).ConfirmAsync(
            order.Id, supplierUserId,
            new ConfirmPaymentRequest { FundsReceived = true, ReceivedAmount = order.Total - 1 }, default);

        Assert.Equal(PaymentOperationStatus.InvalidRequest, result.Status);
        Assert.Equal(PaymentStatus.Unpaid, order.Payment!.Status);
    }

    [Fact]
    public async Task InvalidPaymentStateIsRejected()
    {
        var supplierUserId = Guid.NewGuid();
        var order = NewOrder(PaymentMethod.OnlinePaymentAndCollect);
        var repository = new StubPaymentRepository(order, NewSupplier(supplierUserId, order.SupplierId));

        var result = await CreateService(repository).ConfirmAsync(
            order.Id, supplierUserId, ValidRequest(order), default);

        Assert.Equal(PaymentOperationStatus.Conflict, result.Status);
        Assert.Equal(PaymentStatus.Unpaid, order.Payment!.Status);
    }

    [Fact]
    public void ConfirmationEndpointIsSupplierOnly()
    {
        var method = typeof(OrderPaymentsController).GetMethod(nameof(OrderPaymentsController.Confirm))!;
        var authorization = Assert.Single(method.GetCustomAttributes(typeof(AuthorizeAttribute), false)
            .Cast<AuthorizeAttribute>());

        Assert.Equal("Supplier", authorization.Roles);
    }

    [Fact]
    public void ConfirmationValidatorRequiresFundsAndAmount()
    {
        var validator = new ConfirmPaymentRequestValidator();

        Assert.False(validator.Validate(new ConfirmPaymentRequest()).IsValid);
        Assert.True(validator.Validate(new ConfirmPaymentRequest
        {
            FundsReceived = true,
            ReceivedAmount = 10
        }).IsValid);
    }

    private static PaymentService CreateService(StubPaymentRepository repository,
        ISettlementWriter? settlements = null) =>
        new(repository, new SubmitPaymentReferenceRequestValidator(), new ConfirmPaymentRequestValidator(),
            settlements ?? new RecordingSettlementWriter());

    private static ConfirmPaymentRequest ValidRequest(Order order) =>
        new() { FundsReceived = true, ReceivedAmount = order.Total };

    private static Order NewOrder(PaymentMethod method, int supplierId = 10) =>
        Order.FromCheckout(
            Guid.NewGuid(), supplierId, "LKR", method, Guid.NewGuid(),
            [new OrderItem(1, "Synthetic electronics", 1, 100)], null, DateTimeOffset.UtcNow);

    private static SupplierEntity NewSupplier(Guid userId, int supplierId)
    {
        var supplier = new SupplierEntity
        {
            ApplicationUserId = userId,
            BusinessName = "Synthetic Supplier",
            OwnerContactName = "Synthetic Owner",
            Phone = "0771234567",
            District = "Colombo",
            BusinessAddress = "Synthetic Address"
        };
        typeof(SupplierEntity).GetProperty(nameof(SupplierEntity.Id))!.SetValue(supplier, supplierId);
        supplier.Approve();
        return supplier;
    }

    private sealed class StubPaymentRepository(Order order, SupplierEntity supplier) : IPaymentRepository
    {
        public int Calls { get; private set; }

        public Task<TResult> ExecuteForOrderAsync<TResult>(
            Guid orderId,
            Guid? supplierUserId,
            Func<Order?, SupplierEntity?, TResult> update,
            CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(update(
                orderId == order.Id ? order : null,
                supplierUserId is null || supplierUserId == supplier.ApplicationUserId ? supplier : null));
        }
    }

    private sealed class RecordingSettlementWriter : ISettlementWriter
    {
        public List<Ecommerce_Backend.Domain.Entities.Settlement.Settlement> Items { get; } = [];

        public void StagePending(Ecommerce_Backend.Domain.Entities.Settlement.Settlement settlement) => Items.Add(settlement);
    }
}
