using System.Security.Cryptography;
using System.Text.Json;
using Ecommerce_Backend.Application.DTOs.Bidding;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Ecommerce_Backend.Domain.Constants;
using Ecommerce_Backend.Infrastructure.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Ecommerce_Backend.Controllers.Bidding;

[ApiController]
[Authorize(Roles = UserRoles.Buyer + "," + UserRoles.Supplier)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Route("api/bidding/operations")]
public sealed class BiddingOperationReceiptsController(ApplicationDbContext db) : ControllerBase
{
    [HttpGet("{operationId:guid}")]
    public async Task<IActionResult> Get(Guid operationId, [FromQuery] long requestId,
        [FromQuery] string action, [FromHeader(Name = "Bidding-Intent-Hash")] string intentHash, CancellationToken ct)
    {
        var account = HttpContext.Features.Get<AuthenticatedJwtAccount>();
        if (account is null || account.UserId == Guid.Empty) return Unauthorized();
        if (operationId == Guid.Empty || requestId <= 0 || string.IsNullOrWhiteSpace(action) ||
            intentHash is null || intentHash.Length != 64 || !intentHash.All(Uri.IsHexDigit)) return BadRequest();
        var buyer = User.IsInRole(UserRoles.Buyer);
        var supplier = User.IsInRole(UserRoles.Supplier);
        var receipt = await db.BiddingOperationReceipts.AsNoTracking().SingleOrDefaultAsync(r =>
            r.OperationId == operationId && r.BiddingRequestId == requestId &&
            ((buyer && r.SupplierUserId == null && r.BuyerUserId == account.UserId) ||
             (supplier && r.SupplierUserId == account.UserId)), ct);
        if (receipt is null) return NotFound();
        if (!string.Equals(receipt.Action, action, StringComparison.Ordinal) ||
            !CryptographicOperations.FixedTimeEquals(receipt.RequestHash, Convert.FromHexString(intentHash)))
            return Conflict(new ProblemDetails { Title = "The operation does not match the requested intent." });
        try
        {
            object? result = receipt.Action switch
            {
                "publish" or "cancel" when receipt.ResponseJson is not null =>
                    BiddingRequestDetailV2.From(JsonSerializer.Deserialize<BiddingRequestResponse>(receipt.ResponseJson)!),
                "extend" when receipt.ResponseJson is not null =>
                    BiddingExtensionResponseV2.From(JsonSerializer.Deserialize<BiddingExtensionResponse>(receipt.ResponseJson)!),
                "offer-submit" or "offer-revise" or "offer-withdraw" when receipt.ResponseJson is not null =>
                    SupplierBidResponseV2.From(JsonSerializer.Deserialize<SupplierBidResponse>(receipt.ResponseJson, new JsonSerializerOptions(JsonSerializerDefaults.Web))!),
                "award" when receipt.AwardId.HasValue => new { awardId = receipt.AwardId.Value, biddingRequestId = requestId.ToString(System.Globalization.CultureInfo.InvariantCulture) },
                _ => null
            };
            return result is null ? Conflict() : Ok(new { status = "committed", operationId, requestId = requestId.ToString(System.Globalization.CultureInfo.InvariantCulture), action = receipt.Action, result });
        }
        catch (Exception e) when (e is JsonException or ArgumentNullException or NullReferenceException)
        {
            return Conflict(new ProblemDetails { Title = "The saved operation could not be verified." });
        }
    }
}
