// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/compiler/program.go (EmitResult).
// Apache-2.0 modifications: immutable public single-file in-memory emit result with explicit failure output semantics.

using System.Collections.ObjectModel;

namespace TypeScriptCS.Public.Emit;

/// <summary>
/// Represents the JavaScript text or diagnostics produced by one in-memory emit.
/// </summary>
/// <remarks>
/// <see cref="JavaScript"/> is non-null only when <see cref="Succeeded"/> is <see langword="true"/>.
/// A failed result never carries partial output. Diagnostics are copied into an immutable snapshot in emission order.
/// </remarks>
public sealed class SourceEmitResult
{
    private static readonly ReadOnlyCollection<SourceEmitDiagnostic> EmptyDiagnostics =
        Array.AsReadOnly(Array.Empty<SourceEmitDiagnostic>());

    internal SourceEmitResult(string? javaScript, ReadOnlyCollection<SourceEmitDiagnostic> diagnostics)
    {
        JavaScript = javaScript;
        Diagnostics = diagnostics;
        Succeeded = javaScript is not null;
    }

    /// <summary>Gets whether emit produced JavaScript without parse or emit diagnostics.</summary>
    public bool Succeeded { get; }

    /// <summary>Gets the emitted JavaScript text, or <see langword="null"/> when emit failed.</summary>
    public string? JavaScript { get; }

    /// <summary>Gets the immutable diagnostics snapshot in production order.</summary>
    public IReadOnlyList<SourceEmitDiagnostic> Diagnostics { get; }

    internal static SourceEmitResult Success(string javaScript)
    {
        return new SourceEmitResult(javaScript, EmptyDiagnostics);
    }

    internal static SourceEmitResult Failure(ReadOnlyCollection<SourceEmitDiagnostic> diagnostics)
    {
        return new SourceEmitResult(null, diagnostics);
    }
}
