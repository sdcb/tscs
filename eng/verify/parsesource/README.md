# Parser.Source verification

This verifier compiles the real mainline `TypeScriptCS.Core` sources together with `Parser/Parser.Source.cs`. It exercises the real `Ast.SourceFile`, `NodeFactory`, `Parser`, scanner, comment-range scanner, diagnostics messages, and UTF-8 byte offsets.

`Parser.Source.cs` owns the source-file entry points and calls sibling parser slices through `SourceFileParserDependencies`:

- `ParseListIndex` supplies the `parseListIndex` implementation for `ParsingContext.SourceElements`.
- `ParseStatement` supplies top-level statement parsing, including variable statements and complete expressions.
- `ParseEntityName` supplies the parser used by `ParseIsolatedEntityName`.
- `WithJSDoc` optionally replaces the complete upstream `withJSDoc` behavior. Without it, TypeScript lazy JSDoc flags are set for ordinary comments and eager JSDoc parsing fails explicitly.
- `AttachDiagnostics`, `AttachJavaScriptDiagnostics`, and `FindCommonJSModuleIndicator` are optional integration points for source-file metadata owned by slices not yet present in mainline `SourceFile`.

The committed default dependencies reject list and statement parsing with `NotSupportedException`. The verifier injects a narrow, explicitly bounded dependency harness for semicolon statements and literal expression statements; the harness rejects every token outside that subset. It does not claim to implement the production list, statement, or expression slices.

The verifier checks:

- Empty files, whitespace-only files, semicolons, numeric/string/keyword literal expression statements, ASI, and trailing trivia.
- UTF-8 byte `Pos`/`End` values, statement-list ranges, EOF ranges, node/text/identifier counts, flags, and distinct node identities.
- `ForEachChild` order and every child-to-parent link, including stopping a traversal early.
- TypeScript, JS, TSX, declaration-file, JSON-empty, and forced-module metadata.
- Scanner comment directives, `@ts-check`/`@ts-nocheck`, triple-slash references, multiline JSX pragmas, and lazy JSDoc flags.
- Explicit `NotSupportedException` paths for missing statement dependencies, non-empty JSON, eager JSDoc, and the current parser diagnostic boundary.
- Exact structural parity with the read-only Go parser at `.reference/TypeScript/tsc/internal` for 39 source-file fixtures. The harness runs the locked Go 1.27.4 parser in an ephemeral module with `GOTOOLCHAIN=local`, `GOWORK=off`, `GOPROXY=off`, and `GOSUMDB=off`.

From the repository root:

```powershell
dotnet build eng/verify/parsesource/ParseSourceVerifier.csproj -c Release -m:1 -nr:false
dotnet eng/verify/parsesource/bin/Release/net11.0/ParseSourceVerifier.dll --upstream .reference/TypeScript/tsc/internal
```

When the upstream tree is elsewhere, pass its read-only `tsc/internal` directory as a relative or temporary path argument:

```powershell
dotnet eng/verify/parsesource/bin/Release/net11.0/ParseSourceVerifier.dll --upstream <tsc-root>/internal
```

The verifier writes only build artifacts and a uniquely named temporary Go module, which it removes before exiting. No upstream files are modified.
