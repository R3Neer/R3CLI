---
type: concept
---

# Help in PowerShell

Compose a help page and reusable syntax fragments. See [[docs/presentation/components/help|Help]] for the C# contract and versioned JSON definition.

## Responsibilities

Assemble usage syntax and authored sections into a help page.

## API contract

```text
New-R3CliHelp [-Sections <HelpSection records>] [-Description <string>]
New-R3CliHelpSection <Id> <Title> [-Children <object[]>] [-Count <int>]
New-R3CliOptionName <Name>; New-R3CliArgumentName <Name>
New-R3CliSyntaxSequence <Items>; New-R3CliOptional <Item>
New-R3CliRepeated <Item>; New-R3CliAlternatives <Items>
```

## Rules

Supply sections in page order with stable IDs. Write option names without leading hyphens. To display chosen sections, build the page with those sections. The PowerShell constructors cover manual authoring; command routing and the C# builder stay outside this facade.

## Example

Run from the repository root with R3CLI_BRIDGE set to the bridge executable or DLL. See [[docs/integration/adapters/powershell/README|adapter setup]].

```powershell
Import-Module ./powershell/R3CLI.Presentation/R3CLI.Presentation.psd1

$argument = New-R3CliOptional (New-R3CliArgumentName profile)
$syntax = New-R3CliSyntaxSequence -Items @((New-R3CliCommand 'modpack project use'), $argument)
$usage = New-R3CliHelpSection usage Usage -Children @($syntax)
New-R3CliHelp -Sections @($usage) -Description 'Choose a project.' |
    Show-R3Cli | Out-Null
```

The usage section shows `modpack project use [<profile>]`.
