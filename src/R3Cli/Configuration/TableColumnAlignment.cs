using System.Numerics;
using System.Runtime.CompilerServices;

namespace R3Cli.Configuration;

/// <summary>Identifies the semantic category that determines a table column's default alignment.</summary>
internal enum TableColumnCategory
{
    /// <summary>Contains no classifiable non-null source values.</summary>
    Other,

    /// <summary>Contains numbers or semantic values displayed as quantities.</summary>
    Number,

    /// <summary>Contains text values.</summary>
    Text,

    /// <summary>Contains Boolean values.</summary>
    Boolean,

    /// <summary>Contains dates, times or timestamps.</summary>
    DateTime,

    /// <summary>Contains elapsed times or durations.</summary>
    Duration,

    /// <summary>Contains values from more than one category.</summary>
    Mixed
}

/// <summary>Tracks the source value category associated with each captured table column.</summary>
internal static class TableColumnAlignment
{
    private static readonly ConditionalWeakTable<PortableValue.Record, Entry> Categories = new();

    /// <summary>Attaches a category to a column description without placing metadata on the wire.</summary>
    internal static void Register(PortableValue.Record column, TableColumnCategory category) =>
        Categories.Add(column, new Entry(category));

    /// <summary>Returns the associated category or Other when no classification was retained.</summary>
    internal static TableColumnCategory For(PortableValue.Record column) =>
        Categories.TryGetValue(column, out var entry) ? entry.Category : TableColumnCategory.Other;

    /// <summary>Classifies non-null source values so automatic alignment matches their meaning.</summary>
    internal static TableColumnCategory Classify(IEnumerable<object?> values)
    {
        TableColumnCategory? category = null;
        foreach (var value in values)
        {
            if (value is null)
                continue;

            var current = value switch
            {
                sbyte or byte or short or ushort or int or uint or long or ulong or nint or nuint
                    or Int128 or UInt128 or Half or float or double or decimal or BigInteger
                    or ByteSize or Percentage or TransferRate => TableColumnCategory.Number,
                string or char => TableColumnCategory.Text,
                bool => TableColumnCategory.Boolean,
                DateTime or DateTimeOffset or DateOnly or TimeOnly or Timestamp or CalendarDate or TimeOfDay => TableColumnCategory.DateTime,
                TimeSpan or Duration => TableColumnCategory.Duration,
                _ => TableColumnCategory.Other
            };
            if (category is not null && category != current)
                return TableColumnCategory.Mixed;

            category = current;
        }
        return category ?? TableColumnCategory.Other;
    }

    private sealed record Entry(TableColumnCategory Category);
}
