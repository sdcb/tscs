# SourceFile verification

Apache-2.0 modifications. Ported from microsoft/TypeScript v7.1.2
(commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7), tsc/internal/ast/ast.go and parseoptions.go.

This standalone verifier references the real TypeScriptCS.Core project and uses
an exact InternalsVisibleTo assembly grant from SourceFile.AssemblyInfo.cs. It
verifies parse-option defaults, NewSourceFile field assignment
and hook order, external-module format detection, casts, ForEachChild order and
short-circuiting, UpdateSourceFile and Clone identity and hook order, lazy
position and line maps, BindOnce, SourceFileDataKey caching, UTF-8 token cache
behavior, JSDoc caching, script-kind detection, parse/JS/JSDoc/bind diagnostic
storage and setters, file-bound diagnostic constructors, content-mapper metadata
with real SpanMap values, generated and hand-written binder fields with the
SourceFile Clone contract, SetExternalModuleIndicator, and a real
Parser-to-SourceFile-to-Diagnostic contract.

Build and run from the repository root:

    dotnet build src/TypeScriptCS.Core/TypeScriptCS.Core.csproj -c Release -m:1 -nr:false
    dotnet build eng/verify/sourcefile/SourceFileVerify.csproj -c Release -m:1 -nr:false
    dotnet eng/verify/sourcefile/bin/Release/net11.0/SourceFileVerify.dll --upstream ../upstream/tsc/internal

For the ignored reference layout, pass --upstream .reference/TypeScript/tsc/internal.
The verifier extracts the eight real external-module functions from upstream
parseoptions.go into a temporary Go module, builds them with GOTOOLCHAIN=local,
GOPROXY=off, and GOWORK=off, and compares all 96 fixture/option combinations
against the C# implementation.

All build output and the temporary Go module are ignored or disposable. No
upstream files are modified.

Deferred SourceFile members depend on contracts that are not yet present in Core:
SubtreeFacts JSX pruning, node-based identifier/declaration maps, and full
symbol/flow fact computation. Diagnostic.cs owns fileless DisplayMessageArgs,
Clone file propagation, and NewDiagnosticChain, while
DiagnosticComparison/DiagnosticsCollection still use their fileless slices;
those files are outside this verifier slice.
