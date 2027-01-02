# Checker mapped types verification

Apache-2.0 modifications of `microsoft/TypeScript` v7.1.2 (commit
`715a8bf8d11b6ffac48be74167ea8caefa09e7a7`). This project is the independent
differential verifier for `src/TypeScriptCS.Core/Checker/MappedTypes`.

`CheckMappedVerifier.csproj` references the real `TypeScriptCS.Core` project,
uses the unique assembly name `CheckMappedVerifier`, and relies on the exact
`InternalsVisibleTo("CheckMappedVerifier")` attribute owned by the mapped-types
slice. It parses and binds real TypeScript sources, initializes the shared
primitive, union, tuple, mapper, symbol-link, and alias models, and never
modifies the upstream checkout.

The Go oracle is an in-package overlay copied into a temporary module. It calls
the pinned upstream mapped-type functions directly and emits deterministic
observations. `verify.json` lists the read-only upstream inputs. Across 34 real
source cases, the transcript currently compares 1,211 observations covering:

- the `TypeNodes` mapped-type entry, `GetTypeFromMappedTypeNode` node-link
  caching, spans, type allocation flags, aliases, constraints, templates, name
  types, homomorphic variables, generic mapped classification, and the shared
  `IsGenericType` generic-object flags;
- literal, keyof, property, and index-signature key enumeration;
- `ResolveMappedTypeMembers`, mapped-symbol flags and check flags, name types,
  key types, containing-type identity, synthetic origins, declaration links,
  duplicate-key merging, and typed member caching through the production
  `GetTypeOfSymbol` mapped-symbol dispatch;
- mapped-symbol type caching, strict and non-strict optionality, exact optional
  missing-type identity and removal, templates that already contain `void` or
  `undefined`, and checker diagnostic count parity;
- `Partial`, `Readonly`, `-readonly`, `-?`, `+?`, and combined optionality,
  including real `T[P]` indexed-access templates and iteration-key templates;
- real `as` remapping, including `as keyof T`, identity `as K`, and constant
  key collapse;
- homomorphic instantiation over objects, multi-parameter aliases, unions of
  literal keys, arrays, readonly arrays, tuples, readonly tuples, and optional
  tuples;
- mapped apparent types for array-constrained type parameters and upstream
  instantiation-cache identity.

`Checker/TypeNodes` now dispatches `Kind.MappedType` to
`GetTypeFromMappedTypeNode(node)` and owns mapped template conditional-flow
constraints through the mapped slice helpers. `Checker/IndexedAccess` owns the
single shared keyof and literal-property implementation, including mapped-key
enumeration. Production `GetObjectTypeInstantiation` now dispatches mapped
targets to `InstantiateMappedType`, and `IsGenericMappedType` delegates to
`IsGenericMappedTypeFromMappedTypes` through the owning checker.
`Checker/ObjectTypes` dispatches mapped member resolution and apparent-type
queries to this slice, and `Checker/Symbols` dispatches the mapped check flag to
`GetTypeOfMappedSymbolFromMappedTypes(symbol)`.

The verifier calls the production `GetObjectTypeInstantiation` for mapped
instantiation and `GetTypeOfSymbol` for mapped properties, then compares
`Checker.IsGenericType` with Go `isGenericType` and compares checker diagnostic
count, code, category, range, and rendered message text.
`InstantiateMappedSliceType` remains only as a forwarding shim for the
remaining `Checker/IndexedAccess` caller and delegates directly to production
`InstantiateType`. `GetTypeOfMappedSymbolFromMappedTypes` is the shared mapped
implementation reached from `Checker/Symbols`, while
`IsGenericMappedTypeFromMappedTypes` serves the mapped and ObjectTypes entries.

Known integration gaps are explicit and bounded:

- Property-level indexed access inside mapped templates (`T[P]`) runs through
  the shared `IndexedAccess` implementation. Mapped-object indexed-access
  constraints and template-literal remapping such as ``as `get${K}` `` still
  await their respective type-node slices.
- Generic variadic tuple key bounds (`GetKnownKeysOfTupleType`) await the tuple
  and relations slices and throw explicitly. Concrete tuple instantiation,
  including required and optional element flags, is verified.
- `GetMappedTypeNameTypeKind` uses the identity fast path for `as K`; where the
  existing relation slice cannot compare another instantiable name expression,
  it uses the remapping path used by the generic differential cases.
- Substitution instantiation applies upstream identity and union-constituent
  assignability before delegating to the relation slice; non-identity
  template-literal relation checks still await relation support.

Run from the repository root:

```powershell
dotnet build src/TypeScriptCS.Core/TypeScriptCS.Core.csproj -c Release -m:1 -nr:false
dotnet build eng/verify/checkmapped/CheckMappedVerifier.csproj -c Release -m:1 -nr:false
pwsh eng/verify/run.ps1 -Name checkmapped -Upstream .reference/TypeScript/tsc/internal
```

The repository runner selects the cached Go 1.27.4 toolchain with
`GOTOOLCHAIN=go1.27.4`, `GOWORK=off`, `GOPROXY=off`, and `GOSUMDB=off`. A direct
invocation of the built DLL accepts `--upstream <tsc/internal>` and honors
`TSCS_GO1274` when set. A successful run reports `PASS check mapped` with the
differential observation and case counts above.
