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
- `Parser.Classes.cs` for class declarations, class elements, constructors, accessors, property declarations, static blocks, private members, and class heritage clauses.
- `Parser.Modules.cs` for enum declarations and members, module and namespace declarations, dotted-namespace synthesis, global augmentations, ambient external modules, and module blocks.
- `Parser.TypeDeclarations.cs` for interface declarations, interface heritage clauses, and type-alias declarations.
- `Parser.Statements.cs` for blocks, `if`/`else`, `return`, `try`/`catch`/`finally`, `throw`, `switch`, `with`, `debugger`, `break`, and `continue` statements.
- `Parser.Imports.cs` and `Parser.Exports.cs` for import/export declarations, clauses, named/namespace bindings, type-only and phase modifiers, re-exports, and namespace exports.
- `Parser.Exports.cs` for export-default, export-equals, and namespace export declarations; `Parser.Imports.cs` for import-equals declarations and external module references.
- `Parser.BindingPatterns.cs` and `Parser.Types.cs` for array/object binding patterns, binding elements, and the shared real `ParsePropertyName` / `ParsePropertyNameWorker` / `ParseComputedPropertyName` methods.
- `Parser.Types.cs` `ParseType` through `Parser.Variables.cs` `ParseTypeHook` for typed variable declarations.
- `Parser.Primary.cs`, `Parser.Binary.cs`, `Parser.Assignment.cs`, `Parser.ObjectLiterals.cs`, `Parser.Functions.cs`, and `Parser.Classes.cs` through production dependency wiring for primary/unary/member expressions, object literals and accessors, function/class/async-function expressions, binary operators, assignments, conditionals, comma expressions, and labeled/expression statement entry.
- `Parser.JSDoc/*.cs` for eager JavaScript JSDoc, eager TypeScript `@see`/link JSDoc, JSDoc tags/types/links, and lazy JSDoc resolution on demand.
- `Parser.Modifiers.cs` for modifier helpers used by arrow-expression dependency wiring.
- `SourceFile.Diagnostics.cs` for real `SetDiagnostics`, `SetJSDiagnostics`, and `SetJSDocDiagnostics` attachment.

The verifier checks:

- Empty/whitespace files, semicolons, literal/keyword/identifier expression statements, ASI, trailing trivia, and UTF-8 byte `Pos`/`End` values.
- `var`, `let`, `const`, `using`, `await using`, ASI, labeled statements, multi-declarator lists, typed declarations, initializers, binary precedence, conditional expressions, comma expressions, and nested/compound assignments.
- `do`, `while`, classic `for`, `for-in`, `for-of`, `for await`, nested loops, and loop-embedded variable/expression statements.
- Blocks with zero or more statements, `if`/`else` chains, `return` with expression/ASI behavior, `try`/`catch`/`finally` in all clause combinations, `throw` including ASI, `switch` with case/default clauses, `with`, `debugger`, `break`/`continue`, labeled statements, and nested statements inside functions and arrow block bodies.
- Function declarations with parameters, return types, nested declarations, exported and ambient forms, arrow functions with block bodies in expression and variable-initializer positions, interface declarations with exported and ambient modifiers, and type-alias declarations with exported and ambient modifiers.
- Class declarations with modifiers, ambient members, heritage clauses, constructors, methods, properties and initializers, accessors, semicolons, static blocks, and private identifiers; enum declarations with const/export/ambient modifiers and initialized members; module, namespace, dotted namespace, global augmentation, ambient external module, and namespace-contained class declarations; export-default expressions and default-exported class/function/interface declarations; export-equals, import-equals, and computed binding elements.
- Side-effect, default, namespace, named, mixed, type-only, defer, and source imports; import attributes (`with`) and deprecated import assertions (`assert`, with their replacement diagnostic); named/local/re-export, star, namespace, type-only, and `export as namespace` declarations; exported and ambient variable declarations.
- Array, nested, rest, object, literal-property, defaulted, and elided binding patterns.
- TypeScript, JS, TSX, declaration-file, JSON-empty, and forced-module metadata.
- Non-empty JSON primitives, empty/positional/member/type-argument calls, `new` expressions, array literals, parenthesized expressions, top-level `await` expressions, and `<` comparison loops.
- Scanner comment directives, `@ts-check`/`@ts-nocheck`, triple-slash references, multiline JSX pragmas, and lazy JSDoc flags.
- Combined whole-file scenarios across modules, interfaces, type aliases, enums, namespaces, classes, imports, default exports, heritage clauses, constructors, accessors, static blocks, private members, object literals, function/class expressions, async arrows, JavaScript `@deprecated`/`@type` JSDoc with `if (count > 1)` binary conditions, and TypeScript JSDoc attachments.
- Multi-error recovery files that combine malformed class members, enum initializers, namespace interface members, conditions, typed declarations, and throws with following valid declarations and statements, verifying recovered AST shape plus attached diagnostics.
- Real parse diagnostics for scanner errors, missing semicolons after expression statements, invalid reference pragmas, invalid `resolution-mode`, type-predicate misuse, and malformed function/interface/type-alias/class/enum/namespace declarations, including code, category, UTF-8 range, message key/arguments, and attached source file.
- Exact structural parity with the read-only Go parser at `.reference/TypeScript/tsc/internal` for 330 source-file fixtures, including 114 complete locked upstream `bundled/libs/*.d.ts` files read without modification. Eighty-three of those whole files contain real interface, class, enum, namespace, type-alias, function, variable, and member declarations rather than only references; the remaining whole files are reference/comment-only compatibility declarations. The harness runs the locked Go 1.27.4 parser in an ephemeral module with `GOTOOLCHAIN=local`, `GOWORK=off`, `GOPROXY=off`, and `GOSUMDB=off`.

No pending or auto-skip fixture list remains. Every fixture in `OracleFixtures` and every locked whole upstream file must parse successfully and match the Go AST, flags, UTF-8 byte ranges, node counts, EOF metadata, and diagnostics; no exception is treated as a passing result. Import attributes and import assertions are strict positive Go-oracle fixtures with direct AST, token, value, and diagnostic checks. The only remaining explicit `NotSupportedException` assertion is `ParseIsolatedEntityName`, which is not a `ParseSourceFile` oracle fixture.

Audit findings outside this verifier slice: `lib.webworker.d.ts` now parses after JSDoc integration but mismatches Go at a template-literal-type segment (`expected "-", actual ""`); `lib.dom.d.ts` contains the same template-literal-type construct and is not in the strict whole-file set. Previously observed JavaScript `@type {number}` node-count and `if (count > 1)` CommonJS-indicator boundaries are now fixed in the mainline parser and are covered by the expanded combined JavaScript scenario above.

`Parser.Entry.cs` records scanner diagnostics, missing-semicolon diagnostics owned by expression-statement entry, and pragma diagnostics directly into real `SourceFile` diagnostic arrays. Grammar diagnostics raised inside merged sibling slices now route through `Parser.Diagnostics.cs` and the same recorder, so the Go-oracle fixtures compare recorded codes, categories, UTF-8 ranges, message key/arguments, and source-file attachment directly.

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
