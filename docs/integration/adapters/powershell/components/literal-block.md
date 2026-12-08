---
type: concept
---

# LiteralBlock in PowerShell

Display literal multiline text. See [[docs/presentation/components/literal-block|LiteralBlock]] for the C# contract and versioned JSON definition.

## Responsibilities

Capture the whitespace and line breaks that belong to a sample or literal output.

## API contract

```text
New-R3CliLiteralBlock <Content>
```

## Rules

Pass a single string or a here-string. The content is displayed literally and keeps deliberate indentation.

## Example

Run from the repository root with R3CLI_BRIDGE set to the bridge executable or DLL. See [[docs/integration/adapters/powershell/README|adapter setup]].

```powershell
Import-Module ./powershell/R3CLI.Presentation/R3CLI.Presentation.psd1

$text = @'
files:
  demo.jar
  test.jar
'@
New-R3CliLiteralBlock $text | Show-R3Cli | Out-Null
```

The two file names preserve their indentation under `files:`.
