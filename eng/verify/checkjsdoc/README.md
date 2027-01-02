# CheckJSDocVerifier

Apache-2.0 modifications of `microsoft/TypeScript` v7.1.2 (commit
`715a8bf8d11b6ffac48be74167ea8caefa09e7a7`).

This standalone verifier exercises `Checker/JSDocChecking` through the real
`ProgramGraphLoader`, `Checker.Program`, `Checker.NewChecker`, parser, binder,
name resolution, symbol, and type objects. Its own `InternalsVisibleTo` grants
only `CheckJSDocVerifier` access to the slice.

The Go oracle is compiled through a temporary read-only `-overlay` of the pinned
upstream `checker` package. It constructs the real `compiler.NewProgram` and
`GetTypeChecker`, walks Program source files in order, reads the real Go
`Node.EagerJSDoc` cache, executes the exact `checkSourceElementWorker` JSDoc
entry using the real `checkJSDocComments`, and records symbol-reference links,
UTF-8 node ranges, JSDoc/tag shapes, and `resolveJSDocMemberName` results. The
C# side performs the same observations through `CheckSourceElementJSDoc`,
`CheckJSDocComments`, `CheckJSDocComment`, and `ResolveJSDocMemberName`.

Coverage includes:

- TypeScript lazy JSDoc for ordinary comments and non-link tags, versus eager
  parsing for inline links and `@see` comments;
- JavaScript eager JSDoc for ordinary text, `@link`, `@linkcode`, and
  `@linkplain`, plus every structured and unknown tag kind whose comment list
  can contain inline links;
- non-JSDoc line and block comments, which never enter JSDoc checking;
- tag order, duplicate links, missing targets, host-signature parameter links,
  qualified namespace exports, prototype/member fallback, and Unicode UTF-8
  byte offsets;
- class prototype links and inherited instance members resolved through the
  shared class base-type path;
- the upstream `Type | Namespace | Value` reference meaning recorded on every
  resolved link symbol.

An additional boundary check uses an inherited interface member link that Go
resolves but the current `Checker/ObjectTypes` interface-heritage resolver
cannot construct. C# must throw a `NotSupportedException` containing the exact
unsupported feature on both first and repeated calls; it does not silently
skip the link.

## Scope and explicit boundaries

`CheckSourceElementJSDoc` is the extracted upstream entry fragment ready for
the next round to call from `Checker/SourceChecking`. That slice still throws
for `HasJSDoc` until integration is performed separately.

This verifier covers `checkJSDocComments` and its direct resolution helpers.
It does not port the separate `checkJSDocType`/`checkJSDocTypeIsInJsFile`
diagnostic path, unresolved qualified-name diagnostic reporting, or complete
Object/Function global augmentation. Interface heritage, some alias paths,
late-bound export containers, and uninitialized global augmentation types fail
explicitly through `NotSupportedException` or the existing Checker/Symbols
unsupported-feature contract.

Run from the repository root:

```powershell
pwsh eng/verify/run.ps1 -Name checkjsdoc -UpstreamRoot ../upstream/tsc/internal
```
