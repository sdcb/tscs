# JavaScript syntax verifier

Apache-2.0 modifications: independently verifies `Parser/Parser.JSSyntax.cs`
and its variable and arrow-function call sites against the locked Microsoft
TypeScript v7.1.2 Go parser.

The verifier uses an in-package `go test` overlay so the read-only upstream
implementation of `checkJSSyntax`, `checkJSDecoratorSyntax`, and
`attachFileToDiagnostics` is called directly on real upstream AST nodes built
with `NodeFactory`. The C# side builds the matching real nodes with the migrated
`Parser` and `NodeFactory`, collects diagnostics in the shared parser
`_jsDiagnostics` storage owned by `Parser.Source.cs`, and observes attachment
through the upstream `ParseSourceFileWorker` path. It compares codes, categories,
UTF-8 byte ranges, message keys, arguments, rendered messages, file association,
related information, and nil-versus-empty diagnostic slices.

The direct cases cover every `checkJSSyntax` branch, illegal and legal decorator
placement, all non-JavaScript modifiers, reparsed child nodes, JavaScript and
non-JavaScript file flags, and UTF-8 trivia trimming. A second set parses
JavaScript imports, exports, `as`, and `satisfies` through the C# parser entry
points. Full-entry cases call the real `Parser.ParseSourceFile` for variable
statements, typed variable declarations, declaration modifiers, JavaScript
recovery, and direct arrow expressions, then compare JS diagnostics, parse
diagnostics, and every node's kind, UTF-8 byte range, and flags with the full
upstream `ParseSourceFile` result.

Run only this verifier from the repository root:

```powershell
pwsh eng/verify/run.ps1 -Name jssyntax -UpstreamRoot ../upstream/tsc/internal
```

The upstream tree is never modified. The temporary overlay, input, output, and
compiled Go test binary stay outside the repository.
