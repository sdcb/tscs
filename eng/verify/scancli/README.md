# Lexical CLI verification

`ScanCliVerifier` starts the real `tscs` CLI as child processes and verifies the `--scan <file>` lexical preview. The verifier references the CLI project only as a build dependency (`ReferenceOutputAssembly="false"`) and does not call CLI code in-process.

Source basis: microsoft/TypeScript v7.1.2, commit `715a8bf8d11b6ffac48be74167ea8caefa09e7a7`, `.reference/TypeScript/tsc/internal/scanner/scanner.go`. Apache-2.0 modifications: original process-level CLI verifier.

The checks cover:

- Existing `--version` output and exact `--help` compatibility text, plus the new lexical preview help.
- Unsupported compilation invocations and malformed `--scan` invocations returning exit code 2 with empty stdout.
- Missing, directory, and empty input paths returning exit code 1 with diagnostics on stderr.
- One JSON object per line on stdout with exactly `kind`, `text`, `start`, `end`, `diagnostics`, and `eof` fields.
- UTF-8 byte offsets with comments, non-ASCII identifiers, supplementary-plane characters, and a raw invalid `0xff` byte.
- Scanner diagnostics with code, category, formatted message, and UTF-8 byte range while a successful lexical scan still exits with code 0.
- Exactly one terminal `EndOfFile` token with `eof: true`, including for an empty input file.

Run from the repository root:

```powershell
dotnet build eng/verify/scancli/ScanCliVerifier.csproj -c Release -m:1 -nr:false
dotnet eng/verify/scancli/bin/Release/net11.0/ScanCliVerifier.dll
```

Run through the shared offline verifier harness:

```powershell
pwsh eng/verify/run.ps1 -Name scancli
pwsh eng/verify/run.ps1 -Name scancli -Aot
```

By default the verifier launches `src/TypeScriptCS.Cli/bin/<Configuration>/net11.0/tscs.dll` through `dotnet`. Pass `--cli <path>` to run another CLI build, including a NativeAOT executable. To verify a Windows NativeAOT CLI build with the framework verifier:

```powershell
dotnet publish src/TypeScriptCS.Cli/TypeScriptCS.Cli.csproj -c Release -r win-x64 -p:PublishAot=true --self-contained true -o .scratch/tscs-aot -m:1 -nr:false
dotnet eng/verify/scancli/bin/Release/net11.0/ScanCliVerifier.dll --cli .scratch/tscs-aot/tscs.exe
```

This checks lexical scanning only. It does not treat parsing, type checking, emit, project loading, or compilation as supported.
