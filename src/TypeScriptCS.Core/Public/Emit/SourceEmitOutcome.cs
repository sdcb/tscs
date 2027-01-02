// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/compiler/program.go (EmitResult) and emitter.go.
// Apache-2.0 modifications: explicit outcome distinguishing a filtered zero-file emit from an emitted empty file.

namespace TypeScriptCS.Public.Emit;

/// <summary>
/// Identifies the observable result of one <see cref="SourceEmitter"/> invocation.
/// </summary>
public enum SourceEmitOutcome : byte
{
    /// <summary>Exactly one JavaScript output file was emitted, including a file whose text is empty.</summary>
    Emitted = 0,

    /// <summary>
    /// Emit completed without failure and produced zero output files after the production file-eligibility filter.
    /// </summary>
    NoOutput = 1,

    /// <summary>Parsing or emitting failed; no output file was produced and diagnostics describe the failure.</summary>
    Failed = 2,
}
