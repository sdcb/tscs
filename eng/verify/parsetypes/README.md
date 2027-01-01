# Parser type-syntax verification

This verifier compiles the real `TypeScriptCS.Core` project with `Parser/Parser.Types.cs` and compares `Parser.ParseType()` with the read-only Microsoft TypeScript v7.1.2 Go parser at commit `715a8bf8d11b6ffac48be74167ea8caefa09e7a7`.

Type parsing uses the mainline production implementations for list parsing and type-start lookahead (`Parser.Lists.cs`), modifiers and constructor-type modifiers (`Parser.Modifiers.cs`), right-side-of-dot names (`Parser.NodeParsing.cs`), binding patterns (`Parser.BindingPatterns.cs`), assignment and computed-name expressions (`Parser.Assignment.cs` and `Parser.Primary.cs`), function blocks (`Parser.Functions.cs`), templates (`Parser.Templates.cs`), JSDoc attachment (`Parser.Source.cs`), and JavaScript syntax diagnostics (`Parser.JSSyntax.cs`). The verifier mirrors `Parser.Entry` by assigning `ParseTypeHook` and `ParsePropertyNameHook` to the real production methods before invoking `ParseType()` directly.

The project builds `ParseTypesVerifier` with its own exact `InternalsVisibleTo` entry in `src/TypeScriptCS.Core/VerificationAccess.cs`. At runtime, the verifier creates a uniquely named temporary directory and runs `go test` with a read-only Go overlay: the upstream `parser_test.go` is hidden and `type_oracle_test.go` is added as an in-package test. Nothing is written under the upstream source tree.

Comparisons cover:

- Simple, qualified, and generic type references, including nested names and type arguments.
- All keyword type nodes, literal types (including negative numbers and bigints), arrays, and indexed-access types.
- Union and intersection precedence, leading operators, conditional types, type operators, infer constraints, predicates, `this` types, and type queries.
- Function and constructor types with type parameters, variance/const modifiers, type and expression constraints, defaults, modifiers, `this`, optional, rest, untyped, and destructured parameters, expression initializers, return predicates, and JSDoc flags.
- Object type literals with properties, methods, call/construct signatures, index signatures, getters/setters, computed property names, accessor bodies, expression initializers, ASI and trailing separators, JSDoc flags, and nested combinations with functions, tuples, unions, and arrays.
- Mapped types with readonly/optional modifiers, key remapping via `as`, missing value annotations, extra members, and nested type forms.
- Tuples with empty, trailing-comma, optional, rest, named, function, object, and mapped element types. Speculative parenthesized tuple binding patterns use the production binding-pattern parser, so discarded node and identifier counts now match Go strictly.
- Template literal types with unions, multiple and nested spans, conditional types, and function types.
- Import types with `with` attribute clauses, quoted and unquoted names, multiple attributes, qualifiers, type arguments, and `typeof import(...)`.
- UTF-8 byte ranges, node flags, token/template flags, list ranges, parser/factory state, identifier and node counts, and child-parent reference identity.
- Complete ordered diagnostic sequences for malformed input, comparing code, category, UTF-8 range, message key/text, stringified arguments, message chains, and related information. Diagnostic fixtures also compare the recovered AST and final parser/scanner state with Go, including multi-error fixtures.
- One explicit `NotSupportedException` boundary for constructor-type parameter decorators because the shared modifier slice does not yet integrate decorator expressions; the Go oracle confirms that fixture parses upstream.

From the repository root, with the read-only upstream mirrored at `.reference/TypeScript/tsc/internal`:

```powershell
dotnet build src/TypeScriptCS.Core/TypeScriptCS.Core.csproj -c Release -m:1 -nr:false
dotnet run --project eng/verify/parsetypes/ParseTypesVerifier.csproj -c Release -m:1 -nr:false -- --upstream .reference/TypeScript/tsc/internal
```

Go is invoked with `GOTOOLCHAIN=go1.27.4`, `GOWORK=off`, and `GOPROXY=off`. Set `TSCS_GO1274` to an explicit Go 1.27.4 executable path if needed.

Each C# type-parse invocation runs with a five-second watchdog so an accidental parser loop is reported as a case-specific timeout instead of hanging the verifier. The Go oracle subprocess is limited to 60 seconds and is terminated as a process tree on timeout.
