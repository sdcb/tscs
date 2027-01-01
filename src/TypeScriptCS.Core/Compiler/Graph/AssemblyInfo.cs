// Apache-2.0 modifications of microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Upstream sources: .reference/TypeScript/tsc/internal/compiler/program.go and
// .reference/TypeScript/tsc/internal/compiler/fileloader.go.
// Grants only the dedicated graph verifier access to this internal slice.
// English documentation is part of the TypeScriptCS port.

using System.Runtime.CompilerServices;

[assembly: InternalsVisibleTo("ProgramGraphVerifier")]
[assembly: InternalsVisibleTo("GraphCorpusProbe")]
