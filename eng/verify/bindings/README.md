# Binding-pattern verifier

Apache-2.0 modifications: differential verification for the array and object
binding-pattern slice derived from `microsoft/TypeScript` v7.1.2
`internal/parser/parser.go`.

This verifier exercises `ParseArrayBindingPatternCore`,
`ParseObjectBindingPatternCore`, `ParseArrayBindingElement`, and
`ParseObjectBindingElement`. It compares complete variable-statement AST
subtrees against the locked upstream Go parser, including node kind, UTF-8
byte range, flags, literal text and token flags, and parent kind. The cases
cover empty patterns, nested patterns, array elisions, rest elements, default
initializers, shorthand and renamed object bindings, literal and computed
property names, comments, Unicode text, and `in` expressions in defaults.

The default production path uses the real `ParseDelimitedListCore` parser and
real assignment-expression entry, resolves array and object binding patterns
without installing hooks, and parses literal, identifier, keyword, and
private property names directly. Default initializers in array and object
bindings therefore run through the production expression path. All full Go
differential cases use the production list, assignment, and binding paths;
computed property names connect to the mainline expression-aware computed
property helper through the optional `ParsePropertyNameHook`. A separate set
of Go differential cases runs through the default production path without any
external delegates, including default initializers. The verifier does not
assert legacy not-implemented exceptions; parsed AST nodes and ordered
production diagnostics are compared with the locked upstream Go parser. Ten
malformed-input cases compare diagnostic codes and UTF-8 byte ranges for missing
commas, binding names, and closing delimiters, including nested same-offset
deduplication and recovery into following binding elements and statements. The
checks cover context clearing and restoration, child identity, parent links,
and compatibility with
`ParseVariableDeclarationWorker`, `ParseIdentifierOrPattern`, and for-statement
declaration lists.

`ParseArrayBindingPatternHook`, `ParseObjectBindingPatternHook`, and
`ParsePropertyNameHook` remain optional overrides for adjacent parser
integration or differential testing. With no hooks assigned, plain array and
object binding patterns use the production implementation.

Run from the repository root:

```powershell
dotnet build src/TypeScriptCS.Core/TypeScriptCS.Core.csproj -c Release -m:1 -nr:false
dotnet build eng/verify/bindings/BindingsVerifier.csproj -c Release -m:1 -nr:false
dotnet exec eng/verify/bindings/bin/Release/net11.0/BindingsVerifier.dll --upstream .reference/TypeScript/tsc/internal
```

Pass `.reference/TypeScript/tsc/internal` for a repository-local upstream
checkout. The Go oracle builds in a temporary directory with `GOWORK=off`,
`GOPROXY=off`, `GOSUMDB=off`, and the cached Go 1.27.4 toolchain, while the
upstream tree remains read-only.
