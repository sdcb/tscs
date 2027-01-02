// Apache-2.0 modifications for the TypeScriptCS port.
// Grants the dedicated object-type verifier access to internal checker contracts.

using System.Runtime.CompilerServices;

[assembly: InternalsVisibleTo("CheckObjectVerifier")]
[assembly: InternalsVisibleTo("CheckComputedVerifier")]
