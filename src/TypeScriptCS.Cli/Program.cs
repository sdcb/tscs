// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/scanner/scanner.go.
// Apache-2.0 modifications: lexical-preview CLI command over TypeScriptCS.Public.Scanning.

using System.Text.Json;
using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.Public.Scanning;

namespace TypeScriptCS.Cli;

internal static class Program
{
    private const int SuccessExitCode = 0;
    private const int IoErrorExitCode = 1;
    private const int UnsupportedInvocationExitCode = 2;

    private static int Main(string[] args)
    {
        if (args is ["--version"])
        {
            Console.Out.WriteLine($"Version {CompilerVersion.Version}");
            return SuccessExitCode;
        }

        if (args is ["--help"])
        {
            WriteHelp();
            return SuccessExitCode;
        }

        if (args.Length > 0 && args[0] == "--scan")
        {
            return RunScanCommand(args);
        }

        Console.Error.WriteLine("tscs: this preview does not implement compiling TypeScript.");
        Console.Error.WriteLine("Only 'tscs --help', 'tscs --version', and 'tscs --scan <file>' are supported; all other invocations fail closed.");
        return UnsupportedInvocationExitCode;
    }

    private static int RunScanCommand(string[] args)
    {
        if (args.Length != 2)
        {
            Console.Error.WriteLine("tscs: --scan expects exactly one input file.");
            Console.Error.WriteLine("Usage: tscs --scan <file>");
            return UnsupportedInvocationExitCode;
        }

        string inputPath = args[1];
        byte[] source;
        try
        {
            source = File.ReadAllBytes(inputPath);
        }
        catch (Exception exception) when (IsInputIoException(exception))
        {
            Console.Error.WriteLine($"tscs: failed to read '{inputPath}': {exception.Message}");
            return IoErrorExitCode;
        }

        using var scanner = new SourceScanner(source.AsSpan());
        Stream output = Console.OpenStandardOutput();
        try
        {
            using var writer = new Utf8JsonWriter(output, new JsonWriterOptions
            {
                Indented = false,
            });
            while (true)
            {
                ScanToken token = scanner.NextToken();
                WriteToken(writer, token);
                writer.Flush();
                output.WriteByte((byte)'\n');
                writer.Reset(output);
                if (token.Kind == Kind.EndOfFile)
                {
                    break;
                }
            }

            output.Flush();
            return SuccessExitCode;
        }
        catch (IOException exception)
        {
            Console.Error.WriteLine($"tscs: failed to write lexical tokens: {exception.Message}");
            return IoErrorExitCode;
        }
    }

    private static void WriteToken(Utf8JsonWriter writer, ScanToken token)
    {
        writer.WriteStartObject();
        writer.WriteString("kind", token.Kind.ToString());
        writer.WriteString("text", token.Text);
        writer.WriteNumber("start", token.Range.Pos);
        writer.WriteNumber("end", token.Range.End);
        writer.WriteStartArray("diagnostics");
        foreach (ScanDiagnostic diagnostic in token.Diagnostics)
        {
            writer.WriteStartObject();
            writer.WriteNumber("code", diagnostic.Code);
            writer.WriteString("category", diagnostic.Category.ToString());
            writer.WriteString("message", diagnostic.Message);
            writer.WriteNumber("start", diagnostic.Range.Pos);
            writer.WriteNumber("end", diagnostic.Range.End);
            writer.WriteEndObject();
        }

        writer.WriteEndArray();
        writer.WriteBoolean("eof", token.Kind == Kind.EndOfFile);
        writer.WriteEndObject();
    }

    private static bool IsInputIoException(Exception exception)
    {
        return exception is IOException
            or UnauthorizedAccessException
            or ArgumentException
            or NotSupportedException
            or System.Security.SecurityException;
    }

    private static void WriteHelp()
    {
        Console.Out.WriteLine($"tscs {CompilerVersion.Version} (lexical preview)");
        Console.Out.WriteLine();
        Console.Out.WriteLine("Usage:");
        Console.Out.WriteLine("  tscs --help");
        Console.Out.WriteLine("  tscs --version");
        Console.Out.WriteLine("  tscs --scan <file>");
        Console.Out.WriteLine();
        Console.Out.WriteLine("Lexical preview:");
        Console.Out.WriteLine("  --scan <file>  Tokenize one UTF-8 source file and write NDJSON to stdout.");
        Console.Out.WriteLine("                 Each line is one token with fields: kind, text, start, end,");
        Console.Out.WriteLine("                 diagnostics, eof. Offsets are half-open UTF-8 byte offsets.");
        Console.Out.WriteLine("                 Diagnostics contain code, category, message, start, and end.");
        Console.Out.WriteLine("                 kind and category use C# enum member names.");
        Console.Out.WriteLine("                 The final token has kind EndOfFile and eof true.");
        Console.Out.WriteLine();
        Console.Out.WriteLine("Exit codes:");
        Console.Out.WriteLine("  0  success");
        Console.Out.WriteLine("  1  input or output error");
        Console.Out.WriteLine("  2  invalid or unsupported invocation");
        Console.Out.WriteLine();
        Console.Out.WriteLine("The TypeScript compiler is not implemented in this preview build.");
        Console.Out.WriteLine("Lexical scanning is available only through --scan <file>.");
        Console.Out.WriteLine("Parsing, type checking, emit, project loading, and watch mode are unavailable.");
        Console.Out.WriteLine("Compilation invocations remain unsupported and exit with code 2.");
    }
}
