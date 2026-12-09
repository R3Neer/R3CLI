---
type: presentation-component
---

# Help

An immutable help page composed from ordered sections. It renders authored pages and provides the presentation model for generated command help and diagnostic explanations.

## Usage

```csharp
var page = new Help("Choose a project.",
    new UsageSection(new Line(new SyntaxSequence(
        new Command("modpack project use"), new ArgumentName("name")))),
    new OptionsSection(
        new Line(new OptionName("no-human"), "  Return structured output."),
        new Line(ColoredText.FromToken("-h, --help", "accent.foreground"),
            "  Show help or selected sections.")),
    new ExamplesSection(new Line(new Command("modpack project use demo"))));
page.SelectSections("usage", "options", "examples").Show();
```

Constructing the description does not print. `Show` is the explicit output boundary; see [[docs/presentation/output/README|Output]].

## API contract

These are API extracts, not implementation bodies or a compiling source file.

```csharp
public sealed class Help : IComponent
{
    public Help(string description, params IEnumerable<HelpSection> sections);
    public Help Configure(Action<HelpBuilder> configure);
    public string Description { get; }
    public IReadOnlyList<HelpSection> Sections { get; }
    public Help SelectSections(params IEnumerable<string> ids);
}

public abstract class HelpSection : Section
{
    protected HelpSection(string id, string title,
        params IEnumerable<ComponentInput> children);
    protected HelpSection(string id, string title,
        IEnumerable<IComponent> children);
    public string Id { get; }
}

public sealed class HelpBuilder
{
    public void AddContent(string sectionId, params IEnumerable<ComponentInput> content);
    public void AddContent(string sectionId, IEnumerable<IComponent> content);
    public void AddSection(HelpSection section, string? after = null);
}

// Inline syntax constructor extracts:
public OptionName(string name);
public ArgumentName(string name);
public SyntaxSequence(params IEnumerable<InlineInput> items);
public SyntaxSequence(IEnumerable<IInlineContent> items);
public Optional(InlineInput item);
public Repeated(InlineInput item);
public Alternatives(params IEnumerable<InlineInput> items);
public Alternatives(IEnumerable<IInlineContent> items);
```

Language adapters are documented for [[docs/integration/adapters/python/components/help|Python]], [[docs/integration/adapters/powershell/components/help|PowerShell]], [[docs/integration/adapters/nushell/components/help|Nushell]].

## Composition

HelpSection inherits Section geometry and adds a stable Id distinct from Title. Standard classes/IDs are UsageSection/usage, SubcommandsSection/subcommands, ParametersSection/parameters, OptionsSection/options, ExamplesSection/examples, InputOutputSection/io and NotesSection/notes. Inline/component input unions normalize strings to Text at authoring boundaries; typed collection overloads accept existing component sequences. Syntax arity and validation apply after normalization. Six inline syntax pieces compose usage: OptionName, ArgumentName, SyntaxSequence, Optional, Repeated and Alternatives.

```mermaid
classDiagram
    IComponent <|.. Help
    Help o-- "0..*" HelpSection
    Section <|-- HelpSection
    HelpSection <|-- UsageSection
    HelpSection <|-- SubcommandsSection
    HelpSection <|-- ParametersSection
    HelpSection <|-- OptionsSection
    HelpSection <|-- ExamplesSection
    HelpSection <|-- InputOutputSection
    HelpSection <|-- NotesSection
    HelpBuilder ..> HelpSection : customizes
    IInlineContent <|.. OptionName
    IInlineContent <|.. ArgumentName
    IInlineContent <|.. SyntaxSequence
    IInlineContent <|.. Optional
    IInlineContent <|.. Repeated
    IInlineContent <|.. Alternatives
    SyntaxSequence o-- "1..*" IInlineContent : items
    Optional --> "1" IInlineContent : item
    Repeated --> "1" IInlineContent : item
    Alternatives o-- "2..*" IInlineContent : items
    UsageSection ..> SyntaxSequence
```

## Behavior and validation

A C# author can construct a Help page from explicit sections and use Configure to create a revised page through HelpBuilder. Construction, configuration and selection leave the supplied pages unchanged. SelectSections with no IDs returns the full view; requested IDs preserve page order, deduplicate, omit introductory prose and reject unknown/absent sections without mutating the page. AddContent appends, can activate an omitted standard section, rejects unknown IDs and ignores empty content. AddSection inserts after an existing anchor or appends; duplicates/absent anchors fail and repeated insertions retain call order.

## Presentation

The preview shows the semantic arrangement. Browser rendering is illustrative; it does not verify terminal cell measurement.

### Colour tokens

| Part | Token |
|---|---|
| Titles | `title.foreground` |
| Option names and commands | `accent.foreground` |
| Placeholder text and prose | `text.foreground` |
| Syntax punctuation, secondary labels and rules | `subtext.foreground` |

### Layout

Use Section for every help subsection, options before examples. Usage delimiters are generated, never included in source names: <argument>, [optional], repeated... and alternatives with |. SyntaxSequence needs at least one item, Alternatives at least two; Optional/Repeated wrap one inline item. Help uses Section margins and shared wrapping. ArgumentName and Optional prefer whole placement when they fit and otherwise use prefix, body and suffix composition. Nested forms such as `[<profile>]` follow the same rules recursively. Each closing delimiter uses the space left by its own body.

Shared wrapping, Unicode and control handling are defined in [[docs/presentation/text-and-layout|Text and layout]]. Automatic margins collapse by maximum; explicit [[docs/presentation/components/blank-line|BlankLine]] remains additional content.

## Preview

![[docs/assets/captures/help.png]]

[Open interactive preview](../../assets/previews/help.html)

### Preview source

```csharp
var page = new Help("Choose a project.",
    new UsageSection(new Line(new SyntaxSequence(
        new Command("modpack project use"), new ArgumentName("name")))),
    new OptionsSection(
        new Line(new OptionName("no-human"), "  Return structured output."),
        new Line(ColoredText.FromToken("-h, --help", "accent.foreground"),
            "  Show help or selected sections.")),
    new ExamplesSection(new Line(new Command("modpack project use demo"))));
page.SelectSections("usage", "options", "examples").Show();
```

## JSON representation

Schema definitions for [`help`](../../schemas/presentation-component-v1.schema.json#/$defs/help), [`help-section`](../../schemas/presentation-component-v1.schema.json#/$defs/help-section), [`option-name`](../../schemas/presentation-component-v1.schema.json#/$defs/option-name), [`argument-name`](../../schemas/presentation-component-v1.schema.json#/$defs/argument-name), [`syntax-sequence`](../../schemas/presentation-component-v1.schema.json#/$defs/syntax-sequence), [`optional`](../../schemas/presentation-component-v1.schema.json#/$defs/optional), [`repeated`](../../schemas/presentation-component-v1.schema.json#/$defs/repeated), [`alternatives`](../../schemas/presentation-component-v1.schema.json#/$defs/alternatives).

The `help` kind carries ordered `sections` and optional introductory `description`. Export the authored or selected page. Each `help-section` carries its stable `id`, visible `title`, ordered `children` and optional `count`. Built-in section types use the same shape. A usage expression preserves its syntax children alongside literal Text and Command pieces. `option-name` and `argument-name` carry the normalized `name`; `optional` and `repeated` carry one `item`; `syntax-sequence` and `alternatives` carry ordered `items`.

```csharp
var page = new Help("Choose a project.",
    new UsageSection(new Line(new SyntaxSequence(
        new Command("modpack project use"),
        new Optional(new ArgumentName("profile"))))));
string json = page.SelectSections("usage").ToJson();
```

```json
{
  "version": 1,
  "component": {
    "kind": "help",
    "sections": [
      {
        "kind": "help-section",
        "id": "usage",
        "title": "Usage",
        "children": [
          {
            "kind": "line",
            "items": [
              {
                "kind": "syntax-sequence",
                "items": [
                  {
                    "kind": "command",
                    "text": "modpack project use"
                  },
                  {
                    "kind": "optional",
                    "item": {
                      "kind": "argument-name",
                      "name": "profile"
                    }
                  }
                ]
              }
            ]
          }
        ]
      }
    ]
  }
}
```

```csharp
string json = new Alternatives(
    new OptionName("local"),
    new Repeated(new ArgumentName("profile"))).ToJson();
```

```json
{
  "version": 1,
  "component": {
    "kind": "alternatives",
    "items": [
      {
        "kind": "option-name",
        "name": "local"
      },
      {
        "kind": "repeated",
        "item": {
          "kind": "argument-name",
          "name": "profile"
        }
      }
    ]
  }
}
```

## Structured data

Usage syntax expresses the meaning of options and arguments. InputOutput documents stdin, stdout, stderr and exit status. The presentation JSON contains sections and syntax only. Command metadata and diagnostic definitions remain with their authoring systems.

## Customization

Use `Help.Configure` to add content or sections through `HelpBuilder` while keeping the original page. Extend `HelpSection` for a reusable section type. See [[docs/integration/adapter-boundaries|Adapter boundaries]] for native customization.

## Command System integration

The [[docs/command-system/help-routing|Help routing]] contract defines how the Command System will build this same component. The command base will expose:

```csharp
public Help GetHelp();
protected virtual void ConfigureHelp(HelpBuilder help);
```

`GetHelp` builds standard sections from command metadata, calls `ConfigureHelp`, validates the completed page and returns it without running the command. The hook adds explanations and examples or inserts sections through `HelpBuilder`. Generated sections remain available independently of a base call. Ordinary inherited author hooks follow normal base-call rules. Selecting sections from the completed page does not rerun customization.

Command help and diagnostic explanations use different generation templates and the same `Help` component. `--help` and `-h` select sections of a command page. `--explain` selects a diagnostic code and optional sections of its explanation. An explanation describes the code independently of a concrete `Diagnostic` occurrence. See [[docs/command-system/diagnostics|Diagnostics]] for the definition and fallback rules.
