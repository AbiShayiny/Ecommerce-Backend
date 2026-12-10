using System.Text.Json;
using Ecommerce_Backend.Application.DTOs.Bidding;
using Ecommerce_Backend.Domain.Entities.Bidding;
using Xunit;

namespace Ecommerce.Backend.Supplier.Tests.Unit;

public sealed class BiddingTimelineV2Tests
{
    [Fact]
    public void MapsRequestAndQuotationIdsWithoutPrecisionLoss()
    {
        var now = DateTimeOffset.UnixEpoch;
        var evt = new BiddingTimelineEvent(default, now, default, "Synthetic", "Fixture", null,
            long.MaxValue, null, null, null, null, null, null);
        var source = new BiddingTimelineResponse(long.MaxValue, BiddingRequestStatus.Draft, now,
            [evt], [], 1, 25, 1, "Fixture");
        var json = JsonSerializer.Serialize(BiddingTimelineResponseV2.From(source), new JsonSerializerOptions(JsonSerializerDefaults.Web));
        using var document = JsonDocument.Parse(json);
        Assert.Equal("9223372036854775807", document.RootElement.GetProperty("biddingRequestId").GetString());
        Assert.Equal("9223372036854775807", document.RootElement.GetProperty("historicalEvents")[0].GetProperty("quotationId").GetString());
    }
}
