using R3Cli;
using System.Collections.Immutable;
using System.Text.Json;

internal static partial class ContractCases
{
    internal static void StructuredPlainTaggedValuesRoundTripExactly()
    {
        var fraction = Math.BitIncrement(1.0);
        var plainValue = ResultRecord(
            ("Largest", new PortableValue.Integer(long.MaxValue)),
            ("Smallest", new PortableValue.Integer(long.MinValue)),
            ("precision", new PortableValue.Float64(fraction)),
            ("flag", new PortableValue.Boolean(true)),
            ("unset", new PortableValue.Null()),
            ("kind", new PortableValue.Text("ordinary record")),
            ("ordered", new PortableValue.Sequence([
                new PortableValue.Text("first"), new PortableValue.Text("second"), new PortableValue.Text("first")
            ])));
        var plain = new StructuredResult(plainValue);
        var envelope = ReadResultEnvelope(plain);
        Check(envelope.GetProperty("version").GetInt32() == 1, "The portable envelope must declare version 1.");
        Check(!envelope.TryGetProperty("schema", out _), "Untyped data must not acquire an inferred schema.");
        var data = envelope.GetProperty("data");
        Check(data.GetProperty("Largest").GetRawText() == "9223372036854775807", "Int64.MaxValue lost precision.");
        Check(data.GetProperty("Smallest").GetInt64() == long.MinValue, "Int64.MinValue lost precision.");
        Check(data.GetProperty("precision").GetDouble() == fraction, "A finite double must round-trip exactly.");
        Check(data.GetProperty("flag").GetBoolean(), "The boolean was not preserved.");
        Check(data.GetProperty("unset").ValueKind == JsonValueKind.Null, "The explicit null was lost.");
        Check(data.GetProperty("ordered").EnumerateArray().Select(value => value.GetString())
                  .SequenceEqual(["first", "second", "first"]), "Array order and repetitions must be preserved.");
        Check(StructuredResult.FromJson(plain.ToJson()).Data is PortableValue.Record plainDecoded &&
              plainDecoded.Fields["kind"] is PortableValue.Text { Value: "ordinary record" } &&
              plainDecoded.Fields["Largest"] is PortableValue.Integer { Value: long.MaxValue },
              "An ordinary kind field must not infer a variant or change numeric types.");

        var semantic = new StructuredResult(new PortableValue.Semantic("bytesize", new PortableValue.Integer(2048)));
        var semanticData = ReadResultEnvelope(semantic).GetProperty("data");
        Check(semanticData.GetProperty("$type").GetString() == "bytesize" &&
              semanticData.GetProperty("value").GetInt64() == 2048, "An undeclared semantic value must carry its tag.");
        Check(StructuredResult.FromJson(semantic.ToJson()).Data is
              PortableValue.Semantic { Type: "bytesize", Value: PortableValue.Integer { Value: 2048 } },
              "The tag must decode to ByteSize's semantic representation.");

        var reserved = new StructuredResult(ResultRecord(
            ("$type", new PortableValue.Text("bytesize")), ("value", new PortableValue.Integer(2048))));
        var escaped = ReadResultEnvelope(reserved).GetProperty("data");
        Check(escaped.GetProperty("$type").GetString() == "record", "The exact reserved record shape must be escaped.");
        Check(escaped.GetProperty("value").GetProperty("$type").GetString() == "bytesize",
              "Escaping a record must preserve the application's original keys and values.");
        Check(StructuredResult.FromJson(reserved.ToJson()).Data is PortableValue.Record ordinary &&
              ordinary.Fields["$type"] is PortableValue.Text { Value: "bytesize" } &&
              ordinary.Fields["value"] is PortableValue.Integer { Value: 2048 },
              "The escaped ordinary record must not decode as a semantic value.");
    }

    internal static void StructuredSchemaRejectsMistypesAndRequiresLocalResolution()
    {
        var integer = ResultSchema.Parse("""{"type":"integer"}""");
        RejectStructured(
            () => new StructuredResult(new PortableValue.Text("42"), integer).ToJson(),
            "Writing a string through an integer schema must fail.");
        RejectStructured(
            () => StructuredResult.FromJson("""{"version":1,"schema":{"type":"integer"},"data":"42"}"""),
            "Reading a string through an integer schema must fail.");
        RejectStructured(
            () => StructuredResult.FromJson(
                """{"version":1,"schema":{"type":"bytesize"},"data":{"$type":"duration","value":2048}}"""),
            "A tagged value must agree with the inline field schema.");
        RejectStructured(
            () => StructuredResult.FromJson("""{"version":1,"data":{"$type":"unknown","value":0}}"""),
            "An unknown reserved tag must fail instead of being decoded as an ordinary record.");
        RejectStructured(
            () => StructuredResult.FromJson("""{"version":1,"data":9223372036854775808}"""),
            "An out-of-range untyped integer must not silently become float64.");

        var nullableField =
            """{"type":"record","fields":{"name":{"type":"nullable","value":{"type":"string"}}}}""";
        RejectStructured(
            () => StructuredResult.FromJson($$$"""{"version":1,"schema":{{{nullableField}}},"data":{}}"""),
            "A nullable field still requires explicit presence.");
        var nulled = StructuredResult.FromJson(
            $$$"""{"version":1,"schema":{{{nullableField}}},"data":{"name":null}}""");
        Check(nulled.Data is PortableValue.Record withNull && withNull.Fields["name"] is PortableValue.Null,
              "The explicit nullable field must preserve null.");
        RejectStructured(
            () => ResultSchema.Parse("""{"type":"record","fields":{},"optional":["undeclared"]}"""),
            "An optional field must be declared in its record schema.");

        var union = """{"type":"union","options":[{"type":"integer"},{"type":"bytesize"}]}""";
        RejectStructured(
            () => StructuredResult.FromJson($$"""{"version":1,"schema":{{union}},"data":1}"""),
            "A positive integer matching both alternatives must not be resolved by option order.");
        var unambiguous = StructuredResult.FromJson($$"""{"version":1,"schema":{{union}},"data":-1}""");
        Check(unambiguous.Data is PortableValue.Integer { Value: -1 },
              "A unique union alternative must be selected by value.");

        const string schemaId = "urn:r3cli-test:bytes:v1";
        const string byIdJson = """{"version":1,"schema":"urn:r3cli-test:bytes:v1","data":2048}""";
        RejectStructured(() => StructuredResult.FromJson(byIdJson), "Schema identifiers require a local resolver.");
        RejectStructured(() => StructuredResult.FromJson(byIdJson, _ => null), "An unknown schema ID must fail.");
        RejectStructured(
            () => new StructuredResult(new PortableValue.Integer(2048), SchemaId: schemaId).ToJson(),
            "Writing by schema ID requires its resolved schema for validation.");

        var bytes = ResultSchema.Parse("""{"type":"bytesize"}""");
        var resolvedId = "";
        var resolved = StructuredResult.FromJson(byIdJson, identifier =>
        {
            resolvedId = identifier;
            return identifier == schemaId ? bytes : null;
        });
        Check(resolvedId == schemaId && resolved.SchemaId == schemaId, "The local resolver must receive the original ID.");
        Check(resolved.Data is PortableValue.Semantic { Type: "bytesize", Value: PortableValue.Integer { Value: 2048 } },
              "The resolved schema must be applied to the data.");
        var reencoded = ReadResultEnvelope(resolved);
        Check(reencoded.GetProperty("schema").GetString() == schemaId &&
              reencoded.GetProperty("data").GetInt64() == 2048, "Re-encoding must preserve the schema ID and typed number.");
    }

    internal static void StructuredVariantsSelectOnlyTheDeclaredCase()
    {
        var schema = ResultSchema.Parse(
            """
            {
              "type":"variant",
              "cases":{
                "completed":{"type":"record","fields":{"files":{"type":"sequence","items":{"type":"string"}}}},
                "unavailable":{"type":"record","fields":{"path":{"type":"string"},"reason":{"type":"string"}}}
              }
            }
            """);
        var completed = new StructuredResult(
            new PortableValue.Variant("completed", ResultRecord(("files", new PortableValue.Sequence([])))), schema);
        var empty = ReadResultEnvelope(completed).GetProperty("data");
        Check(empty.GetProperty("kind").GetString() == "completed" && empty.GetProperty("files").GetArrayLength() == 0,
              "An empty successful variant must retain its discriminator and empty files.");

        var unavailable = new StructuredResult(new PortableValue.Variant("unavailable", ResultRecord(
            ("path", new PortableValue.Text("projects/demo")), ("reason", new PortableValue.Text("Missing root")))), schema);
        var decoded = StructuredResult.FromJson(unavailable.ToJson()).Data;
        Check(decoded is PortableValue.Variant { Kind: "unavailable", Fields: var payload } &&
              payload.Fields["path"] is PortableValue.Text { Value: "projects/demo" } &&
              payload.Fields["reason"] is PortableValue.Text { Value: "Missing root" },
              "Variant decoding must use its selected payload instead of guessing a record shape.");
        RejectStructured(
            () => new StructuredResult(new PortableValue.Variant("unknown", ResultRecord()), schema).ToJson(),
            "An undeclared variant cannot be encoded.");
        RejectStructured(
            () => new StructuredResult(new PortableValue.Variant("unavailable", ResultRecord(
                ("files", new PortableValue.Sequence([])))), schema).ToJson(),
            "The fields of one variant must not satisfy another variant.");
    }

    internal static void StructuredTableRetainsOriginalRowsAndHiddenFields()
    {
        var column = Column.For<ByteSize>("Visible size label", field: "size",
            presentation: _ => (IInlineContent)new Text("Custom presentation size"));
        var row = Row.FromFields(new Dictionary<string, object?>
        {
            ["Name"] = "demo.jar",
            ["size"] = new ByteSize(2048),
            ["hidden"] = true,
        });
        var table = new Table(new[] { column }, row);
        var visual = Describe(table);
        Check(visual.GetProperty("rows")[0][0].GetProperty("text").GetString() == "Custom presentation size",
              "The fixture must display something different from the original ByteSize.");

        var untyped = ReadResultEnvelope(StructuredResult.FromTable(table)).GetProperty("data")[0];
        Check(untyped.GetProperty("size").GetProperty("$type").GetString() == "bytesize" &&
              untyped.GetProperty("size").GetProperty("value").GetInt64() == 2048,
              "Without a schema, the source ByteSize must retain its type and number.");

        var schema = ResultSchema.Parse(
            """{"type":"sequence","items":{"type":"record","fields":{"Name":{"type":"string"},"size":{"type":"bytesize"}}}}""");
        var typed = ReadResultEnvelope(StructuredResult.FromTable(table, schema));
        var typedRow = typed.GetProperty("data")[0];
        Check(typedRow.GetProperty("Name").GetString() == "demo.jar" &&
              typedRow.GetProperty("hidden").GetBoolean(), "Undisplayed source fields and spelling must be retained.");
        Check(typedRow.GetProperty("size").GetInt64() == 2048, "The declared ByteSize stores original bytes.");
        Check(!typedRow.TryGetProperty("Visible size label", out _), "A column header must not invent a structured field.");
        Check(typed.GetProperty("schema").GetProperty("items").GetProperty("fields").GetProperty("size")
                  .GetProperty("type").GetString() == "bytesize", "The original semantic type belongs in the schema.");

        var positional = new Table(new[] { "Shown" }, new Row("demo", long.MaxValue));
        var positionalRow = ReadResultEnvelope(StructuredResult.FromTable(positional)).GetProperty("data")[0];
        Check(positionalRow.ValueKind == JsonValueKind.Array && positionalRow[0].GetString() == "demo" &&
              positionalRow[1].GetInt64() == long.MaxValue, "Positional source rows and hidden values must remain arrays.");
    }

    internal static void StructuredTreePreservesNodeFieldsAndChildOrder()
    {
        var node = new FixtureDataNode("root", 1,
        [
            new FixtureDataNode("left", 2, [new FixtureDataNode("leaf", long.MaxValue, [])]),
            new FixtureDataNode("right", 3, []),
        ]);
        var tree = Tree.From(
            node,
            data: entry => new Dictionary<string, object?>
            {
                ["name"] = entry.Name,
                ["id"] = entry.Id,
                ["children"] = "application field",
            },
            children: entry => entry.Children,
            presentation: _ => new Line("Rendered only"));
        var result = StructuredResult.FromTree(tree);
        var root = ReadResultEnvelope(result).GetProperty("data");
        Check(root.GetProperty("data").GetProperty("name").GetString() == "root", "The root retains original fields.");
        Check(root.GetProperty("data").GetProperty("children").GetString() == "application field",
              "The structural children list must not overwrite an application field with the same name.");
        var children = root.GetProperty("children");
        Check(children.GetArrayLength() == 2 &&
              children[0].GetProperty("data").GetProperty("name").GetString() == "left" &&
              children[1].GetProperty("data").GetProperty("name").GetString() == "right", "Sibling order must be retained.");
        var leaf = children[0].GetProperty("children")[0];
        Check(leaf.GetProperty("data").GetProperty("name").GetString() == "leaf" &&
              leaf.GetProperty("data").GetProperty("id").GetInt64() == long.MaxValue &&
              leaf.GetProperty("children").GetArrayLength() == 0, "Leaves must retain their data and empty child lists.");
        Excludes(result.ToJson(), "Rendered only");
    }

    static PortableValue.Record ResultRecord(params (string Name, PortableValue Value)[] fields) =>
        new(fields.ToImmutableDictionary(field => field.Name, field => field.Value, StringComparer.Ordinal));

    static JsonElement ReadResultEnvelope(StructuredResult result)
    {
        using var document = JsonDocument.Parse(result.ToJson());
        return document.RootElement.Clone();
    }

    static void RejectStructured(Action action, string message)
    {
        try
        {
            action();
        }
        catch (Exception exception) when (exception is ArgumentException or FormatException or JsonException
                                          or InvalidOperationException or InvalidDataException or OverflowException)
        {
            return;
        }
        throw new Exception(message);
    }
}
