# JsNum verification

This verifier references the real `src/TypeScriptCS.Core/TypeScriptCS.Core.csproj` project and checks the public `TypeScriptCS.JsNum` API used by the scanner plus the rest of the migrated number slice. Upstream sources are `.reference/TypeScript/tsc/internal/jsnum/jsnum.go`, `string.go`, and `pseudobigint.go`.

The verifier covers:

- Scanner replacement calls: `Number.FromString(text).ToString()` and `PseudoBigInt.ParsePseudoBigInt(text)`.
- Upstream formatting cases, exponentiation boundary values, numeric operations, and `FromString` edge cases.
- A fixed-seed differential of 50,000 binary64 bit patterns against Node's `String(number)`.
- A fixed-seed differential of 10,000 numeric strings against Node's `Number(string)`.
- Fixed-seed `PseudoBigInt` literals against Node `BigInt`, plus curated grammar and validation cases.
- A Go 1.27.4 oracle for `Exponentiate` and exhaustive three-character plus seeded `PseudoBigInt` grammar inputs.

The verifier calls only `TypeScriptCS.JsNum` and does not invoke the temporary `Scanner/JsNumber.cs` helpers. Their call sites map to the migrated API as follows:

| Temporary scanner call | Migrated JsNum call |
| --- | --- |
| `JsNumber.FromString(text)` | `Number.FromString(text)` |
| `JsNumber.NumberToString(JsNumber.FromString(text))` | `Number.FromString(text).ToString()` |
| `JsNumber.ParsePseudoBigInt(text)` | `PseudoBigInt.ParsePseudoBigInt(text)` |

The upstream exported functions and methods are all present in `TypeScriptCS.JsNum`; no additional compatibility wrapper is required.

From the repository root:

```powershell
dotnet build src/TypeScriptCS.Core/TypeScriptCS.Core.csproj -c Release -m:1 -nr:false
dotnet build eng/verify/jsnum/JsNumVerifier.csproj -c Release -m:1 -nr:false
dotnet run --project eng/verify/jsnum/JsNumVerifier.csproj -c Release --no-build --no-restore
```

The verifier requires a local `node` executable and the cached Go 1.27.4 toolchain. The Go oracle runs offline with `GOTOOLCHAIN=go1.27.4`, `GOWORK=off`, and `GOPROXY=off`. Build outputs and caches are ignored.
