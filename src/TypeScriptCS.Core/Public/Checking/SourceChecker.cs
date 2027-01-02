// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/compiler/program.go,
// .reference/TypeScript/tsc/internal/compiler/checkerpool.go,
// .reference/TypeScript/tsc/internal/checker/checker.go (GetDiagnostics and the local
// CheckSourceFileAndGetDiagnostics companion
// over the migrated checker/sourcechecking slice).
// Apache-2.0 modifications: side-effect-free public preview facade that creates a real Program over
// a private in-memory single-file project, binds through Program.GetTypeChecker, and runs
// Checker.CheckSourceFileAndGetDiagnostics while classifying syntax, semantic, and unsupported outcomes.

using System.Globalization;
using System.Text;
using TypeScriptCS.Ast;
using TypeScriptCS.Compiler.Graph;
using TypeScriptCS.Core;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.TsOptions.Config;
using TypeScriptCS.TsOptions.Projects;
using TypeScriptCS.TsPath;
using CheckerApi = TypeScriptCS.Checker.Checker;
using CheckerProgram = TypeScriptCS.Checker.Program;
using Diagnostic = TypeScriptCS.Ast.Diagnostic;
using TsPathHelpers = TypeScriptCS.TsPath.TsPath;

namespace TypeScriptCS.Public.Checking;

/// <summary>
/// Provides a preview single-file TypeScript checker over the migrated production parser, binder, and checker.
/// </summary>
/// <remarks>
/// <para>
/// This facade supports one strict TypeScript source file with the production project options
/// <c>noLib</c>, <c>strict</c>, target ES2022, module ESNext, module resolution Bundler, and no automatic type
/// packages. The migrated checker slice currently accepts unmodified top-level <c>let</c> and <c>const</c>
/// variable statements, empty statements, and the primitive literal/union/intersection type and expression forms
/// implemented by its production slices. Syntax errors are reported before semantic checking. Any production
/// <see cref="NotSupportedException"/> becomes <see cref="SourceCheckStatus.Unsupported"/> and never success.
/// </para>
/// <para>
/// All configuration, parsing, module lookup, and checking use a private read-only in-memory filesystem. The
/// call has no host filesystem side effects and does not write output artifacts.
/// </para>
/// </remarks>
public static class SourceChecker
{
    private const string ConfigFileNameSuffix = ".tscsconfig.json";

    /// <summary>
    /// Checks one TypeScript source file through a real in-memory Program, Binder, and checker path.
    /// </summary>
    /// <param name="sourceText">The source text to check.</param>
    /// <param name="fileName">
    /// The rooted, normalized source file name. Its directory and base name identify the virtual source file.
    /// </param>
    /// <param name="scriptKind">
    /// The source language kind. The preview supports <see cref="ScriptKind.TS"/>; known script kinds other than
    /// TypeScript return <see cref="SourceCheckStatus.Unsupported"/>.
    /// </param>
    /// <returns>An immutable result whose diagnostics use half-open UTF-8 byte offsets.</returns>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="sourceText"/> or <paramref name="fileName"/> is <see langword="null"/>.
    /// </exception>
    /// <exception cref="InvalidOperationException">
    /// <paramref name="fileName"/> is not rooted and normalized, or <paramref name="scriptKind"/> is
    /// <see cref="ScriptKind.Unknown"/>.
    /// </exception>
    /// <exception cref="ArgumentException">
    /// The rooted file extension selects a different script kind than <paramref name="scriptKind"/>.
    /// </exception>
    public static SourceCheckResult CheckSourceFile(string sourceText, string fileName, ScriptKind scriptKind)
    {
        ArgumentNullException.ThrowIfNull(sourceText);
        ArgumentNullException.ThrowIfNull(fileName);

        RootedFilePath filePath = TsPathHelpers.RootedFilePathFromNormalized(fileName);
        if (scriptKind == ScriptKind.Unknown)
        {
            throw new InvalidOperationException("SourceChecker requires a known script kind.");
        }

        ScriptKind extensionKind = ProgramGraphModes.EnsureScriptKindFromFileName(filePath);
        if (extensionKind != scriptKind)
        {
            throw new ArgumentException(
                "The file extension selects script kind '" + extensionKind + "', which does not match '" +
                scriptKind + "'.",
                nameof(scriptKind));
        }

        int sourceByteLength = PathText.ByteLength(sourceText);
        if (scriptKind != ScriptKind.TS)
        {
            return Unsupported(
                fileName,
                scriptKind,
                new TextRange(0, sourceByteLength),
                [],
                "The preview SourceChecker supports ScriptKind.TS source files only; requested '" +
                scriptKind + "'.");
        }

        CheckerProgram? program = null;
        CheckerApi? checker = null;
        SourceFile? sourceFile = null;
        try
        {
            SourceCheckFileSystem fileSystem = CreateProjectFilesystem(filePath, sourceText);
            RootedFilePath configPath = filePath.Directory().ResolveFile(filePath.BaseName() + ConfigFileNameSuffix);
            var host = new DefaultParseConfigHost(fileSystem);
            (ParsedProjectCommandLine? commandLine, Diagnostic[] loadingErrors) =
                ProjectLoader.GetParsedCommandLineOfConfigFile(configPath, host);
            if (commandLine is null || loadingErrors.Length != 0)
            {
                string detail = loadingErrors.Length != 0 ? loadingErrors[0].ToString() : "no command line";
                throw new InvalidOperationException(
                    "The preview SourceChecker could not construct its in-memory project: " + detail);
            }

            ProgramGraph graph = ProgramGraphLoader.Load(commandLine, fileSystem);
            program = new CheckerProgram(graph);
            sourceFile = program.GetSourceFile(filePath)
                ?? throw new InvalidOperationException(
                    "The preview Program did not load its in-memory source file.");

            Diagnostic[] syntaxDiagnostics = DiagnosticSnapshots.FilterAndSort(
                sourceFile.Diagnostics() ?? []);
            if (syntaxDiagnostics.Length != 0)
            {
                return CreateResult(
                    fileName,
                    scriptKind,
                    SourceCheckStatus.SyntaxErrors,
                    DiagnosticSnapshots.Copy(syntaxDiagnostics, SourceCheckDiagnosticKind.Syntax),
                    sourceFile);
            }

            if (TryFindUnsupportedSourceConstruct(
                    sourceFile,
                    out TextRange unsupportedRange,
                    out string unsupportedMessage))
            {
                return Unsupported(
                    fileName,
                    scriptKind,
                    unsupportedRange,
                    [],
                    unsupportedMessage);
            }

            // GetTypeChecker binds the Program through the production Binder before checking.
            checker = program.GetTypeChecker();
            Diagnostic[] bindDiagnostics = program.GetBindDiagnostics(sourceFile);
            Diagnostic[]? checkDiagnostics = checker.CheckSourceFileAndGetDiagnostics(sourceFile);
            Diagnostic[] combined = DiagnosticSnapshots.FilterAndSort(
                Combine(bindDiagnostics, checkDiagnostics ?? []));
            if (combined.Length != 0)
            {
                return CreateResult(
                    fileName,
                    scriptKind,
                    SourceCheckStatus.SemanticErrors,
                    DiagnosticSnapshots.Copy(combined, SourceCheckDiagnosticKind.Semantic),
                    sourceFile,
                    checker);
            }

            return CreateResult(fileName, scriptKind, SourceCheckStatus.Succeeded, [], sourceFile, checker);
        }
        catch (NotSupportedException exception)
        {
            var partialDiagnostics = new List<Diagnostic>();
            if (program is not null && sourceFile is not null && sourceFile.IsBound())
            {
                partialDiagnostics.AddRange(program.GetBindDiagnostics(sourceFile));
                if (checker?.Diagnostics.GetDiagnosticsForFile(sourceFile) is { } semantic)
                {
                    partialDiagnostics.AddRange(semantic);
                }
            }

            Diagnostic[] ordered = DiagnosticSnapshots.FilterAndSort(partialDiagnostics);
            TextRange range = new(0, sourceByteLength);
            string message = string.IsNullOrWhiteSpace(exception.Message)
                ? "The production checker reached an unsupported branch."
                : exception.Message;
            return Unsupported(
                fileName,
                scriptKind,
                range,
                DiagnosticSnapshots.Copy(ordered, SourceCheckDiagnosticKind.Semantic),
                message,
                sourceFile,
                checker);
        }
    }

    private static SourceCheckFileSystem CreateProjectFilesystem(RootedFilePath sourcePath, string sourceText)
    {
        var fileSystem = new SourceCheckFileSystem();
        RootedFilePath configPath = sourcePath.Directory().ResolveFile(sourcePath.BaseName() + ConfigFileNameSuffix);
        string configText =
            "{\n" +
            "  \"compilerOptions\": {\n" +
            "    \"noLib\": true,\n" +
            "    \"strict\": true,\n" +
            "    \"target\": \"es2022\",\n" +
            "    \"module\": \"esnext\",\n" +
            "    \"moduleResolution\": \"bundler\",\n" +
            "    \"types\": []\n" +
            "  },\n" +
            "  \"files\": [" + QuoteJson(sourcePath.BaseName()) + "]\n" +
            "}\n";
        fileSystem.AddFile(configPath, configText);
        fileSystem.AddFile(sourcePath, sourceText);
        return fileSystem;
    }

    private static bool TryFindUnsupportedSourceConstruct(
        SourceFile sourceFile,
        out TextRange range,
        out string message)
    {
        if (sourceFile.CommentDirectives is { Length: > 0 } directives)
        {
            range = directives[0].Loc;
            message = "@ts-ignore and @ts-expect-error comment directives are outside the preview SourceChecker support range.";
            return true;
        }

        if (sourceFile.CheckJsDirective is { } checkJsDirective)
        {
            range = checkJsDirective.Range.TextRange;
            message = "@ts-check and @ts-nocheck comment directives are outside the preview SourceChecker support range.";
            return true;
        }

        if (sourceFile.ReferencedFiles is { Length: > 0 } referencedFiles)
        {
            range = referencedFiles[0].TextRange;
            message = "Triple-slash file references are outside the preview SourceChecker support range.";
            return true;
        }

        if (sourceFile.TypeReferenceDirectives is { Length: > 0 } typeReferences)
        {
            range = typeReferences[0].TextRange;
            message = "Triple-slash type references are outside the preview SourceChecker support range.";
            return true;
        }

        if (sourceFile.LibReferenceDirectives is { Length: > 0 } libReferences)
        {
            range = libReferences[0].TextRange;
            message = "Triple-slash library references are outside the preview SourceChecker support range.";
            return true;
        }

        range = default;
        message = string.Empty;
        return false;
    }

    private static SourceCheckResult Unsupported(
        string fileName,
        ScriptKind scriptKind,
        TextRange range,
        SourceCheckDiagnostic[] existing,
        string message,
        SourceFile? productionSourceFile = null,
        CheckerApi? productionChecker = null)
    {
        var diagnostics = new SourceCheckDiagnostic[existing.Length + 1];
        Array.Copy(existing, diagnostics, existing.Length);
        diagnostics[^1] = new SourceCheckDiagnostic(
            SourceCheckDiagnosticKind.Unsupported,
            code: null,
            Category.Error,
            range,
            message);
        return CreateResult(
            fileName,
            scriptKind,
            SourceCheckStatus.Unsupported,
            diagnostics,
            productionSourceFile,
            productionChecker);
    }

    private static SourceCheckResult CreateResult(
        string fileName,
        ScriptKind scriptKind,
        SourceCheckStatus status,
        SourceCheckDiagnostic[] diagnostics,
        SourceFile? productionSourceFile = null,
        CheckerApi? productionChecker = null) =>
        new(fileName, scriptKind, status, diagnostics, productionSourceFile, productionChecker);

    private static Diagnostic[] Combine(Diagnostic[] left, Diagnostic[] right)
    {
        if (left.Length == 0)
        {
            return right;
        }

        if (right.Length == 0)
        {
            return left;
        }

        var result = new Diagnostic[left.Length + right.Length];
        Array.Copy(left, result, left.Length);
        Array.Copy(right, 0, result, left.Length, right.Length);
        return result;
    }

    private static string QuoteJson(string value)
    {
        var builder = new StringBuilder(value.Length + 2);
        builder.Append('"');
        foreach (char item in value)
        {
            switch (item)
            {
                case '"':
                    builder.Append("\\\"");
                    break;
                case '\\':
                    builder.Append("\\\\");
                    break;
                case '\b':
                    builder.Append("\\b");
                    break;
                case '\f':
                    builder.Append("\\f");
                    break;
                case '\n':
                    builder.Append("\\n");
                    break;
                case '\r':
                    builder.Append("\\r");
                    break;
                case '\t':
                    builder.Append("\\t");
                    break;
                default:
                    if (item < 0x20)
                    {
                        builder.Append("\\u");
                        builder.Append(((int)item).ToString("x4", CultureInfo.InvariantCulture));
                    }
                    else
                    {
                        builder.Append(item);
                    }

                    break;
            }
        }

        builder.Append('"');
        return builder.ToString();
    }
}
