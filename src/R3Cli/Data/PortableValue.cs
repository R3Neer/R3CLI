using System.Collections.Immutable;
using System.Text.Json;

namespace R3Cli;

/// <summary>Represents one value in the portable data model shared across adapters.</summary>
internal abstract record PortableValue
{
    /// <summary>Writes this value in a component description.</summary>
    internal abstract void WriteDescription(Utf8JsonWriter writer);

    /// <summary>Represents an explicit null value.</summary>
    internal sealed record Null : PortableValue
    {
        /// <inheritdoc />
        internal override void WriteDescription(Utf8JsonWriter writer) => writer.WriteNullValue();
    }

    /// <summary>Represents a true or false value.</summary>
    /// <param name="Value">The boolean value.</param>
    internal sealed record Boolean(bool Value) : PortableValue
    {
        /// <inheritdoc />
        internal override void WriteDescription(Utf8JsonWriter writer) => writer.WriteBooleanValue(Value);
    }

    /// <summary>Represents an exact signed 64-bit integer.</summary>
    /// <param name="Value">The exact signed 64-bit value.</param>
    internal sealed record Integer(long Value) : PortableValue
    {
        /// <inheritdoc />
        internal override void WriteDescription(Utf8JsonWriter writer) => writer.WriteNumberValue(Value);
    }

    /// <summary>Represents a double-precision floating-point value.</summary>
    /// <param name="Value">The double-precision value.</param>
    internal sealed record Float64(double Value) : PortableValue
    {
        /// <inheritdoc />
        internal override void WriteDescription(Utf8JsonWriter writer) => writer.WriteNumberValue(Value);
    }

    /// <summary>Represents a string value.</summary>
    /// <param name="Value">The string value.</param>
    internal sealed record Text(string Value) : PortableValue
    {
        /// <inheritdoc />
        internal override void WriteDescription(Utf8JsonWriter writer) => writer.WriteStringValue(Value);
    }

    /// <summary>Represents ordered items.</summary>
    /// <param name="Items">The portable values in order.</param>
    internal sealed record Sequence(ImmutableArray<PortableValue> Items) : PortableValue
    {
        /// <inheritdoc />
        internal override void WriteDescription(Utf8JsonWriter writer)
        {
            writer.WriteStartArray();
            foreach (var item in Items)
                Description.Write(writer, item);
            writer.WriteEndArray();
        }
    }

    /// <summary>Represents named fields with portable values.</summary>
    /// <param name="Fields">The immutable map of named fields.</param>
    internal sealed record Record(ImmutableDictionary<string, PortableValue> Fields) : PortableValue
    {
        /// <inheritdoc />
        internal override void WriteDescription(Utf8JsonWriter writer)
        {
            writer.WriteStartObject();
            WriteFields(writer);
            writer.WriteEndObject();
        }

        /// <summary>Writes the fields in ordinal order within an open object.</summary>
        internal void WriteFields(Utf8JsonWriter writer)
        {
            foreach (var (key, value) in Fields.OrderBy(field => field.Key, StringComparer.Ordinal))
            {
                writer.WritePropertyName(key);
                Description.Write(writer, value);
            }
        }
    }

    /// <summary>Represents a named case and its fields.</summary>
    /// <param name="Kind">The name of the selected case.</param>
    /// <param name="Fields">The fields associated with the selected case.</param>
    internal sealed record Variant(string Kind, Record Fields) : PortableValue
    {
        /// <inheritdoc />
        internal override void WriteDescription(Utf8JsonWriter writer)
        {
            writer.WriteStartObject();
            writer.WriteString("kind", Kind);
            Fields.WriteFields(writer);
            writer.WriteEndObject();
        }
    }

    /// <summary>Represents a tagged value with a known domain interpretation.</summary>
    /// <param name="Type">The registered semantic type name.</param>
    /// <param name="Value">The portable representation of the underlying semantic value.</param>
    internal sealed record Semantic(string Type, PortableValue Value) : PortableValue
    {
        /// <inheritdoc />
        internal override void WriteDescription(Utf8JsonWriter writer)
        {
            writer.WriteStartObject();
            writer.WriteString("$type", Type);
            writer.WritePropertyName("value");
            Description.Write(writer, Value);
            writer.WriteEndObject();
        }
    }
}
