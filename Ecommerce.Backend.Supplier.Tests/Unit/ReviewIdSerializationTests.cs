using System.Text.Json;
using Ecommerce_Backend.Application.DTOs.Review;
using Xunit;

namespace Ecommerce.Backend.Supplier.Tests.Unit;

public sealed class ReviewIdSerializationTests
{
    [Fact]
    public void SerializesInt64ReviewIdentifierAsExactDecimalString()
    {
        var response = new ProductReviewResponse(
            long.MaxValue.ToString(System.Globalization.CultureInfo.InvariantCulture), 5, null,
            DateTimeOffset.UnixEpoch, "Anonymous");
        var json = JsonSerializer.Serialize(response, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        using var document = JsonDocument.Parse(json);
        Assert.Equal("9223372036854775807", document.RootElement.GetProperty("id").GetString());
    }
}
