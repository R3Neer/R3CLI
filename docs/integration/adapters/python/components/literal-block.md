---
type: concept
---

# LiteralBlock in Python

Display literal multiline text. See [[docs/presentation/components/literal-block|LiteralBlock]] for the C# contract and versioned JSON definition.

## Responsibilities

Capture the whitespace and line breaks that belong to a sample or literal output.

## API contract

```text
LiteralBlock(content: str)
```

## Rules

Supply one string; preserve deliberate indentation and explicit newlines in the input. The shared renderer supplies the block's visual padding.

## Example

Set R3CLI_BRIDGE to the bridge executable or DLL before running the example. See [[docs/integration/adapters/python/README|adapter setup]].

```python
from r3_cli.presentation import LiteralBlock, Session

with Session():
    LiteralBlock('files:\n  demo.jar\n  test.jar').show()
```

The two file names preserve their indentation under `files:`.
