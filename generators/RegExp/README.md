# RegExp Unicode table generator

Source: microsoft/TypeScript v7.1.2 at commit
715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
Apache-2.0 modifications: this generator and its output are adapted for
TypeScriptCS from the Go implementation in
`.reference/TypeScript/tsc/internal/scanner/unicodeproperties.go`.

The generator reads the five upstream declarations and emits
`src/TypeScriptCS.Core/Scanner/UnicodeProperties.cs`. It preserves the exact
Table 66 non-binary aliases, Table 67 binary properties, Table 68 properties of
strings, Unicode 15.1 script values, and General_Category values and aliases.
Generation fails on missing declarations, reordering, duplicates, or an
inventory mismatch: 6 non-binary aliases, 98 binary properties, 7 binary
properties of strings, 324 script values, and 80 General_Category values.

The generated C# API exposes read-only frozen lookup tables named after the Go
variables plus query methods with Go map semantics. Unknown non-binary aliases
return the empty string, unknown canonical property names return `null`, and
membership queries return `false`. The `Script` and `Script_Extensions` entries
refer to the same `ScriptValues` instance, preserving upstream set identity.

Build and run from the repository root:

```powershell
dotnet build generators/RegExp/TypeScriptCS.Generators.RegExp.csproj -m:1 -nr:false
dotnet generators/RegExp/bin/Debug/net11.0/TypeScriptCS.Generators.RegExp.dll `
  --input .reference/TypeScript/tsc/internal/scanner/unicodeproperties.go `
  --output src/TypeScriptCS.Core/Scanner/UnicodeProperties.cs
```

Use `--check` instead of writing to verify that the generated source is current.
