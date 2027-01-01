# tsconfig verifier

Apache-2.0 modifications of microsoft/TypeScript v7.1.2. This program verifies
the independent `TsOptions.Config` slice: TypeScript-scanner JSONC parsing,
raw config conversion, compiler/type-acquisition option conversion, path
normalization, `${configDir}` substitution, and recursive `extends` merging.

It uses an in-memory `TypeScriptCS.Vfs.FS` and does not perform module or
include-file discovery. Run it through `eng/verify/run.ps1 -Name tsconfig` or
directly with the .NET 11 SDK in Release mode.
