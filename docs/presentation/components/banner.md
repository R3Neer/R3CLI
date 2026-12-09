---
type: presentation-component
---

# Banner

A title between two repeated separators, intended for explicit introductions rather than help pages.

## Usage

```csharp
new Banner("ModpackTools 5.0.0", new Symbol("═")).Show();
```

Constructing the description does not print. `Show` is the explicit output boundary; see [[docs/presentation/output/README|Output]].

## API contract

These are API extracts, not implementation bodies or a compiling source file.

```csharp
public sealed class Banner : IComponent
{
    public Banner(string title);
    public Banner(string title, Symbol symbol);
}
```

Language adapters are documented for [[docs/integration/adapters/python/components/banner|Python]], [[docs/integration/adapters/powershell/components/banner|PowerShell]], [[docs/integration/adapters/nushell/components/banner|Nushell]].

## Composition

Composes a Title and two Separators using the same Symbol. The pattern is a value, not a child component.

```mermaid
classDiagram
    IComponent <|.. Banner
    Banner ..> Title
    Banner ..> Separator
    Separator --> Symbol
```

## Behavior and validation

Title is single-line text. Default pattern is =; the explicit valid Symbol applies to both rules. Banner owns = as its safe fallback. No width or colour options on the instance. Do not insert banners into Help.

## Presentation

The preview shows the semantic arrangement. Browser rendering is illustrative; it does not verify terminal cell measurement.

### Colour tokens

| Part | Token |
|---|---|
| Title | `title.foreground` |
| Rules | `subtext.foreground` |

### Layout

Both rules extend four terminal cells beyond the widest rendered title row, capped at the available width. No inner blank line between the title and rules. Request one collapsed lower gap after the bottom rule.

Shared wrapping, Unicode and control handling are defined in [[docs/presentation/text-and-layout|Text and layout]]. Automatic margins collapse by maximum; explicit [[docs/presentation/components/blank-line|BlankLine]] remains additional content.

## Preview

![[docs/assets/captures/banner.png]]

[Open interactive preview](../../assets/previews/banner.html)

### Preview source

```csharp
new Banner("ModpackTools 5.0.0", new Symbol("═")).Show();
```

## JSON representation

Schema definitions for [`banner`](../../schemas/presentation-component-v1.schema.json#/$defs/banner).

The `banner` kind carries `title` and an optional `symbol` shared by both rules. Omission selects the built-in pattern. The available width sets the repeats.

```csharp
string json = new Banner("ModpackTools", new Symbol("═")).ToJson();
```

```json
{
  "version": 1,
  "component": {
    "kind": "banner",
    "title": "ModpackTools",
    "symbol": "═"
  }
}
```
