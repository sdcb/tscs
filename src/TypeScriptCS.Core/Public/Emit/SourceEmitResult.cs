// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/compiler/program.go (EmitResult).
// Apache-2.0 modifications: immutable public single-file in-memory emit result distinguishing emitted output,
// filtered zero-file success, and failure.

using System.Collections.ObjectModel;

namespace TypeScriptCS.Public.Emit;

/// <summary>
/// Represents the JavaScript output, filtered no-output state, or diagnostics produced by one in-memory emit.
/// </summary>
/// <remarks>
/// <see cref="Outcome"/> is the authoritative state. <see cref="Succeeded"/> retains the has-output meaning: it is
/// <see langword="true"/> only for <see cref="SourceEmitOutcome.Emitted"/>, including when the emitted file text is
/// the empty string. <see cref="SourceEmitOutcome.NoOutput"/> has no JavaScript, no output file name, and no
/// diagnostics. A failed result never carries partial output. Diagnostics are copied into an immutable snapshot in
/// emission order.
/// </remarks>
public sealed class SourceEmitResult
{
    private static readonly ReadOnlyCollection<SourceEmitDiagnostic> EmptyDiagnostics =
        Array.AsReadOnly(Array.Empty<SourceEmitDiagnostic>());

    internal SourceEmitResult(
        SourceEmitOutcome outcome,
        string? javaScript,
        string? outputFileName,
        ReadOnlyCollection<SourceEmitDiagnostic> diagnostics)
    {
        if (outcome == SourceEmitOutcome.Emitted)
        {
            ArgumentNullException.ThrowIfNull(javaScript);
            ArgumentNullException.ThrowIfNull(outputFileName);
        }
        else if (javaScript is not null || outputFileName is not null)
        {
            throw new ArgumentException("Only an emitted result may carry JavaScript or an output file name.");
        }

        Outcome = outcome;
        JavaScript = javaScript;
        OutputFileName = outputFileName;
        Diagnostics = diagnostics;
        Succeeded = outcome == SourceEmitOutcome.Emitted;
    }

    /// <summary>Gets the explicit emit outcome.</summary>
    public SourceEmitOutcome Outcome { get; }

    /// <summary>Gets whether emit produced one JavaScript output file without diagnostics.</summary>
    /// <remarks>This property is <see langword="false"/> for both <see cref="SourceEmitOutcome.NoOutput"/> and failure.</remarks>
    public bool Succeeded { get; }

    /// <summary>
    /// Gets the emitted JavaScript text, or <see langword="null"/> when no file was emitted. An emitted file may have
    /// an empty string value.
    /// </summary>
    public string? JavaScript { get; }

    /// <summary>
    /// Gets the rooted output file name when <see cref="Outcome"/> is <see cref="SourceEmitOutcome.Emitted"/>;
    /// otherwise <see langword="null"/>.
    /// </summary>
    public string? OutputFileName { get; }

    /// <summary>Gets the immutable diagnostics snapshot in production order.</summary>
    public IReadOnlyList<SourceEmitDiagnostic> Diagnostics { get; }

    internal static SourceEmitResult Success(string javaScript, string outputFileName)
    {
        return new SourceEmitResult(SourceEmitOutcome.Emitted, javaScript, outputFileName, EmptyDiagnostics);
    }

    internal static SourceEmitResult NoOutput()
    {
        return new SourceEmitResult(SourceEmitOutcome.NoOutput, null, null, EmptyDiagnostics);
    }

    internal static SourceEmitResult Failure(ReadOnlyCollection<SourceEmitDiagnostic> diagnostics)
    {
        return new SourceEmitResult(SourceEmitOutcome.Failed, null, null, diagnostics);
    }
}
