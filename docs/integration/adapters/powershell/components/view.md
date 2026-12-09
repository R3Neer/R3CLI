---
type: concept
---

# View in PowerShell

Group ordered output under a view handle. See [[docs/presentation/components/view|View]] for the C# contract and versioned JSON definition.

## Responsibilities

Collect related fragments and let the caller replace or close the mounted group independently.

## API contract

```text
New-R3CliView [-Children <object[]>]
Get-R3CliViewHandle <View>
New-R3CliBoundView <Source> <Build>
Show-R3Cli; Update-R3Cli; Close-R3Cli; Remove-R3Cli
```

## Rules

Strings become Text. Show returns a root handle, Update replaces its contents, Close freezes it, and Remove invalidates it. `Get-R3CliViewHandle` returns the handle reserved by the view. It can be used after the view is shown, including when it is nested inside another component. Retaining the same view in an update to its immediate parent preserves its handle and current content. A mounted view belongs to one session and one parent. Closing or removing its parent applies recursively. A bound view rebuilds its contents from a state value. Use `Set-R3CliState` to refresh it while mounted. See [[docs/integration/adapters/powershell/README|the PowerShell adapter]] for binding lifetime and callbacks.

## Example

Run from the repository root with R3CLI_BRIDGE set to the bridge executable or DLL. See [[docs/integration/adapters/powershell/README|adapter setup]].

```powershell
Import-Module ./powershell/R3CLI.Presentation/R3CLI.Presentation.psd1

$files = New-R3CliView (New-R3CliField Files 2)
$report = Show-R3Cli 'Running' $files
Update-R3Cli (Get-R3CliViewHandle $files) (New-R3CliField Files 3) | Out-Null
$report | Close-R3Cli
```

The child shows `Files: 3`. Closing the report freezes the child as well.
