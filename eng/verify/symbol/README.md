# Symbol verification

Apache-2.0 modifications. Ported from microsoft/TypeScript v7.1.2
(commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7), `tsc/internal/ast/symbol.go`,
`symbol_test.go`, `ids.go`, and the symbol helper section of `utilities.go`.

This verifier links the real `Symbol.cs`, `SymbolTable.cs`, `Ids.cs`, `SymbolUtilities.cs`,
`SourceFile.cs`, generated AST nodes, and the existing `Node.cs` and flag definitions into an
isolated executable. It does not use reflection or dynamic code. It checks:

- symbol accessors, null versus empty declarations, and shared `SymbolData`;
- independent per-symbol flags and IDs on symbols that share data;
- lazy `SymbolExtra` allocation and on-demand members and exports tables;
- `SymbolWithData.Initialize` identity and data rebinding;
- name-proxy insertion, unwrapped symbol identity, in-place replacement, and insertion order;
- table growth, deletion, index rebuilds, cloning, clearing, capacity hints, and nil-table reads;
- internal symbol names and all three escaping functions;
- ambient module symbol names, including quoted, Unicode, pattern, and marker edge cases;
- modifier flags, private-identifier class element declarations, symbol naming, and static detection;
- source-file ancestry and published symbol ownership, including transient and prototype invariants;
- global atomic node and symbol IDs under contention, plus high-range generator blocks and cached hits.

From the repository root, build the real main project in Release, then build and run the verifier:

```powershell
dotnet build src/TypeScriptCS.Core/TypeScriptCS.Core.csproj -c Release -m:1 -nr:false
dotnet build eng/verify/symbol/SymbolVerifier.csproj -c Release -m:1 -nr:false
dotnet eng/verify/symbol/bin/Release/net11.0/SymbolVerifier.dll
```

When an ignored upstream checkout is present beside the worktree, the source reference layout
is `.reference/TypeScript/tsc/internal`; this verifier does not modify or run the upstream tree.

`SymbolUtilities.cs` supplies `GetSourceFileOfNode`, `IsMethodOrAccessor`,
`IsPrivateIdentifierClassElementDeclaration`, `IsAmbientModuleSymbolName`,
`TryGetAmbientModuleNameFromSymbolName`, and the modifier-flags node helper. This completes the
`symbol.go` functions that depend on them.

The utility `Ast.IsExternalModule(SourceFile)` and `IsExternalOrCommonJSModule` remain deferred
because the current `SourceFile` does not yet carry `ExternalModuleIndicator` or
`CommonJSModuleIndicator`. The full generic `Node.Name()` and `Node.Text()` dispatchers are also
outside this slice; private-identifier symbol naming uses the real generated node interfaces
directly.
