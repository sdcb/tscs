// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/scanner/scanner.go,
// .reference/TypeScript/tsc/internal/core/core.go,
// .reference/TypeScript/tsc/internal/parser/parser.go, and
// .reference/TypeScript/tsc/internal/compiler/emitter.go.
// Apache-2.0 modifications: preview CLI commands over the public Core facades.

using System.Text;
using System.Text.Json;
using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.Public.Parsing;
using TypeScriptCS.Public.Scanning;
using TypeScriptCS.TsPath;
using RootedDirectoryPath = TypeScriptCS.TsPath.RootedDirectoryPath;
using RootedFilePath = TypeScriptCS.TsPath.RootedFilePath;
using TsPathHelpers = TypeScriptCS.TsPath.TsPath;

namespace TypeScriptCS.Cli;

internal static class Program
{
    private const int SuccessExitCode = 0;
    private const int IoErrorExitCode = 1;
    private const int UnsupportedInvocationExitCode = 2;
    private const int ParseErrorExitCode = 3;
    private const int UnsupportedParseExitCode = 4;
    private static readonly UTF8Encoding StrictUtf8 = new(
        encoderShouldEmitUTF8Identifier: false,
        throwOnInvalidBytes: true);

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

        if (args.Length > 0 && args[0] == "--parse")
        {
            return RunParseCommand(args);
        }

        if (EmitCommand.IsEmitInvocation(args))
        {
            return EmitCommand.Run(args);
        }

        if (args.Length > 0 && args[0] == "--check")
        {
            return CheckCommand.Run(args);
        }

        if (args.Length > 0 && args[0] == "--lsp")
        {
            return LspCommand.Run(args);
        }

        if (args.Length > 0 &&
            (args[0].Equals("--watch", StringComparison.OrdinalIgnoreCase) ||
             args[0].Equals("-w", StringComparison.OrdinalIgnoreCase)))
        {
            return WatchCommand.Run(args);
        }

        if (args.Length > 0 && ListFilesCommand.IsListFilesInvocation(args))
        {
            return ListFilesCommand.Run(args);
        }

        Console.Error.WriteLine("tscs: this preview does not implement compiling TypeScript.");
        Console.Error.WriteLine("Only 'tscs --help', 'tscs --version', 'tscs --scan <file>', 'tscs --parse <file>', 'tscs --emit <file.ts|file.mts>', 'tscs --check <file.ts>', 'tscs --lsp', 'tscs --listFilesOnly [-p|--project <config-file>]', and 'tscs --watch --listFilesOnly -p <config-file>' are supported; all other invocations fail closed.");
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

    private static int RunParseCommand(string[] args)
    {
        if (args.Length != 2)
        {
            Console.Error.WriteLine("tscs: --parse expects exactly one input file.");
            Console.Error.WriteLine("Usage: tscs --parse <file>");
            return UnsupportedInvocationExitCode;
        }

        string inputPath = args[1];
        var currentDirectory = new RootedDirectoryPath(
            TsPathHelpers.GetNormalizedAbsolutePath(Directory.GetCurrentDirectory(), default));
        string normalizedFileName = TsPathHelpers.GetNormalizedAbsolutePath(inputPath, currentDirectory);
        RootedFilePath rootedFileName = TsPathHelpers.RootedFilePathFromNormalized(normalizedFileName);
        ScriptKind scriptKind = GetScriptKindFromFileName(rootedFileName);
        if (scriptKind == ScriptKind.Unknown)
        {
            string extension = rootedFileName.AnyExtension(null, CaseSensitivity.CaseSensitive);
            string extensionText = extension.Length == 0 ? "no file extension" : $"'{extension}'";
            Console.Error.WriteLine($"tscs: unsupported input extension ({extensionText}) for '{inputPath}'.");
            Console.Error.WriteLine("Supported extensions: .ts, .tsx, .mts, .cts, .js, .jsx, .mjs, .cjs, .json.");
            return UnsupportedInvocationExitCode;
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

        string sourceText;
        try
        {
            sourceText = StrictUtf8.GetString(sourceBytes);
        }
        catch (DecoderFallbackException exception)
        {
            Console.Error.WriteLine($"tscs: input file is not valid UTF-8: '{inputPath}': {exception.Message}");
            return IoErrorExitCode;
        }

        ParsedSourceFile parsed;
        try
        {
            parsed = SourceParser.ParseSourceFile(sourceText, rootedFileName.AsString(), scriptKind);
        }
        catch (NotSupportedException exception)
        {
            Console.Error.WriteLine($"tscs: parsing is not supported for this input: {exception.Message}");
            return UnsupportedParseExitCode;
        }
        catch (InvalidOperationException exception)
        {
            Console.Error.WriteLine($"tscs: failed to parse '{inputPath}': {exception.Message}");
            return IoErrorExitCode;
        }

        int errorDiagnosticCount = 0;
        foreach (ParseDiagnostic diagnostic in parsed.Diagnostics)
        {
            if (diagnostic.Category == Category.Error)
            {
                errorDiagnosticCount++;
            }
        }

        Stream output = Console.OpenStandardOutput();
        try
        {
            WriteParseResult(parsed, output);
        }
        catch (IOException exception)
        {
            Console.Error.WriteLine($"tscs: failed to write syntax tree: {exception.Message}");
            return IoErrorExitCode;
        }

        if (errorDiagnosticCount > 0)
        {
            Console.Error.WriteLine($"tscs: parsing completed with {errorDiagnosticCount} error diagnostic(s).");
            return ParseErrorExitCode;
        }

        return SuccessExitCode;
    }

    private static void WriteParseResult(ParsedSourceFile parsed, Stream output)
    {
        using var writer = new Utf8JsonWriter(output, new JsonWriterOptions
        {
            Indented = false,
        });
        var pending = new System.Collections.Generic.Stack<(ParsedNode Node, int Depth)>();
        pending.Push((parsed.Root, 0));
        while (pending.Count > 0)
        {
            (ParsedNode node, int depth) = pending.Pop();
            WriteParseNode(writer, node, depth, parsed.ScriptKind);
            WriteNdjsonLine(writer, output);

            IReadOnlyList<ParsedNode> children = node.Children;
            for (int index = children.Count - 1; index >= 0; index--)
            {
                pending.Push((children[index], depth + 1));
            }
        }

        foreach (ParseDiagnostic diagnostic in parsed.Diagnostics)
        {
            WriteParseDiagnostic(writer, diagnostic);
            WriteNdjsonLine(writer, output);
        }

        output.Flush();
    }

    private static void WriteParseNode(
        Utf8JsonWriter writer,
        ParsedNode node,
        int depth,
        ScriptKind scriptKind)
    {
        writer.WriteStartObject();
        writer.WriteString("record", "node");
        writer.WriteNumber("depth", depth);
        writer.WriteString("kind", node.Kind.ToString());
        writer.WriteNumber("flags", (uint)node.Flags);
        writer.WriteNumber("pos", node.Range.Pos);
        writer.WriteNumber("end", node.Range.End);
        if (depth == 0)
        {
            writer.WriteString("scriptKind", scriptKind.ToString());
        }

        writer.WriteEndObject();
    }

    private static void WriteParseDiagnostic(Utf8JsonWriter writer, ParseDiagnostic diagnostic)
    {
        writer.WriteStartObject();
        writer.WriteString("record", "diagnostic");
        writer.WriteNumber("code", diagnostic.Code);
        writer.WriteString("category", diagnostic.Category.ToString());
        writer.WriteString("message", diagnostic.Message);
        writer.WriteNumber("pos", diagnostic.Range.Pos);
        writer.WriteNumber("end", diagnostic.Range.End);
        writer.WriteEndObject();
    }

    private static void WriteNdjsonLine(Utf8JsonWriter writer, Stream output)
    {
        writer.Flush();
        output.WriteByte((byte)'\n');
        writer.Reset(output);
    }

    private static ScriptKind GetScriptKindFromFileName(RootedFilePath fileName)
    {
        string extension = fileName.AnyExtension(null, CaseSensitivity.CaseSensitive);
        if (extension.Length == 0)
        {
            return ScriptKind.Unknown;
        }

        return extension.ToLowerInvariant() switch
        {
            TsPathHelpers.ExtensionJs or
            TsPathHelpers.ExtensionCjs or
            TsPathHelpers.ExtensionMjs => ScriptKind.JS,
            TsPathHelpers.ExtensionJsx => ScriptKind.JSX,
            TsPathHelpers.ExtensionTs or
            TsPathHelpers.ExtensionCts or
            TsPathHelpers.ExtensionMts => ScriptKind.TS,
            TsPathHelpers.ExtensionTsx => ScriptKind.TSX,
            TsPathHelpers.ExtensionJson => ScriptKind.JSON,
            _ => ScriptKind.Unknown,
        };
    }

    private static bool IsInputIoException(Exception exception)
    {
        return exception is IOException
            or UnauthorizedAccessException
            or ArgumentException
            or NotSupportedException
            or System.Security.SecurityException;
    }

    internal static void WriteHelp()
    {
        Console.Out.WriteLine($"tscs {CompilerVersion.Version} (preview)");
        Console.Out.WriteLine();
        Console.Out.WriteLine("Usage:");
        Console.Out.WriteLine("  tscs --help");
        Console.Out.WriteLine("  tscs --version");
        Console.Out.WriteLine("  tscs --scan <file>");
        Console.Out.WriteLine("  tscs --parse <file>");
        Console.Out.WriteLine("  tscs --emit <file.ts>");
        Console.Out.WriteLine("  tscs --emit <file.mts>");
        Console.Out.WriteLine("  tscs --emit --verbatimModuleSyntax <file.ts|file.mts>");
        Console.Out.WriteLine("  tscs --check <file.ts>");
        Console.Out.WriteLine("  tscs --lsp");
        Console.Out.WriteLine("  tscs --listFilesOnly -p <config-file>");
        Console.Out.WriteLine("  tscs --listFilesOnly [--project <config-file>]");
        Console.Out.WriteLine("  tscs --watch --listFilesOnly -p <config-file>");
        Console.Out.WriteLine();
        Console.Out.WriteLine("Lexical preview:");
        Console.Out.WriteLine("  --scan <file>  Tokenize one UTF-8 source file and write NDJSON to stdout.");
        Console.Out.WriteLine("                 Each line is one token with fields: kind, text, start, end,");
        Console.Out.WriteLine("                 diagnostics, eof. Offsets are half-open UTF-8 byte offsets.");
        Console.Out.WriteLine("                 Diagnostics contain code, category, message, start, and end.");
        Console.Out.WriteLine("                 kind and category use C# enum member names.");
        Console.Out.WriteLine("                 The final token has kind EndOfFile and eof true.");
        Console.Out.WriteLine();
        Console.Out.WriteLine("Parsing preview:");
        Console.Out.WriteLine("  --parse <file> Parse one UTF-8 source file selected by its extension and write NDJSON.");
        Console.Out.WriteLine("                 Supports .ts, .tsx, .mts, .cts, .js, .jsx, .mjs, .cjs, and .json.");
        Console.Out.WriteLine("                 Node records contain record, depth, kind, flags, pos, end; the root");
        Console.Out.WriteLine("                 also contains scriptKind. Diagnostics follow in emission order.");
        Console.Out.WriteLine("                 Offsets are half-open UTF-8 byte offsets and flags is the unsigned uint value.");
        Console.Out.WriteLine();
        Console.Out.WriteLine("JavaScript emit preview:");
        Console.Out.WriteLine("  --emit <file.ts|file.mts>");
        Console.Out.WriteLine("                 Parse and emit one strictly UTF-8 non-declaration .ts or .mts file to");
        Console.Out.WriteLine("                 JavaScript on stdout. The target and module kind are fixed to ESNext; comments");
        Console.Out.WriteLine("                 are retained, line endings are LF, and output has no byte-order mark.");
        Console.Out.WriteLine("                 A leading UTF-8 BOM in the input is accepted and removed.");
        Console.Out.WriteLine("                 No type checking, compiler options, or tsconfig discovery are performed,");
        Console.Out.WriteLine("                 and no files are written. An exact lowercase .ts or .mts extension is required.");
        Console.Out.WriteLine("                 ESNext modules supported by SourceEmitter are emitted: exported declarations,");
        Console.Out.WriteLine("                 side-effect imports, type-only imports/exports, export *, import.meta,");
        Console.Out.WriteLine("                 dynamic import, and forced-module .mts output. Checker-dependent value");
        Console.Out.WriteLine("                 imports/exports require --verbatimModuleSyntax. That flag maps to");
        Console.Out.WriteLine("                 SourceEmitOptions.VerbatimModuleSyntax = true; it may appear before or after");
        Console.Out.WriteLine("                 --emit or the input file. It preserves runtime import/export bindings and");
        Console.Out.WriteLine("                 enables guarded runtime emit for enums, namespaces, and parameter properties.");
        Console.Out.WriteLine("                 Default --emit keeps the checker-independent behavior and rejects those constructs.");
        Console.Out.WriteLine("                 Decorators, JSX, using declarations, and auto-accessors remain rejected.");
        Console.Out.WriteLine("                 Success writes only JavaScript bytes to stdout. Failures write a diagnostic");
        Console.Out.WriteLine("                 to stderr, write no JavaScript to stdout, and never fall back.");
        Console.Out.WriteLine();
        Console.Out.WriteLine("Strict semantic check preview:");
        Console.Out.WriteLine("  --check <file.ts>");
        Console.Out.WriteLine("                 Parse, bind, and check one strictly UTF-8 non-declaration .ts file through");
        Console.Out.WriteLine("                 SourceChecker with fixed options: noLib, strict, target ES2022, module ESNext,");
        Console.Out.WriteLine("                 moduleResolution bundler, and no automatic type packages.");
        Console.Out.WriteLine("                 A leading UTF-8 BOM is accepted and removed. No tsconfig, compiler options,");
        Console.Out.WriteLine("                 emit, or disk writes are used. Diagnostics are written one per stdout line as");
        Console.Out.WriteLine("                 path(line,column): error TS2322: message, with one-based lines and UTF-16");
        Console.Out.WriteLine("                 columns; related diagnostics are indented by two spaces. Unsupported checker");
        Console.Out.WriteLine("                 boundaries print path(line,column): unsupported: message and exit with code 8.");
        Console.Out.WriteLine("                 Only the migrated top-level let/const and primitive expression/type slice is");
        Console.Out.WriteLine("                 supported. This is a strict preview, not a complete compiler or type checker.");
        Console.Out.WriteLine();
        Console.Out.WriteLine("Language Server Protocol:");
        Console.Out.WriteLine("  --lsp          Run the stdio LSP server over Content-Length framed JSON-RPC on stdin/stdout.");
        Console.Out.WriteLine("                 stdio is implicit; no additional arguments or project options are accepted.");
        Console.Out.WriteLine("                 Supports initialize/initialized, didOpen/didChange/didSave/didClose, pull");
        Console.Out.WriteLine("                 diagnostics, documentSymbol, foldingRange, selectionRange, $/cancelRequest, shutdown, and exit.");
        Console.Out.WriteLine("                 Standard output contains only LSP frames; errors go to stderr. A shutdown request");
        Console.Out.WriteLine("                 followed by exit, an exit notification, or stdin EOF terminates the process.");
        Console.Out.WriteLine("                 Stdio/framing errors exit with code 1; malformed invocations exit with code 2;");
        Console.Out.WriteLine("                 console cancellation closes stdin and exits with code 130.");
        Console.Out.WriteLine();
        Console.Out.WriteLine("Project file listing:");
        Console.Out.WriteLine("  --listFilesOnly [-p|--project <config-file>]");
        Console.Out.WriteLine("                 Load one tsconfig through the source-loading program graph and write each");
        Console.Out.WriteLine("                 loaded file path, one per line, in Go CLI order: bundled libraries first,");
        Console.Out.WriteLine("                 then source dependencies and roots. Configuration and syntax diagnostics");
        Console.Out.WriteLine("                 are written to stdout before the file list.");
        Console.Out.WriteLine("                 Without -p/--project, search the current directory and its ancestors for");
        Console.Out.WriteLine("                 the nearest tsconfig.json. The project path may name a config file or a");
        Console.Out.WriteLine("                 directory containing tsconfig.json. Option names are case-insensitive.");
        Console.Out.WriteLine("                 This reports the source-loading stage only; it does not type-check or emit.");
        Console.Out.WriteLine("                 Unsupported graph features fail explicitly and never report success.");
        Console.Out.WriteLine();
        Console.Out.WriteLine("Project file watch preview:");
        Console.Out.WriteLine("  --watch --listFilesOnly -p <config-file>");
        Console.Out.WriteLine("                 Run a restricted Windows-only preview over one explicitly named tsconfig");
        Console.Out.WriteLine("                 through ProjectWatcher and its production disk watch session. Real filesystem");
        Console.Out.WriteLine("                 notifications update the source-loading file list without polling, type-checking,");
        Console.Out.WriteLine("                 or JavaScript/declaration emit. Standard output uses LF and this deterministic");
        Console.Out.WriteLine("                 line protocol: 'tscs-watch: event=initial', followed by 'tscs-watch: files',");
        Console.Out.WriteLine("                 one file path per line in Go program order, and 'tscs-watch: end files=N'.");
        Console.Out.WriteLine("                 Later cycles emit event=graph-changed with config-reloaded and recovered flags,");
        Console.Out.WriteLine("                 or event=config-error followed by diagnostics and the retained file list.");
        Console.Out.WriteLine("                 Option names are case-insensitive. --watch must be the first argument; only");
        Console.Out.WriteLine("                 --listFilesOnly and one -p|--project <config-file> may follow it in either order.");
        Console.Out.WriteLine("                 Ctrl+C stops all native watches and exits with code 130.");
        Console.Out.WriteLine("                 Unsupported combinations include watch compilation or emit, full type checking,");
        Console.Out.WriteLine("                 --build/-b, source-file watch, implicit tsconfig search, -w shorthand, repeated");
        Console.Out.WriteLine("                 options, extra compiler options or files, the legacy trailing --watch order, and");
        Console.Out.WriteLine("                 non-Windows hosts. The upstream Go CLI rejects --watch with --listFilesOnly;");
        Console.Out.WriteLine("                 this preview is a narrow extension that only reports source-loading file lists.");
        Console.Out.WriteLine();
        Console.Out.WriteLine("Exit codes:");
        Console.Out.WriteLine("  0  success");
        Console.Out.WriteLine("  1  input or output error, invalid UTF-8, or --listFilesOnly completed with diagnostics");
        Console.Out.WriteLine("  2  invalid or unsupported invocation, unsupported input, or project configuration read error");
        Console.Out.WriteLine("  3  syntax, parse, or emit diagnostics were reported (--emit writes no JavaScript)");
        Console.Out.WriteLine("  4  parser slice is not supported for this input");
        Console.Out.WriteLine("  5  --listFilesOnly source-loading feature is not supported");
        Console.Out.WriteLine("  6  --emit input is outside the guarded ESNext emit slice");
        Console.Out.WriteLine("  7  --check reported semantic diagnostics");
        Console.Out.WriteLine("  8  --check reached an unsupported source or checker slice");
        Console.Out.WriteLine("  130  --lsp was cancelled by the console interrupt");
        Console.Out.WriteLine();
        Console.Out.WriteLine("The TypeScript compiler is not yet complete in this preview build.");
        Console.Out.WriteLine("Lexical scanning is available only through --scan <file>.");
        Console.Out.WriteLine("Full type checking, downlevel emit, module transforms, project references, build orchestration, and watch mode are unavailable.");
        Console.Out.WriteLine("The --parse preview produces syntax trees only; it does not type-check or emit code.");
        Console.Out.WriteLine("The --emit preview performs guarded single-file ESNext JavaScript and module emit only; it does not type-check.");
        Console.Out.WriteLine("The --check preview runs a narrow strict single-file checker slice; it is not a complete type checker.");
        Console.Out.WriteLine("The --listFilesOnly preview reports source loading only; it does not type-check or emit code.");
        Console.Out.WriteLine("The restricted --watch --listFilesOnly preview reports source-loading graph changes only.");
        Console.Out.WriteLine("Compilation invocations remain unsupported and exit with code 2.");
    }
}
