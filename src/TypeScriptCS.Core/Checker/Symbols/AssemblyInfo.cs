// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Apache-2.0 modifications for the TypeScriptCS port: grants only the dedicated
// Checker/Symbols and object-literal widening verifiers access to internal contracts.

using System.Runtime.CompilerServices;

[assembly: InternalsVisibleTo("CheckSymbolsVerifier")]
[assembly: InternalsVisibleTo("CheckWidenVerifier")]
