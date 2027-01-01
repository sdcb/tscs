# Parser context and kind-decision verification

This verifier compiles the new parser context and decision slice against the real checked-in `Kind`, `NodeFlags`, `ScriptKind`, and `LanguageVariant` sources. It intentionally does not compile or modify `Parser/Utilities.cs`, whose scanner and AST node dependencies are not integrated yet.

Decisions that require scanning another token, line-break state, AST nodes, diagnostics, or the not-yet-integrated `OperatorPrecedence` table remain deferred rather than being backed by test doubles.

The verifier parses the upstream `ParsingContext` declarations, extracts the selected Go methods and functions into a temporary Go oracle, and compares:

- All 26 parsing contexts, `ParsingContext.Count`, and each `ParsingContexts` bit.
- Three Kind-only parser helpers and parser token decisions for every signed 16-bit `Kind` value.
- Identifier context combinations for Yield and Await.
- Update-expression behavior for both language variants.
- All `ScriptKind` values plus boundary sentinels for `IsJavaScript`.
- The five parser context flags, setting/clearing flags, and `DoInContext` restoration across all 32 relevant flag combinations.

From the repository root:

```powershell
dotnet build eng/verify/parser/ParserVerifier.csproj -m:1 -nr:false
dotnet eng/verify/parser/bin/Debug/net11.0/ParserVerifier.dll --upstream ../upstream/tsc/internal
```

The verifier writes only disposable build artifacts and a uniquely named temporary Go module, which it removes before exiting.
