// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Apache-2.0 modifications: grants repository verification executables access to internal Core APIs for differential tests.

using System.Runtime.CompilerServices;

[assembly: InternalsVisibleTo("AstDiagnosticsVerifier")]
[assembly: InternalsVisibleTo("ExprAstVerifier")]
[assembly: InternalsVisibleTo("FlowVerifier")]
[assembly: InternalsVisibleTo("ImportsVerifier")]
[assembly: InternalsVisibleTo("ParseJsxVerifier")]
[assembly: InternalsVisibleTo("ParserVerifier")]
[assembly: InternalsVisibleTo("ParseTypesVerifier")]
[assembly: InternalsVisibleTo("PositionMapVerify")]
[assembly: InternalsVisibleTo("SymbolVerifier")]
[assembly: InternalsVisibleTo("TokenUtilitiesVerifier")]
[assembly: InternalsVisibleTo("TypeScriptCS.Comments.Verify")]
