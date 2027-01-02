// Apache-2.0 modifications for the TypeScriptCS port.
// Grants the dedicated expression verifiers access to internal checker contracts.

using System.Runtime.CompilerServices;

[assembly: InternalsVisibleTo("LiteralTypesVerifier")]
[assembly: InternalsVisibleTo("CheckIdentifierVerifier")]
[assembly: InternalsVisibleTo("CheckFactsVerifier")]
