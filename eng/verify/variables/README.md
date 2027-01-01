# Variable statement verifier

Apache-2.0 modifications: differential verification for the variable declaration
slice derived from `microsoft/TypeScript` v7.1.2 `internal/parser/parser.go`.

The verifier exercises `ParseVariableStatement`,
`ParseVariableDeclarationList`, `ParseVariableDeclarationWorker`, simple
identifier bindings, array and object binding patterns, initializer ordering,
exclamation assertions, and var/let/const/using/await-using flags. It runs the
locked upstream Go parser to produce real AST metadata and compares kind, UTF-8
byte range, flags, token flags, literal text, and relative parent kind for every
node in the variable statement subtrees.

Five malformed-input cases compare ordered production parser diagnostics with
the Go oracle by numeric code and UTF-8 byte range, together with recovered
statement trees and context state. They cover missing variable names, missing
initializer expressions, missing declaration commas, same-offset deduplication,
Unicode byte offsets, and recovery into later declarations and statements.

Variable declaration lists and array/object binding patterns use the default
production entry points (`ParseDelimitedListCore`,
`ParseArrayBindingPatternCore`, and `ParseObjectBindingPatternCore`) without
installing list or pattern hooks. Type annotations also use the default
production path through `ParseType` without installing `ParseTypeHook`.
Go-oracle cases cover keyword, union, array, and UTF-8-named typed declarations
alongside multi-name lists, elisions, nested patterns, and object
shorthand/rename/rest forms. The already ported literal expression parser is
supplied through `ParseAssignmentExpressionOrHigherHook` for numeric and string
initializers.

Error branches use explicit callbacks that return `null`: a null delimited-list
element for the real list core, a null declaration-list hook result, a null
initializer hook result, and a null type hook result. These checks verify token
and context behavior while preserving explicit hook-override semantics.

Run from the repository root:

```powershell
dotnet build src/TypeScriptCS.Core/TypeScriptCS.Core.csproj -c Release -m:1 -nr:false
dotnet build eng/verify/variables/VariablesVerifier.csproj -c Release -m:1 -nr:false
dotnet run --project eng/verify/variables/VariablesVerifier.csproj -c Release --no-build -- --upstream .reference/TypeScript/tsc/internal
```

For a repository-local upstream checkout, pass
`.reference/TypeScript/tsc/internal` instead. The Go oracle uses `GOWORK=off`,
`GOPROXY=off`, and the cached Go 1.27.4 toolchain without modifying upstream.
