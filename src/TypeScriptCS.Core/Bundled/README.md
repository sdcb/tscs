# Bundled TypeScript standard library declarations

These resources are synchronized from microsoft/TypeScript v7.1.2, commit
`715a8bf8d11b6ffac48be74167ea8caefa09e7a7`, directory
`tsc/internal/bundled`.

Apache-2.0 modifications: the C# source and build files provide the .NET port
of the embedded provider, manifest metadata, and reproducible generation. The
116 files under `libs` and `CopyrightNotice.txt` are preserved byte-for-byte from
upstream; every declaration still begins with the original Microsoft Apache 2.0
notice. `LICENSE.txt` and `NOTICE.txt` are copied unchanged from the same
upstream revision.

The following files are generated and must not be edited by hand:

- `LibNames.Generated.cs`: ordinal-sorted bundled file names.
- `BundledManifest.Generated.cs`: lengths, SHA-256 digests, and manifest
  resource names for runtime validation.
- `bundled-manifest.json`: versioned source and file manifest.
- `bundled.sha256`: checksums for all declarations, legal notices, and the JSON
  manifest in standard `sha256sum` format.

Run `dotnet run generators/Bundled/BundledGenerator.cs -- --check` from the
repository root to verify generation. Pass `--import-from` to the read-only
upstream `tsc/internal/bundled` directory to synchronize a later revision.

## Resource packaging

`Bundled.targets` is the self-contained MSBuild fragment imported by
`TypeScriptCS.Core.csproj` after its item groups. It embeds the raw declarations,
`CopyrightNotice.txt`, `LICENSE.txt`, `NOTICE.txt`, `bundled-manifest.json`, and
`bundled.sha256` with stable logical names:

- declarations: `TypeScriptCS.Core.Bundled.libs.<file name>`
- legal and metadata files: `TypeScriptCS.Core.Bundled.<file name>`

The C# source files are picked up by the Core project's normal compile glob;
the fragment only adds the embedded resource items.

Run `pwsh eng/verify/bundled/verify.ps1` from the repository root to verify the
real Core assembly, NuGet packing, and win-x64 NativeAOT publishing against all
116 upstream declaration files.

`BundledEmbeddedResources` validates embedded byte lengths and SHA-256 digests
on first access. The `NOEMBED` compile symbol selects executable-directory
lookup for unpackaged layouts. The Core `Vfs` and `TsPath` contracts now exist,
but the shared `Vfs` fallback wrapper and `WrapFS` delegation are not integrated
yet, so embedded and executable-directory lookups remain separate.
