using System.Collections.Immutable;

namespace R3Cli;

/// <summary>Applies ordered edits to the sections of a help page.</summary>
public sealed class HelpBuilder
{
    private static readonly string[] StandardOrder =
    [
        UsageSection.Identifier, SubcommandsSection.Identifier, ParametersSection.Identifier, OptionsSection.Identifier,
        ExamplesSection.Identifier, InputOutputSection.Identifier, NotesSection.Identifier
    ];

    private readonly List<HelpSection> _sections;
    private readonly Dictionary<string, string> _insertionTail = new(StringComparer.Ordinal);
    private bool _frozen;

    /// <summary>Starts a configuration operation from the page's current section order.</summary>
    internal HelpBuilder(IEnumerable<HelpSection> sections) => _sections = [.. sections];

    /// <summary>Appends content to an existing section without changing its identity or position.</summary>
    /// <param name="sectionId">The identifier of the section to extend.</param>
    /// <param name="content">The content to capture in presentation order.</param>
    public void AddContent(string sectionId, params IEnumerable<ComponentInput> content) =>
        AddContent(sectionId, ContentCapture.Blocks(content));

    /// <summary>Appends content to an existing section without changing its identity or position.</summary>
    /// <param name="sectionId">The identifier of the section to extend.</param>
    /// <param name="content">The content to capture in presentation order.</param>
    public void AddContent(string sectionId, IEnumerable<IComponent> content) =>
        AddContent(sectionId, ContentCapture.Blocks(content));

    private void AddContent(string sectionId, ImmutableArray<IComponent> content)
    {
        CheckEditable();
        HelpSection.ValidateId(sectionId);
        int existing = IndexOf(sectionId);
        int order = Array.IndexOf(StandardOrder, sectionId);
        if (existing < 0 && order < 0)
            throw Help.UnknownSection(sectionId, _sections);
        if (content.IsEmpty)
            return;

        Help.RejectBanners(content);
        if (existing >= 0)
        {
            _sections[existing] = (HelpSection)_sections[existing].AppendChildren(content);
            return;
        }

        int next = _sections.FindIndex(section => Array.IndexOf(StandardOrder, section.Id) > order);
        _sections.Insert(next >= 0 ? next : _sections.Count, MakeStandard(sectionId, content));
    }

    /// <summary>Appends a new section or inserts it after the named section.</summary>
    /// <param name="section">The new uniquely identified section.</param>
    /// <param name="after">The identifier the section should follow, or null to append it.</param>
    /// <exception cref="ArgumentException">The new identifier is already in use, or the insertion point is unknown.</exception>
    public void AddSection(HelpSection section, string? after = null)
    {
        CheckEditable();
        ArgumentNullException.ThrowIfNull(section);
        if (IndexOf(section.Id) >= 0)
            throw new ArgumentException($"Duplicate help section '{section.Id}'.", nameof(section));

        Help.RejectBanners(section.Children);
        if (after is null)
        {
            _sections.Add(section);
            return;
        }

        HelpSection.ValidateId(after);
        int index = IndexOf(after);
        if (index < 0)
            throw Help.UnknownSection(after, _sections);

        string anchor = after;
        while (_insertionTail.TryGetValue(anchor, out var tail))
            anchor = tail;
        index = IndexOf(anchor);
        _sections.Insert(index + 1, section);
        _insertionTail[after] = section.Id;
    }

    /// <summary>Returns the configured sections and invalidates the builder for subsequent edits.</summary>
    internal ImmutableArray<HelpSection> Freeze()
    {
        CheckEditable();
        _frozen = true;
        return [.. _sections];
    }

    private int IndexOf(string id) => _sections.FindIndex(section => section.Id == id);

    private void CheckEditable()
    {
        if (_frozen)
            throw new InvalidOperationException("The help page has already been frozen.");
    }

    private static HelpSection MakeStandard(string id, IEnumerable<IComponent> content) => id switch
    {
        UsageSection.Identifier => new UsageSection(content),
        SubcommandsSection.Identifier => new SubcommandsSection(content),
        ParametersSection.Identifier => new ParametersSection(content),
        OptionsSection.Identifier => new OptionsSection(content),
        ExamplesSection.Identifier => new ExamplesSection(content),
        InputOutputSection.Identifier => new InputOutputSection(content),
        NotesSection.Identifier => new NotesSection(content),
        _ => throw new InvalidOperationException("Unknown standard help section.")
    };
}
