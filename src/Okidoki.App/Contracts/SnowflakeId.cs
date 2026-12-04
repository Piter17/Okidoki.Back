using System.Globalization;

namespace Okidoki.App.Contracts;

public readonly record struct SnowflakeId(long Value)
{
    public static bool TryParse(string? value, out SnowflakeId result)
    {
        if (long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
        {
            result = new SnowflakeId(parsed);
            return true;
        }

        result = default;
        return false;
    }

    public static implicit operator SnowflakeId(long value) => new(value);
    public static implicit operator long(SnowflakeId value) => value.Value;
}