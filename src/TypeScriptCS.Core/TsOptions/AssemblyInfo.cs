// Apache-2.0 modifications for the TypeScriptCS port.
// Exposes internal option metadata to the reproducible options verifier only.

using System.Runtime.CompilerServices;

[assembly: InternalsVisibleTo("TypeScriptCS.OptionsVerifier")]
