---
type: concept
---

# Tree in PowerShell

Render one rooted hierarchy. See [[docs/presentation/components/tree|Tree]] for the C# contract and versioned JSON definition.

## Responsibilities

Compose one root with ordered children and a line for every node.

## API contract

```text
New-R3CliTree <Root>
New-R3CliTreeNode <Line> [-Children <object[]>]
```

## Rules

The node constructor stores display lines and children. The PowerShell facade builds one root and its nested presentation. Return node fields separately through structured data when consumers need to filter them.

## Example

Run from the repository root with R3CLI_BRIDGE set to the bridge executable or DLL. See [[docs/integration/adapters/powershell/README|adapter setup]].

```powershell
Import-Module ./powershell/R3CLI.Presentation/R3CLI.Presentation.psd1

$file = New-R3CliTreeNode 'demo.jar'
$root = New-R3CliTreeNode 'mods' -Children @($file)
New-R3CliTree $root | Show-R3Cli | Out-Null
```

`demo.jar` appears as a child of `mods`.
