using System.Collections.Immutable;
using System.Globalization;

namespace R3Cli;

/// <summary>Stores a duration in exact nanoseconds.</summary>
public readonly record struct Duration : ISemanticValue
{
    /// <summary>Creates a duration from a signed nanosecond count.</summary>
    /// <param name="nanoseconds">The signed duration in nanoseconds.</param>
    public Duration(long nanoseconds) => Nanoseconds = nanoseconds;

    /// <summary>Gets the exact nanosecond count.</summary>
    public long Nanoseconds { get; }

    /// <inheritdoc />
    public IInlineContent Presentation => new Text(SemanticPresentation.Duration(Nanoseconds));
}

/// <summary>Stores a moment in time together with its original UTC offset.</summary>
public readonly record struct Timestamp : ISemanticValue
{
    /// <summary>Creates a timestamp from a date, time and offset.</summary>
    /// <param name="value">The moment in time and its original UTC offset.</param>
    public Timestamp(DateTimeOffset value) => Value = value;

    /// <summary>Gets the captured date, time and UTC offset.</summary>
    public DateTimeOffset Value { get; }

    /// <inheritdoc />
    public IInlineContent Presentation => new Text(Value.ToString("yyyy-MM-dd HH:mm:ss.FFFFFFF zzz", CultureInfo.InvariantCulture));

    /// <summary>Compares date, local time and offset exactly.</summary>
    /// <param name="other">The timestamp to compare with this instance.</param>
    public bool Equals(Timestamp other) => Value.EqualsExact(other.Value);

    /// <summary>Gets a hash code that includes the original offset.</summary>
    public override int GetHashCode() => HashCode.Combine(Value.Ticks, Value.Offset);
}

/// <summary>Stores a calendar day without a time or offset.</summary>
public readonly record struct CalendarDate : ISemanticValue
{
    /// <summary>Creates a calendar date from a date-only value.</summary>
    /// <param name="value">The date without a time or offset.</param>
    public CalendarDate(DateOnly value) => Value = value;

    /// <summary>Gets the calendar date.</summary>
    public DateOnly Value { get; }

    /// <inheritdoc />
    public IInlineContent Presentation => new Text(Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
}

/// <summary>Stores a local time without a date or offset.</summary>
public readonly record struct TimeOfDay : ISemanticValue
{
    /// <summary>Creates a time of day from a time-only value.</summary>
    /// <param name="value">The time without a date or offset.</param>
    public TimeOfDay(TimeOnly value) => Value = value;

    /// <summary>Gets the time of day.</summary>
    public TimeOnly Value { get; }

    /// <inheritdoc />
    public IInlineContent Presentation => new Text(Value.ToString("HH:mm:ss.FFFFFFF", CultureInfo.InvariantCulture));
}

/// <summary>Stores and validates a Semantic Versioning 2.0.0 string.</summary>
public sealed record SemanticVersion : ISemanticValue
{
    /// <summary>Creates a semantic version from its written form.</summary>
    /// <param name="value">A string using Semantic Versioning 2.0.0 syntax.</param>
    public SemanticVersion(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (!IsValid(value))
            throw new ArgumentException("Expected a Semantic Versioning 2.0.0 version.", nameof(value));
        Value = value;
    }

    /// <summary>Gets the validated version string, including any prerelease or build metadata.</summary>
    public string Value { get; }

    /// <inheritdoc />
    public IInlineContent Presentation => new Text(Value);

    // Semantic Versioning 2.0.0 https://semver.org/spec/v2.0.0.html
    private static bool IsValid(ReadOnlySpan<char> version)
    {
        int build = version.IndexOf('+');
        if (build >= 0)
        {
            if (!ValidIdentifiers(version[(build + 1)..], allowNumericLeadingZeros: true))
                return false;
            version = version[..build];
        }

        int prerelease = version.IndexOf('-');
        if (prerelease >= 0)
        {
            if (!ValidIdentifiers(version[(prerelease + 1)..], allowNumericLeadingZeros: false))
                return false;
            version = version[..prerelease];
        }

        int count = 0;
        foreach (var range in version.Split('.'))
        {
            var number = version[range];
            if (number.IsEmpty || HasLeadingZero(number) || !IsNumeric(number))
                return false;
            count++;
        }
        return count == 3;
    }

    private static bool ValidIdentifiers(ReadOnlySpan<char> value, bool allowNumericLeadingZeros)
    {
        foreach (var range in value.Split('.'))
        {
            var identifier = value[range];
            if (identifier.IsEmpty
                || !allowNumericLeadingZeros && HasLeadingZero(identifier) && IsNumeric(identifier))
                return false;

            foreach (char character in identifier)
            {
                if (!char.IsAsciiLetterOrDigit(character) && character != '-')
                    return false;
            }
        }
        return true;
    }

    private static bool HasLeadingZero(ReadOnlySpan<char> number) => number.Length > 1 && number[0] == '0';

    private static bool IsNumeric(ReadOnlySpan<char> value)
    {
        foreach (char character in value)
        {
            if (!char.IsAsciiDigit(character))
                return false;
        }
        return true;
    }
}

/// <summary>Stores a decimal ratio that is formatted as a percentage.</summary>
public readonly record struct Percentage : ISemanticValue
{
    /// <summary>Creates a percentage from a ratio, where one represents 100 percent.</summary>
    /// <param name="ratio">The decimal ratio. One represents 100 percent.</param>
    public Percentage(decimal ratio) => Ratio = ratio;

    /// <summary>Gets the unscaled decimal ratio.</summary>
    public decimal Ratio { get; }

    // The formatting engine scales the digits without an intermediate decimal multiplication.
    /// <inheritdoc />
    public IInlineContent Presentation => new Text(Ratio.ToString("0.## %", CultureInfo.InvariantCulture));
}

/// <summary>Stores a transfer rate as decimal bytes per second.</summary>
public readonly record struct TransferRate : ISemanticValue
{
    /// <summary>Creates a transfer rate from a non-negative count of bytes per second.</summary>
    /// <param name="bytesPerSecond">The non-negative number of bytes transferred per second.</param>
    public TransferRate(decimal bytesPerSecond)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(bytesPerSecond);
        BytesPerSecond = bytesPerSecond;
    }

    /// <summary>Gets the exact rate in bytes per second.</summary>
    public decimal BytesPerSecond { get; }

    /// <inheritdoc />
    public IInlineContent Presentation => new Text(SemanticPresentation.Binary(BytesPerSecond, "/s"));
}

/// <summary>Captures bytes for structured output and displays their size by default.</summary>
public sealed class BinaryData : ISemanticValue
{
    /// <summary>Copies the supplied byte sequence into immutable storage.</summary>
    /// <param name="bytes">The sequence of bytes to copy.</param>
    public BinaryData(IEnumerable<byte> bytes)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        Bytes = [.. bytes];
    }

    /// <summary>Gets the captured bytes in their original order.</summary>
    public ImmutableArray<byte> Bytes { get; }

    /// <inheritdoc />
    public IInlineContent Presentation => new Text(SemanticPresentation.Binary(Bytes.Length));
}

/// <summary>Formats supported semantic values for presentation without changing their stored quantities.</summary>
internal static class SemanticPresentation
{
    private const ulong NanosecondsPerMicrosecond = 1_000;
    private const ulong NanosecondsPerMillisecond = 1_000_000;
    private const ulong NanosecondsPerSecond = 1_000_000_000;
    private const ulong NanosecondsPerMinute = 60 * NanosecondsPerSecond;
    private const ulong NanosecondsPerHour = 60 * NanosecondsPerMinute;
    private const ulong NanosecondsPerDay = 24 * NanosecondsPerHour;

    /// <summary>Formats a byte quantity in binary units, appending the supplied suffix to the unit.</summary>
    internal static string Binary(decimal quantity, string suffix = "")
    {
        ReadOnlySpan<string> units = ["B", "KiB", "MiB", "GiB", "TiB", "PiB", "EiB", "ZiB", "YiB", "RiB"];
        int unit = 0;
        while (quantity >= 1024 && unit < units.Length - 1)
        {
            quantity /= 1024;
            unit++;
        }
        return FormattableString.Invariant($"{quantity:0.##} {units[unit]}{suffix}");
    }

    /// <summary>Formats a duration as a compact sequence of time units.</summary>
    internal static string Duration(long nanoseconds)
    {
        string sign = nanoseconds < 0 ? "-" : "";
        ulong remaining = nanoseconds < 0 ? (ulong)(-(nanoseconds + 1)) + 1 : (ulong)nanoseconds;
        if (remaining < NanosecondsPerMinute)
            return sign + ScaleSubMinute(remaining);

        ReadOnlySpan<(ulong Magnitude, string Unit)> units =
        [
            (NanosecondsPerDay, "d"),
            (NanosecondsPerHour, "h"),
            (NanosecondsPerMinute, "min")
        ];
        string? first = null;
        foreach (var (magnitude, unit) in units)
        {
            ulong count = remaining / magnitude;
            if (count == 0)
                continue;

            string part = FormattableString.Invariant($"{count} {unit}");
            if (first is not null)
                return $"{sign}{first} {part}";
            first = part;
            remaining %= magnitude;
        }
        return remaining == 0 ? sign + first : $"{sign}{first} {ScaleSubMinute(remaining)}";
    }

    private static string ScaleSubMinute(ulong nanoseconds)
    {
        (ulong magnitude, string unit) = nanoseconds switch
        {
            >= NanosecondsPerSecond => (NanosecondsPerSecond, "s"),
            >= NanosecondsPerMillisecond => (NanosecondsPerMillisecond, "ms"),
            >= NanosecondsPerMicrosecond => (NanosecondsPerMicrosecond, "µs"),
            _ => (1UL, "ns")
        };
        return FormattableString.Invariant($"{(decimal)nanoseconds / magnitude:0.##} {unit}");
    }
}
