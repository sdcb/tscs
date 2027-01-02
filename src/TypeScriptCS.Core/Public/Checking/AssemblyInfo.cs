// Apache-2.0 modifications for the TypeScriptCS port.
// Grants only the dedicated public-checking verifier access to Core internals.

using System.Runtime.CompilerServices;

[assembly: InternalsVisibleTo("PublicCheckVerifier")]
