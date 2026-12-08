using System.Buffers;
using System.Collections.Immutable;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using R3Cli.Sessions;

namespace R3Cli;

/// <summary>Represents one presentation component and its named fields before serialization.</summary>
/// <param name="Kind">The component kind declared in the presentation schema.</param>
/// <param name="Fields">The captured fields of the component. The component kind is stored separately.</param>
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
        if (value is null)
            throw new ArgumentNullException(nameof(value));
        value.WriteDescription(writer);
    }
}
