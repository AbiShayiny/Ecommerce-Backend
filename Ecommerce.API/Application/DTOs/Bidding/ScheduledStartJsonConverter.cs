using System.Text.Json;
using System.Text.Json.Serialization;

namespace Ecommerce_Backend.Application.DTOs.Bidding;

internal sealed class ScheduledStartJsonConverter : JsonConverter<DateTimeOffset?>
{
    public override DateTimeOffset? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Null)
            return null;

        if (reader.TokenType == JsonTokenType.String && reader.TryGetDateTimeOffset(out var timestamp))
        {
            var text = reader.GetString()!;
            if (text.EndsWith('Z') || (text.Length > 6 && text[^6] is '+' or '-' && text[^3] == ':'))
                return timestamp.ToUniversalTime();
        }

        throw new JsonException("The scheduled start must include an explicit UTC offset.");
    }

    public override void Write(Utf8JsonWriter writer, DateTimeOffset? value, JsonSerializerOptions options)
    {
        if (value is { } timestamp)
            writer.WriteStringValue(timestamp.ToUniversalTime());
        else
            writer.WriteNullValue();
    }
}
