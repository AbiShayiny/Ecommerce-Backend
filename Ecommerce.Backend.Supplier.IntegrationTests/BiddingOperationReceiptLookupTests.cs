using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Ecommerce.Backend.Supplier.IntegrationTests.Infrastructure;
using Ecommerce_Backend.Domain.Constants;
using Ecommerce_Backend.Domain.Entities.Bidding;
using Ecommerce_Backend.Infrastructure.Data;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Ecommerce.Backend.Supplier.IntegrationTests;

public sealed class BiddingOperationReceiptLookupTests(SupplierIntegrationFixture fixture) : IClassFixture<SupplierIntegrationFixture>
{
    [Theory]
    [InlineData("publish")]
    [InlineData("cancel")]
    [InlineData("extend")]
    [InlineData("award")]
    [InlineData("offer-submit")]
    [InlineData("offer-revise")]
    [InlineData("offer-withdraw")]
    public async Task SyntheticReceiptIsReadForEachActionAndBoundToItsOwner(string action)
    {
        var supplierAction = action.StartsWith("offer-", StringComparison.Ordinal);
        var owner = supplierAction ? (await fixture.CreateSupplierAsync(Ecommerce_Backend.Domain.Enums.Supplier.SupplierApprovalStatus.Approved)).UserId : (await fixture.CreateUserAsync(UserRoles.Buyer)).UserId;
        var other = supplierAction ? (await fixture.CreateSupplierAsync(Ecommerce_Backend.Domain.Enums.Supplier.SupplierApprovalStatus.Approved)).UserId : (await fixture.CreateUserAsync(UserRoles.Buyer)).UserId;
        var operation = Guid.NewGuid(); var award = Guid.NewGuid(); var now = DateTimeOffset.UtcNow;
        var row = new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 };
        var hash = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes("synthetic-" + action));
        var request = new Ecommerce_Backend.Application.DTOs.Bidding.BiddingRequestResponse(long.MaxValue, null, "Synthetic", "Synthetic", null,
            BiddingRequestStatus.Open, null, null, null, null, null, now, now, null, null, row, []);
        var extension = new Ecommerce_Backend.Application.DTOs.Bidding.BiddingExtensionResponse(long.MaxValue, BiddingRequestStatus.Open,
            1, 10, now, now.AddMinutes(10), null, 1, 1, "Synthetic", now, row);
        var bid = new Ecommerce_Backend.Application.DTOs.Bidding.SupplierBidResponse(long.MaxValue, long.MaxValue, "Synthetic", null,
            BiddingRequestStatus.Open, action == "offer-withdraw" ? SupplierBidStatus.Withdrawn : SupplierBidStatus.Active,
            10, null, now, now, null, null, 1, row, []);
        var response = supplierAction ? System.Text.Json.JsonSerializer.Serialize(bid, new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web)) :
            action == "extend" ? System.Text.Json.JsonSerializer.Serialize(extension) : System.Text.Json.JsonSerializer.Serialize(request);
        await using (var scope = fixture.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            db.BiddingOperationReceipts.Add(new BiddingOperationReceipt { OperationId = operation, BuyerUserId = supplierAction ? Guid.Empty : owner,
                SupplierUserId = supplierAction ? owner : null, BiddingRequestId = long.MaxValue, Action = action,
                RequestHash = hash, AwardId = action == "award" ? award : null, ResponseJson = response, CompletedAtUtc = now });
            await db.SaveChangesAsync();
        }
        var path = $"/api/bidding/operations/{operation:D}?requestId={long.MaxValue}&action={action}";
        async Task<HttpResponseMessage> Get(Guid user, string digest)
        {
            using var message = new HttpRequestMessage(HttpMethod.Get, path);
            message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", fixture.IssueToken(user, supplierAction ? UserRoles.Supplier : UserRoles.Buyer));
            message.Headers.Add("Bidding-Intent-Hash", digest);
            return await fixture.Client.SendAsync(message);
        }
        using var good = await Get(owner, Convert.ToHexString(hash));
        Assert.Equal(HttpStatusCode.OK, good.StatusCode);
        var body = await good.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>();
        Assert.Equal(long.MaxValue.ToString(), body.GetProperty("requestId").GetString());
        Assert.Equal(action, body.GetProperty("action").GetString());
        var idProperty = action == "award" || action == "extend" ? "biddingRequestId" : "id";
        Assert.Equal(long.MaxValue.ToString(), body.GetProperty("result").GetProperty(idProperty).GetString());
        using var foreign = await Get(other, Convert.ToHexString(hash)); Assert.Equal(HttpStatusCode.NotFound, foreign.StatusCode);
        using var conflict = await Get(owner, new string('0', 64)); Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
    }
    [Fact]
    public async Task AllowedFrontendCanPreflightReceiptIntentHeader()
    {
        using var request = new HttpRequestMessage(HttpMethod.Options, $"/api/bidding/operations/{Guid.NewGuid():D}");
        request.Headers.Add("Origin", fixture.FrontendOrigin);
        request.Headers.Add("Access-Control-Request-Method", "GET");
        request.Headers.Add("Access-Control-Request-Headers", "authorization,bidding-intent-hash");
        using var response = await fixture.Client.SendAsync(request);
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Contains("Bidding-Intent-Hash", response.Headers.GetValues("Access-Control-Allow-Headers").Single(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task LookupBindsActorResourceActionAndIntentWithoutReplayingMutation()
    {
        var owner = await fixture.CreateUserAsync(UserRoles.Buyer);
        var other = await fixture.CreateUserAsync(UserRoles.Buyer);
        var supplier = await fixture.CreateSupplierAsync(Ecommerce_Backend.Domain.Enums.Supplier.SupplierApprovalStatus.Approved);
        var operation = Guid.NewGuid(); var award = Guid.NewGuid(); var hash = Enumerable.Range(0,32).Select(i => (byte)i).ToArray();
        await using (var scope = fixture.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            db.BiddingOperationReceipts.Add(new BiddingOperationReceipt { OperationId=operation, BuyerUserId=owner.UserId,
                BiddingRequestId=long.MaxValue, Action="award", RequestHash=hash, AwardId=award, CompletedAtUtc=DateTimeOffset.UtcNow });
            await db.SaveChangesAsync();
        }
        var path=$"/api/bidding/operations/{operation:D}?requestId={long.MaxValue}&action=award";
        async Task<HttpResponseMessage> Get(string? token, string url, string? intentHash = null)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get,url);
            request.Headers.Add("Bidding-Intent-Hash", intentHash ?? Convert.ToHexString(hash));
            if (token is not null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer",token);
            return await fixture.Client.SendAsync(request);
        }
        var ownerToken=fixture.IssueToken(owner.UserId,UserRoles.Buyer);
        using var good=await Get(ownerToken,path); Assert.Equal(HttpStatusCode.OK,good.StatusCode);
        var body=await good.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>();
        Assert.Equal(long.MaxValue.ToString(),body.GetProperty("requestId").GetString());
        Assert.Equal(award,body.GetProperty("result").GetProperty("awardId").GetGuid());
        using var foreign=await Get(fixture.IssueToken(other.UserId,UserRoles.Buyer),path); Assert.Equal(HttpStatusCode.NotFound,foreign.StatusCode);
        using var wrongRole=await Get(fixture.IssueToken(supplier.UserId,UserRoles.Supplier),path); Assert.Equal(HttpStatusCode.NotFound,wrongRole.StatusCode);
        using var missing=await Get(ownerToken,path.Replace(operation.ToString("D"),Guid.NewGuid().ToString("D"))); Assert.Equal(HttpStatusCode.NotFound,missing.StatusCode);
        using var target=await Get(ownerToken,path.Replace(long.MaxValue.ToString(),"1")); Assert.Equal(HttpStatusCode.NotFound,target.StatusCode);
        using var action=await Get(ownerToken,path.Replace("action=award","action=cancel")); Assert.Equal(HttpStatusCode.Conflict,action.StatusCode);
        using var digest=await Get(ownerToken,path,new string('0',64)); Assert.Equal(HttpStatusCode.Conflict,digest.StatusCode);
        using var anonymous=await Get(null,path); Assert.Equal(HttpStatusCode.Unauthorized,anonymous.StatusCode);

        var supplierOperation=Guid.NewGuid();
        var syntheticBid=new Ecommerce_Backend.Application.DTOs.Bidding.SupplierBidResponse(
            long.MaxValue, long.MaxValue, "Synthetic", null,
            Ecommerce_Backend.Domain.Entities.Bidding.BiddingRequestStatus.Open,
            Ecommerce_Backend.Domain.Entities.Bidding.SupplierBidStatus.Active, 10, null,
            DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, null, null, 1, new byte[8], []);
        await using (var scope = fixture.Services.CreateAsyncScope())
        {
            var db=scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            db.BiddingOperationReceipts.Add(new BiddingOperationReceipt { OperationId=supplierOperation, BuyerUserId=Guid.Empty,
                SupplierUserId=supplier.UserId, BiddingRequestId=long.MaxValue, Action="offer-submit", RequestHash=hash,
                ResponseJson=System.Text.Json.JsonSerializer.Serialize(syntheticBid,new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web)), CompletedAtUtc=DateTimeOffset.UtcNow });
            await db.SaveChangesAsync();
        }
        var supplierPath=$"/api/bidding/operations/{supplierOperation:D}?requestId={long.MaxValue}&action=offer-submit";
        using var supplierResult=await Get(fixture.IssueToken(supplier.UserId,UserRoles.Supplier),supplierPath);
        Assert.Equal(HttpStatusCode.OK,supplierResult.StatusCode);
        var supplierBody=await supplierResult.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>();
        Assert.Equal(long.MaxValue.ToString(),supplierBody.GetProperty("result").GetProperty("id").GetString());
        using var buyerCannotReadSupplier=await Get(ownerToken,supplierPath);
        Assert.Equal(HttpStatusCode.NotFound,buyerCannotReadSupplier.StatusCode);
    }
}
