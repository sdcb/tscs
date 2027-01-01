// Apache-2.0 modifications
// Ported from microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// internal/diagnostics/diagnostics.go and diagnostics_generated.go.

namespace TypeScriptCS.Generators.Diagnostics;

internal enum DiagnosticCategory
{
    Warning = 0,
    Error = 1,
    Suggestion = 2,
    Message = 3,
}

internal sealed record DiagnosticRecord(
    string GoName,
    int Code,
    DiagnosticCategory Category,
    string Key,
    string Text,
    bool ReportsUnnecessary,
    bool ElidedInCompatibilityPyramid,
    bool ReportsDeprecated);

internal sealed record GoDiagnosticsDocument(
    IReadOnlyList<DiagnosticRecord> Messages,
    IReadOnlyList<string> AllMessageReferences);
