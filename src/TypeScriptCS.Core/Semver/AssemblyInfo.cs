// Apache-2.0 modifications for TypeScriptCS: grant the dedicated semantic-version
// verification assembly access to internal parser helpers without widening the production API.

using System.Runtime.CompilerServices;

[assembly: InternalsVisibleTo("SemverVerifier")]
