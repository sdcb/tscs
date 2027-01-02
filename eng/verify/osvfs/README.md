# OS VFS verification

This verifier builds the real `src/TypeScriptCS.Core/TypeScriptCS.Core.csproj`
project and exercises `TypeScriptCS.Vfs.OsVfs` against the behavior of
`tsc/internal/vfs/osvfs/os.go`, `realpath_test.go`, and `os_test.go` from
TypeScript v7.1.2.

Checks cover the shared `FS()` instance, host case-sensitivity detection,
UTF-8 and UTF-16 BOM reads, invalid UTF-8 replacement, shared read/write file
handles, failed reads, UTF-8 writes and appends, nested directory creation,
`Stat` metadata, timestamps, symlink and Windows junction discovery, realpath
resolution and casing, `GetAccessibleEntries`, `WalkDir` link handling, POSIX
network-path rejection, `Remove`, and cache-location selection.

Read decoding, BOM handling, shared access, and failure cases are compared with
an offline Go oracle built against the locked upstream `vfs/osvfs` package. The
oracle projects Go strings to UTF-16 code units, so invalid UTF-8 bytes are
checked with Go's one-replacement-per-invalid-byte rune semantics. The oracle
process is run with `GOTOOLCHAIN=go1.27.4`, `GOWORK=off`, and `GOPROXY=off`.

From the repository root:

```powershell
dotnet build src/TypeScriptCS.Core/TypeScriptCS.Core.csproj -c Release -m:1 -nr:false --nologo -v:minimal
dotnet build eng/verify/osvfs/OsVfsVerifier.csproj -c Release -m:1 -nr:false --nologo -v:minimal
dotnet eng/verify/osvfs/bin/Release/net11.0/OsVfsVerifier.dll --upstream .reference/TypeScript/tsc/internal
```

Each run creates a unique directory under the ignored `.scratch/osvfs` path.
The verifier creates test files and links only below that directory, performs
no recursive cleanup, and leaves the directory in place for inspection. Pass
`--scratch <directory>` to choose another disposable scratch root. Pass
`--upstream <tsc/internal>` or set `UPSTREAM_TSC_ROOT` to select the locked
upstream tree; the default is `.reference/TypeScript/tsc/internal`.

On Windows hosts without file-symlink privilege, file-link cases are reported
as a `NOTE` and omitted while directory-junction coverage still runs. POSIX
`//` network-path rejection is skipped on Windows because its semantics are
host-specific.
