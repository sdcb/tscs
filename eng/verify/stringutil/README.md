# StringUtil differential verification

Apache-2.0 modifications for TypeScriptCS.

This project builds against the real `src/TypeScriptCS.Core/TypeScriptCS.Core.csproj`
in Release mode. Its Go 1.27.4 oracle imports the read-only upstream
`.reference/TypeScript/tsc/internal/stringutil` package and emits a binary stream
that is checked against the production C# assembly.

## Run

Place the read-only TypeScript checkout at `.reference/TypeScript/tsc` so that
`.reference/TypeScript/tsc/internal/stringutil` is available, or set
`UPSTREAM_TSC_ROOT` to that checkout root. `--upstream <tsc-root>` is also accepted.

```powershell
$env:GOTOOLCHAIN = "go1.27.4"
$env:GOWORK = "off"
$env:GOPROXY = "off"
dotnet build eng/verify/stringutil/StringUtil.Verify.csproj -c Release -m:1 -nr:false
dotnet eng/verify/stringutil/bin/Release/net11.0/StringUtil.Verify.dll
```

The verifier requires the oracle header to report `go1.27.4` and Unicode `17.0.0`.
It validates:

- all 1,112,064 non-surrogate scalar values for Go simple lowercase, uppercase,
  `SimpleFold`, identifier start/part, JavaScript single-scalar casing, and
  `DecodeJSStringRune`;
- every simple-fold orbit, including `U+0130`/`U+0131` and Unicode 17 additions
  such as `U+1C89`/`U+1C8A` and `U+A7CB` through `U+A7CF`;
- reusable path-facing `Rune` casing, fold-key, and `EqualFold` functions;
- JavaScript `Final_Sigma` context, expansions, supplementary characters, lone
  surrogates, and `encodeURI`;
- quote, escape, BOM, rune-truncation, split-line, and UTF-8 byte indentation
  boundaries;
- ordinal/comparison order, compatibility comparers, prefix/suffix overlap, and
  Go's UTF-8 byte-length prefix/suffix folding behavior;
- WTF-8 decoding, surrogate-pair conversion, and `EncodeJSStringRune`.

## Regenerate simple-case tables

`src/TypeScriptCS.Core/StringUtil/GoSimpleCase.Generated.cs` is generated from the
pinned Go 1.27.4 standard library. With `.reference/TypeScript/tsc` present:

```powershell
Set-Location eng/verify/stringutil/oracle
$env:GOTOOLCHAIN = "go1.27.4"
$env:GOWORK = "off"
$env:GOPROXY = "off"
go run . --generate-tables ../../../../src/TypeScriptCS.Core/StringUtil/GoSimpleCase.Generated.cs
```

## Path integration

The adjacent `path/src/TypeScriptCS.Core/TsPath` implementation currently has
local `GoToLower` and `FoldKey` helpers in `PathText.cs` and a per-rune
`Rune.ToLowerInvariant` loop in `Path.cs`. Replace those bodies with delegation
to the shared functions so only one casing implementation remains:

| Path usage | Shared StringUtil function |
| --- | --- |
| `PathText.GoToLower(Rune)` | `StringUtil.GoToLower(Rune)` |
| `PathText.FoldKey(int)` | `StringUtil.GoFoldKey(int)` or `GoRunesEqualFold(left, right)` |
| `PathText.CompareCaseInsensitive` | `(int)StringUtil.CompareStringsCaseInsensitive(left, right)` |
| `PathText.EqualsCaseInsensitive` | `StringUtil.EquateStringCaseInsensitive(left, right)` |
| `Path.ToFileNameLowerCase` fallback | `StringUtil.GoToLower(rune)` while retaining its `U+0130` check |

`StringUtil.GoToUpper`, `GoSimpleFold`, and `GoRunesEqualFold` are also available.
The integer helpers are named `GoToLowerRune`, `GoToUpperRune`, `GoSimpleFold`,
`GoFoldKey`, and `GoRunesEqualFold`. The local `FoldKey` closure based on
lower/upper is not Go `SimpleFold` for `U+0131` and other asymmetric mappings;
the shared orbit key and equality functions are verified against Go 1.27.4.
