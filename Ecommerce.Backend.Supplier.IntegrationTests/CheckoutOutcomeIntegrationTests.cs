using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Ecommerce.Backend.Supplier.IntegrationTests.Infrastructure;
using Ecommerce_Backend.Domain.Constants;
using Ecommerce_Backend.Domain.Enums.Supplier;
using Ecommerce_Backend.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Ecommerce.Backend.Supplier.IntegrationTests;

public sealed class CheckoutOutcomeIntegrationTests(SupplierIntegrationFixture fixture) : IClassFixture<SupplierIntegrationFixture>
{
    [Fact]
    public async Task CommittedOrdersAreBuyerScopedAndMissingKeysStayUnresolved()
    {
        var buyer=await fixture.CreateUserAsync(UserRoles.Buyer);
        var other=await fixture.CreateUserAsync(UserRoles.Buyer);
        var first=await fixture.CreateSupplierAsync(SupplierApprovalStatus.Approved);
        var second=await fixture.CreateSupplierAsync(SupplierApprovalStatus.Approved);
        var key=Guid.NewGuid();
        await using(var scope=fixture.Services.CreateAsyncScope())
        {
            var db=scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            foreach(var supplier in new[]{first.SupplierId,second.SupplierId})
            {
                var id=Guid.NewGuid();
                await db.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO dbo.Orders (Id,BuyerUserId,SupplierId,Total,Currency,PaymentMethod,PaymentState,CheckoutKey,IsPickupEnrolled) VALUES ({id},{buyer.UserId},{supplier},{10m},{"LKR"},{2},{0},{key},{true})");
            }
            // An order without a checkout key, as used by other order origins, must not contaminate the result.
            var unrelated=Guid.NewGuid();
            await db.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO dbo.Orders (Id,BuyerUserId,SupplierId,Total,Currency,PaymentMethod,PaymentState,CheckoutKey,IsPickupEnrolled) VALUES ({unrelated},{buyer.UserId},{first.SupplierId},{90m},{"LKR"},{2},{0},{(Guid?)null},{true})");
        }
        using var own=await GetAsync(fixture.IssueToken(buyer.UserId,UserRoles.Buyer),key.ToString("D"));
        Assert.Equal(HttpStatusCode.OK,own.StatusCode);
        using var json=JsonDocument.Parse(await own.Content.ReadAsStringAsync());
        Assert.Equal("committed",json.RootElement.GetProperty("status").GetString());
        Assert.Equal(2,json.RootElement.GetProperty("checkout").GetProperty("orders").GetArrayLength());
        Assert.Equal(20m,json.RootElement.GetProperty("checkout").GetProperty("total").GetDecimal());
        using var wrong=await GetAsync(fixture.IssueToken(other.UserId,UserRoles.Buyer),key.ToString("D"));
        using var wrongJson=JsonDocument.Parse(await wrong.Content.ReadAsStringAsync());
        Assert.Equal("unresolved",wrongJson.RootElement.GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.Null,wrongJson.RootElement.GetProperty("checkout").ValueKind);
        using var missing=await GetAsync(fixture.IssueToken(buyer.UserId,UserRoles.Buyer),Guid.NewGuid().ToString("D"));
        using var missingJson=JsonDocument.Parse(await missing.Content.ReadAsStringAsync());
        Assert.Equal("unresolved",missingJson.RootElement.GetProperty("status").GetString());
    }

    [Fact]
    public async Task LookupNeverReportsUncommittedOrdersAndCanRecoverAfterCommit()
    {
        var buyer=await fixture.CreateUserAsync(UserRoles.Buyer);
        var supplier=await fixture.CreateSupplierAsync(SupplierApprovalStatus.Approved);
        var key=Guid.NewGuid(); var token=fixture.IssueToken(buyer.UserId,UserRoles.Buyer);
        await using var scope=fixture.Services.CreateAsyncScope();
        var db=scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        await using var tx=await db.Database.BeginTransactionAsync();
        var id=Guid.NewGuid();
        await db.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO dbo.Orders (Id,BuyerUserId,SupplierId,Total,Currency,PaymentMethod,PaymentState,CheckoutKey,IsPickupEnrolled) VALUES ({id},{buyer.UserId},{supplier.SupplierId},{10m},{"LKR"},{2},{0},{key},{true})");
        var pending=GetAsync(token,key.ToString("D"));
        if(await Task.WhenAny(pending,Task.Delay(300))==pending)
        {
            using var before=await pending;
            using var beforeJson=JsonDocument.Parse(await before.Content.ReadAsStringAsync());
            Assert.Equal("unresolved",beforeJson.RootElement.GetProperty("status").GetString());
        }
        await tx.CommitAsync();
        if(!pending.IsCompleted) { using var completed=await pending; Assert.Equal(HttpStatusCode.OK,completed.StatusCode); }
        using var after=await GetAsync(token,key.ToString("D"));
        using var afterJson=JsonDocument.Parse(await after.Content.ReadAsStringAsync());
        Assert.Equal("committed",afterJson.RootElement.GetProperty("status").GetString());
        Assert.Equal(id,afterJson.RootElement.GetProperty("checkout").GetProperty("orders")[0].GetProperty("orderId").GetGuid());
    }

    [Fact]
    public async Task RejectsMalformedKeyAndAnonymousCaller()
    {
        var buyer=await fixture.CreateUserAsync(UserRoles.Buyer);
        using var invalid=await GetAsync(fixture.IssueToken(buyer.UserId,UserRoles.Buyer),"invalid");
        Assert.Equal(HttpStatusCode.BadRequest,invalid.StatusCode);
        using var anonymous=await GetAsync(null,Guid.NewGuid().ToString("D"));
        Assert.Equal(HttpStatusCode.Unauthorized,anonymous.StatusCode);
    }

    private async Task<HttpResponseMessage> GetAsync(string? token,string key)
    {
        using var request=new HttpRequestMessage(HttpMethod.Get,"/api/checkout/outcome");
        request.Headers.Add("Idempotency-Key",key);
        if(token is not null) request.Headers.Authorization=new AuthenticationHeaderValue("Bearer",token);
        return await fixture.Client.SendAsync(request);
    }
}
