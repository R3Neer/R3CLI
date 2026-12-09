using System.Buffers;
using System.Collections.Immutable;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using R3Cli.Sessions;

namespace R3Cli;

/// <summary>A captured presentation that components can return from an existing composition.</summary>
/// <remarks>Create a description by calling <see cref="IComponent.ToDescription"/> on a component.</remarks>
public sealed record ComponentDescription
{
    /// <summary>Captures the renderer kind and fields used to render a component.</summary>
    internal ComponentDescription(string kind, PortableValue.Record fields)
    {
        Kind = kind;
        Fields = fields;
    }

    /// <summary>Gets the component kind declared by the presentation schema.</summary>
    internal string Kind { get; }

    /// <summary>Gets or replaces the captured fields separately from the kind.</summary>
    internal PortableValue.Record Fields { get; init; }
}

/// <summary>Constructs and serializes the renderer's captured presentation model.</summary>

internal static class Description
{
    /// <summary>Creates a description from renderer fields with ordinal keys.</summary>
    internal static ComponentDescription Create(string kind, params (string Key, PortableValue Value)[] fields) =>
        new(kind, new(fields.ToImmutableDictionary(field => field.Key, field => field.Value, StringComparer.Ordinal)));

    /// <summary>Adds the component kind to its fields and preserves binding metadata.</summary>
    internal static PortableValue.Record AsRecord(ComponentDescription component)
    {
        var record = new PortableValue.Record(component.Fields.Fields.Add("kind", new PortableValue.Text(component.Kind)));
        BoundDescriptions.Copy(component.Fields, record);
        return record;
    }

    /// <summary>Encodes a component in the versioned presentation document.</summary>
    internal static string ToJson(ComponentDescription component) =>
        Json(writer =>
        {
            writer.WriteStartObject();
            writer.WriteNumber("version", 1);
            writer.WritePropertyName("component");
            Write(writer, AsRecord(component));
            writer.WriteEndObject();
        });

    /// <summary>Writes one JSON value to a UTF-8 buffer and returns its text.</summary>
    internal static string Json(Action<Utf8JsonWriter> write)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer, new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
            write(writer);
        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }

    /// <summary>Writes a value in the presentation description format.</summary>
    internal static void Write(Utf8JsonWriter writer, PortableValue value)
    {
        if (value is null)
            throw new ArgumentNullException(nameof(value));
        value.WriteDescription(writer);
    }
}
