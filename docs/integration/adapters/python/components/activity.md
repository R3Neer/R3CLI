---
type: concept
---

# Activity in Python

Announce ongoing work. See [[docs/presentation/components/activity|Activity]] for the C# contract and versioned JSON definition.

## Responsibilities

Pair an ongoing action with its fixed activity symbol.

## API contract

```text
Activity(body: MessageBody | str)
ColoredActivity(body: str)
```

## Rules

A plain string uses ordinary text. The colored variant assigns the symbol's colour to the supplied string. Use Activity(ColoredText(...)) for a custom literal or token, and Subtext for supporting text.

## Example

Set R3CLI_BRIDGE to the bridge executable or DLL before running the example. See [[docs/integration/adapters/python/README|adapter setup]].

```python
from r3_cli.presentation import ColoredActivity, Activity, View, Session

with Session():
    View(Activity('Checking files'), ColoredActivity('Checking files')).show()
```

Both messages show an activity arrow.
