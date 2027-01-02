# Checker conditional types verification

Apache-2.0 modifications of `microsoft/TypeScript` v7.1.2 (commit
`715a8bf8d11b6ffac48be74167ea8caefa09e7a7`). This project is the independent
differential verifier for `src/TypeScriptCS.Core/Checker/ConditionalTypes`.

`CheckerConditionalTypesVerifier.csproj` references the real
`TypeScriptCS.Core` project, has the unique assembly name
`CheckerConditionalTypesVerifier`, and relies on the exact
`InternalsVisibleTo("CheckerConditionalTypesVerifier")` attribute in the
conditional-types slice. It uses real parsed and bound source files, real
checker primitive, union, tuple, mapper, relation, link, and type-parameter
models, with no C# test doubles.

`oracle_hook.go` is overlaid only into a temporary build of the read-only Go
checker package using `-overlay`; the upstream directory is never modified.
`verify.json` lists the pinned upstream inputs. The transcript compares the
following observable behavior line by line:

- concrete true/false selection for `any`, `unknown`, `never`, primitive,
  literal, nullable, union, and tuple operands;
- eager branch unions, lazy true/false/inferred-true caching, and reference
  identity of node and branch results;
- distributive instantiation over concrete types, unions, `never`, `any`, and
  `unknown`, including constraint instantiations;
- non-distributive tuple conditionals, root cache seeding, identity-mapper
  behavior, and non-distributed conditional identity;
- direct `InstantiateTypeWithAlias` and `InstantiateTypeWorker` dispatch with
  and without explicit aliases, including distributed unions, deferred
  conditionals, multi-parameter aliases, and non-distributive tuples;
- resolution of a conditional nested in a mapped type through the shared
  TypeNodes and conditional-type paths;
- immediately nested false branches, nested `any` chains, mapped branch
  parameters, parenthesized nested conditionals, and outer parameters from
  aliases, functions, interfaces, methods, and nested conditionals;
- infer parameter metadata and `GetTypeFromInferTypeNode` link caching;
- type counts for conditional construction and instantiation where the
  participating cross-slice helpers allocate identically in both engines.

The explicit-gap check confirms that inference-context evaluation fails with
its documented `NotSupportedException` instead of fabricating results. Tuple-
relation fixtures omit only allocation counts because the existing Relations
slice does not materialize tuple base members identically; type shape, flags,
roots, caches, branch identity, and branch results remain differential. Free
type-parameter restrictive relation is not part of this slice because the
existing Relater lacks the upstream type-parameter constraint shortcut.

Run from the repository root:

```powershell
dotnet build src/TypeScriptCS.Core/TypeScriptCS.Core.csproj -c Release -m:1 -nr:false
dotnet build eng/verify/checkconditionaltypes/CheckerConditionalTypesVerifier.csproj -c Release -m:1 -nr:false
pwsh eng/verify/run.ps1 -Name checkconditionaltypes -UpstreamRoot .reference/TypeScript/tsc/internal
```

The repository runner selects the cached Go 1.27.4 toolchain with
`GOTOOLCHAIN=go1.27.4`, `GOWORK=off`, `GOPROXY=off`, and `GOSUMDB=off`. A direct
invocation of the built DLL accepts `--upstream <tsc/internal>` and uses
`TSCS_GO1274` when set. A successful run reports `PASS checker conditional
types` with 808 differential observations across 60 real-source cases and one
explicit-gap check.
