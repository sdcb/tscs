# Checker flags verification

Apache-2.0 modifications of `microsoft/TypeScript` v7.1.2
(commit `715a8bf8d11b6ffac48be74167ea8caefa09e7a7`) for the TypeScriptCS port.

This verifier compiles against the real `TypeScriptCS.Core` project and checks
all 53 checker-owned numeric enums and 558 constants. The generated
`FlagInventory.g.cs` references every enum member directly, so no reflection or
dynamic code is used. It validates `[Flags]` classification, visibility, backing
widths, source member order, value aliases, representative bitwise operations,
and confirms that no Checker flag duplicates an enum already owned by `Ast`.

The verifier also scans the pinned upstream `internal/checker` sources to
confirm that every declaration, constant block, and member order is represented.
It then builds a temporary Go module and runs it with Go 1.27.4 (`GOWORK=off`,
`GOPROXY=off`). Exported enums are read directly from the real
upstream `checker` package. The four unexported Go enums, plus the exported
`SignatureFlags` block because it contains one unexported constant, are copied
verbatim from their upstream declaration blocks into the oracle so the Go
compiler evaluates them as well. Every decimal value and underlying width is
compared with the compiled C# values.

Run from the repository root:

```powershell
dotnet build src/TypeScriptCS.Core/TypeScriptCS.Core.csproj -c Release -m:1 -nr:false --disable-build-servers
dotnet build eng/verify/checkerflags/CheckerFlagsVerifier.csproj -c Release -m:1 -nr:false --disable-build-servers
dotnet eng/verify/checkerflags/bin/Release/net11.0/CheckerFlagsVerifier.dll --upstream .reference/TypeScript/tsc/internal
```

The temporary Go module is created under the system temp directory and removed
afterward; the upstream tree is read-only.
