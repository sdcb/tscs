# Public read-only parsing API verification

This verifier calls `TypeScriptCS.Public.Parsing` from a separate `PublicParseVerifier` assembly through the real `TypeScriptCS.Core` project reference. It has no `InternalsVisibleTo` access and uses only the public facade together with the public `Kind`, `NodeFlags`, `TextRange`, `ScriptKind`, and `Category` value types.

Source basis: microsoft/TypeScript v7.1.2, commit `715a8bf8d11b6ffac48be74167ea8caefa09e7a7`, `.reference/TypeScript/tsc/internal/parser/parser.go`, `.reference/TypeScript/tsc/internal/ast/ast.go`, `.reference/TypeScript/tsc/internal/ast/parseoptions.go`, and `.reference/TypeScript/tsc/internal/ast/diagnostic.go`. Apache-2.0 modifications: original public API verifier, read-only-view checks, and static baselines generated from the read-only Go production parser.

The verifier checks:

- Full ordered trees for empty TypeScript, exported Unicode TypeScript with declarations and nested expressions, a Unicode class declaration with modifiers, a field, and a method, a decorated Unicode class with class, field, and parameter decorators, Unicode TSX/JSX, a Unicode JSON object, and a JavaScript variable statement.
- Every visited node's `Kind`, half-open UTF-8 byte `Range`, `NodeFlags`, child count, and ordered child identity against the Go baselines.
- Parse diagnostic code, category, UTF-8 byte range, and formatted message for missing semicolons, an unterminated string after a four-byte emoji, a Unicode identifier recovery diagnostic, and decorator placement recovery with its recovered class tree.
- Stable lazy child and diagnostic collections: repeated accesses reuse the same collection and child views, the backing arrays are not exposed, collection mutation is rejected, and failed mutation does not alter the result.
- Explicit input failure validation: `ScriptKind.Unknown` and non-rooted file names surface the production `InvalidOperationException`; null text and file names are rejected with `ArgumentNullException`.
- AOT compatibility through ordinary generics and collection types, with no reflection or dynamic code.

Run directly from the repository root:

```powershell
dotnet build eng/verify/publicparse/PublicParseVerifier.csproj -c Release -m:1 -nr:false
dotnet eng/verify/publicparse/bin/Release/net11.0/PublicParseVerifier.dll --upstream .reference/TypeScript/tsc/internal
```

Run through the shared offline verifier harness, including NativeAOT:

```powershell
pwsh eng/verify/run.ps1 -Name publicparse -UpstreamRoot .reference/TypeScript
pwsh eng/verify/run.ps1 -Name publicparse -UpstreamRoot .reference/TypeScript -Aot
```

This verifier validates the public read-only parsing facade over the currently migrated production parser slices. Syntax branches that still throw `NotSupportedException` remain explicit failures and are not represented as parsed trees.
