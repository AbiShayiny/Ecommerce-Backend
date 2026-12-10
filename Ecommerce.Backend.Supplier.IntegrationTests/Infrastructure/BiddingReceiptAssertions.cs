using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Ecommerce_Backend.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
namespace Ecommerce.Backend.Supplier.IntegrationTests.Infrastructure;
internal static class BiddingReceiptAssertions
{
    public static async Task Verify(SupplierIntegrationFixture fixture,Guid operation,long requestId,string action,string token)
    {
        await using var scope=fixture.Services.CreateAsyncScope();
        var db=scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var receipt=await db.BiddingOperationReceipts.AsNoTracking().SingleAsync(r=>r.OperationId==operation);
        Assert.Equal(requestId,receipt.BiddingRequestId); Assert.Equal(action,receipt.Action);
        using var request=new HttpRequestMessage(HttpMethod.Get,$"/api/bidding/operations/{operation:D}?requestId={requestId}&action={action}");
        request.Headers.Authorization=new AuthenticationHeaderValue("Bearer",token);
        request.Headers.Add("Bidding-Intent-Hash",Convert.ToHexString(receipt.RequestHash));
        using var response=await fixture.Client.SendAsync(request);Assert.Equal(HttpStatusCode.OK,response.StatusCode);
        var body=await response.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>();
        Assert.Equal("committed",body.GetProperty("status").GetString());
        Assert.Equal(operation,body.GetProperty("operationId").GetGuid());
        Assert.Equal(requestId.ToString(System.Globalization.CultureInfo.InvariantCulture),body.GetProperty("requestId").GetString());
    }
}
