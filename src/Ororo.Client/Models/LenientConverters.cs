using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Ororo.Client.Models;

/// <summary>Reads strings, numbers or booleans as a string. Empty strings become null.</summary>
public sealed class LenientStringConverter : JsonConverter<string?>
{
    /// <inheritdoc />
    public override bool HandleNull => true;

    /// <inheritdoc />
    public override string? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        switch (reader.TokenType)
        {
            case JsonTokenType.String:
                var s = reader.GetString();
                return string.IsNullOrWhiteSpace(s) ? null : s;
            case JsonTokenType.Number:
                return reader.TryGetInt64(out var l)
                    ? l.ToString(CultureInfo.InvariantCulture)
                    : reader.GetDouble().ToString(CultureInfo.InvariantCulture);
            case JsonTokenType.True:
                return "true";
            case JsonTokenType.False:
                return "false";
            default:
                LenientNumbers.SkipValue(ref reader);
                return null;
        }
    }

    /// <inheritdoc />
    public override void Write(Utf8JsonWriter writer, string? value, JsonSerializerOptions options)
    {
        if (value is null)
        {
            writer.WriteNullValue();
        }
        else
        {
            writer.WriteStringValue(value);
        }
    }
}

/// <summary>Reads a number or numeric string as int?. Anything else becomes null.</summary>
public sealed class LenientIntConverter : JsonConverter<int?>
{
    /// <inheritdoc />
    public override bool HandleNull => true;

    /// <inheritdoc />
    public override int? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        var l = LenientNumbers.ReadLong(ref reader);
        return l is >= int.MinValue and <= int.MaxValue ? (int)l.Value : null;
    }

    /// <inheritdoc />
    public override void Write(Utf8JsonWriter writer, int? value, JsonSerializerOptions options)
    {
        if (value is null)
        {
            writer.WriteNullValue();
        }
        else
        {
            writer.WriteNumberValue(value.Value);
        }
    }
}

/// <summary>Reads a number or numeric string as long?.</summary>
public sealed class LenientLongConverter : JsonConverter<long?>
{
    /// <inheritdoc />
    public override bool HandleNull => true;

    /// <inheritdoc />
    public override long? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        => LenientNumbers.ReadLong(ref reader);

    /// <inheritdoc />
    public override void Write(Utf8JsonWriter writer, long? value, JsonSerializerOptions options)
    {
        if (value is null)
        {
            writer.WriteNullValue();
        }
        else
        {
            writer.WriteNumberValue(value.Value);
        }
    }
}

/// <summary>Reads a number or numeric string as double?.</summary>
public sealed class LenientDoubleConverter : JsonConverter<double?>
{
    /// <inheritdoc />
    public override bool HandleNull => true;

    /// <inheritdoc />
    public override double? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        switch (reader.TokenType)
        {
            case JsonTokenType.Number:
                return reader.GetDouble();
            case JsonTokenType.String:
                return double.TryParse(reader.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : null;
            default:
                LenientNumbers.SkipValue(ref reader);
                return null;
        }
    }

    /// <inheritdoc />
    public override void Write(Utf8JsonWriter writer, double? value, JsonSerializerOptions options)
    {
        if (value is null)
        {
            writer.WriteNullValue();
        }
        else
        {
            writer.WriteNumberValue(value.Value);
        }
    }
}

/// <summary>Reads true/false, "true"/"false", 1/0 as bool?.</summary>
public sealed class LenientBoolConverter : JsonConverter<bool?>
{
    /// <inheritdoc />
    public override bool HandleNull => true;

    /// <inheritdoc />
    public override bool? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        switch (reader.TokenType)
        {
            case JsonTokenType.True:
                return true;
            case JsonTokenType.False:
                return false;
            case JsonTokenType.Number:
                return reader.TryGetInt64(out var l) ? l != 0 : null;
            case JsonTokenType.String:
                var s = reader.GetString();
                if (bool.TryParse(s, out var b))
                {
                    return b;
                }

                return s switch { "1" => true, "0" => false, _ => null };
            default:
                LenientNumbers.SkipValue(ref reader);
                return null;
        }
    }

    /// <inheritdoc />
    public override void Write(Utf8JsonWriter writer, bool? value, JsonSerializerOptions options)
    {
        if (value is null)
        {
            writer.WriteNullValue();
        }
        else
        {
            writer.WriteBooleanValue(value.Value);
        }
    }
}

internal static class LenientNumbers
{
    /// <summary>
    /// Consumes an unexpected value. Never calls <see cref="Utf8JsonReader.Skip"/>: it throws on non-final blocks,
    /// which is always the case when DeserializeAsync streams a large response. Inside a converter the whole value is
    /// already buffered, so TrySkip succeeds; null and other scalars need nothing.
    /// </summary>
    /// <param name="reader">The reader, positioned on the value.</param>
    public static void SkipValue(ref Utf8JsonReader reader)
    {
        if (reader.TokenType is JsonTokenType.StartObject or JsonTokenType.StartArray && !reader.TrySkip())
        {
            throw new JsonException("Could not skip an unexpected value.");
        }
    }

    public static long? ReadLong(ref Utf8JsonReader reader)
    {
        switch (reader.TokenType)
        {
            case JsonTokenType.Number:
                if (reader.TryGetInt64(out var l))
                {
                    return l;
                }

                var d = reader.GetDouble();
                return double.IsFinite(d) && d >= long.MinValue && d <= long.MaxValue ? (long)d : null;
            case JsonTokenType.String:
                var s = reader.GetString();
                if (long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var ls))
                {
                    return ls;
                }

                return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var ds) && double.IsFinite(ds)
                    ? (long)ds
                    : null;
            default:
                LenientNumbers.SkipValue(ref reader);
                return null;
        }
    }
}
