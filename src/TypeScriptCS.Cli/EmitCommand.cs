// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/execute/tsc.go and
// .reference/TypeScript/tsc/internal/execute/tsc/emit.go.
// Apache-2.0 modifications: fail-closed --emit command over the public
// in-memory SourceEmitter facade for fixed ESNext JavaScript and module output,
// including optional verbatimModuleSyntax mapping.

using System.Text;
using TypeScriptCS.Public.Emit;
using TypeScriptCS.TsPath;
using RootedDirectoryPath = TypeScriptCS.TsPath.RootedDirectoryPath;
using RootedFilePath = TypeScriptCS.TsPath.RootedFilePath;
using TsPathHelpers = TypeScriptCS.TsPath.TsPath;

namespace TypeScriptCS.Cli;

internal static class EmitCommand
{
    private const int SuccessExitCode = 0;
    private const int IoErrorExitCode = 1;
    private const int InvalidInvocationExitCode = 2;
    private const int EmitDiagnosticsExitCode = 3;
    private const int UnsupportedEmitSliceExitCode = 6;

    private static readonly UTF8Encoding StrictUtf8 = new(
        encoderShouldEmitUTF8Identifier: false,
        throwOnInvalidBytes: true);

    internal static int Run(string[] args)
    {
        if (!TryParseInvocation(args, out string inputPath, out bool verbatimModuleSyntax))
        {
            Console.Error.WriteLine(
                "tscs: --emit expects exactly one input file and an optional --verbatimModuleSyntax flag.");
            Console.Error.WriteLine("Usage: tscs --emit [--verbatimModuleSyntax] <file.ts|file.mts>");
            return InvalidInvocationExitCode;
        }

        RootedFilePath rootedFileName;
        try
        {
            var currentDirectory = new RootedDirectoryPath(
                TsPathHelpers.GetNormalizedAbsolutePath(Directory.GetCurrentDirectory(), default));
            string normalizedFileName = TsPathHelpers.GetNormalizedAbsolutePath(inputPath, currentDirectory);
            rootedFileName = TsPathHelpers.RootedFilePathFromNormalized(normalizedFileName);
        }
        catch (Exception exception) when (IsInputPathException(exception))
        {
            Console.Error.WriteLine($"tscs: invalid input path for --emit: {exception.Message}");
            return InvalidInvocationExitCode;
        }

        if ((!rootedFileName.ExtensionIs(TsPathHelpers.ExtensionTs) &&
             !rootedFileName.ExtensionIs(TsPathHelpers.ExtensionMts)) ||
            TsPathHelpers.IsDeclarationFileName(rootedFileName.AsString()))
        {
            Console.Error.WriteLine($"tscs: unsupported input for --emit: '{inputPath}'.");
            Console.Error.WriteLine(
                "tscs: --emit accepts only one non-declaration .ts or .mts source file with an exact lowercase extension.");
            return InvalidInvocationExitCode;
        }

        byte[] sourceBytes;
        try
        {
            sourceBytes = File.ReadAllBytes(inputPath);
        }
        catch (Exception exception) when (IsInputIoException(exception))
        {
            Console.Error.WriteLine($"tscs: failed to read '{inputPath}': {exception.Message}");
            return IoErrorExitCode;
        }

        int sourceOffset = sourceBytes.AsSpan().StartsWith(Utf8Bom) ? Utf8Bom.Length : 0;
        string sourceText;
        try
        {
            sourceText = StrictUtf8.GetString(sourceBytes, sourceOffset, sourceBytes.Length - sourceOffset);
        }
        catch (DecoderFallbackException exception)
        {
            Console.Error.WriteLine($"tscs: input file is not valid UTF-8: '{inputPath}': {exception.Message}");
            return IoErrorExitCode;
        }

        SourceEmitResult result;
        try
        {
            SourceEmitOptions emitOptions = verbatimModuleSyntax
                ? new SourceEmitOptions(verbatimModuleSyntax: true)
                : default;
            result = SourceEmitter.EmitSourceFile(sourceText, rootedFileName.AsString(), emitOptions);
        }
        catch (NotSupportedException exception)
        {
            Console.Error.WriteLine($"tscs: --emit rejected '{inputPath}': {exception.Message}");
            Console.Error.WriteLine(
                "tscs: fail closed: the guarded ESNext emit slice does not support this input; no JavaScript was written and no fallback was attempted.");
            return UnsupportedEmitSliceExitCode;
        }
        catch (InvalidOperationException exception)
        {
            Console.Error.WriteLine($"tscs: --emit failed internally for '{inputPath}': {exception.Message}");
            return IoErrorExitCode;
        }

        if (!result.Succeeded)
        {
            Console.Error.WriteLine(
                $"tscs: --emit failed for '{inputPath}' with {result.Diagnostics.Count} diagnostic(s); no JavaScript was written.");
            foreach (SourceEmitDiagnostic diagnostic in result.Diagnostics)
            {
                Console.Error.WriteLine(
                    $"tscs: TS{diagnostic.Code} {diagnostic.Category} [{diagnostic.Range.Pos}..{diagnostic.Range.End}): {diagnostic.Message}");
            }

            if (result.Diagnostics.Count == 0 || result.JavaScript is not null)
            {
                Console.Error.WriteLine("tscs: --emit result violated its exclusive success/failure contract.");
            }

            return EmitDiagnosticsExitCode;
        }

        if (result.JavaScript is null || result.Diagnostics.Count != 0)
        {
            Console.Error.WriteLine("tscs: --emit result violated its exclusive success/failure contract.");
            return IoErrorExitCode;
        }

        byte[] outputBytes;
        try
        {
            outputBytes = StrictUtf8.GetBytes(result.JavaScript);
        }
        catch (EncoderFallbackException exception)
        {
            Console.Error.WriteLine($"tscs: emitted JavaScript is not valid UTF-8 for '{inputPath}': {exception.Message}");
            return IoErrorExitCode;
        }

        Stream output = Console.OpenStandardOutput();
        try
        {
            output.Write(outputBytes);
            output.Flush();
        }
        catch (IOException exception)
        {
            Console.Error.WriteLine($"tscs: failed to write JavaScript: {exception.Message}");
            return IoErrorExitCode;
        }

        return SuccessExitCode;
    }

    internal static bool IsEmitInvocation(string[] args)
    {
        if (args.Length == 0)
        {
            return false;
        }

        if (args[0] == "--emit")
        {
            return true;
        }

        bool hasEmit = false;
        bool hasVerbatimModuleSyntax = false;
        foreach (string argument in args)
        {
            hasEmit |= argument == "--emit";
            hasVerbatimModuleSyntax |= argument == "--verbatimModuleSyntax";
        }

        return hasEmit && hasVerbatimModuleSyntax;
    }

    private static bool TryParseInvocation(
        string[] args,
        out string inputPath,
        out bool verbatimModuleSyntax)
    {
        inputPath = string.Empty;
        verbatimModuleSyntax = false;
        bool emitSeen = false;
        int fileCount = 0;
        foreach (string argument in args)
        {
            switch (argument)
            {
                case "--emit":
                    if (emitSeen)
                    {
                        return false;
                    }

                    emitSeen = true;
                    break;
                case "--verbatimModuleSyntax":
                    if (verbatimModuleSyntax)
                    {
                        return false;
                    }

                    verbatimModuleSyntax = true;
                    break;
                default:
                    if (argument.StartsWith("--", StringComparison.Ordinal))
                    {
                        return false;
                    }

                    fileCount++;
                    if (fileCount > 1)
                    {
                        return false;
                    }

                    inputPath = argument;
                    break;
            }
        }

        return emitSeen && fileCount == 1;
    }

    private static ReadOnlySpan<byte> Utf8Bom => [0xEF, 0xBB, 0xBF];

    private static bool IsInputPathException(Exception exception)
    {
        return exception is ArgumentException
            or NotSupportedException
            or System.Security.SecurityException;
    }

    private static bool IsInputIoException(Exception exception)
    {
        return exception is IOException
            or UnauthorizedAccessException
            or ArgumentException
            or NotSupportedException
            or System.Security.SecurityException;
    }
}
