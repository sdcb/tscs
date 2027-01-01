# SourceFile verification

Apache-2.0 modifications. Ported from microsoft/TypeScript v7.1.2
(commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7), tsc/internal/ast/ast.go and parseoptions.go.

This standalone verifier links the migrated Ast/SourceFile*.cs, ParseOptions.cs,
PositionMap.cs, the existing generated AST nodes, and their real Core and TsPath
dependencies. It verifies parse-option defaults, NewSourceFile field assignment
and hook order, external-module format detection, casts, ForEachChild order and
short-circuiting, UpdateSourceFile and Clone identity and hook order, lazy
position and line maps, BindOnce, SourceFileDataKey caching, UTF-8 token cache
behavior, JSDoc caching, script-kind detection, and SourceFile support types.

Build and run from the repository root:

    dotnet build src/TypeScriptCS.Core/TypeScriptCS.Core.csproj -c Release -m:1 -nr:false
    dotnet build eng/verify/sourcefile/SourceFileVerify.csproj -c Release -m:1 -nr:false
    dotnet eng/verify/sourcefile/bin/Release/net11.0/SourceFileVerify.dll

All build output is ignored and disposable. No upstream files are modified.

Deferred SourceFile members depend on contracts that are not yet present in Core:
Diagnostic storage and setter methods, SpanMap/content-mapper metadata,
NodeVisitor/VisitEachChild, SubtreeFacts, pattern ambient modules, symbol tables,
SetExternalModuleIndicator tree walkers, and node-based identifier/declaration
maps.
