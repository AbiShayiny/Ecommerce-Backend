using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Ecommerce_Backend.Domain.Constants;
using Ecommerce_Backend.Domain.Enums.Order;
using Ecommerce_Backend.Domain.Enums.Payment;
using Ecommerce_Backend.Domain.Enums.Supplier;
using Ecommerce_Backend.Infrastructure.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Ecommerce.Backend.Supplier.IntegrationTests.Infrastructure;

// In-memory fixture data only. No production payment service writes this store.
public sealed class SyntheticPaymentReferenceReceiptStore
{
    private readonly ConcurrentDictionary<Guid, object> _receipts = new();

    public void Seed(Guid operationId, Guid buyerUserId, Guid orderId, string reference, decimal amountDue, string currency)
    {
        if (operationId == Guid.Empty || buyerUserId == Guid.Empty || orderId == Guid.Empty)
            throw new ArgumentException("Synthetic operation, Buyer and order IDs are required.");
        var hash = SyntheticPaymentReferenceIntent.Hash(reference, amountDue, currency);
        if (!_receipts.TryAdd(operationId, new SyntheticPaymentReferenceReceipt(operationId, buyerUserId, orderId, hash, amountDue, currency)))
            throw new InvalidOperationException("A synthetic operation ID cannot be seeded twice.");
    }

    public void SeedAcknowledgement(Guid operationId, Guid supplierUserId, Guid orderId, decimal amountDue, string currency)
    {
        if (operationId == Guid.Empty || supplierUserId == Guid.Empty || orderId == Guid.Empty)
            throw new ArgumentException("Synthetic operation, Supplier and order IDs are required.");
        var hash = SyntheticPaymentAcknowledgementIntent.Hash(amountDue, currency);
        if (!_receipts.TryAdd(operationId, new SyntheticPaymentAcknowledgementReceipt(operationId, supplierUserId, orderId, hash, amountDue, currency)))
            throw new InvalidOperationException("A synthetic operation ID cannot be seeded twice.");
    }

    public void SeedCollection(Guid operationId, Guid supplierUserId, Guid orderId, decimal amountDue, string currency, PaymentMethod method)
    {
        if (operationId == Guid.Empty || supplierUserId == Guid.Empty || orderId == Guid.Empty)
            throw new ArgumentException("Synthetic operation, Supplier and order IDs are required.");
        var hash = SyntheticCollectionIntent.Hash(amountDue, currency, method);
        if (!_receipts.TryAdd(operationId, new SyntheticCollectionReceipt(operationId, supplierUserId, orderId, hash, amountDue, currency, method)))
            throw new InvalidOperationException("A synthetic operation ID cannot be seeded twice.");
    }

    internal bool TryGet(Guid operationId, out SyntheticPaymentReferenceReceipt? receipt)
    {
        receipt = _receipts.TryGetValue(operationId, out var value) ? value as SyntheticPaymentReferenceReceipt : null;
        return receipt is not null;
    }

    internal bool TryGetAcknowledgement(Guid operationId, out SyntheticPaymentAcknowledgementReceipt? receipt)
    {
        receipt = _receipts.TryGetValue(operationId, out var value) ? value as SyntheticPaymentAcknowledgementReceipt : null;
        return receipt is not null;
    }

    internal bool TryGetCollection(Guid operationId, out SyntheticCollectionReceipt? receipt)
    {
        receipt = _receipts.TryGetValue(operationId, out var value) ? value as SyntheticCollectionReceipt : null;
        return receipt is not null;
    }
}

internal sealed record SyntheticPaymentReferenceReceipt(Guid OperationId, Guid BuyerUserId, Guid OrderId,
    byte[] IntentHash, decimal AmountDue, string Currency);
internal sealed record SyntheticPaymentAcknowledgementReceipt(Guid OperationId, Guid SupplierUserId, Guid OrderId,
    byte[] IntentHash, decimal AmountDue, string Currency);
internal sealed record SyntheticCollectionReceipt(Guid OperationId, Guid SupplierUserId, Guid OrderId,
    byte[] IntentHash, decimal AmountDue, string Currency, PaymentMethod Method);

public static class SyntheticPaymentReferenceIntent
{
    // Exact UTF-8 reference follows fixed version/currency/minor-unit fields.
    public static byte[] Hash(string reference, decimal amountDue, string currency)
    {
        if (string.IsNullOrWhiteSpace(reference) || reference.Length > 1024 || reference != reference.Trim())
            throw new ArgumentException("Invalid synthetic reference intent.");
        var minorUnits = MinorUnits(amountDue, currency);
        var utf8 = new UTF8Encoding(false, true);
        return SHA256.HashData(utf8.GetBytes($"bidlify-synthetic-payment-reference-v1\n{currency}\n{minorUnits}\n{reference}"));
    }

    internal static string MinorUnits(decimal amountDue, string currency)
    {
        if (amountDue < 0 || amountDue > 90071992547409.91m || decimal.Round(amountDue, 2) != amountDue ||
            currency is null || currency.Length != 3 || !currency.All(char.IsAsciiLetterUpper))
            throw new ArgumentException("Invalid synthetic amount or currency.");
        return (amountDue * 100m).ToString("0", CultureInfo.InvariantCulture);
    }
}

public static class SyntheticPaymentAcknowledgementIntent
{
    public static byte[] Hash(decimal amountDue, string currency)
    {
        var minorUnits = SyntheticPaymentReferenceIntent.MinorUnits(amountDue, currency);
        return SHA256.HashData(Encoding.UTF8.GetBytes($"bidlify-synthetic-supplier-acknowledgement-v1\n{currency}\n{minorUnits}\nfundsReceived:true"));
    }
}

public static class SyntheticCollectionIntent
{
    public static byte[] Hash(decimal amountDue, string currency, PaymentMethod method)
    {
        if (method is not (PaymentMethod.OnlinePaymentAndCollect or PaymentMethod.PayOnCollection))
            throw new ArgumentException("Invalid synthetic collection payment method.");
        var minorUnits = SyntheticPaymentReferenceIntent.MinorUnits(amountDue, currency);
        return SHA256.HashData(Encoding.UTF8.GetBytes($"bidlify-synthetic-collection-v1\n{currency}\n{minorUnits}\n{(int)method}\n{(int)PaymentStatus.Paid}\nPendingSecureHandoverVerification"));
    }
}

// Discovered only when the integration fixture explicitly adds this test assembly as an MVC part.
[ApiController]
[Authorize(Roles = UserRoles.Buyer)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Route("__synthetic/api/orders/{orderId:guid}/payment/reference-operations")]
public sealed class SyntheticPaymentReferenceReceiptsController(
    SyntheticPaymentReferenceReceiptStore receipts, ApplicationDbContext db) : ControllerBase
{
    [HttpGet("{operationId:guid}")]
    public async Task<IActionResult> Get(Guid orderId, Guid operationId,
        [FromHeader(Name = "Synthetic-Intent-Hash")] string? intentHash, CancellationToken cancellationToken)
    {
        var account = HttpContext.Features.Get<AuthenticatedJwtAccount>();
        if (account is null || account.UserId == Guid.Empty) return Unauthorized();
        if (orderId == Guid.Empty || operationId == Guid.Empty || intentHash is null ||
            intentHash.Length != 64 || !intentHash.All(Uri.IsHexDigit)) return BadRequest();
        if (!receipts.TryGet(operationId, out var receipt) || receipt is null ||
            receipt.BuyerUserId != account.UserId || receipt.OrderId != orderId) return NotFound();
        var order = await db.Orders.AsNoTracking().Where(row => row.Id == orderId && row.BuyerUserId == account.UserId)
            .Select(row => new { row.Total, row.Currency, row.PaymentState,
                AmountDue = row.Payment == null ? (decimal?)null : row.Payment.AmountDue,
                Method = row.Payment == null ? (PaymentMethod?)null : row.Payment.Method,
                Status = row.Payment == null ? (PaymentStatus?)null : row.Payment.Status })
            .SingleOrDefaultAsync(cancellationToken);
        if (order is null) return NotFound();
        if (order.Total != receipt.AmountDue || order.AmountDue != receipt.AmountDue || order.Currency != receipt.Currency ||
            order.PaymentState != OrderPaymentState.AwaitingPayment || order.Method != PaymentMethod.OnlinePaymentAndCollect ||
            order.Status != PaymentStatus.PendingSupplierVerification ||
            !CryptographicOperations.FixedTimeEquals(receipt.IntentHash, Convert.FromHexString(intentHash))) return Conflict();
        return Ok(new { status = "recorded-synthetic", operationId, orderId, amountDue = receipt.AmountDue,
            currency = receipt.Currency, paymentStatus = "PendingSupplierVerification" });
    }
}

// Test assembly only: a recorded acknowledgement is not verification of funds.
[ApiController]
[Authorize(Roles = UserRoles.Supplier)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Route("__synthetic/api/supplier/orders/{orderId:guid}/payment/acknowledgement-operations")]
public sealed class SyntheticPaymentAcknowledgementReceiptsController(
    SyntheticPaymentReferenceReceiptStore receipts, ApplicationDbContext db) : ControllerBase
{
    [HttpGet("{operationId:guid}")]
    public async Task<IActionResult> Get(Guid orderId, Guid operationId,
        [FromHeader(Name = "Synthetic-Intent-Hash")] string? intentHash, CancellationToken cancellationToken)
    {
        var account = HttpContext.Features.Get<AuthenticatedJwtAccount>();
        if (account is null || account.UserId == Guid.Empty) return Unauthorized();
        if (orderId == Guid.Empty || operationId == Guid.Empty || intentHash is null ||
            intentHash.Length != 64 || !intentHash.All(Uri.IsHexDigit)) return BadRequest();
        if (!receipts.TryGetAcknowledgement(operationId, out var receipt) || receipt is null ||
            receipt.SupplierUserId != account.UserId || receipt.OrderId != orderId) return NotFound();
        var order = await db.Orders.AsNoTracking().Where(row => row.Id == orderId && db.Suppliers.Any(s =>
                s.Id == row.SupplierId && s.ApplicationUserId == account.UserId && s.ApprovalStatus == SupplierApprovalStatus.Approved))
            .Select(row => new { row.Total, row.Currency, row.PaymentState, row.PaymentMethod,
                AmountDue = row.Payment == null ? (decimal?)null : row.Payment.AmountDue,
                Method = row.Payment == null ? (PaymentMethod?)null : row.Payment.Method,
                Status = row.Payment == null ? (PaymentStatus?)null : row.Payment.Status })
            .SingleOrDefaultAsync(cancellationToken);
        if (order is null) return NotFound();
        var eligible = order.Method == PaymentMethod.OnlinePaymentAndCollect && order.Status == PaymentStatus.PendingSupplierVerification ||
                       order.Method == PaymentMethod.PayOnCollection && order.Status == PaymentStatus.Unpaid;
        if (order.Total != receipt.AmountDue || order.AmountDue != receipt.AmountDue || order.Currency != receipt.Currency ||
            order.PaymentState != OrderPaymentState.AwaitingPayment || order.Method != order.PaymentMethod || !eligible ||
            !CryptographicOperations.FixedTimeEquals(receipt.IntentHash, Convert.FromHexString(intentHash))) return Conflict();
        return Ok(new { status = "recorded-synthetic", operationId, orderId, receivedAmount = receipt.AmountDue,
            currency = receipt.Currency, acknowledgement = "AcknowledgementRecorded" });
    }
}

// Test assembly only: the record does not establish a physical handover.
[ApiController]
[Authorize(Roles = UserRoles.Supplier)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Route("__synthetic/api/supplier/orders/{orderId:guid}/pickup/collection-operations")]
public sealed class SyntheticCollectionReceiptsController(
    SyntheticPaymentReferenceReceiptStore receipts, ApplicationDbContext db) : ControllerBase
{
    [HttpGet("{operationId:guid}")]
    public async Task<IActionResult> Get(Guid orderId, Guid operationId,
        [FromHeader(Name = "Synthetic-Intent-Hash")] string? intentHash, CancellationToken cancellationToken)
    {
        var account = HttpContext.Features.Get<AuthenticatedJwtAccount>();
        if (account is null || account.UserId == Guid.Empty) return Unauthorized();
        if (orderId == Guid.Empty || operationId == Guid.Empty || intentHash is null ||
            intentHash.Length != 64 || !intentHash.All(Uri.IsHexDigit)) return BadRequest();
        if (!receipts.TryGetCollection(operationId, out var receipt) || receipt is null ||
            receipt.SupplierUserId != account.UserId || receipt.OrderId != orderId) return NotFound();
        var order = await db.Orders.AsNoTracking().Where(row => row.Id == orderId && db.Suppliers.Any(s =>
                s.Id == row.SupplierId && s.ApplicationUserId == account.UserId && s.ApprovalStatus == SupplierApprovalStatus.Approved))
            .Select(row => new { row.Total, row.Currency, row.PaymentState, row.PaymentMethod,
                row.IsPickupEnrolled, row.ReadyAtUtc, row.CollectedAtUtc,
                AmountDue = row.Payment == null ? (decimal?)null : row.Payment.AmountDue,
                Method = row.Payment == null ? (PaymentMethod?)null : row.Payment.Method,
                Status = row.Payment == null ? (PaymentStatus?)null : row.Payment.Status })
            .SingleOrDefaultAsync(cancellationToken);
        if (order is null) return NotFound();
        if (order.Total != receipt.AmountDue || order.AmountDue != receipt.AmountDue || order.Currency != receipt.Currency ||
            order.PaymentState != OrderPaymentState.PaymentConfirmed || order.Method != order.PaymentMethod || order.Method != receipt.Method ||
            order.Status != PaymentStatus.Paid || !order.IsPickupEnrolled || order.ReadyAtUtc is null || order.CollectedAtUtc is not null ||
            !CryptographicOperations.FixedTimeEquals(receipt.IntentHash, Convert.FromHexString(intentHash))) return Conflict();
        return Ok(new { status = "recorded-synthetic", operationId, orderId, amountDue = receipt.AmountDue,
            currency = receipt.Currency, paymentMethod = (int)receipt.Method, paymentStatus = (int)PaymentStatus.Paid,
            confirmation = "PendingSecureHandoverVerification" });
    }
}
