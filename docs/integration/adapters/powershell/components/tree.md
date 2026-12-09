---
type: concept
---

# Tree in PowerShell

Render one rooted hierarchy. See [[docs/presentation/components/tree|Tree]] for the C# contract and versioned description.

## Responsibilities

Capture the node fields, ordered children and each node's presentation independently.

## API contract

```text
New-R3CliTree <Root>
New-R3CliTree -Source <object> -Data <scriptblock> -Children <scriptblock> -Presentation <scriptblock>
New-R3CliTreeNode <Line> [-Children <object[]>] [-Data <dictionary>] [-MaxChildren <int>] [-Source <object>]
ConvertTo-R3CliTreeResult <Tree> [-Schema <dictionary>] [-SchemaId <string>]
```

## Rules

A node's data is a dictionary with string keys. Its line determines the label and may be supplied as `-Presentation`. A node with no children may declare `-MaxChildren 0`. The optional source object can be retained as a reference. Tree construction rejects cycles and repeated node positions.

With `-Source`, each scriptblock receives the current source node. `-Data` returns the fields dictionary, `-Children` returns the child sources in order, and `-Presentation` returns a line or string. The presentation JSON contains lines and children. The tree result contains each node's captured `data` and ordered `children`.

## Example

Run from the repository root with `R3CLI_BRIDGE` set to the bridge executable or DLL.

```powershell
Import-Module ./powershell/R3CLI.Presentation/R3CLI.Presentation.psd1

$file = New-R3CliTreeNode 'demo.jar' -Data @{ name = 'demo.jar'; size = 2048 } -MaxChildren 0
$root = New-R3CliTreeNode 'mods' -Data @{ name = 'mods' } -Children @($file)
$tree = New-R3CliTree $root
$tree | Show-R3Cli | Out-Null
$tree | ConvertTo-R3CliTreeResult
```

The tree shows `demo.jar` under `mods`. The portable result preserves the size and both names.
