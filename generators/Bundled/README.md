# Bundled resource generator

Source: microsoft/TypeScript v7.1.2 (`715a8bf8d11b6ffac48be74167ea8caefa09e7a7`),
`tsc/internal/bundled/generate.go` and `tsc/internal/bundled/libs_generated.go`.

Apache-2.0 modifications: this is a C#/.NET port that also emits a deterministic
JSON manifest and SHA-256 checksum file, supports a read-only check mode, and
can synchronize the upstream resource directory into this repository.

The generator is a .NET 11 file-based app, so no project file is needed:

```powershell
dotnet run generators/Bundled/BundledGenerator.cs -- --check
dotnet run generators/Bundled/BundledGenerator.cs
dotnet run generators/Bundled/BundledGenerator.cs -- --import-from C:/path/to/upstream/tsc/internal/bundled
```

Normal generation reads only the checked-in resources under
`src/TypeScriptCS.Core/Bundled`. It validates that every entry in `libs` is a
`lib.*.d.ts` file beginning with the exact `CopyrightNotice.txt` header, then
renders these files with LF line endings and no timestamps:

- `LibNames.Generated.cs`
- `BundledManifest.Generated.cs`
- `bundled-manifest.json`
- `bundled.sha256`

`--check` exits with status 0 and no output when those generated files are
current, and reports each missing or stale file with a non-zero status.
`--import-from` first validates the upstream snapshot, copies the declaration
bytes and `CopyrightNotice.txt` unchanged, copies the nearest ancestor
`LICENSE.txt` and `NOTICE.txt`, removes stale entries from `libs`, and then
generates all outputs. Generation after import is offline and repeatable. When
adopting a later TypeScript revision, update the `SourceVersion` and
`SourceCommit` constants in `BundledGenerator.cs` together with the import.
