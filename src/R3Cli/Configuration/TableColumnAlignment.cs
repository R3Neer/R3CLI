using System.Numerics;
using System.Runtime.CompilerServices;

namespace R3Cli.Configuration;

internal enum TableColumnCategory { Other, Number, Text, Boolean, DateTime, Duration, Mixed }

internal static class TableColumnAlignment
{
    private static readonly ConditionalWeakTable<PortableValue.Record, Entry> Categories = new();

    internal static void Register(PortableValue.Record column, TableColumnCategory category) =>
        Categories.Add(column, new Entry(category));

    internal static TableColumnCategory For(PortableValue.Record column) =>
        Categories.TryGetValue(column, out var entry) ? entry.Category : TableColumnCategory.Other;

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
