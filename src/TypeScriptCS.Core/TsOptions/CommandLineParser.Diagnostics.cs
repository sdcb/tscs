// Apache-2.0 modifications of microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Upstream source: internal/tsoptions/diagnostics.go
// English documentation is part of the TypeScriptCS port.

using TypeScriptCS.Diagnostics;
using System.Runtime.CompilerServices;

[assembly: InternalsVisibleTo("TypeScriptCS.CliOptions.Verify")]

namespace TypeScriptCS.TsOptions;

/// <summary>Identifies the alternate-mode option map and its diagnostic.</summary>
internal sealed class AlternateModeDiagnostics
{
    internal Message? Diagnostic { get; init; }

    internal NameMap? OptionsNameMap { get; init; }
}

/// <summary>Stores the declarations and diagnostics used for unknown option recovery.</summary>
internal sealed class DidYouMeanOptionsDiagnostics
{
    internal AlternateModeDiagnostics? AlternateMode { get; init; }

    internal CommandLineOption[] OptionDeclarations { get; init; } = [];

    internal Message? UnknownOptionDiagnostic { get; init; }

    internal Message? UnknownDidYouMeanDiagnostic { get; init; }
}

/// <summary>Stores the diagnostics used while parsing one worker mode.</summary>
internal sealed class ParseCommandLineWorkerDiagnostics
{
    internal DidYouMeanOptionsDiagnostics DidYouMean { get; init; } = new();

    internal Message? OptionTypeMismatchDiagnostic { get; init; }
}
