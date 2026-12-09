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
New-R3CliHelpSection -Standard <Id> [-Children <object[]>] [-Count <int>]
Select-R3CliHelpSection <Help> [-Id <string[]>]
Edit-R3CliHelp <Help> -Configure <scriptblock>
Add-R3CliHelpContent <Builder> <Id> [-Content <object[]>]
Add-R3CliHelpSection <Builder> <Section> [-After <Id>]
New-R3CliOptionName <Name>; New-R3CliArgumentName <Name>
New-R3CliSyntaxSequence <Items>; New-R3CliOptional <Item>
New-R3CliRepeated <Item>; New-R3CliAlternatives <Items>
```

## Rules

Supply sections in page order with stable IDs. Write option names without leading hyphens. Standard section identifiers are `usage`, `subcommands`, `parameters`, `options`, `examples`, `io` and `notes`.

Selection preserves page order, deduplicates IDs and omits the introduction. Unknown IDs raise an error. An empty selection restores the full page. Use `-Id` when passing a page through the pipeline. `Edit-R3CliHelp` invokes a scriptblock with a builder and returns a new page. The builder appends content, activates omitted standard sections and inserts sections after an existing anchor or at the end. Application command routing has a separate contract.

## Example

Run from the repository root with R3CLI_BRIDGE set to the bridge executable or DLL. See [[docs/integration/adapters/powershell/README|adapter setup]].

```powershell
Import-Module ./powershell/R3CLI.Presentation/R3CLI.Presentation.psd1

$argument = New-R3CliOptional (New-R3CliArgumentName profile)
$syntax = New-R3CliSyntaxSequence -Items @((New-R3CliCommand 'modpack project use'), $argument)
$usage = New-R3CliHelpSection -Standard usage -Children @($syntax)
New-R3CliHelp -Sections @($usage) -Description 'Choose a project.' |
    Select-R3CliHelpSection -Id usage | Show-R3Cli | Out-Null
```

The usage section shows `modpack project use [<profile>]`.
