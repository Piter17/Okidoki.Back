using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

public sealed class SnowflakeIdJsonConverter(SnowflakeMode format)
    : JsonConverter<SnowflakeId>
{
    public override SnowflakeId Read(
        ref Utf8JsonReader reader,
        Type typeToConvert,
        JsonSerializerOptions options) => reader.TokenType switch
        {
            JsonTokenType.Number => DecodeLong(ref reader),
            JsonTokenType.String => DecodeString(ref reader),
            _ => throw new JsonException($"Unexprected SnowflakeId format while decoding: {reader.TokenType}"),
        };

    static long DecodeLong(ref Utf8JsonReader reader) => reader.TryGetInt64(out var value)
            ? value
            : throw new JsonException($"Failed to decode SnowflakeId from Numer.");


    static long DecodeString(ref Utf8JsonReader reader) => long.TryParse(reader.GetString(), NumberStyles.None,
                CultureInfo.InvariantCulture, out var value)
            ? value
            : throw new JsonException($"Failed to decode SnowflakeId from String.");


    public override void Write(
        Utf8JsonWriter writer,
        SnowflakeId value,
        JsonSerializerOptions options) => JsonSerializer.Serialize(writer, format switch
        {
            SnowflakeMode.Long => (object)value.Value,
            SnowflakeMode.String => value.Value.ToString(CultureInfo.InvariantCulture),
            _ => throw new JsonException($"Unsupported SnowflakeId format: {format}.")
        }, options);
}