---
type: concept
---

# Build baseline

C# 15 preview is the language for the shared backend and official contracts. The root global.json pins SDK 11.0.100-rc.2.26504.105 with allowPrerelease enabled and rollForward disabled. The SDK supplies the compiler.

## Responsibilities

Build the C# library, bridge and Nushell plugin with the pinned SDK and LangVersion preview. An explicit dotnet path is convenient when the SDK is installed outside PATH. Applications consume the library from a matching .NET runtime. See [[docs/integration/local-artifacts|Local presentation artifacts]] for the bundle and its requirements.

## Rules

- Native InlineInput and ComponentInput unions accept interface and string cases at authoring boundaries.
- Use params IEnumerable<T> for variadic sequences and retain the required-first-row table overload.
- Keep validation, named arguments and identity in the public API when applying newer syntax.
- The framework-dependent bundle is the verified local baseline. [[docs/questions/native-aot-or-jit|Native AOT or JIT]] tracks the deployment decision.

## Example

```json
{
  "sdk": {
    "version": "11.0.100-rc.2.26504.105",
    "rollForward": "disable",
    "allowPrerelease": true
  }
}
```

```xml
<PropertyGroup>
  <LangVersion>preview</LangVersion>
</PropertyGroup>
```

Run dotnet --version from the repository root to verify SDK resolution. [Microsoft's union documentation](https://learn.microsoft.com/en-us/dotnet/csharp/whats-new/tutorials/unions) describes the preview feature. The pin records a reproducible compiler selection; it does not install an SDK or change the other installed SDK.
