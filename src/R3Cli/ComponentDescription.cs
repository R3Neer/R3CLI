using System.Buffers;
using System.Collections.Immutable;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace R3Cli;

public abstract record PortableValue
{
    public sealed record Null : PortableValue;
    public sealed record Boolean(bool Value) : PortableValue;
    public sealed record Integer(long Value) : PortableValue;
    public sealed record Float64(double Value) : PortableValue;
    public sealed record Text(string Value) : PortableValue;
    public sealed record Sequence(ImmutableArray<PortableValue> Items) : PortableValue;
    public sealed record Record(ImmutableDictionary<string, PortableValue> Fields) : PortableValue;
    public sealed record Variant(string Kind, Record Fields) : PortableValue;
    public sealed record Semantic(string Type, PortableValue Value) : PortableValue;
}

public sealed record ComponentDescription(string Kind, PortableValue.Record Fields);

internal static class Description
{
    internal static ComponentDescription Create(string kind, params (string Key, PortableValue Value)[] fields) =>
        new(kind, new(fields.ToImmutableDictionary(field => field.Key, field => field.Value, StringComparer.Ordinal)));

    internal static PortableValue.Record AsRecord(ComponentDescription component)
    {
        var record = new PortableValue.Record(component.Fields.Fields.Add("kind", new PortableValue.Text(component.Kind)));
        BoundDescriptions.Copy(component.Fields, record);
        return record;
    }

    internal static string ToJson(ComponentDescription component) =>
        Json(writer =>
        {
            writer.WriteStartObject();
            writer.WriteNumber("version", 1);
            writer.WritePropertyName("component");
            Write(writer, AsRecord(component));
            writer.WriteEndObject();
        });

    internal static string Json(Action<Utf8JsonWriter> write)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer, new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
            write(writer);
        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }

    internal static void Write(Utf8JsonWriter writer, PortableValue value)
    {
        switch (value)
        {
            case PortableValue.Null: writer.WriteNullValue(); break;
            case PortableValue.Boolean item: writer.WriteBooleanValue(item.Value); break;
            case PortableValue.Integer item: writer.WriteNumberValue(item.Value); break;
            case PortableValue.Float64 item: writer.WriteNumberValue(item.Value); break;
            case PortableValue.Text item: writer.WriteStringValue(item.Value); break;
            case PortableValue.Sequence item:
                writer.WriteStartArray();
                foreach (var child in item.Items)
                    Write(writer, child);
                writer.WriteEndArray();
                break;
            case PortableValue.Record item:
                writer.WriteStartObject();
                WriteFields(writer, item);
                writer.WriteEndObject();
                break;
            case PortableValue.Variant item:
                writer.WriteStartObject();
                writer.WriteString("kind", item.Kind);
                WriteFields(writer, item.Fields);
                writer.WriteEndObject();
                break;
            case PortableValue.Semantic item:
                writer.WriteStartObject();
                writer.WriteString("$type", item.Type);
                writer.WritePropertyName("value");
                Write(writer, item.Value);
                writer.WriteEndObject();
                break;
            default:
                throw new ArgumentException("Unsupported portable value.", nameof(value));
        }
    }

    private static void WriteFields(Utf8JsonWriter writer, PortableValue.Record record)
    {
        foreach (var (key, value) in record.Fields.OrderBy(field => field.Key, StringComparer.Ordinal))
        {
            writer.WritePropertyName(key);
            Write(writer, value);
        }
    }
}
