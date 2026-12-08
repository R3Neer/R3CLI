using System.Collections.Immutable;
using System.Text.Json;
using R3Cli;

namespace R3Cli.Bridge;

internal static partial class PresentationInput
{
    private static void ReadSpinner(JsonElement component, ImmutableDictionary<string, PortableValue>.Builder fields)
    {
        CheckFields(component, ["kind", "source"], ["frames"]);
        var source = component.GetProperty("source");
        var mode = GetString(source, "kind");
        FrameSource framesSource;
        switch (mode)
        {
            case "timed":
                CheckFields(source, ["kind", "intervalMs"]);
                framesSource = new TimedFrames(source.GetProperty("intervalMs").GetInt32());
                break;
            case "selected":
                CheckFields(source, ["kind", "index"]);
                framesSource = new SelectedFrame(source.GetProperty("index").GetInt32());
                break;
            default:
                throw new ArgumentException("Unsupported frame source.");
        }

        Spinner spinner = component.TryGetProperty("frames", out var frames)
            ? new Spinner(frames.EnumerateArray().Select(frame =>
                new Symbol(frame.GetString() ?? throw new ArgumentException("A spinner frame must be text."))), framesSource)
            : new Spinner(framesSource);
        foreach (var (key, value) in spinner.ToDescription().Fields.Fields)
            fields.Add(key, value);
    }

    private static void ReadTaskDisplay(
        JsonElement component,
        ImmutableDictionary<string, PortableValue>.Builder fields,
        bool hasProgress)
    {
        CheckFields(component, hasProgress ? ["kind", "title", "state", "progress"] : ["kind", "title", "state"],
            ["detail", "spinner", "diagnostic"]);
        fields.Add("title", new PortableValue.Text(GetSingleLine(component, "title")));
        string state = GetString(component, "state");
        if (state is not ("pending" or "running" or "succeeded" or "failed" or "cancelled"))
            throw new ArgumentException("Invalid task state.");
        fields.Add("state", new PortableValue.Text(state));

        if (component.TryGetProperty("detail", out _))
            fields.Add("detail", new PortableValue.Text(GetString(component, "detail")));
        if (component.TryGetProperty("spinner", out var spinner))
            fields.Add("spinner", ReadComponent(spinner, Placement.Spinner));
        if (component.TryGetProperty("diagnostic", out var diagnostic))
            fields.Add("diagnostic", ReadComponent(diagnostic, Placement.Diagnostic));
        if (hasProgress)
        {
            var progress = component.GetProperty("progress");
            CheckFields(progress, ["completed", "total"], ["unit"]);
            var values = ImmutableDictionary.CreateBuilder<string, PortableValue>(StringComparer.Ordinal);
            ReadCounts(progress, values);
            if (progress.TryGetProperty("unit", out _))
            {
                string unit = GetString(progress, "unit");
                if (string.IsNullOrWhiteSpace(unit))
                    throw new ArgumentException("A progress unit must contain text.");
                values.Add("unit", new PortableValue.Text(unit));
            }
            fields.Add("progress", new PortableValue.Record(values.ToImmutable()));
        }
    }

    private static void ReadCounts(JsonElement component, ImmutableDictionary<string, PortableValue>.Builder fields)
    {
        long completed = component.GetProperty("completed").GetInt64();
        long total = component.GetProperty("total").GetInt64();
        if (completed < 0 || total < 0 || completed > total)
            throw new ArgumentException("Progress requires 0 <= completed <= total.");
        fields.Add("completed", new PortableValue.Integer(completed));
        fields.Add("total", new PortableValue.Integer(total));
    }

    private static void ReadStages(JsonElement component, ImmutableDictionary<string, PortableValue>.Builder fields)
    {
        CheckFields(component, ["kind", "title", "stages"]);
        fields.Add("title", new PortableValue.Text(GetSingleLine(component, "title")));
        fields.Add("stages", new PortableValue.Sequence([
            .. component.GetProperty("stages").EnumerateArray().Select(stage =>
            {
                CheckFields(stage, ["kind", "children"]);
                if (GetString(stage, "kind") != "view")
                    throw new ArgumentException("Expected a stage view.");
                var children = stage.GetProperty("children");
                if (children.GetArrayLength() != 1)
                    throw new ArgumentException("A stage view needs one task display.");
                var task = ReadComponent(children[0], Placement.Task);
                return (PortableValue)new PortableValue.Record(ImmutableDictionary<string, PortableValue>.Empty
                    .Add("kind", new PortableValue.Text("view"))
                    .Add("children", new PortableValue.Sequence([task])));
            })
        ]));
    }
}
