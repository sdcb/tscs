# Checker enums

Apache-2.0 modifications of `microsoft/TypeScript` v7.1.2 (commit
`715a8bf8d11b6ffac48be74167ea8caefa09e7a7`) for the TypeScriptCS port.

This slice ports the enum functions from upstream `internal/checker/checker.go`:
`checkEnumDeclaration`, `checkEnumMember`, member value computation and caching,
constant expression evaluation, declared enum and enum member types, and the
numeric-name and constant-expression diagnostics attached to those functions. It
uses the existing checker symbol,
literal, union, relation, and diagnostic implementations together with the shared
`NodeLinks`, `DeclaredTypeLinks`, `NameResolution`, Symbols entity-name resolver,
and alias-resolution tables. This slice does not declare parallel name-resolution
or node-link state.

`CheckEnumDeclaration` and `CheckEnumMember` are the SourceChecking entry points.
Declaration checks preserve Go order for modifier grammar, generated-code name
collisions, merged-declaration export consistency, member checking, erasable
syntax, enum value computation, const/non-const merging, and the one-omitted-first-
initializer rule. Expression checks reuse the shared expression checker; explicit
mainline enum-reference/property-access and cross-file comparison boundaries fall
back to enum reference resolution and value checking until those slices expose them.

`CheckerEnumResolver` adapts the checker result to `IRuntimeSyntaxResolver`, while
the checker's enum slice ports the enum-relevant export-container resolution from upstream
`internal/binder/referenceresolver.go`, so `Transformer/RuntimeTypeScript` can
emit enum initializers and qualified member references with checker values.

Run the dedicated offline differential verifier from the repository root:

```powershell
dotnet build src/TypeScriptCS.Core/TypeScriptCS.Core.csproj -c Release -m:1 -nr:false --disable-build-servers
dotnet build eng/verify/checkenum/CheckerEnumsVerifier.csproj -c Release -m:1 -nr:false --disable-build-servers
dotnet eng/verify/checkenum/bin/Release/net11.0/CheckerEnumsVerifier.dll --upstream .reference/TypeScript/tsc/internal
```
