# Binary-expression diagnostic verification

Apache-2.0 modifications of `microsoft/TypeScript` v7.1.2
(commit `715a8bf8d11b6ffac48be74167ea8caefa09e7a7`).

`CheckBinaryVerifier` references the real `TypeScriptCS.Core` project and calls the public
`SourceChecker.CheckSourceFile` entry point. Each fixture also runs through an independently
compiled in-memory Go `compiler.Program` with the same strict, no-lib, ES2022 configuration.
The comparison includes status, diagnostic code, category, half-open UTF-8 byte range, formatted
message, related information, count, and order.

The positive and negative matrix covers equality overlap (`TS2367`), relational and addition
operator compatibility (`TS2365`), arithmetic and boolean-bitwise diagnostics (`TS2362`,
`TS2363`, `TS2447`), comma side-effect analysis including prefix/postfix updates (`TS2695`),
nullish-coalescing nullability and mixing rules (`TS2871`, `TS2869`, `TS5076`), and production
assignment dispatch for simple, compound, logical-assignment, bigint, readonly, and update
operators. It includes
literal, primitive, union, nullable, `any`, conditional-union flow preservation, compound
nullish assignment, and non-ASCII UTF-8 range cases. `eng/verify/literaltypes` additionally
checks shift-simplification suggestions and `TypeOnly` diagnostic suppression directly on the
checker collections.

Run from the repository root:

```powershell
dotnet build eng/verify/checkbinary/CheckBinaryVerifier.csproj -c Release -m:1 -nr:false --disable-build-servers
dotnet eng/verify/checkbinary/bin/Release/net11.0/CheckBinaryVerifier.dll --upstream .reference/TypeScript/tsc/internal
```

The `verify.json` manifest supplies the offline Go toolchain requirement and pinned upstream
files for `eng/verify/run.ps1`.
