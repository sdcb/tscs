// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/compiler/program.go and
// .reference/TypeScript/tsc/internal/ast/diagnostic.go.
// Apache-2.0 modifications: immutable result model for the preview single-file checker.

using System.Collections.ObjectModel;
using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using CheckerType = TypeScriptCS.Checker.Checker;

namespace TypeScriptCS.Public.Checking;

/// <summary>
/// Represents the immutable result of checking one source file.
/// </summary>
public sealed class SourceCheckResult
{
    private static readonly ReadOnlyCollection<SourceCheckDiagnostic> EmptyDiagnostics =
        Array.AsReadOnly(Array.Empty<SourceCheckDiagnostic>());

    private readonly ReadOnlyCollection<SourceCheckDiagnostic> _diagnostics;

    internal SourceCheckResult(
        string fileName,
        ScriptKind scriptKind,
        SourceCheckStatus status,
        SourceCheckDiagnostic[] diagnostics,
        SourceFile? productionSourceFile = null,
        CheckerType? productionChecker = null)
    {
        FileName = fileName;
        ScriptKind = scriptKind;
        Status = status;
        ProductionSourceFile = productionSourceFile;
        ProductionChecker = productionChecker;
        _diagnostics = diagnostics.Length == 0
            ? EmptyDiagnostics
            : Array.AsReadOnly((SourceCheckDiagnostic[])diagnostics.Clone());
    }

    /// <summary>Gets the rooted, normalized file name supplied for this check.</summary>
    public string FileName { get; }

    /// <summary>Gets the script kind requested for this check.</summary>
    public ScriptKind ScriptKind { get; }

    /// <summary>Gets the explicit outcome of the check.</summary>
    public SourceCheckStatus Status { get; }

    /// <summary>Gets whether parsing, binding, and supported semantic checking completed without diagnostics.</summary>
    public bool Succeeded => Status == SourceCheckStatus.Succeeded;

    /// <summary>Gets whether the result contains syntax diagnostics.</summary>
    public bool HasSyntaxErrors => Status == SourceCheckStatus.SyntaxErrors;

    /// <summary>Gets whether the result contains ordinary semantic diagnostics.</summary>
    public bool HasSemanticErrors => Status == SourceCheckStatus.SemanticErrors;

    /// <summary>Gets whether the preview reached an unsupported source kind or production branch.</summary>
    public bool HasUnsupportedFeatures => Status == SourceCheckStatus.Unsupported;

    /// <summary>
    /// Gets an immutable snapshot of diagnostics in production order. Unsupported entries are always last.
    /// </summary>
    public IReadOnlyList<SourceCheckDiagnostic> Diagnostics => _diagnostics;

    /// <summary>Gets the production source file for dedicated internal verification, or null when unavailable.</summary>
    internal SourceFile? ProductionSourceFile { get; }

    /// <summary>Gets the production checker for dedicated internal verification, or null before checking starts.</summary>
    internal CheckerType? ProductionChecker { get; }
}
