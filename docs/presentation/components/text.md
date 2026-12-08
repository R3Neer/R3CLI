---
type: presentation-component
---

# Text and ColoredText

Literal text captured from a value. Text uses the ordinary foreground. ColoredText selects an explicit RGB/token or inherits the enclosing message symbol colour, falling back to text.foreground outside that context. Strings in visual-content positions normalize to Text through the input unions; string -> Text is the only implicit text-style conversion.

## Usage

```csharp
Output.Show(
    "Project ready",
    new ColoredText("Inherited outside a message"),
    new ColoredText("Custom highlight", "#E879F9"),
    ColoredText.FromToken("Token highlight", "accent.foreground"));
```

Constructing the description does not print. `Show` is the explicit output boundary; see [[docs/presentation/output/README|Output]].

## API contract

These are API extracts, not implementation bodies or a compiling source file. TextBase captures the original value, runtime type and textual representation through get-only properties; conversion and validation bodies are omitted.

```csharp
public sealed class Text(object? value) : TextBase(value), IMessageBody
{
    public static implicit operator Text(string value);
    public Text With(Alignment alignment);
    public static IMessageBody Bind<T>(State<T> source);
    public static IMessageBody Bind<T>(State<T> source, Func<T, string> format);
    // OriginalValue, OriginalType and Value are inherited from TextBase.
}

public sealed class ColoredText : TextBase, IMessageBody
{
    public ColoredText(object? value, string? colour = null);
    public static ColoredText FromToken(object? value, string token);
    public string? Colour { get; }
    public string? Token { get; }
    public ColoredText With(Alignment alignment);
    public static IMessageBody Bind<T>(State<T> source, string? colour = null,
        Func<T, string>? format = null);
    public static IMessageBody BindFromToken<T>(State<T> source, string token,
        Func<T, string>? format = null);
}
```

Language adapters are documented for [[docs/integration/adapters/python/components/text|Python]], [[docs/integration/adapters/powershell/components/text|PowerShell]], [[docs/integration/adapters/nushell/components/text|Nushell]].

## Composition

Inherits the non-instantiable TextBase foundation; see [[docs/presentation/composition|Composition]]. Both types can be placed in Line and implement IMessageBody. ColoredText has no implicit string conversion.

```mermaid
classDiagram
    TextBase <|-- Text
    TextBase <|-- ColoredText
    IMessageBody <|.. Text
    IMessageBody <|.. ColoredText
    IInlineContent <|-- IMessageBody
```

## Behavior and validation

Bind returns an IMessageBody that captures a new text description when its source changes. ColoredText.Bind keeps the inherited or literal colour choice for every value. BindFromToken keeps the specified theme token. See [[docs/presentation/architecture/bound-content|State and bound content]].

Use the shared value-to-text policy in [[docs/presentation/composition|Composition]]. Captured Value is non-null and well-formed Unicode. Explicit LF/CRLF and internal empty lines are preserved; unsupported controls are rendered visibly rather than interpreted. Empty text does not itself force a blank line.

## Presentation

The preview shows the semantic arrangement. Browser rendering is illustrative; it does not verify terminal cell measurement.

### Colour selection

| Choice | Effective foreground |
|---|---|
| Explicit colour | Supplied #RRGGBB |
| FromToken | Resolved exact token name |
| Neither, as a message body | Effective colour of that message's symbol |
| Neither, elsewhere | text.foreground |

Colour and Token are mutually exclusive get-only choices. The ordinary constructor sets no Token; FromToken sets no Colour. Null colour selects inheritance. Reject malformed RGB and null/empty token names at construction. Resolve token existence against output configuration before writing; an unknown name is an error. Capture content and colour choice, not theme RGB. Reusing a body in Info and Warning must not mutate it. Explicit colour changes only the body. colour = never suppresses all these colours; limited-colour outputs adapt through the backend. No colour-animation API is defined.

### Colour tokens

| Part | Token |
|---|---|
| Text and standalone inherited ColoredText | `text.foreground` |
| Message-inherited ColoredText | Owning message indicator token |
| Explicit choice | Supplied RGB or exact standard/custom token |

### Layout

No independent lower margin. `With(Alignment.Center)` returns a description of the same type with a local alignment override and shares the captured content. It accepts Left, Center, Right and Justify. Auto and undefined values are invalid. The override applies when the description governs its own block. The containing flow governs alignment for embedded text. See [[docs/presentation/text-and-layout|Text and layout]]. Content wraps to the available terminal-cell width without adding a heading or separator.

Shared wrapping, Unicode and control handling are defined in [[docs/presentation/text-and-layout|Text and layout]]. Automatic margins collapse by maximum; explicit [[docs/presentation/components/blank-line|BlankLine]] remains additional content.

## Preview

![[docs/assets/captures/text.png]]

[Open interactive preview](../../assets/previews/text.html)

### Preview source

```csharp
Output.Show(
    "Project ready",
    new ColoredText("Inherited outside a message"),
    new ColoredText("Custom highlight", "#E879F9"),
    ColoredText.FromToken("Token highlight", "accent.foreground"));
```

## JSON representation

Schema definitions for [`text`](../../schemas/presentation-component-v1.schema.json#/$defs/text), [`colored-text`](../../schemas/presentation-component-v1.schema.json#/$defs/colored-text).

The `text` and `colored-text` kinds carry captured `text` and an optional local `alignment` override. `colored-text` carries a `colour` choice. `inherit` selects the owning message's colour when available, `literal` uses `value`, and `token` resolves `name` in the current theme.

```csharp
string json = new Text("Project ready").ToJson();
```

```json
{
  "version": 1,
  "component": {
    "kind": "text",
    "text": "Project ready"
  }
}
```

```csharp
string json = ColoredText.FromToken(
    "Selected project", "accent.foreground").ToJson();
```

```json
{
  "version": 1,
  "component": {
    "kind": "colored-text",
    "text": "Selected project",
    "colour": {
      "mode": "token",
      "name": "accent.foreground"
    }
  }
}
```

```csharp
string json = new ColoredText("Custom highlight", "#E879F9").ToJson();
```

```json
{
  "version": 1,
  "component": {
    "kind": "colored-text",
    "text": "Custom highlight",
    "colour": {
      "mode": "literal",
      "value": "#E879F9"
    }
  }
}
```

## Additional examples

```csharp
Text ready = "Project ready";
var count = new Text(12);
Output.Show(ready, count);
```

OriginalValue retains 12 as an integer; Value is its captured display text. There is no implicit conversion from arbitrary object to Text, nor from string to Subtext or ColoredText. Explicit RGB is a local code choice, not another theme token. Prefer tokens for colours that should follow configuration.
