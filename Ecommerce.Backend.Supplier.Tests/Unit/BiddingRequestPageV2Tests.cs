using System.Text.Json;
using Ecommerce_Backend.Application.DTOs.Bidding;
using Ecommerce_Backend.Domain.Entities.Bidding;
using Xunit;

namespace Ecommerce.Backend.Supplier.Tests.Unit;

public sealed class BiddingRequestPageV2Tests
{
    [Fact]
    public void SerializesInt64IdentifiersWithoutLosingPrecision()
    {
        var now=DateTimeOffset.UtcNow;
        var page=new BiddingRequestPage([new BiddingRequestSummary(long.MaxValue,"Synthetic",default(BiddingRequestStatus),1,now,now,null,null)],1,20,1);
        var json=JsonSerializer.Serialize(BiddingRequestPageV2.From(page),new JsonSerializerOptions(JsonSerializerDefaults.Web));
        using var document=JsonDocument.Parse(json);
        Assert.Equal("9223372036854775807",document.RootElement.GetProperty("items")[0].GetProperty("id").GetString());
    }

    [Fact]
    public void DetailAndExtensionContractsMapEveryInt64IdentifierToDecimalStrings()
    {
        var now = DateTimeOffset.UnixEpoch;
        var response = new BiddingRequestResponse(long.MaxValue, long.MaxValue, "Synthetic", "Location", null,
            BiddingRequestStatus.Draft, null, null, null, null, null, now, now, null, null, new byte[8],
            [new BiddingRequestItemResponse(long.MaxValue, 1, null, "Requirement", 1, "Specs", null, 0)]);
        var detail = BiddingRequestDetailV2.From(response);
        Assert.Equal("9223372036854775807", detail.Id);
        Assert.Equal("9223372036854775807", detail.SettingsVersionId);
        Assert.Equal("9223372036854775807", Assert.Single(detail.Items).Id);

        var extension = BiddingExtensionResponseV2.From(new BiddingExtensionResponse(long.MaxValue,
            BiddingRequestStatus.Open, 1, 5, now, now.AddMinutes(5), now.AddHours(1), 1, 1,
            "Synthetic", now, new byte[8]));
        Assert.Equal("9223372036854775807", extension.BiddingRequestId);
    }
}
