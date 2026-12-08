using System.Collections.Immutable;

namespace R3Cli;

public sealed class Help : IComponent
{
    private readonly ImmutableArray<HelpSection> _allSections;
    private readonly ImmutableArray<HelpSection> _sections;
    private readonly bool _showDescription;

    public Help(string description, params IEnumerable<HelpSection> sections)
    {
        ArgumentNullException.ThrowIfNull(description);
        TextValidation.RequireUnicode(description);
        ArgumentNullException.ThrowIfNull(sections);

        _allSections = [.. sections];
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var section in _allSections)
        {
            if (section is null)
                throw new ArgumentException("A help section cannot be null.", nameof(sections));
            if (!ids.Add(section.Id))
                throw new ArgumentException($"Duplicate help section '{section.Id}'.", nameof(sections));
            RejectBanners(section.Children);
        }

        Description = description;
        _sections = _allSections;
        _showDescription = true;
    }

    private Help(string description, ImmutableArray<HelpSection> allSections, ImmutableArray<HelpSection> selected)
    {
        Description = description;
        _allSections = allSections;
        _sections = selected;
    }

    public string Description { get; }
    public IReadOnlyList<HelpSection> Sections => _sections;

    public Help SelectSections(params IEnumerable<string> ids)
    {
        ArgumentNullException.ThrowIfNull(ids);
        var selected = new HashSet<string>(StringComparer.Ordinal);
        foreach (var id in ids)
        {
            HelpSection.ValidateId(id);
            if (!_allSections.Any(section => section.Id == id))
                throw UnknownSection(id, _allSections);
            selected.Add(id);
        }

        if (selected.Count == 0)
            return _showDescription ? this : new Help(Description, _allSections);
        return new Help(Description, _allSections, [.. _allSections.Where(section => selected.Contains(section.Id))]);
    }

    public Help Configure(Action<HelpBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        var builder = new HelpBuilder(_allSections);
        configure(builder);
        var page = new Help(Description, builder.Freeze());
        return _showDescription ? page : page.SelectSections(_sections.Select(section => section.Id));
    }

    public ComponentDescription ToDescription() => DescribeWithSections(ContentCapture.Describe(_sections));

    internal ComponentDescription DescribeWithSections(PortableValue.Sequence sections) =>
        _showDescription && Description.Length != 0
            ? R3Cli.Description.Create("help", ("sections", sections), ("description", new PortableValue.Text(Description)))
            : R3Cli.Description.Create("help", ("sections", sections));

    internal static ArgumentException UnknownSection(string id, IEnumerable<HelpSection> sections) =>
        new($"Unknown or unavailable help section '{id}'. Available sections: {string.Join(", ", sections.Select(section => section.Id))}.");

    internal static void RejectBanners(IEnumerable<IComponent> content)
    {
        foreach (var component in content)
        {
            switch (component)
            {
                case Banner:
                    throw new ArgumentException("Help content cannot contain a banner.", nameof(content));
                case Section section:
                    RejectBanners(section.Children);
                    break;
                case View view:
                    RejectBanners(view.InitialContent);
                    break;
            }
        }
    }
}

public abstract class HelpSection : Section
{
    protected HelpSection(string id, string title, params IEnumerable<ComponentInput> children) : base(title, children)
    {
        ValidateId(id);
        Id = id;
    }

    protected HelpSection(string id, string title, IEnumerable<IComponent> children) : base(title, children)
    {
        ValidateId(id);
        Id = id;
    }

    public string Id { get; }

    internal static void ValidateId(string id)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ContentCapture.RequireSingleLine(id, nameof(id));
    }

    internal sealed override ComponentDescription DescribeWithChildren(PortableValue.Sequence children)
    {
        var section = base.DescribeWithChildren(children);
        return new ComponentDescription("help-section",
            new PortableValue.Record(section.Fields.Fields.Add("id", new PortableValue.Text(Id))));
    }
}

public sealed class UsageSection : HelpSection
{
    internal const string Identifier = "usage";

    public UsageSection(params IEnumerable<ComponentInput> children) : base(Identifier, "Usage", children) { }
    public UsageSection(IEnumerable<IComponent> children) : base(Identifier, "Usage", children) { }
}

public sealed class SubcommandsSection : HelpSection
{
    internal const string Identifier = "subcommands";

    public SubcommandsSection(params IEnumerable<ComponentInput> children) : base(Identifier, "Subcommands", children) { }
    public SubcommandsSection(IEnumerable<IComponent> children) : base(Identifier, "Subcommands", children) { }
}

public sealed class ParametersSection : HelpSection
{
    internal const string Identifier = "parameters";

    public ParametersSection(params IEnumerable<ComponentInput> children) : base(Identifier, "Parameters", children) { }
    public ParametersSection(IEnumerable<IComponent> children) : base(Identifier, "Parameters", children) { }
}

public sealed class OptionsSection : HelpSection
{
    internal const string Identifier = "options";

    public OptionsSection(params IEnumerable<ComponentInput> children) : base(Identifier, "Options", children) { }
    public OptionsSection(IEnumerable<IComponent> children) : base(Identifier, "Options", children) { }
}

public sealed class ExamplesSection : HelpSection
{
    internal const string Identifier = "examples";

    public ExamplesSection(params IEnumerable<ComponentInput> children) : base(Identifier, "Examples", children) { }
    public ExamplesSection(IEnumerable<IComponent> children) : base(Identifier, "Examples", children) { }
}

public sealed class InputOutputSection : HelpSection
{
    internal const string Identifier = "io";

    public InputOutputSection(params IEnumerable<ComponentInput> children) : base(Identifier, "Input/output", children) { }
    public InputOutputSection(IEnumerable<IComponent> children) : base(Identifier, "Input/output", children) { }
}

public sealed class NotesSection : HelpSection
{
    internal const string Identifier = "notes";

    public NotesSection(params IEnumerable<ComponentInput> children) : base(Identifier, "Notes", children) { }
    public NotesSection(IEnumerable<IComponent> children) : base(Identifier, "Notes", children) { }
}
