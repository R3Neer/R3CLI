using System.Collections.Immutable;
using System.Globalization;

namespace R3Cli;

public readonly record struct Duration : ISemanticValue
{
    public Duration(long nanoseconds) => Nanoseconds = nanoseconds;

    public long Nanoseconds { get; }
    public IInlineContent Presentation => new Text(SemanticPresentation.Duration(Nanoseconds));
}

public readonly record struct Timestamp : ISemanticValue
{
    public Timestamp(DateTimeOffset value) => Value = value;

    public DateTimeOffset Value { get; }
    public IInlineContent Presentation => new Text(Value.ToString("yyyy-MM-dd HH:mm:ss.FFFFFFF zzz", CultureInfo.InvariantCulture));

    public bool Equals(Timestamp other) => Value.EqualsExact(other.Value);
    public override int GetHashCode() => HashCode.Combine(Value.Ticks, Value.Offset);
}

public readonly record struct CalendarDate : ISemanticValue
{
    public CalendarDate(DateOnly value) => Value = value;

    public DateOnly Value { get; }
    public IInlineContent Presentation => new Text(Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
}

public readonly record struct TimeOfDay : ISemanticValue
{
    public TimeOfDay(TimeOnly value) => Value = value;

    public TimeOnly Value { get; }
    public IInlineContent Presentation => new Text(Value.ToString("HH:mm:ss.FFFFFFF", CultureInfo.InvariantCulture));
}

public sealed record SemanticVersion : ISemanticValue
{
    public SemanticVersion(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (!IsValid(value))
            throw new ArgumentException("Expected a Semantic Versioning 2.0.0 version.", nameof(value));
        Value = value;
    }

    public string Value { get; }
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

public readonly record struct Percentage : ISemanticValue
{
    public Percentage(decimal ratio) => Ratio = ratio;

    public decimal Ratio { get; }

    // The formatting engine scales the digits without an intermediate decimal multiplication.
    public IInlineContent Presentation => new Text(Ratio.ToString("0.## %", CultureInfo.InvariantCulture));
}

public readonly record struct TransferRate : ISemanticValue
{
    public TransferRate(decimal bytesPerSecond)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(bytesPerSecond);
        BytesPerSecond = bytesPerSecond;
    }

    public decimal BytesPerSecond { get; }
    public IInlineContent Presentation => new Text(SemanticPresentation.Binary(BytesPerSecond, "/s"));
}

public sealed class BinaryData : ISemanticValue
{
    public BinaryData(IEnumerable<byte> bytes)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        Bytes = [.. bytes];
    }

    public ImmutableArray<byte> Bytes { get; }
    public IInlineContent Presentation => new Text(SemanticPresentation.Binary(Bytes.Length));
}

internal static class SemanticPresentation
{
    private const ulong NanosecondsPerMicrosecond = 1_000;
    private const ulong NanosecondsPerMillisecond = 1_000_000;
    private const ulong NanosecondsPerSecond = 1_000_000_000;
    private const ulong NanosecondsPerMinute = 60 * NanosecondsPerSecond;
    private const ulong NanosecondsPerHour = 60 * NanosecondsPerMinute;
    private const ulong NanosecondsPerDay = 24 * NanosecondsPerHour;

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
