using System.Collections.Immutable;

namespace R3Cli;

/// <summary>An ordered help page with a short description and individually selectable sections.</summary>
public sealed class Help : IComponent
{
    private readonly ImmutableArray<HelpSection> _allSections;
    private readonly ImmutableArray<HelpSection> _sections;
    private readonly bool _showDescription;

    /// <summary>Creates a help page and captures its sections by unique identifier.</summary>
    /// <param name="description">A concise introduction for the help page.</param>
    /// <param name="sections">The sections to include in presentation order, with unique identifiers.</param>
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

    /// <summary>Gets the introductory text of the help page.</summary>
    public string Description { get; }

    /// <summary>Gets the ordered sections included in this page.</summary>
    public IReadOnlyList<HelpSection> Sections => _sections;

    /// <summary>Creates a help page containing the requested sections in page order, with the introduction omitted when a selection is provided.</summary>
    /// <param name="ids">The section identifiers to show. An empty selection restores the full page.</param>
    /// <returns>A help page with the original section identities and layout order, or the full page if no identifiers are supplied.</returns>
    /// <exception cref="ArgumentException">A supplied identifier does not identify a section on this page.</exception>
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

    /// <summary>Applies additions to a copy of the page and preserves the current section selection.</summary>
    /// <param name="configure">The edits to apply to the page's section builder.</param>
    /// <returns>A help page incorporating the builder edits without mutating this instance.</returns>
    public Help Configure(Action<HelpBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        var builder = new HelpBuilder(_allSections);
        configure(builder);
        var page = new Help(Description, builder.Freeze());
        return _showDescription ? page : page.SelectSections(_sections.Select(section => section.Id));
    }

    /// <inheritdoc />
    public ComponentDescription ToDescription() => DescribeWithSections(ContentCapture.Describe(_sections));

    /// <summary>Builds the help description from the page introduction and supplied snapshots of the sections.</summary>
    internal ComponentDescription DescribeWithSections(PortableValue.Sequence sections) =>
        _showDescription && Description.Length != 0
            ? R3Cli.Description.Create("help", ("sections", sections), ("description", new PortableValue.Text(Description)))
            : R3Cli.Description.Create("help", ("sections", sections));

    /// <summary>Creates the validation error shared by section selection and configuration operations.</summary>
    internal static ArgumentException UnknownSection(string id, IEnumerable<HelpSection> sections) =>
        new($"Unknown or unavailable help section '{id}'. Available sections: {string.Join(", ", sections.Select(section => section.Id))}.");

    /// <summary>Rejects banners anywhere in an authored help section because help has its own layout.</summary>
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

/// <summary>Defines an extensible help section with a stable lookup identifier.</summary>
public abstract class HelpSection : Section
{
    /// <summary>Creates a help section for direct use and selection by identifier.</summary>
    /// <param name="id">The stable section identifier used for lookup.</param>
    /// <param name="title">The text displayed as a heading.</param>
    /// <param name="children">The components to capture in display order.</param>
    protected HelpSection(string id, string title, params IEnumerable<ComponentInput> children) : base(title, children)
    {
        ValidateId(id);
        Id = id;
    }

    /// <summary>Creates a help section for direct use and selection by identifier.</summary>
    /// <param name="id">The stable section identifier used for lookup.</param>
    /// <param name="title">The text displayed as a heading.</param>
    /// <param name="children">The components to capture in display order.</param>
    protected HelpSection(string id, string title, IEnumerable<IComponent> children) : base(title, children)
    {
        ValidateId(id);
        Id = id;
    }

    /// <summary>Gets the identifier used for section filtering and insertion.</summary>
    public string Id { get; }

    /// <summary>Validates that a section identifier is suitable for addressing it within a help page.</summary>
    internal static void ValidateId(string id)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ContentCapture.RequireSingleLine(id, nameof(id));
    }

    /// <inheritdoc />
    internal sealed override ComponentDescription DescribeWithChildren(PortableValue.Sequence children)
    {
        var section = base.DescribeWithChildren(children);
        return new ComponentDescription("help-section",
            new PortableValue.Record(section.Fields.Fields.Add("id", new PortableValue.Text(Id))));
    }
}

/// <summary>Presents the usage forms of a command.</summary>
public sealed class UsageSection : HelpSection
{
    /// <summary>Identifies the section that explains command syntax.</summary>
    internal const string Identifier = "usage";

    /// <summary>Creates this help section with its standard title and identifier.</summary>
    /// <param name="children">The components to capture in display order.</param>
    public UsageSection(params IEnumerable<ComponentInput> children) : base(Identifier, "Usage", children) { }

    /// <summary>Creates this help section with its standard title and identifier.</summary>
    /// <param name="children">The components to capture in display order.</param>
    public UsageSection(IEnumerable<IComponent> children) : base(Identifier, "Usage", children) { }
}

/// <summary>Lists the available subcommands and their descriptions.</summary>
public sealed class SubcommandsSection : HelpSection
{
    /// <summary>Identifies the section that lists child commands.</summary>
    internal const string Identifier = "subcommands";

    /// <summary>Creates this help section with its standard title and identifier.</summary>
    /// <param name="children">The components to capture in display order.</param>
    public SubcommandsSection(params IEnumerable<ComponentInput> children) : base(Identifier, "Subcommands", children) { }

    /// <summary>Creates this help section with its standard title and identifier.</summary>
    /// <param name="children">The components to capture in display order.</param>
    public SubcommandsSection(IEnumerable<IComponent> children) : base(Identifier, "Subcommands", children) { }
}

/// <summary>Describes the command's positional parameters.</summary>
public sealed class ParametersSection : HelpSection
{
    /// <summary>Identifies the section that describes positional parameters.</summary>
    internal const string Identifier = "parameters";

    /// <summary>Creates this help section with its standard title and identifier.</summary>
    /// <param name="children">The components to capture in display order.</param>
    public ParametersSection(params IEnumerable<ComponentInput> children) : base(Identifier, "Parameters", children) { }

    /// <summary>Creates this help section with its standard title and identifier.</summary>
    /// <param name="children">The components to capture in display order.</param>
    public ParametersSection(IEnumerable<IComponent> children) : base(Identifier, "Parameters", children) { }
}

/// <summary>Describes the command's named options.</summary>
public sealed class OptionsSection : HelpSection
{
    /// <summary>Identifies the section that describes named options.</summary>
    internal const string Identifier = "options";

    /// <summary>Creates this help section with its standard title and identifier.</summary>
    /// <param name="children">The components to capture in display order.</param>
    public OptionsSection(params IEnumerable<ComponentInput> children) : base(Identifier, "Options", children) { }

    /// <summary>Creates this help section with its standard title and identifier.</summary>
    /// <param name="children">The components to capture in display order.</param>
    public OptionsSection(IEnumerable<IComponent> children) : base(Identifier, "Options", children) { }
}

/// <summary>Presents representative invocations and their results.</summary>
public sealed class ExamplesSection : HelpSection
{
    /// <summary>Identifies the section that shows representative invocations.</summary>
    internal const string Identifier = "examples";

    /// <summary>Creates this help section with its standard title and identifier.</summary>
    /// <param name="children">The components to capture in display order.</param>
    public ExamplesSection(params IEnumerable<ComponentInput> children) : base(Identifier, "Examples", children) { }

    /// <summary>Creates this help section with its standard title and identifier.</summary>
    /// <param name="children">The components to capture in display order.</param>
    public ExamplesSection(IEnumerable<IComponent> children) : base(Identifier, "Examples", children) { }
}

/// <summary>Describes standard input, output and error streams.</summary>
public sealed class InputOutputSection : HelpSection
{
    /// <summary>Identifies the section that describes supported input and output.</summary>
    internal const string Identifier = "io";

    /// <summary>Creates this help section with its standard title and identifier.</summary>
    /// <param name="children">The components to capture in display order.</param>
    public InputOutputSection(params IEnumerable<ComponentInput> children) : base(Identifier, "Input/output", children) { }

    /// <summary>Creates this help section with its standard title and identifier.</summary>
    /// <param name="children">The components to capture in display order.</param>
    public InputOutputSection(IEnumerable<IComponent> children) : base(Identifier, "Input/output", children) { }
}

/// <summary>Presents supplementary information about a command.</summary>
public sealed class NotesSection : HelpSection
{
    /// <summary>Identifies the section that provides supplementary information.</summary>
    internal const string Identifier = "notes";

    /// <summary>Creates this help section with its standard title and identifier.</summary>
    /// <param name="children">The components to capture in display order.</param>
    public NotesSection(params IEnumerable<ComponentInput> children) : base(Identifier, "Notes", children) { }

    /// <summary>Creates this help section with its standard title and identifier.</summary>
    /// <param name="children">The components to capture in display order.</param>
    public NotesSection(IEnumerable<IComponent> children) : base(Identifier, "Notes", children) { }
}
