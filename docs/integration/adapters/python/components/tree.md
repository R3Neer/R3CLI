---
type: concept
---

# Tree

Use `encode_tree(tree)` to write the captured node data and child order as a structured result. in Python

Render one rooted hierarchy. See [[docs/presentation/components/tree|Tree]] for the C# contract and versioned JSON definition.

## Responsibilities

Compose one root with ordered children and a line for every node.

## API contract

```text
Tree(root: TreeNode)
TreeNode(data, children, presentation, *, max_children=None, source=None)
Tree.from_data(root, *, data, children, presentation)
```

## Rules

TreeNode captures a string-keyed mapping, ordered children and a Line or string. Use the three selectors with application records. Tree rejects a repeated node or cycle. A presentation description retains line text and hierarchy. Return data separately via the structured result contract when consumers need node fields.

## Example

Set R3CLI_BRIDGE to the bridge executable or DLL before running the example. See [[docs/integration/adapters/python/README|adapter setup]].

```python
from r3_cli.presentation import Tree, TreeNode, Session

with Session():
    leaf = TreeNode({'name': 'demo.jar', 'size': 2048}, [], 'demo.jar', max_children=0)
    Tree(TreeNode({'name': 'mods'}, [leaf], 'mods')).show()
```

`demo.jar` appears as a child of `mods`.
