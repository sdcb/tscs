// Apache-2.0 modifications for the TypeScriptCS port.
// Grants the dedicated checker type verifier access to internal model contracts.

using System.Runtime.CompilerServices;

[assembly: InternalsVisibleTo("CheckerTypesVerifier")]
