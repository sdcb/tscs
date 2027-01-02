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
observations. `verify.json` lists the read-only upstream inputs. Across 23 real
source cases, the transcript currently compares 670 observations covering:

- `GetTypeFromMappedTypeNode` node-link caching, spans, type allocation flags,
  aliases, constraints, templates, name types, homomorphic variables, and
  generic classification;
- literal, keyof, property, and index-signature key enumeration;
- `ResolveMappedTypeMembers`, mapped-symbol flags and check flags, name types,
  key types, containing-type identity, synthetic origins, declaration links,
  duplicate-key merging, and typed member caching;
- `Partial`, `Readonly`, `-readonly`, `-?`, `+?`, and combined optionality;
- real `as` remapping, including `as keyof T`, identity `as K`, and constant
  key collapse;
- homomorphic instantiation over objects, multi-parameter aliases, unions of
  literal keys, arrays, readonly arrays, tuples, readonly tuples, and optional
  tuples;
- mapped apparent types for array-constrained type parameters and upstream
  instantiation-cache identity.

The slice intentionally leaves existing mainline stubs untouched while they are
owned by other checker files. The wiring required when integrating this slice is:

- `Checker/TypeNodes/TypeNodes.cs`: route `Kind.MappedType` to
  `GetTypeFromMappedTypeNode(node)` and the `TypeOperator` `KeyOfKeyword` case to
  `GetTypeFromKeyOfTypeOperatorNode(node)` (or `GetIndexType` on its operand).
- `Checker/ObjectTypes/Checker.ObjectTypes.cs`: replace the mapped branch in
  `ResolveStructuredTypeMembers` with `ResolveMappedTypeMembers(type)`, and the
  mapped branch in `GetApparentTypeWorker` with
  `GetApparentTypeOfMappedType(type)`.
- `Checker/Symbols/Checker.Symbols.cs`: replace the `GetTypeOfMappedSymbol` stub
  with `return GetTypeOfMappedSymbolFromMappedTypes(symbol);`.
- `Checker/Types/InstantiationTypes.cs`: make `IsGenericMappedType` an instance
  method delegating to `IsGenericMappedTypeFromMappedTypes(type)`, and replace
  the mapped branch in `GetObjectTypeInstantiation` with
  `InstantiateMappedType(target, typeParameters, newMapper, newAlias)`.
- `Checker/Types/InstantiationTypes.cs`: eventually route the standard `Index`
  instantiation branch to `GetIndexType(InstantiateType(target, mapper))`; the
  mapped slice currently provides that routing internally through
  `InstantiateMappedSliceType`.

`GetObjectTypeInstantiationForMappedType`, `GetTypeOfMappedSymbolFromMappedTypes`,
and `IsGenericMappedTypeFromMappedTypes` are the standalone entry points used by
the verifier until those stubs are replaced. They preserve upstream parameter,
cache, and symbol-link behavior and are not placeholder results.

Known integration gaps are explicit and bounded:

- `TypeNodes.cs` remains unchanged, so ordinary `GetTypeFromTypeNode` dispatch
  for mapped and keyof nodes still throws until the wiring above lands. The
  verifier calls the mapped entry points directly.
- Existing indexed-access and template-literal type-node slices are still
  separate work. Fixtures therefore use mapped templates over the iteration key
  (`Partial<T> = { [P in keyof T]?: P }`, `Readonly<T> = { readonly [P in keyof T]: P }`),
  while template-literal remapping such as ``as `get${K}` `` awaits those slices.
- Generic variadic tuple key bounds (`GetKnownKeysOfTupleType`) await the tuple
  and relations slices and throw explicitly. Concrete tuple instantiation,
  including required and optional element flags, is verified.
- Generic reducible-union deferral in `ShouldDeferIndexType` awaits the
  union-reduction slice; non-reducible unions and mapped key unions are verified.
- `GetMappedTypeNameTypeKind` uses the identity fast path for `as K`; where the
  existing relation slice cannot compare another instantiable name expression,
  it uses the remapping path used by the generic differential cases.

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
