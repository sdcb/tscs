# Parser.Source production-entry verification

This verifier compiles the real mainline `TypeScriptCS.Core` sources and calls the production entry directly:

```csharp
Parser.ParseSourceFile(options, sourceText, scriptKind)
```

No statement, list, expression, entity-name, JSDoc, or diagnostic test delegates are passed. `Parser.Entry.cs` and `Parser.Source.cs` wire the merged production slices directly:

- `Parser.Lists.cs` for source-element and delimited lists, statement/list decisions, and lookahead.
- `Parser.Variables.cs` for `var`, `let`, `const`, `using`, `await using`, declaration lists, initializers, semicolons, and lower-case binding declarations.
- `Parser.BindingPatterns.cs` and `Parser.Types.cs` for array/object binding patterns, binding elements, and the shared real `ParsePropertyName` / `ParsePropertyNameWorker` / `ParseComputedPropertyName` methods.
- `Parser.Types.cs` `ParseType` through `Parser.Variables.cs` `ParseTypeHook` for typed variable declarations.
- `Parser.Binary.cs` and the parameterless `Parser.Assignment.cs` entry points for ordinary operands, binary operators, assignment operators, conditional expressions, comma expressions, and labeled/expression statement entry.
- `Parser.Modifiers.cs` for modifier helpers used by arrow-expression dependency wiring.
- `SourceFile.Diagnostics.cs` for real `SetDiagnostics`, `SetJSDiagnostics`, and `SetJSDocDiagnostics` attachment.

The verifier checks:

- Empty/whitespace files, semicolons, literal/keyword/identifier expression statements, ASI, trailing trivia, and UTF-8 byte `Pos`/`End` values.
- `var`, `let`, `const`, `using`, `await using`, ASI, labeled statements, multi-declarator lists, typed declarations, initializers, binary precedence, conditional expressions, comma expressions, and nested/compound assignments.
- Array, nested, rest, object, literal-property, defaulted, and elided binding patterns.
- TypeScript, JS, TSX, declaration-file, JSON-empty, and forced-module metadata.
- Scanner comment directives, `@ts-check`/`@ts-nocheck`, triple-slash references, multiline JSX pragmas, and lazy JSDoc flags.
- Real parse diagnostics for scanner errors, missing semicolons after expression statements, invalid reference pragmas, invalid `resolution-mode`, and type-predicate misuse, including code, category, UTF-8 range, message key/arguments, and attached source file.
- Explicit `NotSupportedException` paths for statement kinds, JSON expressions, eager JSDoc, computed binding properties, call expressions, and top-level await reparsing that require slices not yet merged.
- Exact structural parity with the read-only Go parser at `.reference/TypeScript/tsc/internal` for 88 source-file fixtures, including ten complete locked upstream `bundled/libs/*.d.ts` files read without modification. The harness runs the locked Go 1.27.4 parser in an ephemeral module with `GOTOOLCHAIN=local`, `GOWORK=off`, `GOPROXY=off`, and `GOSUMDB=off`.

`Parser.Entry.cs` records scanner diagnostics, missing-semicolon diagnostics owned by expression-statement entry, and pragma diagnostics directly into real `SourceFile` diagnostic arrays. Grammar diagnostics raised inside merged sibling slices still call the legacy diagnostics boundary in `Parser.cs`; those unsupported paths throw `NotSupportedException` explicitly and are not claimed as recovered diagnostics.

The verifier executable has the unique assembly name `ParseSourceVerifier`. Remaining expression dependencies are explicit: direct arrow parsing in `Parser.Assignment.cs` still defers type-parameter, parameter-list, and function-block operations, while direct binary parsing in `Parser.Binary.cs` still uses ordinary operands and does not yet delegate to `Parser.Primary.cs`.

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
