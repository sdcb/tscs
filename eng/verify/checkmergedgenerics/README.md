# CheckMergedGenericsVerifier

Apache-2.0 modifications of microsoft/TypeScript v7.1.2 commit
`715a8bf8d11b6ffac48be74167ea8caefa09e7a7`.

This standalone verifier reproduces the merged generic interface path behind
the Hono module-check mismatch. Four `interface Promise<T>` declarations in
separate script files merge into one global symbol; resolving
`Promise<HtmlEscapedString>` and a generic `Promise<T>` must produce one
effective type parameter and no TS2314 diagnostics, while an explicit wrong
arity must still report TS2314 with the merged parameter count.

The verifier parses and binds synthetic multi-file fixtures and the real
bundled `lib.es5.d.ts`, `lib.es2015.iterable.d.ts`,
`lib.es2015.symbol.wellknown.d.ts`, and `lib.es2018.promise.d.ts` files through
the production C# parser, binder, and checker, then compares type identities,
resolved arguments, type parameters, effective arguments, and complete target
diagnostic fields (including UTF-8 byte ranges, keys, and message arguments)
line by line with a temporary Go overlay of the read-only upstream checker.

Run it from the repository root:

```powershell
pwsh eng/verify/run.ps1 -Name checkmergedgenerics -Upstream .reference/TypeScript/tsc/internal
```

The verifier assembly is `CheckMergedGenericsVerifier`.
