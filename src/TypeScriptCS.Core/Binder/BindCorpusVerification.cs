// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/binder/binder.go verification boundary.
// Apache-2.0 modifications: grants BindCorpusProbe access to internal binder and AST types
// for the locked real-file Binder differential without adding production APIs.

using System.Runtime.CompilerServices;

[assembly: InternalsVisibleTo("BindCorpusProbe")]
