---
type: concept
---

# Build baseline

C# 15 is the language for the shared backend and official contracts. The root global.json pins SDK 11.0.101 with allowPrerelease disabled and rollForward disabled. The SDK supplies the compiler.

## Responsibilities

Build the C# library, bridge and Nushell plugin with the pinned SDK and LangVersion 15.0. An explicit dotnet path is convenient when the SDK is installed outside PATH. Applications consume the library from a matching .NET runtime. See [[docs/integration/local-artifacts|Local presentation artifacts]] for the bundle and its requirements.

## Rules

- Native InlineInput and ComponentInput unions accept interface and string cases at authoring boundaries.
- Use params IEnumerable<T> for variadic sequences and retain the required-first-row table overload.
- Keep validation, named arguments and identity in the public API when applying newer syntax.
- The root `Directory.Build.props` enables nullable analysis and promotes the `nullable` warning group to errors for every C# project, including the session contract tests.
- The core project generates its XML API documentation and treats missing XML comments on visible API as a build error (`CS1591`). Use XML documentation for public and internal declarations. Explain implementation invariants where the code relies on them.
- The native presentation CI job uses the pinned SDK, verifies C# formatting and runs the C#, bridge, Python, PowerShell and Nushell contract suites on Windows.
- Run `python scripts/check_dotnet_api.py` from a checkout containing commit `6abedf9`. This builds both revisions with the pinned SDK and checks public and protected binary and source declarations, including member visibility, nullable annotations, parameter names and optional defaults. Canonical shape checks run on the managed metadata before trimming.
- Run `python scripts/check_portability.py linux-x64` on Linux, `osx-arm64` on Apple Silicon or `win-x64` on Windows, with the corresponding Native AOT prerequisites. Install `pyte==0.8.2` on Unix or `pywinpty` on Windows. The suite runs layout and timing contracts, then executes the public session and terminal consumers under both .NET and Native AOT. The CI matrix treats publish warnings as errors.
- The framework-dependent bundle is the verified local baseline. [[docs/questions/native-aot-or-jit|Native AOT or JIT]] tracks the deployment decision.

## Example

```json
{
  "sdk": {
    "version": "11.0.101",
    "rollForward": "disable",
    "allowPrerelease": false
  }
}
```

```xml
<PropertyGroup>
  <LangVersion>15.0</LangVersion>
</PropertyGroup>
```

Run dotnet --version from the repository root to verify SDK resolution. [Microsoft's union documentation](https://learn.microsoft.com/en-us/dotnet/csharp/whats-new/tutorials/unions) describes the language feature. The pin records a reproducible compiler selection; it does not install an SDK or change the other installed SDK.
