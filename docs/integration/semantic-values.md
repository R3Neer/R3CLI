---
type: concept
---

# Semantic values

A semantic value couples an exact value with a known meaning and a default human presentation. An adapter projects it to a native value when it can preserve that meaning and precision, or to an exact common representation with a declared type.

## Responsibilities

| Owner | Responsibility |
|---|---|
| Semantic value | Hold its typed contents and derive its default inline presentation |
| Presentation caller | Select or override the display when context requires it |
| Portable codec | Preserve the exact common value and its declared semantic type |
| Adapter | Select an exact native projection or use the common representation |

## Rules

When a caller supplies a cell presentation callback, its result controls the cell. Otherwise a value implementing ISemanticValue provides its default Presentation. Apply the same default value conversion in Field. Capture the selected display at the component boundary and retain the original value. A field named size does not infer a ByteSize. Table columns retain the existing selection and override contracts.

The [[docs/integration/structured-results|structured result]] declares the semantic type with the field schema or a value tag. A codec mapping is required to preserve a new type across a boundary. Theme and terminal settings belong to presentation. A native value such as a Nushell filesize follows the host's own formatting preferences.

| Type and portable identifier | Default R3CLI display | Exact common representation | Nushell | PowerShell | Python |
|---|---|---|---|---|---|
| ByteSize, `bytesize` | `2 KiB` | Nonnegative signed 64-bit byte count | filesize | Int64 bytes | int bytes |
| Duration, `duration` | `350 ms` or `1 min 32 s` | Signed 64-bit nanoseconds | duration | TimeSpan if exact, otherwise nanoseconds | timedelta if exact, otherwise nanoseconds |
| Timestamp, `timestamp` | `2026-12-08 14:30:00 +01:00` | RFC 3339 text with offset, with up to seven fractional digits | datetime if exact | DateTimeOffset | datetime with offset if exact |
| CalendarDate, `calendar-date` | `2026-12-08` | ISO calendar-date text | ISO text | DateOnly | date |
| TimeOfDay, `time-of-day` | `09:30:15.12` | ISO time text with up to seven fractional digits | ISO text | TimeOnly | time if exact |
| SemanticVersion, `semver` | `5.0.0-rc.2+build.7` | Strict SemVer text | semver | SemVer text | SemVer text |
| Percentage, `percentage` | `72.5 %` | Exact decimal ratio as text | Exact decimal text | Decimal | Decimal |
| TransferRate, `transfer-rate` | `12 MiB/s` | Exact nonnegative decimal bytes per second as text | Exact decimal text | Decimal | Decimal |
| BinaryData, `binary` | `32 B` | Base64 text | binary | byte array | bytes |

When a listed native type is unavailable or cannot preserve the complete value, use the common representation in its column. A duration of 101 nanoseconds is preserved as 101 in that fallback. Use binary units for sizes and rates and at most two fractional digits in scaled magnitudes and percentages, omitting trailing zeros. This rounding affects display only. Duration admits signed values. Percentage stores a ratio and supports negative values and values above one. CalendarDate and TimeOfDay carry only their declared values. Timestamp retains its offset. A semantic version validates its prerelease and build identifiers. BinaryData captures a finite immutable copy of its bytes.

## API contract

These are C# signature extracts. Each concrete type implements ISemanticValue.Presentation. Constructors validate constraints before storing values.

```csharp
using System.Collections.Immutable;

public interface ISemanticValue
{
    IInlineContent Presentation { get; }
}

public readonly record struct ByteSize : ISemanticValue
{
    public ByteSize(long bytes);
    public long Bytes { get; }
    public IInlineContent Presentation { get; }
}

public readonly record struct Duration : ISemanticValue
{
    public Duration(long nanoseconds);
    public long Nanoseconds { get; }
    public IInlineContent Presentation { get; }
}

public readonly record struct Timestamp : ISemanticValue
{
    public Timestamp(DateTimeOffset value);
    public DateTimeOffset Value { get; }
    public IInlineContent Presentation { get; }
}

public readonly record struct CalendarDate : ISemanticValue
{
    public CalendarDate(DateOnly value);
    public DateOnly Value { get; }
    public IInlineContent Presentation { get; }
}

public readonly record struct TimeOfDay : ISemanticValue
{
    public TimeOfDay(TimeOnly value);
    public TimeOnly Value { get; }
    public IInlineContent Presentation { get; }
}

public sealed record SemanticVersion : ISemanticValue
{
    public SemanticVersion(string value);
    public string Value { get; }
    public IInlineContent Presentation { get; }
}

public readonly record struct Percentage : ISemanticValue
{
    public Percentage(decimal ratio);
    public decimal Ratio { get; }
    public IInlineContent Presentation { get; }
}

public readonly record struct TransferRate : ISemanticValue
{
    public TransferRate(decimal bytesPerSecond);
    public decimal BytesPerSecond { get; }
    public IInlineContent Presentation { get; }
}

public sealed class BinaryData : ISemanticValue
{
    public BinaryData(IEnumerable<byte> bytes);
    public ImmutableArray<byte> Bytes { get; }
    public IInlineContent Presentation { get; }
}
```

## Class diagram

```mermaid
classDiagram
    ISemanticValue <|.. ByteSize
    ISemanticValue <|.. Duration
    ISemanticValue <|.. Timestamp
    ISemanticValue <|.. CalendarDate
    ISemanticValue <|.. TimeOfDay
    ISemanticValue <|.. SemanticVersion
    ISemanticValue <|.. Percentage
    ISemanticValue <|.. TransferRate
    ISemanticValue <|.. BinaryData
    ISemanticValue ..> IInlineContent : presentation
```

## Example

```csharp
var table = new Table(
    [new Column("Size", field: "size")],
    Row.FromFields(new Dictionary<string, object?>
    {
        ["size"] = new ByteSize(2048)
    }));

table.Show();
```

The displayed cell is `2 KiB`. The original value remains a ByteSize. An explicit `Column.For<ByteSize>` formatter can choose the number of bytes and preserve that same original value.
