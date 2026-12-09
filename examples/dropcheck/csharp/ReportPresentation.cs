using R3Cli;

namespace Dropcheck;

internal static class ReportPresentation
{
    internal static readonly TabLeader Leader = new(18, new Symbol("."));

    internal static View Create(DeliveryReport report)
    {
        var manifest = report.Manifest;
        string title = manifest.Title;
        var columns = new Column[]
        {
            new("File", field: "path"),
            new("Size", field: "size", alignment: Alignment.Right),
            Column.For<string>("Status", field: "kind", presentation: value => StatusText(value))
        };
        var table = new Table(columns, report.Files.Select(file => Row.FromFields(ReportData.FileFields(file))));

        var root = Folder.From(title, report.Files);
        var tree = Tree.From<TreeEntry>(root, node => node.Fields, node => node.Children, node => node.Presentation);
        var details = new View(
            new Section("Files", report.Files.Count, table),
            new Section("Hierarchy", tree));

        return new View(
            new Banner(title, new Symbol("=")),
            new Title("Delivery summary"),
            new Line(new Text("Dropcheck "), new Subtext("· "), ColoredText.FromToken("Offline delivery", "accent.foreground")),
            new Field("Version", new SemanticVersion(manifest.Version), Leader),
            new Field("Created", new Timestamp(manifest.CreatedAt), Leader),
            new Field("Delivery date", new CalendarDate(manifest.DeliveryDate), Leader),
            new Field("Cutoff", new TimeOfDay(manifest.Cutoff), Leader),
            new Field("Total size", new ByteSize(manifest.TotalSize), Leader),
            new BlankLine(),
            new Separator(),
            new Section("Delivery", details),
            Outcome(report));
    }

    private static View Outcome(DeliveryReport report)
    {
        if (report.Operation == Operation.Inspect)
            return new View(new Info("Manifest inspected."), new ColoredInfo("Files have not been opened."));

        if (!report.HasIssues)
            return new View(new Success("Delivery verified."), new ColoredSuccess("All declared files match."));

        List<IComponent> messages =
        [
            new Warning("The delivery did not pass verification."),
            new ColoredWarning("Review the file diagnostics below.")
        ];
        foreach (var file in report.Files.Where(file => file.Code is not null))
        {
            var help = HelpPages.DiagnosticFor(file.Code!);
            messages.Add(new Diagnostic(DiagnosticLevel.Warning, help.Code,
                $"{file.File.Path}: {help.Cause}", recovery: new Command($"dropcheck explain {help.Code}")));
        }
        messages.Add(new LiteralBlock(HelpPages.ManifestEntry));
        return new View(messages);
    }

    private static string StatusText(string kind) => char.ToUpperInvariant(kind[0]) + kind[1..];

    private abstract class TreeEntry
    {
        internal abstract IReadOnlyDictionary<string, object?> Fields { get; }
        internal abstract IEnumerable<TreeEntry> Children { get; }
        internal abstract Line Presentation { get; }
    }

    private sealed class Folder(string name) : TreeEntry
    {
        private readonly Dictionary<string, Folder> _folders = new(StringComparer.OrdinalIgnoreCase);
        private readonly List<TreeEntry> _children = [];

        internal override IReadOnlyDictionary<string, object?> Fields =>
            new Dictionary<string, object?> { ["kind"] = "folder", ["name"] = name };
        internal override IEnumerable<TreeEntry> Children => _children;
        internal override Line Presentation => new(ColoredText.FromToken(name + "/", "accent.foreground"));

        internal static Folder From(string title, IReadOnlyList<FileResult> files)
        {
            var root = new Folder(title);
            foreach (var file in files)
            {
                string[] segments = file.File.Path.Split('/');
                var current = root;
                foreach (string segment in segments.AsSpan(0, segments.Length - 1))
                    current = current.GetFolder(segment);

                current._children.Add(new FileEntry(segments[^1], file));
            }
            return root;
        }

        private Folder GetFolder(string segment)
        {
            if (_folders.TryGetValue(segment, out var item))
                return item;

            var folder = new Folder(segment);
            _folders.Add(segment, folder);
            _children.Add(folder);
            return folder;
        }
    }

    private sealed class FileEntry(string name, FileResult file) : TreeEntry
    {
        internal override IReadOnlyDictionary<string, object?> Fields => ReportData.FileFields(file);
        internal override IEnumerable<TreeEntry> Children => [];
        internal override Line Presentation => new(name, new Subtext($" ({StatusText(file.Kind)})"));
    }
}
