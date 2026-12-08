---
type: concept
---

# Spinner in Python

Put a changing glyph inside a line or an activity. See [[docs/presentation/components/spinner|Spinner]] for the C# contract and versioned JSON definition.

## Responsibilities

Set the frames and selection mode for the renderer's activity glyph.

## API contract

```text
Spinner(frames=None, source=None)
TimedFrames(interval_ms=100)
SelectedFrame(index)
```

## Rules

Use default frames or a nonempty collection of Symbol patterns. The interval is in milliseconds. Use a nonnegative existing index for a fixed frame. Custom frame selectors running in the host are outside this adapter.

## Example

Set R3CLI_BRIDGE to the bridge executable or DLL before running the example. See [[docs/integration/adapters/python/README|adapter setup]].

```python
from r3_cli.presentation import ActivityDisplay, Spinner, Symbol, TimedFrames, Session

with Session():
    spinner = Spinner([Symbol('|'), Symbol('/')], TimedFrames(140))
    ActivityDisplay('Scanning', spinner=spinner).show()
```

The glyph cycles when the destination permits animation. Stable output uses a fixed frame.
