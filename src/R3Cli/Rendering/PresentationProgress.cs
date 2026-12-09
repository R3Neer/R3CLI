using Spectre.Console;
using Spectre.Console.Rendering;

namespace R3Cli.Rendering;

internal sealed partial class PresentationRenderer
{
    private const int ProgressBarWidth = 20;

    private StaticLineLayout.Glyph SpinnerGlyph(PortableValue.Record? spinner, int width)
    {
        string[] frames = spinner?.Fields.GetValueOrDefault("frames") is PortableValue.Sequence custom
            ? [.. custom.Items.Cast<PortableValue.Text>().Select(frame => frame.Value)]
            : [.. Spinner.DefaultFrames.Select(frame => frame.Value)];

        var source = spinner?.Fields.GetValueOrDefault("source") as PortableValue.Record;
        int index = source is null ? 0 : StringField(source, "kind") switch
        {
            "timed" => 0,
            "selected" => checked((int)IntegerField(source, "index")),
            _ => throw new ArgumentException("Unsupported spinner frame source.")
        };

        if ((uint)index >= (uint)frames.Length)
            throw new ArgumentException("The selected spinner frame is out of range.");

        int reserved = frames.Max(Width);
        if (reserved > width || (UseAscii && frames.Any(frame => frame.Any(character => !char.IsAscii(character)))))
        {
            frames = [.. Spinner.AsciiFrames.Select(frame => frame.Value)];
            index %= frames.Length;
            reserved = frames.Max(Width);
        }

        string frame = frames[index];
        string padded = frame + new string(' ', reserved - Width(frame));
        return new StaticLineLayout.Glyph(padded, TokenStyle("accent.foreground"), reserved, false);
    }

    private IEnumerable<Segment[]> SpinnerRows(PortableValue.Record spinner, int width)
    {
        var glyph = SpinnerGlyph(spinner, width);
        yield return [new Segment(glyph.Text, glyph.Style)];
    }

    private IEnumerable<Segment[]> ProgressBarRows(PortableValue.Record progress, int width)
    {
        var (completed, total) = ProgressCounts(progress);
        yield return ProgressBarLine(completed, total, width);
    }

    private Segment[] ProgressBarLine(long completed, long total, int width)
    {
        int barWidth = Math.Min(width, ProgressBarWidth);
        int filled = total == 0 ? barWidth : (int)((decimal)completed * barWidth / total);
        var result = new List<Segment>(2);
        if (filled > 0)
            result.Add(new Segment(new string(UseAscii ? '=' : '━', filled), TokenStyle("text.foreground")));
        if (filled < barWidth)
            result.Add(new Segment(new string(UseAscii ? '-' : '─', barWidth - filled), SecondaryStyle));
        return [.. result];
    }

    private IEnumerable<Segment[]> TaskRows(PortableValue.Record task, int width)
    {
        var indicator = TaskIndicator(task, width);
        var titleStyle = TokenStyle("text.foreground");
        string title = EscapeDisplay(StringField(task, "title"));
        var progress = task.Fields.GetValueOrDefault("progress") as PortableValue.Record;
        var heading = new List<StaticLineLayout.Glyph> { indicator };
        int indent = indicator.Cells + 1 <= width / 2 ? indicator.Cells + 1 : 0;
        var (completed, total) = progress is not null ? ProgressCounts(progress) : (0L, 0L);
        if (title.Length > 0 || progress is not null)
        {
            if (indicator.Cells < width)
                heading.Add(new StaticLineLayout.Glyph(" ", Style.Plain, 1, false));
            heading.AddRange(StaticLineLayout.Text(title, titleStyle, width));
            if (progress is not null)
            {
                string unit = OptionalString(progress, "unit") is { } value ? " " + EscapeDisplay(value) : "";
                string separator = UseAscii ? " | " : " · ";
                int percentage = total == 0 ? 100 : (int)((decimal)completed * 100 / total);
                string counts = FormattableString.Invariant($"{completed}/{total}{unit}{separator}{percentage}%");
                if (title.Length > 0)
                    heading.Add(new StaticLineLayout.Glyph(" ", Style.Plain, 1, true));
                heading.AddRange(StaticLineLayout.Text(counts, titleStyle, width));
            }
        }

        foreach (var row in StaticLineLayout.Wrap(heading, "left", indent, availableWidth: width))
            yield return row;

        if (progress is not null)
        {
            var bar = ProgressBarLine(completed, total, width - indent);
            yield return AtIndent(bar, indent).Row!;
        }

        if (OptionalString(task, "detail") is { } detail)
        {
            foreach (var logical in EscapeDisplay(detail).Split('\n'))
                foreach (var row in StaticLineLayout.Wrap(StaticLineLayout.Text(logical, SecondaryStyle, width).ToList(),
                    "left", indent, indent, width))
                    yield return row;
        }

        if (task.Fields.GetValueOrDefault("diagnostic") is PortableValue.Record diagnostic)
        {
            foreach (var row in DiagnosticRows(diagnostic, width - indent))
                yield return AtIndent(row, indent).Row!;
        }
    }

    private StaticLineLayout.Glyph TaskIndicator(PortableValue.Record task, int width)
    {
        string state = StringField(task, "state");
        if (state == "running")
            return SpinnerGlyph(task.Fields.GetValueOrDefault("spinner") as PortableValue.Record, width);

        var (unicode, ascii, token) = state switch
        {
            "pending" => ("○", "o", "subtext.foreground"),
            "succeeded" => ("✓", "+", "success.symbol.foreground"),
            "failed" => ("×", "x", "failure.symbol.foreground"),
            "cancelled" => ("–", "-", "subtext.foreground"),
            _ => throw new ArgumentException($"Unsupported task state '{state}'.")
        };
        string marker = UseAscii ? ascii : unicode;
        return new StaticLineLayout.Glyph(marker, TokenStyle(token), Width(marker), false);
    }

    private IEnumerable<Segment[]> StagesRows(PortableValue.Record group, int width, int depth)
    {
        var title = TitleRows(StringField(group, "title"), width).ToArray();
        foreach (var row in title)
            yield return row;
        foreach (var row in RuleRows(depth <= 1 ? "─" : "-", HeadingRuleWidth(title, width)))
            yield return row;

        int childIndent = Math.Min(2, Math.Max(0, width - 8));
        foreach (var stage in Records(group, "stages"))
        {
            var items = Records(stage, "children")
                .SelectMany(child => BlockItems(child, depth + 1, childIndent, width));
            foreach (var row in CollapseMargins(items))
                yield return row;
        }
    }

    private static long IntegerField(PortableValue.Record record, string key) =>
        ((PortableValue.Integer)record.Fields[key]).Value;

    private static (long Completed, long Total) ProgressCounts(PortableValue.Record record) =>
        (IntegerField(record, "completed"), IntegerField(record, "total"));
}
