using System.Data;
using System.Security.Cryptography;
using System.Text.Json;
using Ecommerce_Backend.Application.DTOs.Chatbot;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Ecommerce_Backend.Domain.Constants;
using Ecommerce_Backend.Domain.Enums.Order;
using Ecommerce_Backend.Domain.Enums.Payment;
using Ecommerce_Backend.Domain.Enums.Supplier;
using Ecommerce_Backend.Infrastructure.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Data.SqlClient;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Ecommerce.Backend.Supplier.IntegrationTests.Infrastructure;

// This context is registered only by an explicitly enabled, verified isolated integration fixture.
// It is not part of the production EF model and never creates or migrates a database.
public sealed class SyntheticRecoveryDbContext(DbContextOptions<SyntheticRecoveryDbContext> options) : DbContext(options)
{
    public DbSet<SyntheticRecoveryEvidence> Evidence => Set<SyntheticRecoveryEvidence>();
    public DbSet<SyntheticRecoveryReceipt> Receipts => Set<SyntheticRecoveryReceipt>();
    protected override void OnModelCreating(ModelBuilder model)
    {
        model.Entity<SyntheticRecoveryEvidence>(b => {
            b.ToTable("Evidence", "SyntheticRecovery"); b.HasKey(x => x.OperationId);
            b.Property(x => x.Action).HasMaxLength(64).IsRequired(); b.Property(x => x.IntentHash).HasMaxLength(32).IsFixedLength().IsRequired();
            b.Property(x => x.Currency).HasMaxLength(3).IsFixedLength().IsUnicode(false).IsRequired(); b.Property(x => x.Amount).HasPrecision(18, 2);
            b.HasIndex(x => new { x.ActorId, x.ResourceId, x.Action }).IsUnique();
        });
        model.Entity<SyntheticRecoveryReceipt>(b => {
            b.ToTable("Receipts", "SyntheticRecovery"); b.HasKey(x => x.OperationId);
            b.Property(x => x.Outcome).HasMaxLength(64).IsRequired();
            b.Property(x => x.ResultJson).HasColumnType("nvarchar(max)");
            b.HasOne<SyntheticRecoveryEvidence>().WithOne().HasForeignKey<SyntheticRecoveryReceipt>(x => x.OperationId).OnDelete(DeleteBehavior.Restrict);
        });
    }

    // The schema belongs only to the disposable, explicitly enabled integration database.
    // It is provisioned directly so the production migration history and model remain unchanged.
    public static async Task EnsureFixtureSchemaAsync(string connectionString, CancellationToken cancellationToken = default)
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            IF SCHEMA_ID(N'SyntheticRecovery') IS NULL
                EXEC(N'CREATE SCHEMA [SyntheticRecovery]');

            IF OBJECT_ID(N'[SyntheticRecovery].[Evidence]', N'U') IS NULL
            BEGIN
                CREATE TABLE [SyntheticRecovery].[Evidence]
                (
                    [OperationId] uniqueidentifier NOT NULL CONSTRAINT [PK_SyntheticRecovery_Evidence] PRIMARY KEY,
                    [ActorId] uniqueidentifier NOT NULL,
                    [ResourceId] uniqueidentifier NOT NULL,
                    [Action] nvarchar(64) NOT NULL,
                    [IntentHash] binary(32) NOT NULL,
                    [Amount] decimal(18,2) NOT NULL,
                    [Currency] char(3) NOT NULL
                );
            END;

            IF OBJECT_ID(N'[SyntheticRecovery].[Receipts]', N'U') IS NULL
            BEGIN
                CREATE TABLE [SyntheticRecovery].[Receipts]
                (
                    [OperationId] uniqueidentifier NOT NULL CONSTRAINT [PK_SyntheticRecovery_Receipts] PRIMARY KEY,
                    [Outcome] nvarchar(64) NOT NULL,
                    [RecordedAtUtc] datetime2 NOT NULL,
                    [ResultJson] nvarchar(max) NULL,
                    CONSTRAINT [FK_SyntheticRecovery_Receipts_Evidence]
                        FOREIGN KEY ([OperationId]) REFERENCES [SyntheticRecovery].[Evidence] ([OperationId])
                );
            END;

            IF COL_LENGTH(N'[SyntheticRecovery].[Receipts]', N'ResultJson') IS NULL
                ALTER TABLE [SyntheticRecovery].[Receipts] ADD [ResultJson] nvarchar(max) NULL;

            IF NOT EXISTS
            (
                SELECT 1 FROM sys.indexes
                WHERE object_id = OBJECT_ID(N'[SyntheticRecovery].[Evidence]')
                  AND name = N'UX_SyntheticRecovery_Evidence_ActorResourceAction'
            )
                CREATE UNIQUE INDEX [UX_SyntheticRecovery_Evidence_ActorResourceAction]
                    ON [SyntheticRecovery].[Evidence] ([ActorId], [ResourceId], [Action]);
            """;
        await command.ExecuteNonQueryAsync(cancellationToken);
    }
}

internal enum SyntheticRecoveryRecordResult
{
    Created,
    AlreadyRecorded,
    NotFound,
    Conflict,
    Duplicate
}

// Shared fixture-only writer for API 09 and the later synthetic recovery fixtures.
// Evidence and receipt are committed in one serializable transaction.
internal sealed class SyntheticRecoveryReceiptPersistence(SyntheticRecoveryDbContext db)
{
    public async Task<SyntheticRecoveryRecordResult> RecordAsync(
        Guid operationId, Guid actorId, Guid resourceId, string action, byte[] intentHash,
        decimal amount, string currency, string outcome, CancellationToken cancellationToken,
        string? resultJson = null)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
        var existing = await db.Evidence.SingleOrDefaultAsync(x => x.OperationId == operationId, cancellationToken);
        if (existing is not null)
        {
            if (existing.ActorId != actorId || existing.ResourceId != resourceId || existing.Action != action)
                return SyntheticRecoveryRecordResult.NotFound;
            if (existing.Amount != amount || existing.Currency != currency ||
                !CryptographicOperations.FixedTimeEquals(existing.IntentHash, intentHash))
                return SyntheticRecoveryRecordResult.Conflict;
            var receipt = await db.Receipts.SingleOrDefaultAsync(x => x.OperationId == operationId && x.Outcome == outcome, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return receipt is not null && (resultJson is null || receipt.ResultJson == resultJson)
                ? SyntheticRecoveryRecordResult.AlreadyRecorded
                : SyntheticRecoveryRecordResult.Conflict;
        }

        if (await db.Evidence.AnyAsync(x => x.ActorId == actorId && x.ResourceId == resourceId && x.Action == action, cancellationToken))
            return SyntheticRecoveryRecordResult.Duplicate;

        db.Evidence.Add(new SyntheticRecoveryEvidence
        {
            OperationId = operationId, ActorId = actorId, ResourceId = resourceId, Action = action,
            IntentHash = intentHash.ToArray(), Amount = amount, Currency = currency
        });
        db.Receipts.Add(new SyntheticRecoveryReceipt
        {
            OperationId = operationId, Outcome = outcome, RecordedAtUtc = DateTime.UtcNow, ResultJson = resultJson
        });
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return SyntheticRecoveryRecordResult.Created;
        }
        catch (DbUpdateException)
        {
            // The unique operation and actor/resource/action keys make a concurrent duplicate safe.
            return SyntheticRecoveryRecordResult.Duplicate;
        }
    }
}

// These generic fields can represent later synthetic actions without adding another receipt table.
public sealed class SyntheticRecoveryEvidence
{
    public Guid OperationId { get; set; }
    public Guid ActorId { get; set; }
    public Guid ResourceId { get; set; }
    public string Action { get; set; } = string.Empty;
    public byte[] IntentHash { get; set; } = [];
    public decimal Amount { get; set; }
    public string Currency { get; set; } = string.Empty;
}
public sealed class SyntheticRecoveryReceipt
{
    public Guid OperationId { get; set; }
    public string Outcome { get; set; } = string.Empty;
    public DateTime RecordedAtUtc { get; set; }
    public string? ResultJson { get; set; }
}

public sealed record SyntheticReferenceOperationRequest(string Reference, decimal AmountDue, string Currency);
public sealed record SyntheticAcknowledgementOperationRequest(decimal ReceivedAmount, string Currency);
public sealed record SyntheticCollectionOperationRequest(decimal AmountDue, string Currency, PaymentMethod PaymentMethod);
public sealed record SyntheticAssistantOperationRequest(string Message, AssistantMessageSubmissionResponse Result);

// Fixture-only endpoint: creates synthetic evidence, never writes an Order or Payment.
[ApiController]
[Authorize(Roles = UserRoles.Buyer)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Route("__synthetic/api/orders/{orderId:guid}/payment/durable-reference-operations")]
public sealed class SyntheticDurablePaymentReferenceController(IServiceProvider services, ApplicationDbContext orders) : ControllerBase
{
    private const string ActionName = "payment-reference";
    private const string Outcome = "reference-recorded-synthetic";

    [HttpPut("{operationId:guid}")]
    public async Task<IActionResult> Record(Guid orderId, Guid operationId, [FromBody] SyntheticReferenceOperationRequest request, CancellationToken cancellationToken)
    {
        var store = services.GetService<SyntheticRecoveryDbContext>();
        if (store is null) return NotFound();
        var account = HttpContext.Features.Get<AuthenticatedJwtAccount>();
        if (account is null || account.UserId == Guid.Empty) return Unauthorized();
        if (orderId == Guid.Empty || operationId == Guid.Empty || request is null ||
            request.Reference is null || !request.Reference.StartsWith("synthetic-", StringComparison.Ordinal)) return BadRequest();
        byte[] hash;
        try { hash = SyntheticPaymentReferenceIntent.Hash(request.Reference, request.AmountDue, request.Currency); }
        catch (ArgumentException) { return BadRequest(); }
        if (!await IsOwnedEligible(orderId, account.UserId, request.AmountDue, request.Currency, cancellationToken)) return NotFound();

        var result = await new SyntheticRecoveryReceiptPersistence(store).RecordAsync(
            operationId, account.UserId, orderId, ActionName, hash, request.AmountDue, request.Currency, Outcome, cancellationToken);
        return result switch
        {
            SyntheticRecoveryRecordResult.Created or SyntheticRecoveryRecordResult.AlreadyRecorded => NoContent(),
            SyntheticRecoveryRecordResult.NotFound => NotFound(),
            SyntheticRecoveryRecordResult.Conflict or SyntheticRecoveryRecordResult.Duplicate => Conflict(),
            _ => Conflict()
        };
    }

    [HttpGet("{operationId:guid}")]
    public async Task<IActionResult> Get(Guid orderId, Guid operationId,
        [FromHeader(Name = "Synthetic-Intent-Hash")] string? intentHash, CancellationToken cancellationToken)
    {
        var store = services.GetService<SyntheticRecoveryDbContext>();
        if (store is null) return NotFound();
        var account = HttpContext.Features.Get<AuthenticatedJwtAccount>();
        if (account is null || account.UserId == Guid.Empty) return Unauthorized();
        if (orderId == Guid.Empty || operationId == Guid.Empty || intentHash is null || intentHash.Length != 64 || !intentHash.All(Uri.IsHexDigit)) return BadRequest();
        var evidence = await store.Evidence.AsNoTracking().SingleOrDefaultAsync(x => x.OperationId == operationId, cancellationToken);
        if (evidence is null || evidence.ActorId != account.UserId || evidence.ResourceId != orderId || evidence.Action != ActionName) return NotFound();
        if (!await IsOwnedEligible(orderId, account.UserId, evidence.Amount, evidence.Currency, cancellationToken)) return NotFound();
        if (!CryptographicOperations.FixedTimeEquals(evidence.IntentHash, Convert.FromHexString(intentHash))) return Conflict();
        var receipt = await store.Receipts.AsNoTracking().SingleOrDefaultAsync(x => x.OperationId == operationId, cancellationToken);
        if (receipt is null || receipt.Outcome != Outcome) return Conflict();
        return Ok(new { status = "durable-recorded-synthetic", operationId, orderId, amountDue = evidence.Amount,
            currency = evidence.Currency, paymentStatus = "PendingSupplierVerification" });
    }

    private Task<bool> IsOwnedEligible(Guid orderId, Guid actorId, decimal amount, string currency, CancellationToken ct) =>
        orders.Orders.AsNoTracking().AnyAsync(x => x.Id == orderId && x.BuyerUserId == actorId && x.Total == amount &&
            x.Currency == currency && x.PaymentState == OrderPaymentState.AwaitingPayment && x.Payment != null &&
            x.Payment.AmountDue == amount && x.Payment.Method == PaymentMethod.OnlinePaymentAndCollect &&
            (x.Payment.Status == PaymentStatus.Unpaid || x.Payment.Status == PaymentStatus.PendingSupplierVerification), ct);
}

// Fixture-only endpoint: records supplier acknowledgement evidence and never writes an Order or Payment.
[ApiController]
[Authorize(Roles = UserRoles.Supplier)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Route("__synthetic/api/supplier/orders/{orderId:guid}/payment/durable-acknowledgement-operations")]
public sealed class SyntheticDurablePaymentAcknowledgementController(IServiceProvider services, ApplicationDbContext orders) : ControllerBase
{
    private const string ActionName = "supplier-payment-acknowledgement";
    private const string Outcome = "acknowledgement-recorded-synthetic";

    [HttpPut("{operationId:guid}")]
    public async Task<IActionResult> Record(Guid orderId, Guid operationId,
        [FromBody] SyntheticAcknowledgementOperationRequest request, CancellationToken cancellationToken)
    {
        var store = services.GetService<SyntheticRecoveryDbContext>();
        if (store is null) return NotFound();
        var account = HttpContext.Features.Get<AuthenticatedJwtAccount>();
        if (account is null || account.UserId == Guid.Empty) return Unauthorized();
        if (orderId == Guid.Empty || operationId == Guid.Empty || request is null) return BadRequest();

        byte[] hash;
        try { hash = SyntheticPaymentAcknowledgementIntent.Hash(request.ReceivedAmount, request.Currency); }
        catch (ArgumentException) { return BadRequest(); }
        if (!await IsOwnedEligible(orderId, account.UserId, request.ReceivedAmount, request.Currency, cancellationToken))
            return NotFound();

        var result = await new SyntheticRecoveryReceiptPersistence(store).RecordAsync(
            operationId, account.UserId, orderId, ActionName, hash, request.ReceivedAmount, request.Currency,
            Outcome, cancellationToken);
        return result switch
        {
            SyntheticRecoveryRecordResult.Created or SyntheticRecoveryRecordResult.AlreadyRecorded => NoContent(),
            SyntheticRecoveryRecordResult.NotFound => NotFound(),
            SyntheticRecoveryRecordResult.Conflict or SyntheticRecoveryRecordResult.Duplicate => Conflict(),
            _ => Conflict()
        };
    }

    [HttpGet("{operationId:guid}")]
    public async Task<IActionResult> Get(Guid orderId, Guid operationId,
        [FromHeader(Name = "Synthetic-Intent-Hash")] string? intentHash, CancellationToken cancellationToken)
    {
        var store = services.GetService<SyntheticRecoveryDbContext>();
        if (store is null) return NotFound();
        var account = HttpContext.Features.Get<AuthenticatedJwtAccount>();
        if (account is null || account.UserId == Guid.Empty) return Unauthorized();
        if (orderId == Guid.Empty || operationId == Guid.Empty || intentHash is null ||
            intentHash.Length != 64 || !intentHash.All(Uri.IsHexDigit)) return BadRequest();

        var evidence = await store.Evidence.AsNoTracking().SingleOrDefaultAsync(
            x => x.OperationId == operationId, cancellationToken);
        if (evidence is null || evidence.ActorId != account.UserId || evidence.ResourceId != orderId ||
            evidence.Action != ActionName) return NotFound();
        if (!await IsOwnedEligible(orderId, account.UserId, evidence.Amount, evidence.Currency, cancellationToken))
            return NotFound();
        if (!CryptographicOperations.FixedTimeEquals(evidence.IntentHash, Convert.FromHexString(intentHash)))
            return Conflict();

        var receipt = await store.Receipts.AsNoTracking().SingleOrDefaultAsync(
            x => x.OperationId == operationId, cancellationToken);
        if (receipt is null || receipt.Outcome != Outcome) return Conflict();
        return Ok(new
        {
            status = "durable-recorded-synthetic",
            operationId,
            orderId,
            receivedAmount = evidence.Amount,
            currency = evidence.Currency,
            acknowledgement = "AcknowledgementRecorded"
        });
    }

    private Task<bool> IsOwnedEligible(Guid orderId, Guid supplierUserId, decimal amount, string currency,
        CancellationToken cancellationToken) =>
        orders.Orders.AsNoTracking().AnyAsync(x =>
            x.Id == orderId && x.Total == amount && x.Currency == currency &&
            x.PaymentState == OrderPaymentState.AwaitingPayment && x.Payment != null &&
            x.Payment.AmountDue == amount && x.PaymentMethod == x.Payment.Method &&
            orders.Suppliers.Any(s => s.Id == x.SupplierId && s.ApplicationUserId == supplierUserId &&
                s.ApprovalStatus == SupplierApprovalStatus.Approved) &&
            ((x.Payment.Method == PaymentMethod.OnlinePaymentAndCollect &&
                x.Payment.Status == PaymentStatus.PendingSupplierVerification) ||
             (x.Payment.Method == PaymentMethod.PayOnCollection &&
                x.Payment.Status == PaymentStatus.Unpaid)), cancellationToken);
}

// Fixture-only endpoint: records synthetic collection evidence and never marks an order collected.
[ApiController]
[Authorize(Roles = UserRoles.Supplier)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Route("__synthetic/api/supplier/orders/{orderId:guid}/pickup/durable-collection-operations")]
public sealed class SyntheticDurableCollectionController(IServiceProvider services, ApplicationDbContext orders) : ControllerBase
{
    private const string ActionName = "supplier-collection-confirmation";
    private const string Outcome = "collection-recorded-synthetic";

    [HttpPut("{operationId:guid}")]
    public async Task<IActionResult> Record(Guid orderId, Guid operationId,
        [FromBody] SyntheticCollectionOperationRequest request, CancellationToken cancellationToken)
    {
        var store = services.GetService<SyntheticRecoveryDbContext>();
        if (store is null) return NotFound();
        var account = HttpContext.Features.Get<AuthenticatedJwtAccount>();
        if (account is null || account.UserId == Guid.Empty) return Unauthorized();
        if (orderId == Guid.Empty || operationId == Guid.Empty || request is null) return BadRequest();

        byte[] hash;
        try { hash = SyntheticCollectionIntent.Hash(request.AmountDue, request.Currency, request.PaymentMethod); }
        catch (ArgumentException) { return BadRequest(); }
        if (!await IsOwnedReadyAndUncollected(orderId, account.UserId, request.AmountDue, request.Currency,
                request.PaymentMethod, cancellationToken)) return NotFound();

        var result = await new SyntheticRecoveryReceiptPersistence(store).RecordAsync(
            operationId, account.UserId, orderId, ActionName, hash, request.AmountDue, request.Currency,
            Outcome, cancellationToken);
        return result switch
        {
            SyntheticRecoveryRecordResult.Created or SyntheticRecoveryRecordResult.AlreadyRecorded => NoContent(),
            SyntheticRecoveryRecordResult.NotFound => NotFound(),
            SyntheticRecoveryRecordResult.Conflict or SyntheticRecoveryRecordResult.Duplicate => Conflict(),
            _ => Conflict()
        };
    }

    [HttpGet("{operationId:guid}")]
    public async Task<IActionResult> Get(Guid orderId, Guid operationId,
        [FromHeader(Name = "Synthetic-Intent-Hash")] string? intentHash, CancellationToken cancellationToken)
    {
        var store = services.GetService<SyntheticRecoveryDbContext>();
        if (store is null) return NotFound();
        var account = HttpContext.Features.Get<AuthenticatedJwtAccount>();
        if (account is null || account.UserId == Guid.Empty) return Unauthorized();
        if (orderId == Guid.Empty || operationId == Guid.Empty || intentHash is null ||
            intentHash.Length != 64 || !intentHash.All(Uri.IsHexDigit)) return BadRequest();

        var evidence = await store.Evidence.AsNoTracking().SingleOrDefaultAsync(
            x => x.OperationId == operationId, cancellationToken);
        if (evidence is null || evidence.ActorId != account.UserId || evidence.ResourceId != orderId ||
            evidence.Action != ActionName) return NotFound();
        if (!await IsOwnedReadyAndUncollected(orderId, account.UserId, evidence.Amount, evidence.Currency,
                null, cancellationToken)) return NotFound();
        var paymentMethod = await orders.Orders.AsNoTracking()
            .Where(x => x.Id == orderId)
            .Select(x => x.Payment == null ? (PaymentMethod?)null : x.Payment.Method)
            .SingleOrDefaultAsync(cancellationToken);
        if (paymentMethod is null) return Conflict();
        byte[] expectedHash;
        try { expectedHash = SyntheticCollectionIntent.Hash(evidence.Amount, evidence.Currency, paymentMethod.Value); }
        catch (ArgumentException) { return Conflict(); }
        if (!CryptographicOperations.FixedTimeEquals(evidence.IntentHash, expectedHash) ||
            !CryptographicOperations.FixedTimeEquals(expectedHash, Convert.FromHexString(intentHash)))
            return Conflict();

        var receipt = await store.Receipts.AsNoTracking().SingleOrDefaultAsync(
            x => x.OperationId == operationId, cancellationToken);
        if (receipt is null || receipt.Outcome != Outcome) return Conflict();

        return Ok(new
        {
            status = "durable-recorded-synthetic",
            operationId,
            orderId,
            amountDue = evidence.Amount,
            currency = evidence.Currency,
            paymentMethod = (int)paymentMethod.Value,
            paymentStatus = (int)PaymentStatus.Paid,
            confirmation = "PendingSecureHandoverVerification"
        });
    }

    private Task<bool> IsOwnedReadyAndUncollected(Guid orderId, Guid supplierUserId, decimal amount,
        string currency, PaymentMethod? requestedMethod, CancellationToken cancellationToken) =>
        orders.Orders.AsNoTracking().AnyAsync(x =>
            x.Id == orderId && x.Total == amount && x.Currency == currency &&
            x.PaymentState == OrderPaymentState.PaymentConfirmed && x.Payment != null &&
            x.Payment.AmountDue == amount && x.PaymentMethod == x.Payment.Method &&
            (requestedMethod == null || x.Payment.Method == requestedMethod) &&
            x.Payment.Status == PaymentStatus.Paid && x.IsPickupEnrolled && x.ReadyAtUtc != null &&
            x.CollectedAtUtc == null &&
            orders.Suppliers.Any(s => s.Id == x.SupplierId && s.ApplicationUserId == supplierUserId &&
                s.ApprovalStatus == SupplierApprovalStatus.Approved), cancellationToken);
}

// Fixture-only endpoint: stores synthetic Assistant evidence and never invokes an AI provider.
[ApiController]
[Authorize(Roles = UserRoles.Buyer)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Route("__synthetic/api/assistant/conversations/{conversationId:guid}/durable-operations")]
public sealed class SyntheticDurableAssistantController(IServiceProvider services, ApplicationDbContext db) : ControllerBase
{
    private const string ActionName = "assistant-message";
    private const string Outcome = "assistant-message-committed-synthetic";
    private const decimal SyntheticAmount = 0m;
    private const string SyntheticCurrency = "SYN";
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    [HttpPut("{operationId:guid}")]
    public async Task<IActionResult> Record(Guid conversationId, Guid operationId,
        [FromBody] SyntheticAssistantOperationRequest request, CancellationToken cancellationToken)
    {
        var store = services.GetService<SyntheticRecoveryDbContext>();
        if (store is null) return NotFound();
        var account = HttpContext.Features.Get<AuthenticatedJwtAccount>();
        if (account is null || account.UserId == Guid.Empty) return Unauthorized();
        if (conversationId == Guid.Empty || operationId == Guid.Empty || request is null ||
            string.IsNullOrEmpty(request.Message) ||
            !request.Message.StartsWith("synthetic:", StringComparison.Ordinal) ||
            !SyntheticAssistantIntent.IsValidSubmission(conversationId, request.Message, request.Result) ||
            request.Result.AssistantMessage.Content is null ||
            !request.Result.AssistantMessage.Content.StartsWith("synthetic:", StringComparison.Ordinal)) return BadRequest();
        if (!await IsOwnedConversation(conversationId, account.UserId, cancellationToken)) return NotFound();

        byte[] hash;
        try { hash = SyntheticAssistantIntent.Hash(request.Message); }
        catch (ArgumentException) { return BadRequest(); }
        var resultJson = JsonSerializer.Serialize(request.Result, JsonOptions);
        if (resultJson.Length > 1_000_000) return BadRequest();

        var result = await new SyntheticRecoveryReceiptPersistence(store).RecordAsync(
            operationId, account.UserId, conversationId, ActionName, hash, SyntheticAmount, SyntheticCurrency,
            Outcome, cancellationToken, resultJson);
        return result switch
        {
            SyntheticRecoveryRecordResult.Created or SyntheticRecoveryRecordResult.AlreadyRecorded => NoContent(),
            SyntheticRecoveryRecordResult.NotFound => NotFound(),
            SyntheticRecoveryRecordResult.Conflict or SyntheticRecoveryRecordResult.Duplicate => Conflict(),
            _ => Conflict()
        };
    }

    [HttpGet("{operationId:guid}")]
    public async Task<IActionResult> Get(Guid conversationId, Guid operationId,
        [FromHeader(Name = "Synthetic-Intent-Hash")] string? intentHash, CancellationToken cancellationToken)
    {
        var store = services.GetService<SyntheticRecoveryDbContext>();
        if (store is null) return NotFound();
        var account = HttpContext.Features.Get<AuthenticatedJwtAccount>();
        if (account is null || account.UserId == Guid.Empty) return Unauthorized();
        if (conversationId == Guid.Empty || operationId == Guid.Empty || intentHash is null ||
            intentHash.Length != 64 || !intentHash.All(Uri.IsHexDigit)) return BadRequest();
        if (!await IsOwnedConversation(conversationId, account.UserId, cancellationToken)) return NotFound();

        var evidence = await store.Evidence.AsNoTracking().SingleOrDefaultAsync(
            x => x.OperationId == operationId, cancellationToken);
        if (evidence is null || evidence.ActorId != account.UserId || evidence.ResourceId != conversationId ||
            evidence.Action != ActionName || evidence.Amount != SyntheticAmount || evidence.Currency != SyntheticCurrency)
            return NotFound();
        if (!CryptographicOperations.FixedTimeEquals(evidence.IntentHash, Convert.FromHexString(intentHash)))
            return Conflict();

        var receipt = await store.Receipts.AsNoTracking().SingleOrDefaultAsync(
            x => x.OperationId == operationId, cancellationToken);
        if (receipt is null || receipt.Outcome != Outcome || string.IsNullOrEmpty(receipt.ResultJson)) return Conflict();

        AssistantMessageSubmissionResponse? result;
        try { result = JsonSerializer.Deserialize<AssistantMessageSubmissionResponse>(receipt.ResultJson, JsonOptions); }
        catch (JsonException) { return Conflict(); }
        if (result is null || !SyntheticAssistantIntent.IsValidSubmission(conversationId,
                result.BuyerMessage.Content, result) ||
            !result.BuyerMessage.Content.StartsWith("synthetic:", StringComparison.Ordinal) ||
            !result.AssistantMessage.Content.StartsWith("synthetic:", StringComparison.Ordinal) ||
            !CryptographicOperations.FixedTimeEquals(evidence.IntentHash,
                SyntheticAssistantIntent.Hash(result.BuyerMessage.Content))) return Conflict();

        return Ok(new
        {
            status = "durable-committed-synthetic",
            operationId,
            conversationId,
            intentHash = Convert.ToHexString(evidence.IntentHash).ToLowerInvariant(),
            result
        });
    }

    private Task<bool> IsOwnedConversation(Guid conversationId, Guid buyerUserId, CancellationToken cancellationToken) =>
        db.AssistantConversations.AsNoTracking().AnyAsync(c => c.Id == conversationId &&
            db.Buyers.Any(b => b.Id == c.BuyerId && b.ApplicationUserId == buyerUserId), cancellationToken);
}
