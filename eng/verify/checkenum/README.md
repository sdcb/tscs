# Checker enums verification

Apache-2.0 modifications of `microsoft/TypeScript` v7.1.2
(commit `715a8bf8d11b6ffac48be74167ea8caefa09e7a7`) for the TypeScriptCS port.

`CheckerEnumsVerifier` compiles against the real `TypeScriptCS.Core` project and
compares the C# enum checker slice with a temporary overlay compiled against the
pinned read-only Go checker package. The observations cover:

- automatic numeric increments, negative numbers, exponential literals, duplicates,
  string enums, templates, unary and binary numeric operators, bit operations,
  shifts, exponentiation, and JavaScript special values;
- unqualified, qualified, and element-access member references within an enum,
  across declarations, forward/self reference diagnostics, and cached values;
- constant variables, ambient enums, const-enum diagnostics, nonconstant computed
  initializers, isolated-module cross-file provenance, numeric member names, and
  UTF-8 diagnostic offsets;
- declared enum unions, computed enum types, fresh/regular enum literal identity,
  member declared types, repeated getter calls, type-count deltas, and shared
  NameResolution symbol-reference flags;
- source-level `checkEnumDeclaration` and `checkEnumMember` observations across
  multi-file programs: duplicate numeric/string values, member references,
  exported and merged declarations, const/non-const merging, omitted-initializer
  rules, erasable syntax, CommonJS name collisions, numeric/private/computed member
  names, unresolved expressions, diagnostics, UTF-8 ranges, and cached enum values;
- checker relation matrices for `Enum` and `EnumLiteral`: enum identity/value caches,
  same-name enum compatibility, numeric and string literal bridges, number-to-enum
  bit-flag assignments, enum unions, computed enums, and const vs regular enums;
- the `CheckerEnumResolver` adapter consumed by `Transformer/RuntimeTypeScript`,
  including member values and referenced export containers.

Run from the repository root:

```powershell
dotnet build src/TypeScriptCS.Core/TypeScriptCS.Core.csproj -c Release -m:1 -nr:false --disable-build-servers
dotnet build eng/verify/checkenum/CheckerEnumsVerifier.csproj -c Release -m:1 -nr:false --disable-build-servers
dotnet eng/verify/checkenum/bin/Release/net11.0/CheckerEnumsVerifier.dll --upstream .reference/TypeScript/tsc/internal
```

The verifier creates its temporary Go module under the system temp directory and
removes it afterward. It never writes to the upstream tree.
