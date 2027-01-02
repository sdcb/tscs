// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/compiler/program.go (Program.Emit) and
// .reference/TypeScript/tsc/internal/parser/parser.go.
// Apache-2.0 modifications: public single-file ESNext TypeScript-to-JavaScript in-memory facade over EmitterDriver,
// including driver-supported ESNext module syntax and production declaration-file filtering.

using System.Collections.ObjectModel;
using TypeScriptCS.Ast;
using TypeScriptCS.Compiler.Emit;
using TypeScriptCS.Core;
using TypeScriptCS.TsPath;
using AstTools = TypeScriptCS.Ast.Ast;
using InternalParser = TypeScriptCS.Parser.Parser;
using TsPathHelpers = TypeScriptCS.TsPath.TsPath;

namespace TypeScriptCS.Public.Emit;

/// <summary>
/// Emits a single TypeScript source file to JavaScript text in memory through the migrated emit driver.
/// </summary>
/// <remarks>
/// <para>
/// This facade fixes the target and module kind to <see cref="ScriptTarget.ESNext"/> and
/// <see cref="ModuleKind.ESNext"/>. It erases TypeScript syntax and prints ESNext JavaScript, including
/// driver-supported ESNext module syntax, without type checking, downleveling, non-ESNext module transforms, or other
/// unsupported transformer stages.
/// </para>
/// <para>
/// Parsing runs before emission. Syntactically valid declaration inputs then pass through the production emit
/// file-eligibility filter in <c>EmitterDriver</c>, which filters them out as a successful zero-file result
/// (<see cref="SourceEmitOutcome.NoOutput"/>). Parse diagnostics produce a failed result with no JavaScript, and
/// unsupported inputs throw <see cref="NotSupportedException"/> before any output is returned. The facade performs
/// no file-system access and invokes no external process.
/// </para>
/// </remarks>
public static class SourceEmitter
{
    /// <summary>
    /// Emits one TypeScript source text as ESNext JavaScript in memory.
    /// </summary>
    /// <param name="sourceText">The TypeScript source text to parse and emit.</param>
    /// <param name="fileName">
    /// The rooted, normalized <c>.ts</c> or <c>.mts</c> file name, including declaration file names. It identifies the
    /// source file and determines the in-memory output path used by the emit driver.
    /// </param>
    /// <param name="options">The supported emit and output text controls.</param>
    /// <returns>
    /// A stable result containing either one emitted JavaScript output (possibly the empty string), a successful
    /// filtered no-output outcome, or failure diagnostics, never a partial combination.
    /// </returns>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="sourceText"/> or <paramref name="fileName"/> is <see langword="null"/>.
    /// </exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <see cref="SourceEmitOptions.NewLine"/> is not <see cref="NewLineKind.None"/>,
    /// <see cref="NewLineKind.LF"/>, or <see cref="NewLineKind.CRLF"/>.
    /// </exception>
    /// <exception cref="InvalidOperationException">
    /// <paramref name="fileName"/> is not rooted and normalized, or the emit driver violates its single-output contract.
    /// </exception>
    /// <exception cref="NotSupportedException">
    /// The file name, syntax, or options request a path outside the migrated guarded emit subset, such as a
    /// non-<c>.ts</c>/<c>.mts</c> file name, checker-dependent import elision without
    /// <see cref="SourceEmitOptions.VerbatimModuleSyntax"/>, decorator, JSX, non-verbatim runtime lowering, or an
    /// unsupported runtime-syntax shape.
    /// </exception>
    public static SourceEmitResult EmitSourceFile(
        string sourceText,
        string fileName,
        SourceEmitOptions options = default)
    {
        ArgumentNullException.ThrowIfNull(sourceText);
        ArgumentNullException.ThrowIfNull(fileName);
        ValidateOptions(options);

        RootedFilePath sourceFilePath = TsPathHelpers.RootedFilePathFromNormalized(fileName);
        if (!sourceFilePath.ExtensionIs(TsPathHelpers.ExtensionTs) &&
            !sourceFilePath.ExtensionIs(TsPathHelpers.ExtensionMts))
        {
            throw new NotSupportedException(
                $"Only .ts and .mts source files are supported; found '{sourceFilePath.AsString()}'.");
        }

        var compilerOptions = new CompilerOptions
        {
            Target = ScriptTarget.ESNext,
            Module = ModuleKind.ESNext,
            NewLine = options.NewLine,
            NoLib = Tristate.TSTrue,
        };
        if (options.RemoveComments)
        {
            compilerOptions.RemoveComments = Tristate.TSTrue;
        }

        if (options.EmitBOM)
        {
            compilerOptions.EmitBOM = Tristate.TSTrue;
        }

        if (options.VerbatimModuleSyntax)
        {
            compilerOptions.VerbatimModuleSyntax = Tristate.TSTrue;
        }

        var metadata = new SourceFileMetaData();
        var parseOptions = new SourceFileParseOptions
        {
            FileName = sourceFilePath,
            PathKey = CaseSensitivity.CaseSensitive.PathKey(sourceFilePath.AsPath()),
            ExternalModuleIndicatorOptions = AstTools.GetExternalModuleIndicatorOptions(
                sourceFilePath,
                compilerOptions,
                metadata),
        };
        SourceFile sourceFile = InternalParser.ParseSourceFile(parseOptions, sourceText, ScriptKind.TS);
        Diagnostic[]? parseDiagnostics = sourceFile.Diagnostics();
        if (parseDiagnostics is { Length: > 0 })
        {
            return SourceEmitResult.Failure(CopyDiagnostics(parseDiagnostics));
        }

        var host = new InMemoryEmitHost(
            compilerOptions,
            [sourceFile],
            sourceFilePath.Directory(),
            CaseSensitivity.CaseSensitive);
        EmitResult? emitResult = EmitterDriver.Emit(
            host,
            CancellationToken.None,
            new EmitOptions
            {
                TargetSourceFiles = [sourceFile],
                EmitOnly = EmitOnly.All,
            });
        if (emitResult is null)
        {
            throw new InvalidOperationException("Non-cancelled emit returned no result.");
        }

        if (emitResult.Diagnostics.Count != 0)
        {
            return SourceEmitResult.Failure(CopyDiagnostics(emitResult.Diagnostics));
        }

        if (emitResult.EmitSkipped)
        {
            return SourceEmitResult.Failure(EmptyDiagnostics);
        }

        if (emitResult.EmittedFiles.Count == 0)
        {
            if (host.WrittenFiles.Count != 0)
            {
                throw new InvalidOperationException(
                    "Zero emitted files disagreed with in-memory output writes.");
            }

            return SourceEmitResult.NoOutput();
        }

        if (emitResult.EmittedFiles.Count != 1 || host.WrittenFiles.Count != 1 ||
            !emitResult.EmittedFiles[0].Equals(host.WrittenFiles[0]))
        {
            throw new InvalidOperationException(
                "Single-file emit did not produce exactly one in-memory JavaScript output.");
        }

        RootedFilePath outputPath = emitResult.EmittedFiles[0];
        if (!host.TryGetOutput(outputPath, out string javaScript))
        {
            throw new InvalidOperationException(
                "Single-file emit reported an output file that was not retained in memory.");
        }

        return SourceEmitResult.Success(javaScript, outputPath.AsString());
    }

    private static readonly ReadOnlyCollection<SourceEmitDiagnostic> EmptyDiagnostics =
        Array.AsReadOnly(Array.Empty<SourceEmitDiagnostic>());

    private static void ValidateOptions(SourceEmitOptions options)
    {
        if (options.NewLine is not (NewLineKind.None or NewLineKind.LF or NewLineKind.CRLF))
        {
            throw new ArgumentOutOfRangeException(
                nameof(options),
                options.NewLine,
                "NewLine must be None, LF, or CRLF.");
        }
    }

    private static ReadOnlyCollection<SourceEmitDiagnostic> CopyDiagnostics(
        IReadOnlyList<Diagnostic> diagnostics)
    {
        var snapshot = new SourceEmitDiagnostic[diagnostics.Count];
        for (int index = 0; index < diagnostics.Count; index++)
        {
            Diagnostic diagnostic = diagnostics[index];
            snapshot[index] = new SourceEmitDiagnostic(
                diagnostic.Code(),
                diagnostic.Category(),
                diagnostic.Loc(),
                diagnostic.ToString());
        }

        return Array.AsReadOnly(snapshot);
    }
}
