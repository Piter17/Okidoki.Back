using System.Text.Json;
using System.Text.Json.Serialization;

namespace Okidoki.Api.Json;

public sealed class FlagsToLongConverter : JsonConverterFactory
{
    public override bool CanConvert(Type typeToConvert)
        => typeToConvert.IsEnum && Attribute.IsDefined(typeToConvert, typeof(FlagsAttribute));

    public override JsonConverter CreateConverter(Type typeToConvert, JsonSerializerOptions options)
    {
        var converterType = typeof(FlagsEnumToLongConverter<>).MakeGenericType(typeToConvert);
        return (JsonConverter)Activator.CreateInstance(converterType, nonPublic: true)!;
    }

    private sealed class FlagsEnumToLongConverter<TEnum> : JsonConverter<TEnum>
        where TEnum : struct, Enum
    {
        private static readonly bool IsUnsigned = Enum.GetUnderlyingType(typeof(TEnum)) == typeof(ulong);

        public override TEnum Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (reader.TokenType != JsonTokenType.Number)
                throw new JsonException("Expected a numeric value for a flags enum.");

            object value = IsUnsigned ? reader.GetUInt64() : reader.GetInt64();
            return (TEnum)Enum.ToObject(typeof(TEnum), value);
        }

        public override void Write(Utf8JsonWriter writer, TEnum value, JsonSerializerOptions options)
        {
            if (IsUnsigned)
                writer.WriteNumberValue(Convert.ToUInt64(value));
            else
                writer.WriteNumberValue(Convert.ToInt64(value));
        }
    }
}
