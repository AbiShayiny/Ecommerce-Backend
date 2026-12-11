using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using Ecommerce_Backend.Application.DTOs.Chatbot;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Ecommerce_Backend.Domain.Constants;
using Ecommerce_Backend.Infrastructure.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Ecommerce.Backend.Supplier.IntegrationTests.Infrastructure;

// Fixture-only evidence, explicitly seeded by an isolated host; no provider or production writes.
public sealed class SyntheticAssistantReceiptStore
{
    private readonly ConcurrentDictionary<Guid, SyntheticAssistantReceipt> _items = new();

    public void Seed(Guid operationId, Guid actorId, Guid conversationId, string message, AssistantMessageSubmissionResponse result)
    {
        if (operationId == Guid.Empty || actorId == Guid.Empty || conversationId == Guid.Empty || result is null ||
            result.ConversationId != conversationId || result.BuyerMessage is null || result.AssistantMessage is null ||
            result.BuyerMessage.Content != message || result.BuyerMessage.Role != "Buyer" || result.AssistantMessage.Role != "Assistant" ||
            result.BuyerMessage.MessageId == Guid.Empty || result.AssistantMessage.MessageId == Guid.Empty ||
            !SyntheticAssistantIntent.IsValidSubmission(conversationId, message, result))
            throw new ArgumentException("Invalid synthetic assistant receipt.");
        var hash = SyntheticAssistantIntent.Hash(message);
        if (!_items.TryAdd(operationId, new(operationId, actorId, conversationId, hash, result)))
            throw new InvalidOperationException("A synthetic operation ID cannot be seeded twice.");
    }

    internal bool TryGet(Guid id, out SyntheticAssistantReceipt? receipt) => _items.TryGetValue(id, out receipt);
}

public static class SyntheticAssistantIntent
{
    public static byte[] Hash(string message)
    {
        if (string.IsNullOrWhiteSpace(message) || message.Length > 2000 || message != message.Trim())
            throw new ArgumentException("Invalid synthetic message intent.");
        return SHA256.HashData(new UTF8Encoding(false, true).GetBytes(message));
    }

    public static bool IsValidSubmission(Guid conversationId, string message, AssistantMessageSubmissionResponse result) =>
        result is not null && !string.IsNullOrEmpty(message) && result.ConversationId == conversationId &&
        result.BuyerMessage is not null && result.AssistantMessage is not null &&
        !string.IsNullOrEmpty(result.BuyerMessage.Content) && !string.IsNullOrEmpty(result.AssistantMessage.Content) &&
        result.BuyerMessage.Content == message &&
        result.BuyerMessage.Role == "Buyer" && result.AssistantMessage.Role == "Assistant" &&
        result.BuyerMessage.MessageId != Guid.Empty && result.AssistantMessage.MessageId != Guid.Empty &&
        result.BuyerMessage.MessageId != result.AssistantMessage.MessageId && result.BuyerMessage.SequenceNumber > 0 &&
        result.AssistantMessage.SequenceNumber == result.BuyerMessage.SequenceNumber + 1 &&
        result.Recommendations is not null;
}

internal sealed record SyntheticAssistantReceipt(Guid OperationId, Guid ActorId, Guid ConversationId,
    byte[] IntentHash, AssistantMessageSubmissionResponse Result);

// Discovered only in the test host; an absent fixture store leaves the endpoint disabled.
[ApiController]
[Authorize(Roles = UserRoles.Buyer)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Route("__synthetic/api/assistant/conversations/{conversationId:guid}/operations")]
public sealed class SyntheticAssistantReceiptsController(IServiceProvider services, ApplicationDbContext db) : ControllerBase
{
    [HttpGet("{operationId:guid}")]
    public async Task<IActionResult> Get(Guid conversationId, Guid operationId,
        [FromHeader(Name = "Synthetic-Intent-Hash")] string? intentHash, CancellationToken cancellationToken)
    {
        var store = services.GetService<SyntheticAssistantReceiptStore>();
        if (store is null) return NotFound();
        var account = HttpContext.Features.Get<AuthenticatedJwtAccount>();
        if (account is null || account.UserId == Guid.Empty) return Unauthorized();
        if (conversationId == Guid.Empty || operationId == Guid.Empty || intentHash is null ||
            intentHash.Length != 64 || !intentHash.All(Uri.IsHexDigit)) return BadRequest();
        if (!store.TryGet(operationId, out var receipt) || receipt is null || receipt.ActorId != account.UserId ||
            receipt.ConversationId != conversationId) return NotFound();
        var owned = await db.AssistantConversations.AsNoTracking().AnyAsync(c => c.Id == conversationId &&
            db.Buyers.Any(b => b.Id == c.BuyerId && b.ApplicationUserId == account.UserId), cancellationToken);
        if (!owned) return NotFound();
        if (!CryptographicOperations.FixedTimeEquals(receipt.IntentHash, Convert.FromHexString(intentHash))) return Conflict();
        return Ok(new { status = "committed-synthetic", operationId, conversationId, intentHash = Convert.ToHexString(receipt.IntentHash).ToLowerInvariant(), result = receipt.Result });
    }
}
