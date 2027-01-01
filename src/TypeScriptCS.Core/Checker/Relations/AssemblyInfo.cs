// Apache-2.0 modifications for the TypeScriptCS port.
// Grants the dedicated checker-relations verifier access to internal contracts.

using System.Runtime.CompilerServices;

[assembly: InternalsVisibleTo("CheckerRelationsVerifier")]
