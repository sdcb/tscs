// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/printer/{textwriter.go,emittextwriter.go,
// singlelinestringwriter.go,semicolon_writer.go,utilities.go,utilities_test.go}.
// Apache-2.0 modifications: offline differential verifier for TypeScriptCS writer and escaping ports.

using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using TypeScriptCS.Core;
using TypeScriptCS.Printer.Writer;
using WriterImpl = TypeScriptCS.Printer.Writer.TextWriter;

namespace TextWriterVerifier;

internal static class Program
{
    private const string RequiredGoVersion = "go1.27.4";

    private static int Main(string[] args)
    {
        string? temporaryDirectory = null;
        try
        {
            string repositoryRoot = FindRepositoryRoot();
            string? requestedUpstream = ParseUpstreamArgument(args);
            string internalRoot = ResolveUpstreamDirectory(repositoryRoot, requestedUpstream);
            temporaryDirectory = PrepareOracleModule(repositoryRoot, internalRoot);

            DifferentialSession session = new();
            session.AppendMeta();
            AppendEscapeDifferentials(session);
            AppendWriterScenarios(session);
            AppendRandomWriterScenarios(session, 80, 25, unchecked((int)0x715A8BF8));

            string actualTranscript = RunOracle(repositoryRoot, temporaryDirectory, session.WireLines);
            CompareTranscripts(session.ExpectedLines, actualTranscript);
            VerifyPoolExclusion();

            if (WriterImpl.GetDefaultIndentSize() != 4)
            {
                throw new InvalidOperationException("GetDefaultIndentSize must return 4.");
            }

            Console.WriteLine(
                $"PASS {session.WireLines.Count} Go oracle commands; " +
                $"{session.EscapeCases} escape cases; " +
                $"{session.SnapshotCount} writer snapshots; pool exclusion verified");
            return 0;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine(exception.Message);
            return 1;
        }
        finally
        {
            if (temporaryDirectory is not null)
            {
                try
                {
                    if (Directory.Exists(temporaryDirectory))
                    {
                        Directory.Delete(temporaryDirectory, recursive: true);
                    }
                }
                catch (IOException)
                {
                }
                catch (UnauthorizedAccessException)
                {
                }
            }
        }
    }

    private static string? ParseUpstreamArgument(string[] args)
    {
        if (args.Length == 0)
        {
            return null;
        }

        if (args.Length == 2 && args[0] == "--upstream")
        {
            return args[1];
        }

        throw new ArgumentException("Usage: TextWriterVerifier [--upstream <tsc-root-or-internal>]");
    }

    private static string FindRepositoryRoot()
    {
        string[] starts =
        [
            Directory.GetCurrentDirectory(),
            AppContext.BaseDirectory,
        ];
        foreach (string start in starts)
        {
            for (DirectoryInfo? directory = new(start); directory is not null; directory = directory.Parent)
            {
                if (File.Exists(Path.Combine(directory.FullName, "TypeScriptCS.slnx")) &&
                    Directory.Exists(Path.Combine(directory.FullName, "eng", "verify", "textwriter")))
                {
                    return directory.FullName;
                }
            }
        }

        throw new DirectoryNotFoundException("Could not locate the TypeScriptCS repository root.");
    }

    private static string ResolveUpstreamDirectory(string repositoryRoot, string? requestedUpstream)
    {
        string[] candidates = requestedUpstream is null
            ?
            [
                Path.Combine(repositoryRoot, "..", "upstream", "tsc", "internal"),
                Path.Combine(repositoryRoot, ".reference", "TypeScript", "tsc", "internal"),
            ]
            :
            [
                Path.GetFullPath(Path.Combine(Directory.GetCurrentDirectory(), requestedUpstream)),
            ];

        foreach (string candidate in candidates)
        {
            foreach (string internalDirectory in CandidateInternalDirectories(candidate))
            {
                if (HasRequiredUpstreamFiles(internalDirectory))
                {
                    return internalDirectory;
                }
            }
        }

        throw new FileNotFoundException(
            "Upstream internal/printer writer sources were not found. " +
            "Pass --upstream <TypeScript root, tsc root, or tsc/internal>.");
    }

    private static IEnumerable<string> CandidateInternalDirectories(string candidate)
    {
        string fullPath = Path.GetFullPath(candidate);
        yield return fullPath;
        yield return Path.Combine(fullPath, "internal");
        yield return Path.Combine(fullPath, "tsc", "internal");
    }

    private static bool HasRequiredUpstreamFiles(string internalDirectory)
    {
        string printerDirectory = Path.Combine(internalDirectory, "printer");
        string tscRoot = Path.GetFullPath(Path.Combine(internalDirectory, ".."));
        return File.Exists(Path.Combine(tscRoot, "go.mod")) &&
               File.Exists(Path.Combine(tscRoot, "go.sum")) &&
               File.Exists(Path.Combine(printerDirectory, "textwriter.go")) &&
               File.Exists(Path.Combine(printerDirectory, "emittextwriter.go")) &&
               File.Exists(Path.Combine(printerDirectory, "singlelinestringwriter.go")) &&
               File.Exists(Path.Combine(printerDirectory, "semicolon_writer.go")) &&
               File.Exists(Path.Combine(printerDirectory, "utilities.go"));
    }

    private static string PrepareOracleModule(string repositoryRoot, string internalRoot)
    {
        string temporaryDirectory = Path.Combine(
            repositoryRoot,
            ".scratch",
            "verify",
            "textwriter-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
        string printerDirectory = Path.Combine(temporaryDirectory, "printer");
        Directory.CreateDirectory(printerDirectory);

        try
        {
            string tscRoot = Path.GetFullPath(Path.Combine(internalRoot, ".."));
            string normalizedRoot = tscRoot.Replace('\\', '/');
            string goMod =
                "module github.com/microsoft/TypeScript/tsc/textwriteroracle\n\n" +
                "go 1.27\n\n" +
                "require github.com/microsoft/TypeScript/tsc v0.0.0\n\n" +
                "replace github.com/microsoft/TypeScript/tsc => " + JsonSerializer.Serialize(normalizedRoot) + "\n";
            File.WriteAllText(Path.Combine(temporaryDirectory, "go.mod"), goMod, new UTF8Encoding(false));
            File.Copy(Path.Combine(tscRoot, "go.sum"), Path.Combine(temporaryDirectory, "go.sum"));

            string upstreamPrinter = Path.Combine(internalRoot, "printer");
            foreach (string fileName in new[]
            {
                "textwriter.go",
                "emittextwriter.go",
                "singlelinestringwriter.go",
                "semicolon_writer.go",
            })
            {
                File.Copy(
                    Path.Combine(upstreamPrinter, fileName),
                    Path.Combine(printerDirectory, fileName));
            }

            string escapeSource = ExtractEscapeUtilities(Path.Combine(upstreamPrinter, "utilities.go"));
            File.WriteAllText(
                Path.Combine(printerDirectory, "escape_utilities.go"),
                escapeSource,
                new UTF8Encoding(false));

            string oracleSource = Path.Combine(AppContext.BaseDirectory, "oracle");
            File.Copy(Path.Combine(oracleSource, "main.go"), Path.Combine(temporaryDirectory, "main.go"));
            File.Copy(Path.Combine(oracleSource, "hooks.go"), Path.Combine(printerDirectory, "hooks.go"));
            return temporaryDirectory;
        }
        catch
        {
            Directory.Delete(temporaryDirectory, recursive: true);
            throw;
        }
    }

    private static string ExtractEscapeUtilities(string utilitiesPath)
    {
        string source = File.ReadAllText(utilitiesPath);
        const string startMarker = "type getLiteralTextFlags int";
        const string endMarker = "\nfunc canUseOriginalText(";
        int start = source.IndexOf(startMarker, StringComparison.Ordinal);
        int end = source.IndexOf(endMarker, StringComparison.Ordinal);
        if (start < 0 || end <= start)
        {
            throw new InvalidOperationException(
                "The locked upstream utilities.go no longer contains the expected escape section markers.");
        }

        string body = source[start..end].TrimEnd() + "\n";
        return
            "// Extracted unchanged at verification time from upstream printer/utilities.go.\n" +
            "package printer\n\n" +
            "import (\n" +
            "\t\"strconv\"\n" +
            "\t\"strings\"\n" +
            "\t\"unicode/utf8\"\n\n" +
            "\t\"github.com/microsoft/TypeScript/tsc/internal/stringutil\"\n" +
            ")\n\n" +
            body;
    }

    private static string ResolveGoExecutable()
    {
        string? configured = Environment.GetEnvironmentVariable("TSCS_GO1274");
        if (!string.IsNullOrWhiteSpace(configured) && File.Exists(configured))
        {
            return configured;
        }

        string? moduleCache = Environment.GetEnvironmentVariable("GOMODCACHE");
        if (string.IsNullOrWhiteSpace(moduleCache))
        {
            moduleCache = QueryGoModuleCache();
        }

        if (!string.IsNullOrWhiteSpace(moduleCache))
        {
            string platform = GetGoPlatform();
            string executable = OperatingSystem.IsWindows() ? "go.exe" : "go";
            string cachedToolchain = Path.Combine(
                moduleCache,
                "golang.org",
                $"toolchain@v0.0.1-{RequiredGoVersion}.{platform}",
                "bin",
                executable);
            if (File.Exists(cachedToolchain))
            {
                return cachedToolchain;
            }
        }

        return "go";
    }

    private static string? QueryGoModuleCache()
    {
        try
        {
            ProcessStartInfo startInfo = new()
            {
                FileName = "go",
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            startInfo.ArgumentList.Add("env");
            startInfo.ArgumentList.Add("GOMODCACHE");
            startInfo.Environment["GOTOOLCHAIN"] = "local";
            startInfo.Environment["GOWORK"] = "off";
            startInfo.Environment["GOPROXY"] = "off";
            using Process process = Process.Start(startInfo) ?? throw new InvalidOperationException();
            string output = process.StandardOutput.ReadToEnd().Trim();
            _ = process.StandardError.ReadToEnd();
            process.WaitForExit(10_000);
            return process.ExitCode == 0 && output.Length != 0 ? output : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static string GetGoPlatform()
    {
        string os = OperatingSystem.IsWindows() ? "windows" : OperatingSystem.IsMacOS() ? "darwin" : "linux";
        string architecture = RuntimeInformation.OSArchitecture switch
        {
            Architecture.X64 => "amd64",
            Architecture.Arm64 => "arm64",
            Architecture.X86 => "386",
            _ => RuntimeInformation.OSArchitecture.ToString().ToLowerInvariant(),
        };
        return $"{os}-{architecture}";
    }

    private static string RunOracle(
        string repositoryRoot,
        string temporaryDirectory,
        IReadOnlyList<string> commands)
    {
        string goExecutable = ResolveGoExecutable();
        ProcessStartInfo startInfo = new()
        {
            FileName = goExecutable,
            WorkingDirectory = temporaryDirectory,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        startInfo.ArgumentList.Add("run");
        startInfo.ArgumentList.Add("-mod=mod");
        startInfo.ArgumentList.Add(".");
        startInfo.Environment["GOTOOLCHAIN"] = Path.IsPathRooted(goExecutable) ? "local" : RequiredGoVersion;
        startInfo.Environment["GOWORK"] = "off";
        startInfo.Environment["GOPROXY"] = "off";
        startInfo.Environment.Remove("GOSUMDB");

        using Process process = new() { StartInfo = startInfo };
        if (!process.Start())
        {
            throw new InvalidOperationException("Unable to start the Go oracle process.");
        }

        Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync();
        Task<string> stderrTask = process.StandardError.ReadToEndAsync();
        try
        {
            foreach (string command in commands)
            {
                process.StandardInput.WriteLine(command);
            }
        }
        catch (IOException)
        {
            // Let the exit-code and stderr diagnostics below report an early oracle failure.
        }
        finally
        {
            try
            {
                process.StandardInput.Close();
            }
            catch (IOException)
            {
            }
        }

        if (!process.WaitForExit(120_000))
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException("The Go writer oracle exceeded 120 seconds.");
        }

        string standardOutput = stdoutTask.GetAwaiter().GetResult();
        string standardError = stderrTask.GetAwaiter().GetResult();
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException(
                $"Go oracle exited with code {process.ExitCode}: {standardError.Trim()}");
        }

        return standardOutput;
    }

    private static void CompareTranscripts(
        IReadOnlyList<string> expectedLines,
        string actualTranscript)
    {
        string normalized = actualTranscript.Replace("\r\n", "\n", StringComparison.Ordinal);
        if (normalized.EndsWith('\n'))
        {
            normalized = normalized[..^1];
        }

        string[] actualLines = normalized.Length == 0
            ? []
            : normalized.Split('\n');
        if (expectedLines.Count != actualLines.Length)
        {
            throw new InvalidOperationException(
                $"Go oracle returned {actualLines.Length} lines for {expectedLines.Count} commands.");
        }

        for (int index = 0; index < expectedLines.Count; index++)
        {
            if (!string.Equals(expectedLines[index], actualLines[index], StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    $"Go differential mismatch at command {index + 1}:\n" +
                    $"  expected: {expectedLines[index]}\n" +
                    $"  actual:   {actualLines[index]}");
            }
        }
    }

    private static void AppendEscapeDifferentials(DifferentialSession session)
    {
        QuoteChar[] quoteChars = [QuoteChar.SingleQuote, QuoteChar.DoubleQuote, QuoteChar.Backtick];
        string[] modes = ["std", "nonascii", "jsx"];
        IReadOnlyList<string> inputs = BuildEscapeInputs();
        foreach (string input in inputs)
        {
            foreach (QuoteChar quoteChar in quoteChars)
            {
                foreach (string mode in modes)
                {
                    session.Escape(mode, quoteChar, input);
                }
            }
        }
    }

    private static IReadOnlyList<string> BuildEscapeInputs()
    {
        List<string> inputs = new();
        HashSet<string> unique = new(StringComparer.Ordinal);
        void Add(string value)
        {
            if (unique.Add(value))
            {
                inputs.Add(value);
            }
        }

        Add(string.Empty);
        Add("abc");
        Add("ab\"c");
        Add("ab\tc");
        Add("ab\nc");
        Add("ab'c");
        Add("ab`c");
        Add("\\${x}");
        Add("a${b}");
        Add("a\r\nb");
        Add("a\rb");
        Add("tab\tvt\vff\fbs\bcr\rcrlf\r\nend");
        Add("line\u2028para\u2029next\u0085");
        Add("ab\u008fc");
        Add("\0");
        Add("\0" + "0");
        Add("\0" + "9");
        Add("\0" + "a");
        Add("\0" + "\u0660");
        Add("\uD7FF\uE000\uFFFD\uFFFF");
        Add(char.ConvertFromUtf32(0x10000));
        Add(char.ConvertFromUtf32(0x1D7D8) + char.ConvertFromUtf32(0x1D7D9));
        Add(char.ConvertFromUtf32(0x1F600));
        Add(char.ConvertFromUtf32(0x10FFFF));

        for (int value = 0; value <= 0xFF; value++)
        {
            Add(new string((char)value, 1));
        }

        Add("\u0100");
        Add("\u07FF");
        Add("\u0800");
        Add("\u200B");
        Add("\u3000");
        Add("\uFEFF");

        string loneHigh = new('\uD800', 1);
        string loneLow = new('\uDC00', 1);
        Add(loneHigh);
        Add(loneLow);
        Add(new string('\uDBFF', 1));
        Add(new string('\uDFFF', 1));
        Add("x" + loneHigh + "y");
        Add(loneHigh + "x" + loneLow);

        string[] alphabet =
        [
            "a", "Z", "0", "9", "\"", "'", "`", "\\", "$", "{", "\0", "\t", "\v",
            "\f", "\b", "\r", "\n", "\r\n", "\u0085", "\u2028", "\u2029", "\u00E9",
            "\u07FF", "\u0800", "\uD7FF", "\uE000", "\uFFFD", "\uFFFF", loneHigh, loneLow,
            char.ConvertFromUtf32(0x1F600), char.ConvertFromUtf32(0x1D7D8),
        ];
        foreach (string first in alphabet)
        {
            foreach (string second in alphabet)
            {
                Add(first + second);
            }
        }

        Random random = new(unchecked((int)0x715A8BFE));
        for (int sample = 0; sample < 320; sample++)
        {
            int length = random.Next(0, 11);
            StringBuilder builder = new();
            for (int index = 0; index < length; index++)
            {
                builder.Append(alphabet[random.Next(alphabet.Length)]);
            }

            Add(builder.ToString());
        }

        return inputs;
    }

    private static void AppendWriterScenarios(DifferentialSession session)
    {
        session.NewWriter("\n", 4);
        session.IncreaseIndent();
        session.Write("const");
        session.WriteSpace(" ");
        session.WriteKeyword("x");
        session.WriteSpace("=");
        session.WriteOperator(" ");
        session.WriteStringLiteral("\"a\"");
        session.WritePunctuation(";");
        session.Snapshot();
        session.WriteLine();
        session.Snapshot();
        session.WriteLine();
        session.Snapshot();
        session.WriteComment("// hi");
        session.Snapshot();
        session.Write(string.Empty);
        session.Snapshot();
        session.RawWrite(string.Empty);
        session.Snapshot();
        session.Write("y");
        session.Snapshot();
        session.Write(" ");
        session.Snapshot();
        session.RawWrite(string.Empty);
        session.Snapshot();
        session.Write("x");
        session.Snapshot();
        session.Clear();
        session.Snapshot();
        session.IncreaseIndent();
        session.Write("\u00E9\u2028" + char.ConvertFromUtf32(0x1F600));
        session.Snapshot();
        session.DecreaseIndent();
        session.DecreaseIndent();
        session.DecreaseIndent();
        session.Snapshot();
        session.Clear();

        session.NewWriter("\r\n", 2);
        session.IncreaseIndent();
        session.RawWrite("a\nb\r\nc\rd\u2028e\u2029f");
        session.Snapshot();
        session.WriteLine();
        session.Snapshot();
        session.RawWrite("Z");
        session.Snapshot();
        session.WriteLineForce(false);
        session.Snapshot();
        session.WriteLineForce(true);
        session.Snapshot();
        session.WriteLine();
        session.Snapshot();
        session.WriteComment("//c");
        session.Snapshot();
        session.Grow(64);
        session.Snapshot();
        session.WriteLine();
        session.Snapshot();

        session.NewWriter(string.Empty, 3);
        session.IncreaseIndent();
        session.Write("a");
        session.WriteLine();
        session.Snapshot();
        session.Write("b");
        session.Snapshot();
        session.WriteLineForce(false);
        session.Snapshot();
        session.WriteLineForce(true);
        session.Snapshot();

        session.NewWriter("\u2028", -2);
        session.IncreaseIndent();
        session.Write("x");
        session.WriteLine();
        session.Snapshot();
        session.Write("y");
        session.Snapshot();

        session.NewWriter("<NL>", 0);
        session.WriteLineForce(true);
        session.Snapshot();
        session.Write("z");
        session.Snapshot();

        session.NewWriter("\n", 0);
        session.WriteComment("//");
        session.Write(string.Empty);
        session.WriteSymbol(string.Empty, null);
        session.WriteSpace(string.Empty);
        session.RawWrite(string.Empty);
        session.Snapshot();
        session.WriteComment(string.Empty);
        session.Snapshot();
        session.WriteKeyword("k");
        session.WriteOperator("+");
        session.WritePunctuation(",");
        session.WriteSpace(" ");
        session.WriteStringLiteral("\"s\"");
        session.WriteParameter("p");
        session.WriteProperty("prop");
        session.WriteSymbol("sym", null);
        session.WriteTrailingSemicolon(";");
        session.WriteLiteral("lit");
        session.Snapshot();

        session.NewWriter("\n", 4);
        session.SingleLine();
        session.Snapshot();
        session.IncreaseIndent();
        session.Write(" \t");
        session.Snapshot();
        session.DecreaseIndent();
        session.WriteLine();
        session.WriteLineForce(false);
        session.Write("A");
        session.WriteKeyword("B");
        session.WriteOperator("C");
        session.WritePunctuation("D");
        session.WriteSpace(" ");
        session.WriteStringLiteral("E");
        session.WriteParameter("F");
        session.WriteProperty("G");
        session.WriteSymbol("H", null);
        session.WriteTrailingSemicolon(";");
        session.WriteLiteral("I");
        session.WriteComment("//c");
        session.WriteLineForce(true);
        session.RawWrite("R");
        session.Grow(8);
        session.Snapshot();
        session.Clear();
        session.Write("\u00E9\u2028" + char.ConvertFromUtf32(0x1F600));
        session.Snapshot();
        session.Write(" ");
        session.Snapshot();
        session.Clear();
        session.Write("\uFFFD");
        session.Snapshot();
        session.Write("\u00A0");
        session.Snapshot();
        session.Write(char.ConvertFromUtf32(0x1F600));
        session.Snapshot();
        session.Write(new string('\uD800', 1));
        session.Snapshot();
        session.ReleaseSingleLine();
        session.SingleLine();
        session.Snapshot();
        session.Write("fresh");
        session.Snapshot();
        session.ReleaseSingleLine();

        session.NewWriter("\r\n", 4);
        session.IncreaseIndent();
        session.Write("abc");
        session.Wrap();
        session.WriteTrailingSemicolon(";");
        session.Snapshot();
        session.WriteTrailingSemicolon("!");
        session.Snapshot();
        session.Write("next");
        session.Snapshot();
        session.WriteTrailingSemicolon(";");
        session.WriteSpace(" ");
        session.Snapshot();
        session.WriteTrailingSemicolon(";");
        session.WriteComment("//c");
        session.Snapshot();
        session.WriteTrailingSemicolon(";");
        session.WriteLine();
        session.Snapshot();
        session.WriteTrailingSemicolon(";");
        session.WriteLine();
        session.Snapshot();
        session.WriteTrailingSemicolon(";");
        session.WriteLineForce(false);
        session.Snapshot();
        session.WriteTrailingSemicolon(";");
        session.IncreaseIndent();
        session.Snapshot();
        session.WriteTrailingSemicolon(";");
        session.DecreaseIndent();
        session.Snapshot();
        session.WriteTrailingSemicolon(";");
        session.RawWrite("raw");
        session.Snapshot();
        session.WriteTrailingSemicolon(";");
        session.WriteLiteral("lit");
        session.Snapshot();
        session.Grow(16);
        session.Snapshot();
        session.WriteTrailingSemicolon(";");
        session.Clear();
        session.Snapshot();
        session.Write("clean");
        session.Snapshot();

        session.NewWriter("\n", 0);
        session.Wrap();
        session.Wrap();
        session.WriteTrailingSemicolon(";");
        session.Write("x");
        session.Snapshot();
        session.WriteTrailingSemicolon(";");
        session.WriteTrailingSemicolon(";");
        session.Write("y");
        session.Snapshot();
        session.Clear();

        session.AppendRandomScenarios(20, 30, unchecked((int)0x51A7E4E1));
    }

    private static void AppendRandomWriterScenarios(
        DifferentialSession session,
        int scenarioCount,
        int operationCount,
        int seed)
    {
        session.AppendRandomScenarios(scenarioCount, operationCount, seed);
    }

    private static void VerifyPoolExclusion()
    {
        const int WorkerCount = 8;
        const int Iterations = 100;
        Parallel.For(0, WorkerCount, worker =>
        {
            for (int iteration = 0; iteration < Iterations; iteration++)
            {
                (EmitTextWriter writer, Action release) =
                    SingleLineStringWriter.GetSingleLineStringWriter();
                try
                {
                    if (writer.ToString() != string.Empty || writer.GetTextPos() != 0)
                    {
                        throw new InvalidOperationException("Pooled single-line writer was not cleared.");
                    }

                    string expected = $"{worker}:{iteration}";
                    writer.Write(expected);
                    if (writer.ToString() != expected)
                    {
                        throw new InvalidOperationException("Pooled single-line writer was shared concurrently.");
                    }
                }
                finally
                {
                    release();
                }
            }
        });
    }
}

internal sealed class DifferentialSession
{
    private static readonly string[] RandomNewLines =
    [
        "\n", "\r\n", "\r", "\u2028", "\u2029", "", "<NL>", "\u0085",
    ];

    private static readonly string[] RandomAlphabet =
    [
        "a", "Z", "0", "9", " ", "\t", "\n", "\r", "\r\n", "\u0085", "\u00A0",
        "\u2028", "\u2029", "\u200B", "\uFEFF", "\u00E9", "\u0800", "\uFFFD",
        char.ConvertFromUtf32(0x1F600), new string('\uD800', 1), new string('\uDC00', 1),
    ];

    private EmitTextWriter? _writer;
    private Action? _release;

    internal List<string> WireLines { get; } = new();

    internal List<string> ExpectedLines { get; } = new();

    internal int EscapeCases { get; private set; }

    internal int SnapshotCount { get; private set; }

    private void Add(string wire, string expected)
    {
        WireLines.Add(wire);
        ExpectedLines.Add(expected);
    }

    internal void AppendMeta()
    {
        Add("meta", $"M|{WriterImpl.GetDefaultIndentSize()}");
    }

    internal void NewWriter(string newLine, int indentSize)
    {
        _writer = WriterImpl.NewTextWriter(newLine, indentSize);
        Add($"nw {WireHex(newLine)} {indentSize.ToString(CultureInfo.InvariantCulture)}", "OK");
    }

    internal void SingleLine()
    {
        (_writer, _release) = SingleLineStringWriter.GetSingleLineStringWriter();
        Add("sl", "OK");
    }

    internal void ReleaseSingleLine()
    {
        if (_release is null)
        {
            throw new InvalidOperationException("No single-line writer release callback is active.");
        }

        _release();
        _release = null;
        Add("rel", "OK");
    }

    internal void Wrap()
    {
        _writer = TrailingSemicolonDeferringWriter.GetTrailingSemicolonDeferringWriter(RequireWriter());
        Add("wrap", "OK");
    }

    internal void Grow(int count)
    {
        bool grew = RequireWriter() is WriterImpl concrete;
        if (grew)
        {
            ((WriterImpl)_writer!).Grow(count);
        }

        Add(
            $"grow {count.ToString(CultureInfo.InvariantCulture)}",
            $"G|{BoolBit(grew)}");
    }

    internal void IncreaseIndent()
    {
        RequireWriter().IncreaseIndent();
        Add("inc", "OK");
    }

    internal void DecreaseIndent()
    {
        RequireWriter().DecreaseIndent();
        Add("dec", "OK");
    }

    internal void Clear()
    {
        RequireWriter().Clear();
        Add("clear", "OK");
    }

    internal void Write(string value)
    {
        RequireWriter().Write(value);
        Add($"wr {WireHex(value)}", "OK");
    }

    internal void RawWrite(string value)
    {
        RequireWriter().RawWrite(value);
        Add($"raw {WireHex(value)}", "OK");
    }

    internal void WriteComment(string value)
    {
        RequireWriter().WriteComment(value);
        Add($"wc {WireHex(value)}", "OK");
    }

    internal void WriteKeyword(string value)
    {
        RequireWriter().WriteKeyword(value);
        Add($"wk {WireHex(value)}", "OK");
    }

    internal void WriteOperator(string value)
    {
        RequireWriter().WriteOperator(value);
        Add($"wo {WireHex(value)}", "OK");
    }

    internal void WritePunctuation(string value)
    {
        RequireWriter().WritePunctuation(value);
        Add($"wp {WireHex(value)}", "OK");
    }

    internal void WriteSpace(string value)
    {
        RequireWriter().WriteSpace(value);
        Add($"ws {WireHex(value)}", "OK");
    }

    internal void WriteStringLiteral(string value)
    {
        RequireWriter().WriteStringLiteral(value);
        Add($"wsl {WireHex(value)}", "OK");
    }

    internal void WriteParameter(string value)
    {
        RequireWriter().WriteParameter(value);
        Add($"wpa {WireHex(value)}", "OK");
    }

    internal void WriteProperty(string value)
    {
        RequireWriter().WriteProperty(value);
        Add($"wpr {WireHex(value)}", "OK");
    }

    internal void WriteSymbol(string value, object? symbol)
    {
        _ = symbol;
        RequireWriter().WriteSymbol(value, null);
        Add($"wsy {WireHex(value)}", "OK");
    }

    internal void WriteTrailingSemicolon(string value)
    {
        RequireWriter().WriteTrailingSemicolon(value);
        Add($"wts {WireHex(value)}", "OK");
    }

    internal void WriteLiteral(string value)
    {
        RequireWriter().WriteLiteral(value);
        Add($"wlit {WireHex(value)}", "OK");
    }

    internal void WriteLine()
    {
        RequireWriter().WriteLine();
        Add("line", "OK");
    }

    internal void WriteLineForce(bool force)
    {
        RequireWriter().WriteLineForce(force);
        Add($"force {BoolBit(force)}", "OK");
    }

    internal void Snapshot()
    {
        EmitTextWriter writer = RequireWriter();
        SnapshotCount++;
        Add(
            "snap",
            $"S|{HexUTF16(writer.ToString() ?? string.Empty)}|" +
            $"{writer.GetTextPos().ToString(CultureInfo.InvariantCulture)}|" +
            $"{writer.GetLine().ToString(CultureInfo.InvariantCulture)}|" +
            $"{writer.GetColumn().Value.ToString(CultureInfo.InvariantCulture)}|" +
            $"{writer.GetIndent().ToString(CultureInfo.InvariantCulture)}|" +
            $"{BoolBit(writer.IsAtStartOfLine())}|" +
            $"{BoolBit(writer.HasTrailingComment())}|" +
            $"{BoolBit(writer.HasTrailingWhitespace())}");
    }

    internal void Escape(string mode, QuoteChar quoteChar, string input)
    {
        string result = mode switch
        {
            "std" => EscapeUtilities.EscapeString(input, quoteChar),
            "nonascii" => EscapeUtilities.EscapeNonAsciiString(input, quoteChar),
            "jsx" => EscapeUtilities.EscapeJsxAttributeString(input, quoteChar),
            _ => throw new InvalidOperationException("Unknown escape mode."),
        };
        EscapeCases++;
        Add(
            $"esc {mode} {((int)quoteChar).ToString(CultureInfo.InvariantCulture)} {WireHex(input)}",
            $"E|{HexUTF16(result)}");
    }

    internal void AppendRandomScenarios(int scenarioCount, int operationCount, int seed)
    {
        Random random = new(seed);
        for (int scenario = 0; scenario < scenarioCount; scenario++)
        {
            bool singleLine = random.Next(6) == 0;
            if (singleLine)
            {
                SingleLine();
            }
            else
            {
                NewWriter(
                    RandomNewLines[random.Next(RandomNewLines.Length)],
                    random.Next(-4, 13));
                int wrapperDepth = random.Next(0, 3);
                for (int depth = 0; depth < wrapperDepth; depth++)
                {
                    Wrap();
                }
            }

            int indentLevel = 0;
            for (int operation = 0; operation < operationCount; operation++)
            {
                string value = RandomString(random);
                switch (random.Next(25))
                {
                    case 0:
                        Write(value);
                        break;
                    case 1:
                        RawWrite(value);
                        break;
                    case 2:
                        WriteComment(value);
                        break;
                    case 3:
                        WriteKeyword(value);
                        break;
                    case 4:
                        WriteOperator(value);
                        break;
                    case 5:
                        WritePunctuation(value);
                        break;
                    case 6:
                        WriteSpace(value);
                        break;
                    case 7:
                        WriteStringLiteral(value);
                        break;
                    case 8:
                        WriteParameter(value);
                        break;
                    case 9:
                        WriteProperty(value);
                        break;
                    case 10:
                        WriteSymbol(value, null);
                        break;
                    case 11:
                        WriteTrailingSemicolon(value);
                        break;
                    case 12:
                        WriteLiteral(value);
                        break;
                    case 13:
                        WriteLine();
                        break;
                    case 14:
                        WriteLineForce(random.Next(2) == 0);
                        break;
                    case 15:
                        IncreaseIndent();
                        indentLevel++;
                        break;
                    case 16:
                        if (indentLevel > 0)
                        {
                            DecreaseIndent();
                            indentLevel--;
                        }
                        else
                        {
                            Snapshot();
                        }
                        break;
                    case 17:
                        if (random.Next(6) == 0)
                        {
                            Clear();
                            indentLevel = 0;
                        }
                        else
                        {
                            Snapshot();
                        }
                        break;
                    case 18:
                        if (!singleLine && random.Next(5) == 0)
                        {
                            Wrap();
                        }
                        else
                        {
                            Snapshot();
                        }
                        break;
                    case 19:
                        Grow(random.Next(0, 65));
                        break;
                    default:
                        Snapshot();
                        break;
                }
            }

            Snapshot();
            if (singleLine)
            {
                ReleaseSingleLine();
            }
        }
    }

    private EmitTextWriter RequireWriter()
    {
        return _writer ?? throw new InvalidOperationException("No writer is active.");
    }

    private static string RandomString(Random random)
    {
        int length = random.Next(0, 9);
        StringBuilder builder = new();
        for (int index = 0; index < length; index++)
        {
            builder.Append(RandomAlphabet[random.Next(RandomAlphabet.Length)]);
        }

        return builder.ToString();
    }

    private static string BoolBit(bool value) => value ? "1" : "0";

    private static string WireHex(string value) => value.Length == 0 ? "-" : HexWTF8(value);

    private static string HexWTF8(string value)
    {
        return Convert.ToHexString(EncodeJSStringBytes(value)).ToLowerInvariant();
    }

    private static string HexUTF16(string value)
    {
        return Convert.ToHexString(EncodeUTF16Bytes(value)).ToLowerInvariant();
    }

    private static byte[] EncodeUTF16Bytes(string value)
    {
        byte[] bytes = new byte[value.Length * 2];
        for (int index = 0; index < value.Length; index++)
        {
            ushort unit = value[index];
            bytes[index * 2] = (byte)(unit >> 8);
            bytes[(index * 2) + 1] = (byte)unit;
        }

        return bytes;
    }

    private static byte[] EncodeJSStringBytes(string value)
    {
        List<byte> bytes = new(value.Length + 4);
        for (int index = 0; index < value.Length;)
        {
            int ch = JsStringEncoding.DecodeRune(value, index, out int charCount, out _);
            if (ch <= 0x7F)
            {
                bytes.Add((byte)ch);
            }
            else if (ch <= 0x7FF)
            {
                bytes.Add((byte)(0xC0 | (ch >> 6)));
                bytes.Add((byte)(0x80 | (ch & 0x3F)));
            }
            else if (ch <= 0xFFFF)
            {
                bytes.Add((byte)(0xE0 | (ch >> 12)));
                bytes.Add((byte)(0x80 | ((ch >> 6) & 0x3F)));
                bytes.Add((byte)(0x80 | (ch & 0x3F)));
            }
            else
            {
                bytes.Add((byte)(0xF0 | (ch >> 18)));
                bytes.Add((byte)(0x80 | ((ch >> 12) & 0x3F)));
                bytes.Add((byte)(0x80 | ((ch >> 6) & 0x3F)));
                bytes.Add((byte)(0x80 | (ch & 0x3F)));
            }

            index += charCount;
        }

        return bytes.ToArray();
    }
}
