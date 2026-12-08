---
type: concept
---

# Banner in PowerShell

Frame a standalone heading with two rules. See [[docs/presentation/components/banner|Banner]] for the C# contract and versioned JSON definition.

## Responsibilities

Frame a title using the same pattern for its upper and lower rules.

## API contract

```text
New-R3CliBanner <Title> [-Symbol <string>]
```

## Rules

The same string pattern is used above and below. An omitted Symbol uses the default equals pattern. Compose Help with its section headings.

## Example

Run from the repository root with R3CLI_BRIDGE set to the bridge executable or DLL. See [[docs/integration/adapters/powershell/README|adapter setup]].

```powershell
Import-Module ./powershell/R3CLI.Presentation/R3CLI.Presentation.psd1

New-R3CliBanner Inventory -Symbol '═' | Show-R3Cli | Out-Null
```

`Inventory` appears between two double-line rules.
