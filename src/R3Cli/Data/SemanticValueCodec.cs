using System.Globalization;
using System.Text.Json;

namespace R3Cli.Data;

/// <summary>Converts supported semantic values between their .NET representation and exact portable payloads.</summary>
internal static class SemanticValueCodec
{
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;
    private static readonly UInt128 MaxDecimalMagnitude = (UInt128.One << 96) - 1;
    private const string DatePattern = "yyyy-MM-dd";
    private const string TimePattern = "HH:mm:ss";
    private const string TimestampPattern = "yyyy-MM-dd'T'HH:mm:ss";

    /// <summary>Identifies the semantic type names accepted by the portable result format.</summary>
    internal static bool IsSemantic(string type) => type is
        "bytesize" or "duration" or "timestamp" or "calendar-date" or "time-of-day"
        or "semver" or "percentage" or "transfer-rate" or "binary";

    /// <summary>Validates a semantic JSON payload and creates its typed .NET value.</summary>
    internal static ISemanticValue Decode(string type, JsonElement value) => type switch
    {
        "bytesize" => new ByteSize(ReadInteger(type, value, nonnegative: true)),
        "duration" => new Duration(ReadInteger(type, value, nonnegative: false)),
        "timestamp" => new Timestamp(ReadTimestamp(ReadText(type, value))),
        "calendar-date" => new CalendarDate(ReadDate(ReadText(type, value))),
        "time-of-day" => new TimeOfDay(ReadTime(ReadText(type, value))),
        "semver" => new SemanticVersion(ReadText(type, value)),
        "percentage" => new Percentage(ReadDecimal(type, ReadText(type, value), signed: true)),
        "transfer-rate" => new TransferRate(ReadDecimal(type, ReadText(type, value), signed: false)),
        "binary" => new BinaryData(ReadBinary(ReadText(type, value))),
        _ => throw new ArgumentException($"Unsupported semantic type '{type}'.", nameof(type))
    };

    /// <summary>Reconstructs the typed .NET value from its captured portable representation.</summary>
    internal static ISemanticValue Materialize(PortableValue.Semantic value) => (value.Type, value.Value) switch
    {
        ("bytesize", PortableValue.Integer item) => new ByteSize(item.Value),
        ("duration", PortableValue.Integer item) => new Duration(item.Value),
        ("timestamp", PortableValue.Text item) => new Timestamp(ReadTimestamp(item.Value)),
        ("calendar-date", PortableValue.Text item) => new CalendarDate(ReadDate(item.Value)),
        ("time-of-day", PortableValue.Text item) => new TimeOfDay(ReadTime(item.Value)),
        ("semver", PortableValue.Text item) => new SemanticVersion(item.Value),
        ("percentage", PortableValue.Text item) => new Percentage(ReadDecimal(value.Type, item.Value, signed: true)),
        ("transfer-rate", PortableValue.Text item) => new TransferRate(ReadDecimal(value.Type, item.Value, signed: false)),
        ("binary", PortableValue.Text item) => new BinaryData(ReadBinary(item.Value)),
        _ => throw Invalid(value.Type, "an exact portable representation")
    };

    /// <summary>Captures the value and the semantic tag needed to preserve its meaning on export.</summary>
    internal static PortableValue.Semantic Encode(ISemanticValue value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return value switch
        {
            ByteSize item => new("bytesize", new PortableValue.Integer(item.Bytes)),
            Duration item => new("duration", new PortableValue.Integer(item.Nanoseconds)),
            Timestamp item => EncodeText("timestamp", TimestampText(item.Value)),
            CalendarDate item => EncodeText("calendar-date", item.Value.ToString(DatePattern, Invariant)),
            TimeOfDay item => EncodeText("time-of-day", item.Value.ToString(TimePattern + ".FFFFFFF", Invariant)),
            SemanticVersion item => EncodeText("semver", item.Value),
            Percentage item => EncodeText("percentage", item.Ratio.ToString(Invariant)),
            TransferRate item => EncodeText("transfer-rate", item.BytesPerSecond.ToString(Invariant)),
            BinaryData item => EncodeText("binary", Convert.ToBase64String(item.Bytes.AsSpan())),
            _ => throw new ArgumentException($"There is no portable codec for '{value.GetType().Name}'.", nameof(value))
        };
    }

    private static PortableValue.Semantic EncodeText(string type, string text) => new(type, new PortableValue.Text(text));

    private static long ReadInteger(string type, JsonElement value, bool nonnegative)
    {
        if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt64(out long integer)
            || (nonnegative && integer < 0))
            throw Invalid(type, nonnegative ? "a nonnegative signed 64-bit integer" : "a signed 64-bit integer");
        return integer;
    }

    private static string ReadText(string type, JsonElement value)
    {
        if (value.ValueKind != JsonValueKind.String)
            throw Invalid(type, "a JSON string");
        return value.GetString()!;
    }

    private static DateOnly ReadDate(string text)
    {
        if (!DateOnly.TryParseExact(text, DatePattern, Invariant, DateTimeStyles.None, out var value))
            throw Invalid("calendar-date", "an ISO calendar date (yyyy-MM-dd)");
        return value;
    }

    private static TimeOnly ReadTime(string text)
    {
        var clock = text.AsSpan();
        if (!HasValidFraction(clock, wholeLength: 8) || !IsClock(clock[..8])
            || !TimeOnly.TryParseExact(clock, clock.Length == 8 ? TimePattern : TimePattern + ".FFFFFFF",
                Invariant, DateTimeStyles.None, out var value))
            throw Invalid("time-of-day", "an ISO time with zero to seven fractional digits");
        return value;
    }

    private static DateTimeOffset ReadTimestamp(string text)
    {
        bool utc = text.EndsWith('Z');
        int offsetLength = utc ? 1 : 6;
        int offsetStart = text.Length - offsetLength;
        if (offsetStart < 19)
            throw InvalidTimestamp();

        var clock = text.AsSpan(0, offsetStart);
        var offset = text.AsSpan(offsetStart);
        if (!HasValidFraction(clock, wholeLength: 19) || clock[10] != 'T' || !IsClock(clock[11..19])
            || (!utc && (!IsNumericOffset(offset) || offset.SequenceEqual("-00:00"))))
            throw InvalidTimestamp();

        string prefix = clock.Length == 19 ? TimestampPattern : TimestampPattern + ".FFFFFFF";
        string numeric = utc ? text[..offsetStart] + "+00:00" : text;
        if (!DateTimeOffset.TryParseExact(numeric, prefix + "zzz", Invariant, DateTimeStyles.None, out var value))
            throw InvalidTimestamp();
        return value;
    }

    private static string TimestampText(DateTimeOffset value) =>
        value.ToString(TimestampPattern + ".FFFFFFF", Invariant)
        + (value.Offset == TimeSpan.Zero ? "Z" : value.ToString("zzz", Invariant));

    private static bool IsClock(ReadOnlySpan<char> time) =>
        time[2] == ':' && time[5] == ':'
        && IsDigits(time[..2]) && IsDigits(time[3..5]) && IsDigits(time[6..8])
        && (time[0] < '2' || (time[0] == '2' && time[1] <= '3'))
        && time[3] <= '5' && time[6] <= '5';

    private static bool IsNumericOffset(ReadOnlySpan<char> offset) =>
        offset.Length == 6 && offset[0] is '+' or '-' && offset[3] == ':'
        && char.IsAsciiDigit(offset[1]) && char.IsAsciiDigit(offset[2])
        && char.IsAsciiDigit(offset[4]) && char.IsAsciiDigit(offset[5]);

    private static bool HasValidFraction(ReadOnlySpan<char> text, int wholeLength)
    {
        if (text.Length == wholeLength)
            return true;
        if (text.Length < wholeLength + 2 || text.Length > wholeLength + 8 || text[wholeLength] != '.')
            return false;
        return IsDigits(text[(wholeLength + 1)..]);
    }

    private static decimal ReadDecimal(string type, string text, bool signed)
    {
        const string expected = "exact decimal text within the .NET Decimal range, with no exponent";
        var magnitude = text.AsSpan();
        bool negative = magnitude.StartsWith("-");
        if (negative)
        {
            if (!signed)
                throw Invalid(type, "nonnegative " + expected);
            magnitude = magnitude[1..];
        }

        int dot = magnitude.IndexOf('.');
        var whole = dot < 0 ? magnitude : magnitude[..dot];
        var fraction = dot < 0 ? ReadOnlySpan<char>.Empty : magnitude[(dot + 1)..];
        if (!IsDigits(whole) || (whole.Length > 1 && whole[0] == '0') || (dot >= 0 && !IsDigits(fraction)))
            throw Invalid(type, expected);

        int originalScale = fraction.Length;
        fraction = fraction.TrimEnd('0');
        int scale = fraction.Length;
        if (scale > 28)
            throw Invalid(type, expected);

        UInt128 coefficient = 0;
        foreach (char digit in whole)
            coefficient = Accumulate(type, coefficient, digit, expected);
        foreach (char digit in fraction)
            coefficient = Accumulate(type, coefficient, digit, expected);

        // Preserve the supplied decimal scale when its trailing zeros still fit in Decimal.
        while (scale < originalScale && scale < 28 && coefficient <= MaxDecimalMagnitude / 10)
        {
            coefficient *= 10;
            scale++;
        }

        return new decimal(
            unchecked((int)(uint)coefficient), unchecked((int)(uint)(coefficient >> 32)),
            unchecked((int)(uint)(coefficient >> 64)), negative, checked((byte)scale));
    }

    private static UInt128 Accumulate(string type, UInt128 coefficient, char character, string expected)
    {
        uint digit = (uint)(character - '0');
        if (coefficient > (MaxDecimalMagnitude - digit) / 10)
            throw Invalid(type, expected);
        return coefficient * 10 + digit;
    }

    private static bool IsDigits(ReadOnlySpan<char> text)
    {
        if (text.IsEmpty)
            return false;
        foreach (char character in text)
            if (!char.IsAsciiDigit(character))
                return false;
        return true;
    }

    private static byte[] ReadBinary(string text)
    {
        byte[] bytes;
        try
        {
            bytes = Convert.FromBase64String(text);
        }
        catch (FormatException)
        {
            throw Invalid("binary", "canonical padded Base64 text");
        }

        if (!string.Equals(Convert.ToBase64String(bytes), text, StringComparison.Ordinal))
            throw Invalid("binary", "canonical padded Base64 text");
        return bytes;
    }

    private static ArgumentException InvalidTimestamp() =>
        Invalid("timestamp", "RFC 3339 text with a representable explicit offset and zero to seven fractional digits");

    private static ArgumentException Invalid(string type, string expected) =>
        new($"Cannot decode '{type}': expected {expected}.", "value");
}
