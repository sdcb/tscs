// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/compiler/program.go and
// .reference/TypeScript/tsc/internal/checker/checker.go.
// Apache-2.0 modifications: public status model for the preview single-file checker.

namespace TypeScriptCS.Public.Checking;

/// <summary>
/// Describes the outcome of checking one source file.
/// </summary>
public enum SourceCheckStatus
{
    /// <summary>The production parser, binder, and supported semantic checker completed with no diagnostics.</summary>
    Succeeded = 0,

    /// <summary>The source file has syntax diagnostics. Semantic checking was not started.</summary>
    SyntaxErrors = 1,

    /// <summary>The source file parsed and ran through checking, which reported semantic diagnostics.</summary>
    SemanticErrors = 2,

    /// <summary>
    /// The preview either does not support the requested source kind or reached a production branch that has not
    /// been migrated. This status is distinct from success and from ordinary semantic errors.
    /// </summary>
    Unsupported = 3,
}
