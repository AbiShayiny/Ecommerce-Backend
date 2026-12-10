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
