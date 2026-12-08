---
type: concept
---

# View in PowerShell

Group ordered output under a root handle. See [[docs/presentation/components/view|View]] for the C# contract and versioned JSON definition.

## Responsibilities

Collect related fragments and give the caller a root handle to replace or close the group.

## API contract

```text
New-R3CliView [-Children <object[]>]
Show-R3Cli; Update-R3Cli; Close-R3Cli; Remove-R3Cli
```

## Rules

Strings become Text. Show returns a root handle, Update replaces its contents, Close freezes it, and Remove invalidates it. A nested group is updated through replacement of its containing root.

## Example

Run from the repository root with R3CLI_BRIDGE set to the bridge executable or DLL. See [[docs/integration/adapters/powershell/README|adapter setup]].

```powershell
Import-Module ./powershell/R3CLI.Presentation/R3CLI.Presentation.psd1

$handle = New-R3CliView -Children @((New-R3CliField Files 2), 'Running') | Show-R3Cli
Update-R3Cli -Handle $handle -InputObject (New-R3CliField Files 3) | Out-Null
$handle | Close-R3Cli
```

The replacement shows `Files: 3` and the handle is closed.
