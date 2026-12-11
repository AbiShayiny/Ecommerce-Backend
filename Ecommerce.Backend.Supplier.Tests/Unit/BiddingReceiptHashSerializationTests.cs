using System.Text.Json;
using Xunit;
namespace Ecommerce.Backend.Supplier.Tests.Unit;
public sealed class BiddingReceiptHashSerializationTests
{
    [Fact]
    public void LifecycleHashJsonMatchesSyntheticClientContract()
    {
        var id=long.MaxValue; var rowVersion=new byte[]{1,2,3,4,5,6,7,8};
        Assert.Equal("{\"action\":\"cancel\",\"id\":9223372036854775807,\"rowVersion\":\"AQIDBAUGBwg=\",\"reason\":\"Synthetic reason\"}", JsonSerializer.Serialize(new { action="cancel", id, rowVersion, reason="Synthetic reason" }));
        var input=new { RowVersion=rowVersion, ExtensionMinutes=15 };
        Assert.Equal("{\"action\":\"extend\",\"id\":9223372036854775807,\"RowVersion\":\"AQIDBAUGBwg=\",\"ExtensionMinutes\":15,\"reason\":\"Synthetic reason\"}", JsonSerializer.Serialize(new { action="extend", id, input.RowVersion, input.ExtensionMinutes, reason="Synthetic reason" }));
        var unusual=new byte[]{251,255,255,255,255,255,255,255};
        var reason="é 漢 😀 <>&'+`\"\\/\n".Trim();
        Assert.Equal("{\"action\":\"cancel\",\"id\":9223372036854775807,\"rowVersion\":\"+/////////8=\",\"reason\":\"\\u00E9 \\u6F22 \\uD83D\\uDE00 \\u003C\\u003E\\u0026\\u0027\\u002B\\u0060\\u0022\\\\/\"}", JsonSerializer.Serialize(new {action="cancel",id,rowVersion=unusual,reason}));
    }
    [Fact]
    public void LifecycleTrimUsesDotNetWhitespaceRatherThanJavascriptWhitespace()
    {
        var reason="\u0085\uFEFFsynthetic\uFEFF\u0085".Trim();
        Assert.Equal("{\"action\":\"cancel\",\"id\":1,\"rowVersion\":\"AQIDBAUGBwg=\",\"reason\":\"\\uFEFFsynthetic\\uFEFF\"}",
            JsonSerializer.Serialize(new {action="cancel", id=1L, rowVersion=new byte[]{1,2,3,4,5,6,7,8}, reason}));
    }
    [Fact]
    public void SupplierHashJsonMatchesSyntheticClientContract()
    {
        var requestId=long.MaxValue; var id=long.MaxValue-1; var rowVersion=new byte[]{1,2,3,4,5,6,7,8};
        var item=new Ecommerce_Backend.Application.DTOs.Bidding.SupplierBidItemInput { BiddingRequestItemId=requestId, ProductId=8, Quantity=1, UnitPrice=25.5m, WarrantyMonths=12, DeliveryDays=3 };
        var input=new Ecommerce_Backend.Application.DTOs.Bidding.SaveSupplierBid { Items=[item], Terms="Offer", RowVersion=rowVersion, RevisionReason="Updated" };
        const string items="[{\"BiddingRequestItemId\":9223372036854775807,\"ProductId\":8,\"Quantity\":1,\"UnitPrice\":25.5,\"WarrantyMonths\":12,\"DeliveryDays\":3,\"Specifications\":null,\"Terms\":null}]";
        Assert.Equal("{\"action\":\"offer-submit\",\"requestId\":9223372036854775807,\"Items\":"+items+",\"Terms\":\"Offer\"}",JsonSerializer.Serialize(new {action="offer-submit",requestId,input.Items,input.Terms}));
        Assert.Equal("{\"action\":\"offer-revise\",\"id\":9223372036854775806,\"RowVersion\":\"AQIDBAUGBwg=\",\"Items\":"+items+",\"Terms\":\"Offer\",\"RevisionReason\":\"Updated\"}",JsonSerializer.Serialize(new {action="offer-revise",id,input.RowVersion,input.Items,input.Terms,input.RevisionReason}));
        Assert.Equal("{\"action\":\"offer-withdraw\",\"id\":9223372036854775806,\"RowVersion\":\"AQIDBAUGBwg=\",\"reason\":\"Synthetic\"}",JsonSerializer.Serialize(new {action="offer-withdraw",id,input.RowVersion,reason="Synthetic"}));
        Assert.Equal("0.0000001",JsonSerializer.Serialize(JsonSerializer.Deserialize<decimal>("1e-7")));
    }
    [Fact]
    public void AwardHashJsonMatchesSyntheticClientContract()
    {
        var id=long.MaxValue; var row=new byte[]{1,2,3,4,5,6,7,8};
        var input=new Ecommerce_Backend.Application.DTOs.Bidding.ConfirmBiddingAward { OperationId=Guid.Parse("11111111-1111-4111-8111-111111111111"), RequestRowVersion=row,
            PaymentMethod=(Ecommerce_Backend.Domain.Enums.Payment.PaymentMethod)1,
            Allocations=[new() { BiddingRequestItemId=id, SupplierBidId=id, SupplierBidItemId=id, LatestRevisionNumber=2, QuotationRowVersion=row }] };
        Assert.Equal("{\"OperationId\":\"11111111-1111-4111-8111-111111111111\",\"RequestRowVersion\":\"AQIDBAUGBwg=\",\"PaymentMethod\":1,\"Allocations\":[{\"BiddingRequestItemId\":9223372036854775807,\"SupplierBidId\":9223372036854775807,\"SupplierBidItemId\":9223372036854775807,\"LatestRevisionNumber\":2,\"QuotationRowVersion\":\"AQIDBAUGBwg=\"}]}",JsonSerializer.Serialize(input));
    }
}
