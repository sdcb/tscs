# tsc# (`tscs`)

`tscs` is an independent C#/.NET migration of the Go TypeScript compiler in
Microsoft TypeScript v7.1.2 (commit `715a8bf8d11b6ffac48be74167ea8caefa09e7a7`).
The read-only Go `tsc/internal` tree is the sole behavioral source for the port;
other C# TypeScript implementations are not used as reference material.

- Project repository: [sdcb/tscs](https://github.com/sdcb/tscs)
- Upstream source: [microsoft/TypeScript at `715a8bf`](https://github.com/microsoft/TypeScript/tree/715a8bf8d11b6ffac48be74167ea8caefa09e7a7/tsc/internal)
- Local upstream checkout convention: `.reference/TypeScript/tsc/internal`

## Status: M0 preview

This repository is at **M0, a preview migration foundation**. It contains a
working lexical scanner, a public scanning facade, a lexical CLI mode, embedded
TypeScript library declarations, and partial internal compiler slices. The
internal slices are the building blocks for the port and remain incomplete.

The documented preview surfaces are:

- `TypeScriptCS.Public.Scanning.SourceScanner` in `Sdcb.TypeScriptCS.Core` for
  lexical scanning of JavaScript/TypeScript text with half-open UTF-8 byte offsets.
- `tscs --help`, `tscs --version`, and `tscs --scan <file>` in the
  `Sdcb.TypeScriptCS.Cli` .NET tool package.

This preview does not implement an end-to-end TypeScript compiler. End-to-end
project loading, parsing, binding, type checking, declaration emit, JavaScript
emit, and watch mode are unavailable through the CLI. The project makes no claim
of complete TypeScript compatibility and does not claim that its NuGet packages
have been published to a public feed.

## Requirements

- .NET SDK `11.0.101`, pinned by `global.json`
- PowerShell 7 for the verification and release scripts under `eng/`
- The target platform's NativeAOT toolchain and native linker when publishing a
  self-contained NativeAOT executable

## CLI lexical scan

Build the CLI from the repository root:

```powershell
dotnet build src/TypeScriptCS.Cli/TypeScriptCS.Cli.csproj -c Release -m:1 -nr:false
```

Supported invocations:

| Invocation | Behavior |
| --- | --- |
| `tscs --help` | Prints the preview help and exits with code 0. |
| `tscs --version` | Prints `Version <version>` and exits with code 0. |
| `tscs --scan <file>` | Scans exactly one file and writes token NDJSON to standard output. |

Exit codes for `--scan` and the process as a whole:

- `0`: help, version, or lexical scanning completed. Lexical diagnostics are
  reported inside token records and do not change a successful scan's exit code.
- `1`: input read error or output write error, with a diagnostic on standard error.
- `2`: malformed or unsupported invocation, including any compilation command or
  unsupported option, with a diagnostic on standard error.

`--scan` reads raw bytes from the input file and uses the default `ScanOptions`:
standard language variant, the scanner's default latest script target, and trivia
skipped. The CLI does not expose JSX selection, trivia inclusion, script-target
selection, compiler options, or `tsconfig` discovery.

Each standard-output line is one JSON object with these fields, in order:

```json
{"kind":"...","text":"...","start":0,"end":0,"diagnostics":[],"eof":false}
```

- `kind` and diagnostic `category` are C# enum member names.
- `start` and `end` are half-open UTF-8 byte offsets into the original input bytes.
- Invalid UTF-8 bytes decode to U+FFFD in `text`, while offsets continue to refer
  to the original input bytes.
- Each diagnostic has `code`, `category`, `message`, `start`, and `end`.
- Scanning ends with exactly one `EndOfFile` record whose `eof` field is `true`.

For a UTF-8 file containing the following two LF-terminated lines:

```ts
// greet
const answer = 42;
```

the command:

```powershell
dotnet src/TypeScriptCS.Cli/bin/Release/net11.0/tscs.dll --scan .scratch/example.ts
```

produces:

```json
{"kind":"ConstKeyword","text":"const","start":9,"end":14,"diagnostics":[],"eof":false}
{"kind":"Identifier","text":"answer","start":15,"end":21,"diagnostics":[],"eof":false}
{"kind":"EqualsToken","text":"=","start":22,"end":23,"diagnostics":[],"eof":false}
{"kind":"NumericLiteral","text":"42","start":24,"end":26,"diagnostics":[],"eof":false}
{"kind":"SemicolonToken","text":";","start":26,"end":27,"diagnostics":[],"eof":false}
{"kind":"EndOfFile","text":"","start":28,"end":28,"diagnostics":[],"eof":true}
```

The leading comment, whitespace, and line breaks are skipped as trivia by default.

## Core `SourceScanner` example

Add a reference to `TypeScriptCS.Core` and use the `TypeScriptCS.Public.Scanning`
namespace. This example scans a string, prints every token range, reports scanner
diagnostics, and stops at `Kind.EndOfFile`:

```csharp
using TypeScriptCS.Ast;
using TypeScriptCS.Public.Scanning;

using var scanner = new SourceScanner("const answer = 42;");
while (true)
{
    ScanToken token = scanner.NextToken();
    Console.WriteLine($"{token.Kind} [{token.Range.Pos}..{token.Range.End}) {token.Text}");

    foreach (ScanDiagnostic diagnostic in token.Diagnostics)
    {
        Console.Error.WriteLine(
            $"TS{diagnostic.Code} ({diagnostic.Category}) " +
            $"[{diagnostic.Range.Pos}..{diagnostic.Range.End}): {diagnostic.Message}");
    }

    if (token.Kind == Kind.EndOfFile)
    {
        break;
    }
}
```

The example prints:

```text
ConstKeyword [0..5) const
Identifier [6..12) answer
EqualsToken [13..14) =
NumericLiteral [15..17) 42
SemicolonToken [17..18) ;
EndOfFile [18..18)
```

`SourceScanner` has two constructors and matching `Reset` overloads. The
`ReadOnlySpan<byte>` form copies raw UTF-8 input bytes and preserves offsets into
those original bytes. The `string` form encodes the string as UTF-8 first. Both
accept `ScanOptions`:

```csharp
using TypeScriptCS.Core;
using TypeScriptCS.Public.Scanning;

var options = new ScanOptions(
    languageVariant: LanguageVariant.JSX,
    scriptTarget: ScriptTarget.ESNext,
    includeTrivia: true);
using var jsxScanner = new SourceScanner("<Component />", options);
```

`ScanToken` owns its text and diagnostics, so saved values remain valid after the
scanner advances, resets, or is disposed. `ScanOptions.ScriptTarget.None` selects
the scanner default. `SourceScanner` is not thread-safe, `Dispose` is idempotent,
and operations after disposal throw `ObjectDisposedException`. The public facade
reports lexical tokens and scanner diagnostics only; it does not parse, bind,
type-check, or emit source.

## Migrated internal capabilities

The production port in `src/TypeScriptCS.Core/` contains the following internal
foundations. These are migration building blocks, not a claim that the compiler
pipeline is complete or that the internal APIs are stable.

| Area | Migrated foundation | Current boundary |
| --- | --- | --- |
| AST and source model | Upstream `Kind` (`short`) and flag widths, precedence, generated node/factory contracts, visitors, updates and clones, symbols, `SourceFile`, diagnostics, flow nodes, and UTF-8 position maps. | Internal contracts are still being integrated and do not provide a complete compiler API. |
| Scanner | UTF-8 byte-offset scanner, Unicode and identifier handling, keywords and punctuation, trivia/comments/JSDoc, rescanning, regular-expression validation, and the public `SourceScanner` facade. | Lexical analysis only; grammar and semantics are outside this slice. |
| Parser | Production slices for expressions, assignments, patterns and lists, statements and loops, classes, functions and members, object literals, templates, JSX, modules/imports/exports, type syntax/declarations, and JSON, including diagnostic recording in the integrated slices. | The full entry pipeline and JavaScript/JSDoc integration remain incomplete. Where a slice is unavailable, the boundary reports an unintegrated branch or throws `NotSupportedException`. |
| Binder | Container flags, scopes and symbol tables, declarations, aliases and symbol publication, simple source files, flow graphs, and control flow for branches, loops, labels, `break`/`continue`, `return`, and `throw`. | JavaScript/CommonJS and deferred expando binding, classes, properties/methods/accessors, module/namespace declarations, `try`/`catch`/`switch` flow, and optional-chain flow remain unported. See `src/TypeScriptCS.Core/Binder/README.md`. |
| Checker | Checker flag inventories, type/signature IDs and contracts, link stores and caches, type allocation, and primitive, literal, structured, and union type construction. | No complete semantic checker, assignability/relation engine, control-flow analysis, checker diagnostics, or emitter exists end to end. |
| Printer writer | Standalone text writers with indentation and byte/column tracking, emit text channels, trailing-semicolon deferral, pooled single-line writers, and JS/JSX string escaping. | Writer and escaping utilities only; AST-dependent change tracking and `getLiteralText`, full printing, declaration emit, and JavaScript emit are not ported. |
| Supporting services | Generated diagnostic messages and formatting, script/module/compiler options, command-line and `tsconfig` parsing, `tsconfig` project file discovery for `files`/`include`/`exclude` globs, paths and VFS/OS VFS, `package.json`/semver/module-resolution helpers, JS numeric behavior, string/identifier utilities, collections, link stores, source and span maps, and embedded standard library declarations. | Many services are partial or internal and are not yet wired into an end-to-end build pipeline. See `src/TypeScriptCS.Core/Bundled/README.md` for bundled declarations and resource validation. |

Focused verification programs live under `eng/verify/`. They compile production
slices and compare them with committed snapshots or temporary offline Go oracles;
`eng/verify/README.md` documents the runner and per-verifier requirements. With
the read-only upstream checkout placed at `.reference/TypeScript`, a public
scanning check can be run from the repository root:

```powershell
pwsh eng/verify/run.ps1 -Name publicscan,scancli -UpstreamRoot .reference/TypeScript
```

## Current limitations

- No end-to-end TypeScript compilation: the CLI rejects compilation invocations,
  and `tsconfig`-driven project loading, complete syntax coverage, binding, type
  checking, emit, and watch mode are not available.
- The parser, binder, and checker in `TypeScriptCS.Core` are partial porting
  slices. Unsupported paths fail explicitly or remain unintegrated.
- `SourceScanner` and `--scan` perform lexical scanning only. Scanner diagnostics
  describe lexical problems and do not make `--scan` a compiler validation mode.
- `--scan` accepts one file with fixed default options and emits NDJSON on
  standard output. It does not inspect file extensions for JSX or script kind.

## Build, packages, and Native AOT

Build the solution and produce local NuGet packages from the repository root:

```powershell
dotnet build TypeScriptCS.slnx -c Release -m:1 -nr:false
dotnet pack src/TypeScriptCS.Core/TypeScriptCS.Core.csproj -c Release -o artifacts/packages -m:1 -nr:false
dotnet pack src/TypeScriptCS.Cli/TypeScriptCS.Cli.csproj -c Release -o artifacts/packages -m:1 -nr:false
```

The package IDs are:

- `Sdcb.TypeScriptCS.Core`: `net11.0` library containing the public scanning
  facade and the internal compiler slices.
- `Sdcb.TypeScriptCS.Cli`: framework-dependent .NET tool package that provides
  the `tscs` command.

Both packages target `net11.0`, include symbol packages (`.snupkg`), and pack the
repository icon, README, `LICENSE`, `NOTICE.txt`, and `THIRD_PARTY_NOTICES.md`.
The packages are consumed from the local pack output unless published separately;
this repository does not claim any existing NuGet publication.

Install the locally packed CLI tool from the local output folder:

```powershell
dotnet tool install --tool-path .scratch/tools --source artifacts/packages --prerelease Sdcb.TypeScriptCS.Cli
./.scratch/tools/tscs.exe --version
./.scratch/tools/tscs.exe --scan .scratch/example.ts
```

On Linux or macOS, use `./.scratch/tools/tscs` without the `.exe` suffix. For a
consuming project, configure `artifacts/packages` as a local NuGet source and
reference the version declared in `Directory.Build.props`, replacing
`PACKED_VERSION` below:

```xml
<ItemGroup>
  <PackageReference Include="Sdcb.TypeScriptCS.Core" Version="PACKED_VERSION" />
</ItemGroup>
```

Both projects declare NativeAOT compatibility. Native AOT is disabled by default
for ordinary builds and tool packing; publish the CLI as a self-contained
NativeAOT executable by supplying `PublishAot=true` and a target runtime
identifier:

```powershell
dotnet publish src/TypeScriptCS.Cli/TypeScriptCS.Cli.csproj -c Release -r win-x64 -p:PublishAot=true --self-contained true -o .scratch/tscs-aot -m:1 -nr:false
./.scratch/tscs-aot/tscs.exe --scan .scratch/example.ts
```

Replace `win-x64` and `tscs.exe` with the target RID and executable name for the
host platform. NativeAOT publishing requires that platform's C/C++ toolchain and
linker.

## Layout

- `src/TypeScriptCS.Core/`: compiler core assembly, `Public/Scanning/` public
  facade, and internal ported slices. Independent slice notes live in
  `Binder/README.md` and `Bundled/README.md`.
- `src/TypeScriptCS.Cli/`: `tscs` entry point and .NET tool package.
- `generators/`: source and manifest generators used by Core.
- `eng/verify/`: focused differential and contract verification programs.
- `eng/oracle/`, `eng/port/`, and `eng/release/`: oracle snapshots, upstream
  inventory tooling, and release checks.
- `assets/`: project artwork used by packages.
- `LICENSE`, `NOTICE.txt`, and `THIRD_PARTY_NOTICES.md`: licensing and provenance.

## Provenance and license

The project repository is `sdcb/tscs` at <https://github.com/sdcb/tscs>. The
upstream is Microsoft TypeScript v7.1.2 at commit
`715a8bf8d11b6ffac48be74167ea8caefa09e7a7`, module
`github.com/microsoft/TypeScript/tsc`; its read-only `tsc/internal` tree is the
only behavioral source. Ported source and documentation identify their upstream
files and mark modifications with `Apache-2.0 modifications` notices.

The project is licensed under Apache-2.0. `LICENSE` reproduces the upstream
`LICENSE.txt`, and `NOTICE.txt` reproduces the upstream notice without
modification. `THIRD_PARTY_NOTICES.md` contains the full third-party inventory.
Bundled library declarations retain their Microsoft notices and are verified
against the pinned upstream files. TypeScript and Microsoft are trademarks of
Microsoft Corporation; `tscs` is an independent project.
