---
type: concept
---

# Output destinations

The host selects where human presentation goes. The session evaluates the capabilities of that specific destination and applies R3CLI output preferences. Native structured values use their own output path.

## Responsibilities

| Owner | Responsibility |
|---|---|
| Host or adapter | Select a standard process channel or supply a specific writer |
| Output session | Bind the destination, apply its capabilities and route presentation events |
| Spectre.Console | Supply technical evidence and encode styles for the selected destination |
| Terminal coordination | Confirm ownership of editable rows and serialize repaint on a shared surface |

## Rules

Use `Output.Use(StandardChannel.Stdout)` or `Output.Use(StandardChannel.Stderr)` to select the corresponding standard process stream. Open and evaluate the same channel. A shell redirection remains effective. Managed replacements installed through `Console.SetOut` or `Console.SetError` are used when the caller passes those managed writers to the writer overload.

Use `Output.Use(TextWriter)` to borrow the exact writer supplied. This overload selects stable output and defaults to plain text under automatic colour policy. An explicit `colour = "always"` may preserve colour sequences in a capture or file. The writer overload performs no cursor operations. The caller retains ownership of borrowed writers. The standard-channel scope releases its own wrappers without closing the process channel.

Evaluate stdout and stderr independently. Use reliable evidence for the bound channel before applying Spectre's ANSI and colour-system detection. Reading a process-global console property or comparing a writer with `Console.Out` does not establish that the writer targets the underlying standard stream. Measure the selected console screen buffer on Windows, or the selected terminal descriptor on Linux and macOS. Recheck the selected surface width when composing each write. Stable output uses the documented unknown-width fallback.

Automatic animation requires cursor support, coordinated ownership of an identifiable region and the effective motion policy. Sessions that share a terminal coordinate repaint even when their logical channels differ. A file, string or unknown forwarding writer uses stable output. A host-specific terminal bridge would need reliable surface identity, dimensions and cursor operations. Defer a general public bridge API until an integration needs it.

The public signatures and scope lifetime are defined in [[docs/presentation/output/sessions-and-handles|Sessions and handles]]. See [[docs/presentation/output/capabilities|Capabilities and stable output]] for colour and motion preferences.

## Example

```csharp
using (Output.Use(StandardChannel.Stderr))
{
    new Warning("Two files skipped").Show();
}

using var capture = new StringWriter();
using (Output.Use(capture))
{
    new Warning("Two files skipped").Show();
}
```

The first scope sends the warning to the process stderr stream. Its presentation follows that channel's destination. The second scope records the warning in memory and keeps the writer usable after disposal.

## Verification

| Scenario | Expected behavior |
|---|---|
| stdout redirected, stderr interactive | stdout uses stable output. stderr can use terminal colour and repaint if eligible. |
| stderr redirected, stdout interactive | stderr uses stable output. stdout is evaluated independently. |
| Both channels share one terminal | Coordinate repaint on the same physical surface. |
| `Console.SetOut(capture)` | `Use(Console.Out)` follows the capture in stable mode. `Use(StandardChannel.Stdout)` follows the process stream and its capabilities. |
| A writer forwards to a file and terminal | Stable output to the supplied writer. Forced colour affects style only. |
| A terminal loses its editable region | Fall back to stable output according to [[docs/presentation/architecture/mounted-views|Mounted views and safe repaint]]. |

## References

- [Opening the standard output stream in .NET](https://learn.microsoft.com/dotnet/api/system.console.openstandardoutput)
- [Setting the managed output writer in .NET](https://learn.microsoft.com/dotnet/api/system.console.setout)
- [Spectre.Console capabilities](https://spectreconsole.net/console/reference/capabilities-reference/)
