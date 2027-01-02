// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/compiler/program.go and
// .reference/TypeScript/tsc/internal/checker/checker.go.
// Apache-2.0 modifications: public classification separating syntax, semantic, and unsupported results.

namespace TypeScriptCS.Public.Checking;

/// <summary>
/// Identifies the origin of a diagnostic returned by the preview source checker.
/// </summary>
public enum SourceCheckDiagnosticKind
{
    /// <summary>A parse or syntactic diagnostic produced by the production parser.</summary>
    Syntax = 0,

    /// <summary>A binder or semantic diagnostic produced by the production checker path.</summary>
    Semantic = 1,

    /// <summary>
    /// A feature or production branch outside the preview support range. These entries have no TypeScript
    /// diagnostic code and never represent a successful check.
    /// </summary>
    Unsupported = 2,
}
