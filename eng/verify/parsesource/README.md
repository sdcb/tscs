# Parser.Source production-entry verification

This verifier compiles the real mainline `TypeScriptCS.Core` sources and calls the production entry directly:

```csharp
Parser.ParseSourceFile(options, sourceText, scriptKind)
```

No statement, list, expression, entity-name, JSDoc, or diagnostic test delegates are passed. `Parser.Entry.cs` and `Parser.Source.cs` wire the merged production slices directly:

- `Parser.Lists.cs` for source-element and delimited lists, statement/list decisions, and lookahead.
- `Parser.Variables.cs` for `var`, `let`, `const`, `using`, `await using`, declaration lists, initializers, semicolons, and lower-case binding declarations.
- `Parser.Loops.cs` for `do`, `while`, `for`, `for-in`, `for-of`, and `for await` statements through production loop dependencies.
- `Parser.Functions.cs` for function declarations, signature flags, function blocks, and arrow-function block bodies through the mainline `Primary` production dependencies.
- `Parser.TypeDeclarations.cs` for interface declarations, interface heritage clauses, and type-alias declarations.
- `Parser.Statements.cs` for blocks, `if`/`else`, `return`, `try`/`catch`/`finally`, `throw`, `switch`, `with`, `debugger`, `break`, and `continue` statements.
- `Parser.Imports.cs` and `Parser.Exports.cs` for import/export declarations, clauses, named/namespace bindings, type-only and phase modifiers, re-exports, and namespace exports.
- `Parser.BindingPatterns.cs` and `Parser.Types.cs` for array/object binding patterns, binding elements, and the shared real `ParsePropertyName` / `ParsePropertyNameWorker` / `ParseComputedPropertyName` methods.
- `Parser.Types.cs` `ParseType` through `Parser.Variables.cs` `ParseTypeHook` for typed variable declarations.
- `Parser.Primary.cs`, `Parser.Binary.cs`, and `Parser.Assignment.cs` through production dependency wiring for primary/unary/member expressions, binary operators, assignments, conditionals, comma expressions, and labeled/expression statement entry.
- `Parser.Modifiers.cs` for modifier helpers used by arrow-expression dependency wiring.
- `SourceFile.Diagnostics.cs` for real `SetDiagnostics`, `SetJSDiagnostics`, and `SetJSDocDiagnostics` attachment.

The verifier checks:

- Empty/whitespace files, semicolons, literal/keyword/identifier expression statements, ASI, trailing trivia, and UTF-8 byte `Pos`/`End` values.
- `var`, `let`, `const`, `using`, `await using`, ASI, labeled statements, multi-declarator lists, typed declarations, initializers, binary precedence, conditional expressions, comma expressions, and nested/compound assignments.
- `do`, `while`, classic `for`, `for-in`, `for-of`, `for await`, nested loops, and loop-embedded variable/expression statements.
- Blocks with zero or more statements, `if`/`else` chains, `return` with expression/ASI behavior, `try`/`catch`/`finally` in all clause combinations, `throw` including ASI, `switch` with case/default clauses, `with`, `debugger`, `break`/`continue`, labeled statements, and nested statements inside functions and arrow block bodies.
- Function declarations with parameters, return types, nested declarations, exported and ambient forms, arrow functions with block bodies in expression and variable-initializer positions, interface declarations with exported and ambient modifiers, and type-alias declarations with exported and ambient modifiers.
- Side-effect, default, namespace, named, mixed, type-only, defer, and source imports; named/local/re-export, star, namespace, type-only, and `export as namespace` declarations; exported and ambient variable declarations.
- Array, nested, rest, object, literal-property, defaulted, and elided binding patterns.
- TypeScript, JS, TSX, declaration-file, JSON-empty, and forced-module metadata.
- Non-empty JSON primitives, empty/positional/member/type-argument calls, `new` expressions, array literals, parenthesized expressions, top-level `await` expressions, and `<` comparison loops.
- Scanner comment directives, `@ts-check`/`@ts-nocheck`, triple-slash references, multiline JSX pragmas, and lazy JSDoc flags.
- Real parse diagnostics for scanner errors, missing semicolons after expression statements, invalid reference pragmas, invalid `resolution-mode`, and type-predicate misuse, including code, category, UTF-8 range, message key/arguments, and attached source file.
- Exact structural parity with the read-only Go parser at `.reference/TypeScript/tsc/internal` for 233 source-file fixtures, including 58 complete locked upstream `bundled/libs/*.d.ts` files read without modification. Forty-eight of those whole files contain real interface, type-alias, function, variable, and member declarations rather than only references. The harness runs the locked Go 1.27.4 parser in an ephemeral module with `GOTOOLCHAIN=local`, `GOWORK=off`, `GOPROXY=off`, and `GOSUMDB=off`.

Fifteen fixtures remain in the pending Go-oracle list: forced-module `await;`, eager JSDoc, computed bindings, export assignments, import-equals, import attributes, JavaScript imports, class/enum declarations, and declaration syntax-error probes whose diagnostics still reach the legacy parser diagnostic boundary. Other upstream library files are not yet in the locked whole-file set because they require still-unimplemented class/enum/namespace/module declarations or computed property names in `Parser.Types`. The Go oracle always parses every fixture. If the C# production entry currently throws `NotSupportedException`, the verifier records that explicit pending state without matching any exception text; once implemented, the same fixture automatically switches to exact AST and diagnostic comparison against Go.

`Parser.Entry.cs` records scanner diagnostics, missing-semicolon diagnostics owned by expression-statement entry, and pragma diagnostics directly into real `SourceFile` diagnostic arrays. Grammar diagnostics raised inside merged sibling slices still call the legacy diagnostics boundary in `Parser.cs`; those unsupported paths throw `NotSupportedException` explicitly and are not claimed as recovered diagnostics.

The verifier executable has the unique assembly name `ParseSourceVerifier`. The separate `ParseIsolatedEntityName` entry remains an explicit `NotSupportedException` check and is not a `ParseSourceFile` oracle fixture.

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
