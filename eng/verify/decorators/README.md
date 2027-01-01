# Decorator parser verification

This standalone verifier compiles the real `TypeScriptCS.Core` project and compares decorator parsing against the locked upstream Go parser through a read-only `go test -overlay` oracle.

Coverage includes TypeScript, TSX, and JavaScript inputs; class, member, constructor, method, arrow, and parameter decorators; multiple and trailing modifier combinations; decorated class expressions; computed property-name boundaries; nested decorated classes; UTF-8 byte offsets; the `@await` recovery path; and malformed decorator recovery.

For every case, the verifier compares the full child traversal order, node kind and name, UTF-8 `Pos`/`End`, `NodeFlags`, identifier and literal text, token/template flags, diagnostic identity/code/range/order, parser counts, source flags, tree count, and parent identity. It also checks that each decorator belongs to its owner's `ModifierList` and that `ModifierFlags.Decorator` agrees with `ModifiersToFlags`.

From the repository root:

```powershell
dotnet build eng/verify/decorators/DecoratorsVerifier.csproj -c Release -m:1 -nr:false
dotnet eng/verify/decorators/bin/Release/net11.0/DecoratorsVerifier.dll --upstream .reference/TypeScript/tsc/internal
```

The verifier manifest at `eng/verify/decorators/verify.json` declares the real upstream `internal` inputs for `eng/verify/run.ps1`.
