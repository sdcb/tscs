// Apache-2.0 modifications for the TypeScriptCS port.
// Grants the dedicated signature verifier access to internal checker signature contracts.

using System.Runtime.CompilerServices;

[assembly: InternalsVisibleTo("SignaturesVerifier")]
[assembly: InternalsVisibleTo("CheckMergedGenericsVerifier")]
