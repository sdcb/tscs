// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/execute/tsc.go,
// .reference/TypeScript/tsc/internal/compiler/program.go, and
// .reference/TypeScript/tsc/internal/checker/checker.go.
// Apache-2.0 modifications: fail-closed --check CLI command over the public
// single-file SourceChecker facade with line-oriented diagnostics and exit codes.

using System.Buffers;
using System.Text;
using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.Public.Checking;
using TypeScriptCS.TsPath;
using RootedDirectoryPath = TypeScriptCS.TsPath.RootedDirectoryPath;
using RootedFilePath = TypeScriptCS.TsPath.RootedFilePath;
using TsPathHelpers = TypeScriptCS.TsPath.TsPath;

namespace TypeScriptCS.Cli;

internal static class CheckCommand
{
    private const int SuccessExitCode = 0;
    private const int IoErrorExitCode = 1;
    private const int InvalidInvocationExitCode = 2;
    private const int SyntaxDiagnosticsExitCode = 3;
    private const int SemanticDiagnosticsExitCode = 7;
    private const int UnsupportedCheckExitCode = 8;

    private static readonly UTF8Encoding StrictUtf8 = new(
        encoderShouldEmitUTF8Identifier: false,
        throwOnInvalidBytes: true);

    internal static int Run(string[] args)
    {
        if (args.Length != 2)
        {
            Console.Error.WriteLine("tscs: --check expects exactly one input file.");
            Console.Error.WriteLine("Usage: tscs --check <file.ts>");
            return InvalidInvocationExitCode;
        }

        string inputPath = args[1];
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
            Console.Error.WriteLine($"tscs: invalid input path for --check: {exception.Message}");
            return InvalidInvocationExitCode;
        }

        if (!rootedFileName.ExtensionIs(TsPathHelpers.ExtensionTs) ||
            TsPathHelpers.IsDeclarationFileName(rootedFileName.AsString()))
        {
            Console.Error.WriteLine($"tscs: unsupported input for --check: '{inputPath}'.");
            Console.Error.WriteLine(
                "tscs: --check accepts only one non-declaration .ts source file with an exact lowercase .ts extension.");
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

        SourceCheckResult result;
        try
        {
            result = SourceChecker.CheckSourceFile(sourceText, rootedFileName.AsString(), ScriptKind.TS);
        }
        catch (NotSupportedException exception)
        {
            Console.Error.WriteLine($"tscs: --check unsupported for '{inputPath}': {exception.Message}");
            return UnsupportedCheckExitCode;
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
        {
            Console.Error.WriteLine($"tscs: --check failed internally for '{inputPath}': {exception.Message}");
            return IoErrorExitCode;
        }

        if (result.Succeeded)
        {
            if (result.Diagnostics.Count != 0)
            {
                Console.Error.WriteLine(
                    "tscs: --check result violated its exclusive success/diagnostic contract.");
                return IoErrorExitCode;
            }

            return SuccessExitCode;
        }

        if (result.Diagnostics.Count == 0)
        {
            Console.Error.WriteLine(
                $"tscs: --check returned status {result.Status} without diagnostics for '{inputPath}'.");
            return IoErrorExitCode;
        }

        try
        {
            WriteDiagnostics(result.Diagnostics, sourceText, inputPath);
        }
        catch (IOException exception)
        {
            Console.Error.WriteLine($"tscs: failed to write --check diagnostics: {exception.Message}");
            return IoErrorExitCode;
        }

        return result.Status switch
        {
            SourceCheckStatus.SyntaxErrors => SyntaxDiagnosticsExitCode,
            SourceCheckStatus.SemanticErrors => SemanticDiagnosticsExitCode,
            SourceCheckStatus.Unsupported => UnsupportedCheckExitCode,
            _ => IoErrorExitCode,
        };
    }

    private static void WriteDiagnostics(
        IReadOnlyList<SourceCheckDiagnostic> diagnostics,
        string sourceText,
        string displayPath)
    {
        byte[] sourceBytes = StrictUtf8.GetBytes(sourceText);
        ECMALineStarts lineStarts = ECMALineStarts.ComputeECMALineStarts(sourceText);
        Stream output = Console.OpenStandardOutput();
        using var writer = new StreamWriter(
            output,
            StrictUtf8,
            bufferSize: 4096,
            leaveOpen: true)
        {
            NewLine = "\n",
        };

        foreach (SourceCheckDiagnostic diagnostic in diagnostics)
        {
            WriteDiagnosticLine(writer, diagnostic, prefix: string.Empty, sourceBytes, lineStarts, displayPath);
            foreach (SourceCheckDiagnostic related in diagnostic.RelatedInformation)
            {
                WriteDiagnosticLine(writer, related, prefix: "  ", sourceBytes, lineStarts, displayPath);
            }
        }

        writer.Flush();
    }

    private static void WriteDiagnosticLine(
        TextWriter writer,
        SourceCheckDiagnostic diagnostic,
        string prefix,
        byte[] sourceBytes,
        ECMALineStarts lineStarts,
        string displayPath)
    {
        (int line, int character) = GetLineAndCharacter(diagnostic.Range.Pos, sourceBytes, lineStarts);
        writer.Write(prefix);
        writer.Write(displayPath);
        writer.Write('(');
        writer.Write(line + 1);
        writer.Write(',');
        writer.Write(character + 1);
        writer.Write("): ");
        if (diagnostic.Kind == SourceCheckDiagnosticKind.Unsupported || diagnostic.Code is not int code)
        {
            writer.Write("unsupported: ");
        }
        else
        {
            writer.Write(diagnostic.Category.Name());
            writer.Write(" TS");
            writer.Write(code);
            writer.Write(": ");
        }

        writer.Write(diagnostic.Message);
        writer.Write('\n');
    }

    private static (int Line, int Character) GetLineAndCharacter(
        int utf8Position,
        byte[] sourceBytes,
        ECMALineStarts lineStarts)
    {
        int position = Math.Clamp(utf8Position, 0, sourceBytes.Length);
        (int line, int byteOffset) = ECMALineStarts.PositionToLineAndByteOffset(position, lineStarts);
        int lineStart = lineStarts[line].Value;
        int end = Math.Min(lineStart + byteOffset, sourceBytes.Length);
        int character = Utf16Length(sourceBytes, lineStart, end);
        return (line, character);
    }

    private static int Utf16Length(byte[] sourceBytes, int start, int end)
    {
        int character = 0;
        int index = start;
        while (index < end)
        {
            OperationStatus status = Rune.DecodeFromUtf8(
                sourceBytes.AsSpan(index, end - index),
                out Rune rune,
                out int consumed);
            if (status != OperationStatus.Done)
            {
                character++;
                index++;
                continue;
            }

            character += rune.Utf16SequenceLength;
            index += consumed;
        }

        return character;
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
