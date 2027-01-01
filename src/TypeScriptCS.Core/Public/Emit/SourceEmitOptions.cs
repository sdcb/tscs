// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/core/options_generated.go (newLine, removeComments, emitBOM).
// Apache-2.0 modifications: immutable public subset of emit options for single-file in-memory JavaScript output.

using TypeScriptCS.Core;

namespace TypeScriptCS.Public.Emit;

/// <summary>
/// Configures the supported text controls for one <see cref="SourceEmitter"/> invocation.
/// </summary>
/// <remarks>
/// The default value emits ESNext JavaScript with LF line endings, retained comments, and no byte-order mark.
/// The target, module kind, output path, and emitter host are fixed by the public facade.
/// </remarks>
public readonly struct SourceEmitOptions
{
    /// <summary>
    /// Initializes emit options.
    /// </summary>
    /// <param name="newLine">
    /// The output line-ending kind. <see cref="NewLineKind.None"/> and <see cref="NewLineKind.LF"/> both select LF;
    /// <see cref="NewLineKind.CRLF"/> selects CRLF.
    /// </param>
    /// <param name="removeComments"><see langword="true"/> to omit comments from the emitted JavaScript.</param>
    /// <param name="emitBOM"><see langword="true"/> to prefix the emitted text with a UTF-8 byte-order mark.</param>
    public SourceEmitOptions(
        NewLineKind newLine = NewLineKind.None,
        bool removeComments = false,
        bool emitBOM = false)
    {
        NewLine = newLine;
        RemoveComments = removeComments;
        EmitBOM = emitBOM;
    }

    /// <summary>Gets the output line-ending kind.</summary>
    public NewLineKind NewLine { get; }

    /// <summary>Gets whether comments are removed from the output.</summary>
    public bool RemoveComments { get; }

    /// <summary>Gets whether the emitted text starts with a UTF-8 byte-order mark.</summary>
    public bool EmitBOM { get; }
}
