// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/printer/{utilities.go,printer.go,emitcontext.go}.
// Apache-2.0 modifications: offline differential verifier for TypeScriptCS literal text generation.

using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.Printer.Literals;
using TypeScriptCS.Printer.Writer;
using TypeScriptCS.TsPath;
using ParserClass = TypeScriptCS.Parser.Parser;
using WriterImpl = TypeScriptCS.Printer.Writer.TextWriter;

namespace PrintLiteralsVerifier;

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
            AppendParsedDifferentials(session);
            AppendSyntheticDifferentials(session);
            AppendUnsupportedNodeDifferential(session);

            string actualTranscript = RunOracle(repositoryRoot, temporaryDirectory, session.WireLines);
            CompareTranscripts(session.ExpectedLines, actualTranscript);

            Console.WriteLine(
                $"PASS {session.WireLines.Count} Go oracle commands; " +
                $"{session.ParsedCases} parsed literal nodes; " +
                $"{session.SyntheticCases} synthetic cases; " +
                $"{session.TextCases} text resolutions; " +
                $"{session.EmitCases} writer emits");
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

    private static void AppendParsedDifferentials(DifferentialSession session)
    {
        int[] selectedFlags = [0, 1, 2, 3, 4, 5, 8, 9, 12, 13, 15];
        int[] targetValues = [0, 1, 7, 8, 99, 100];
        int[] emitTargets = [0, 7, 8, 99];

        foreach (ParsedCase literalCase in BuildParsedCases())
        {
            session.NoteParsedCase();
            for (int flags = 0; flags < 16; flags++)
            {
                session.AddParsedCan(literalCase, flags, 0);
                session.AddParsedText(literalCase, flags, 0, 0);
                session.AddParsedText(literalCase, flags, 0, 1);
            }

            foreach (int mutation in new[] { 1, 2 })
            {
                foreach (int flags in selectedFlags)
                {
                    session.AddParsedCan(literalCase, flags, mutation);
                    session.AddParsedText(literalCase, flags, mutation, 0);
                }
            }

            foreach (int flags in new[] { 0, 1, 2, 3 })
            {
                session.AddParsedCan(literalCase, flags, 3);
                session.AddParsedText(literalCase, flags, 3, 0);
                if (literalCase.Kind == Kind.StringLiteral)
                {
                    session.AddParsedCan(literalCase, flags, 4);
                    session.AddParsedText(literalCase, flags, 4, 0);
                }
            }

            foreach (int mutation in new[] { 5, 6 })
            {
                foreach (int flags in new[] { 0, 1, 2, 4, 8, 12, 15 })
                {
                    session.AddParsedCan(literalCase, flags, mutation);
                    session.AddParsedText(literalCase, flags, mutation, 0);
                }
            }

            foreach (int target in targetValues)
            {
                session.AddParsedNode(literalCase, 0, target, false, 0);
                session.AddParsedNode(literalCase, 0, target, true, 0);
            }

            foreach (int target in emitTargets)
            {
                foreach (bool neverAscii in new[] { false, true })
                {
                    foreach (bool terminate in new[] { false, true })
                    {
                        foreach (bool noAscii in new[] { false, true })
                        {
                            session.AddParsedEmit(literalCase, target, neverAscii, terminate, noAscii, 0);
                        }
                    }
                }
            }
        }
    }

    private static IReadOnlyList<ParsedCase> BuildParsedCases()
    {
        return
        [
            new("\"test\";", Kind.StringLiteral),
            new("'test';", Kind.StringLiteral),
            new("\"a\\n\\t\\\"b\";", Kind.StringLiteral),
            new("'\\u00e9\\u{1F600}';", Kind.StringLiteral),
            new("\"\u00E9\U0001F600\";", Kind.StringLiteral),
            new("\"\\uD800\";", Kind.StringLiteral),
            new("\"\\uD83D\\uDE00\";", Kind.StringLiteral),
            new("\"unterminated", Kind.StringLiteral),
            new("'unterminated", Kind.StringLiteral),
            new("/*lead*/ /*\u00E9\U0001F600*/ 'caf\u00E9';\n", Kind.StringLiteral),
            new("type T = \"  * abc\";", Kind.StringLiteral),
            new("0;", Kind.NumericLiteral),
            new("10_000;", Kind.NumericLiteral),
            new("0x1_F;", Kind.NumericLiteral),
            new("0b1010_0101;", Kind.NumericLiteral),
            new("0o7_7;", Kind.NumericLiteral),
            new("1.2_3e+4_5;", Kind.NumericLiteral),
            new("08;", Kind.NumericLiteral),
            new("0_1;", Kind.NumericLiteral),
            new("0b102;", Kind.NumericLiteral),
            new("0n;", Kind.BigIntLiteral),
            new("10_000n;", Kind.BigIntLiteral),
            new("0x1_fn;", Kind.BigIntLiteral),
            new("/a/;", Kind.RegularExpressionLiteral),
            new("/a/g;", Kind.RegularExpressionLiteral),
            new("/a[\\/]b/gi;", Kind.RegularExpressionLiteral),
            new("/unterminated", Kind.RegularExpressionLiteral),
            new("/unterminated\\", Kind.RegularExpressionLiteral),
            new("``;", Kind.NoSubstitutionTemplateLiteral),
            new("`plain`;", Kind.NoSubstitutionTemplateLiteral),
            new("`a\\nb`;", Kind.NoSubstitutionTemplateLiteral),
            new("`a\r\nb`;", Kind.NoSubstitutionTemplateLiteral),
            new("`unterminated", Kind.NoSubstitutionTemplateLiteral),
            new("`${x}`;", Kind.TemplateHead),
            new("`${x}`;", Kind.TemplateTail),
            new("`head${x}mid${y}tail`;", Kind.TemplateHead),
            new("`head${x}mid${y}tail`;", Kind.TemplateMiddle),
            new("`head${x}mid${y}tail`;", Kind.TemplateTail),
            new("`a\\`b${x}c\\${d}e`;", Kind.TemplateHead),
            new("`a\\`b${x}c\\${d}e`;", Kind.TemplateTail),
            new("`unterminated${x}middle${y}tail", Kind.TemplateHead),
            new("`unterminated${x}middle${y}tail", Kind.TemplateMiddle),
            new("`unterminated${x}middle${y}tail", Kind.TemplateTail),
        ];
    }

    private static void AppendSyntheticDifferentials(DifferentialSession session)
    {
        int[] selectedFlags = [0, 1, 2, 3, 4, 5, 8, 9, 12, 13, 15];
        int[] nodeTargets = [0, 7, 8, 99];
        int[] emitTargets = [0, 8];

        foreach (SyntheticCase syntheticCase in BuildDefaultSyntheticCases())
        {
            session.NoteSyntheticCase();
            for (int flags = 0; flags < 16; flags++)
            {
                session.AddSynthetic("synth", syntheticCase, flags, 0, false, false, false);
                session.AddSynthetic("stext", syntheticCase, flags, 0, false, false, false);
            }

            foreach (int flags in selectedFlags)
            {
                session.AddSynthetic("stext", syntheticCase.WithSourceMode(1), flags, 0, false, false, false);
            }

            foreach (int target in nodeTargets)
            {
                session.AddSynthetic("snode", syntheticCase, 0, target, false, false, false);
                session.AddSynthetic("snode", syntheticCase, 0, target, false, false, true);
            }

            foreach (int target in emitTargets)
            {
                foreach (bool neverAscii in new[] { false, true })
                {
                    foreach (bool terminate in new[] { false, true })
                    {
                        foreach (bool noAscii in new[] { false, true })
                        {
                            session.AddSynthetic("semit", syntheticCase, 0, target, neverAscii, terminate, noAscii);
                        }
                    }
                }
            }
        }

        foreach (SyntheticCase sourceCase in BuildSourceBackedSyntheticCases())
        {
            session.NoteSyntheticCase();
            for (int flags = 0; flags < 16; flags++)
            {
                session.AddSynthetic("synth", sourceCase, flags, 0, false, false, false);
                session.AddSynthetic("stext", sourceCase, flags, 0, false, false, false);
            }

            foreach (int target in new[] { 0, 7, 8, 99 })
            {
                session.AddSynthetic("snode", sourceCase, 0, target, false, false, false);
                session.AddSynthetic("snode", sourceCase, 0, target, false, false, true);
            }

            foreach (int target in emitTargets)
            {
                foreach (bool neverAscii in new[] { false, true })
                {
                    foreach (bool terminate in new[] { false, true })
                    {
                        foreach (bool noAscii in new[] { false, true })
                        {
                            session.AddSynthetic("semit", sourceCase, 0, target, neverAscii, terminate, noAscii);
                        }
                    }
                }
            }
        }
    }

    private static IReadOnlyList<SyntheticCase> BuildDefaultSyntheticCases()
    {
        string controlText = "a\"'`\\\t\n\r\v\f\b\0" + "0";
        string unicodeText = "\u00E9\U0001F600\u2028\u2029\u0085";
        string loneSurrogate = new string('\uD800', 1) + "x" + new string('\uDC00', 1);
        return
        [
            new(Kind.StringLiteral, "", ""),
            new(Kind.StringLiteral, "abc", ""),
            new(Kind.StringLiteral, controlText, ""),
            new(Kind.StringLiteral, unicodeText, ""),
            new(Kind.StringLiteral, loneSurrogate, ""),
            new(Kind.StringLiteral, "${x}`", ""),
            new(Kind.StringLiteral, "unterminated", "", tokenFlags: TokenFlags.Unterminated),
            new(Kind.StringLiteral, "single", "", tokenFlags: TokenFlags.SingleQuote),
            new(Kind.StringLiteral, "both", "", tokenFlags: TokenFlags.SingleQuote | TokenFlags.Unterminated),
            new(Kind.NumericLiteral, "123", ""),
            new(Kind.NumericLiteral, "10000", "", tokenFlags: TokenFlags.ContainsSeparator),
            new(Kind.NumericLiteral, "0x1f", "", tokenFlags: TokenFlags.HexSpecifier | TokenFlags.ContainsSeparator),
            new(Kind.NumericLiteral, "0777", "", tokenFlags: TokenFlags.Octal),
            new(Kind.NumericLiteral, "0888", "", tokenFlags: TokenFlags.ContainsLeadingZero),
            new(Kind.NumericLiteral, "1e+5", "", tokenFlags: TokenFlags.Scientific),
            new(Kind.BigIntLiteral, "100n", ""),
            new(Kind.BigIntLiteral, "10000n", "", tokenFlags: TokenFlags.ContainsSeparator),
            new(Kind.RegularExpressionLiteral, "/a/g", ""),
            new(Kind.RegularExpressionLiteral, "abc", ""),
            new(Kind.RegularExpressionLiteral, "/abc/", "", tokenFlags: TokenFlags.Unterminated),
            new(Kind.RegularExpressionLiteral, "/abc\\", "", tokenFlags: TokenFlags.Unterminated),
            new(Kind.NoSubstitutionTemplateLiteral, "", ""),
            new(Kind.NoSubstitutionTemplateLiteral, "abc", ""),
            new(Kind.NoSubstitutionTemplateLiteral, "a\nb", ""),
            new(Kind.NoSubstitutionTemplateLiteral, "a\r\nb", ""),
            new(Kind.NoSubstitutionTemplateLiteral, "a\nb", "a\\nb"),
            new(Kind.NoSubstitutionTemplateLiteral, "other", "raw"),
            new(Kind.NoSubstitutionTemplateLiteral, "unterminated", "", templateFlags: TokenFlags.Unterminated),
            new(Kind.NoSubstitutionTemplateLiteral, loneSurrogate, ""),
            new(Kind.TemplateHead, "", ""),
            new(Kind.TemplateHead, "a\n${x}", ""),
            new(Kind.TemplateHead, "a\nb", "a\\nb"),
            new(Kind.TemplateHead, "tail", "", templateFlags: TokenFlags.Unterminated),
            new(Kind.TemplateHead, "", "raw"),
            new(Kind.TemplateHead, loneSurrogate, ""),
            new(Kind.TemplateMiddle, "", ""),
            new(Kind.TemplateMiddle, "a\r\nb", ""),
            new(Kind.TemplateMiddle, "mid", "r\\nm"),
            new(Kind.TemplateMiddle, "tail", "", templateFlags: TokenFlags.Unterminated),
            new(Kind.TemplateTail, "", ""),
            new(Kind.TemplateTail, "a\nb", ""),
            new(Kind.TemplateTail, "${", "r\\n"),
            new(Kind.TemplateTail, "tail", "", templateFlags: TokenFlags.Unterminated),
        ];
    }

    private static IReadOnlyList<SyntheticCase> BuildSourceBackedSyntheticCases()
    {
        const string quotedSource = "/*\u00E9\U0001F600*/ 'caf\u00E9' + \"x\";\n";
        int quotedStart = ByteIndexOf(quotedSource, "'caf\u00E9'");
        int quotedEnd = quotedStart + WTF8ByteLength("'caf\u00E9'");

        const string reparserSource = "  /*\u00E9\U0001F600*/ abc + 1;";
        int abcStart = ByteIndexOf(reparserSource, "abc");
        int abcEnd = abcStart + WTF8ByteLength("abc");

        const string missingSource = "/*x*/ abc";
        int missingStart = ByteIndexOf(missingSource, "abc");

        const string numericSource = "  /*x*/ 10_000;";
        int numericStart = ByteIndexOf(numericSource, "10_000");
        int numericEnd = numericStart + WTF8ByteLength("10_000");

        const string bigintSource = "10_000n;";
        int bigintStart = ByteIndexOf(bigintSource, "10_000n");
        int bigintEnd = bigintStart + WTF8ByteLength("10_000n");

        const string templateSource = "  `raw${x}`;";
        int templateStart = ByteIndexOf(templateSource, "`raw${");
        int templateEnd = templateStart + WTF8ByteLength("`raw${");

        string surrogateSource = "abc\uD800def";
        int surrogateEnd = WTF8ByteLength(surrogateSource);

        const string jsdocSource = "type T = \"  * abc\";";
        int jsdocStart = ByteIndexOf(jsdocSource, "  * abc");
        int jsdocEnd = jsdocStart + WTF8ByteLength("  * abc");

        return
        [
            new(
                Kind.StringLiteral,
                "caf\u00E9",
                "",
                tokenFlags: TokenFlags.SingleQuote,
                locPos: quotedStart,
                locEnd: quotedEnd,
                sourceMode: 1,
                source: quotedSource),
            new(
                Kind.StringLiteral,
                "caf\u00E9",
                "",
                tokenFlags: TokenFlags.SingleQuote,
                nodeFlags: NodeFlags.Synthesized,
                locPos: quotedStart,
                locEnd: quotedEnd,
                sourceMode: 1,
                source: quotedSource),
            new(
                Kind.StringLiteral,
                "caf\u00E9",
                "",
                tokenFlags: TokenFlags.SingleQuote,
                locPos: quotedStart,
                locEnd: quotedEnd,
                sourceMode: 2,
                source: quotedSource),
            new(
                Kind.StringLiteral,
                "abc",
                "",
                nodeFlags: NodeFlags.ReparserTransformedLiteral,
                locPos: abcStart,
                locEnd: abcEnd,
                sourceMode: 1,
                source: reparserSource),
            new(
                Kind.StringLiteral,
                "missing",
                "",
                locPos: missingStart,
                locEnd: missingStart,
                sourceMode: 1,
                source: missingSource),
            new(
                Kind.StringLiteral,
                "partial",
                "",
                locPos: missingStart,
                locEnd: -1,
                sourceMode: 1,
                source: missingSource),
            new(
                Kind.NumericLiteral,
                "10000",
                "",
                tokenFlags: TokenFlags.ContainsSeparator,
                locPos: numericStart,
                locEnd: numericEnd,
                sourceMode: 1,
                source: numericSource),
            new(
                Kind.BigIntLiteral,
                "10000n",
                "",
                tokenFlags: TokenFlags.ContainsSeparator,
                locPos: bigintStart,
                locEnd: bigintEnd,
                sourceMode: 1,
                source: bigintSource),
            new(
                Kind.TemplateHead,
                "raw",
                "raw",
                locPos: templateStart,
                locEnd: templateEnd,
                sourceMode: 1,
                source: templateSource),
            new(
                Kind.StringLiteral,
                "fallback",
                "",
                locPos: 0,
                locEnd: surrogateEnd,
                sourceMode: 1,
                source: surrogateSource),
            new(
                Kind.StringLiteral,
                "ignored",
                "",
                nodeFlags: NodeFlags.JSDoc | NodeFlags.Reparsed,
                locPos: jsdocStart,
                locEnd: jsdocEnd,
                sourceMode: 3,
                source: jsdocSource),
        ];
    }

    private static void AppendUnsupportedNodeDifferential(DifferentialSession session)
    {
        session.AddUnsupportedText();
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

        throw new ArgumentException("Usage: PrintLiteralsVerifier [--upstream <tsc-root-or-internal>]");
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
                    Directory.Exists(Path.Combine(directory.FullName, "eng", "verify", "printliterals")))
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
            "Upstream printer literal sources were not found. " +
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
        string tscRoot = Path.GetFullPath(Path.Combine(internalDirectory, ".."));
        return File.Exists(Path.Combine(tscRoot, "go.mod")) &&
               File.Exists(Path.Combine(tscRoot, "go.sum")) &&
               File.Exists(Path.Combine(internalDirectory, "printer", "utilities.go")) &&
               File.Exists(Path.Combine(internalDirectory, "printer", "printer.go")) &&
               File.Exists(Path.Combine(internalDirectory, "printer", "emitcontext.go")) &&
               File.Exists(Path.Combine(internalDirectory, "printer", "emitflags.go")) &&
               File.Exists(Path.Combine(internalDirectory, "parser", "parser.go")) &&
               File.Exists(Path.Combine(internalDirectory, "scanner", "utilities.go"));
    }

    private static string PrepareOracleModule(string repositoryRoot, string internalRoot)
    {
        string temporaryDirectory = Path.Combine(
            repositoryRoot,
            ".scratch",
            "verify",
            "printliterals-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
        string printerDirectory = Path.Combine(temporaryDirectory, "printer");
        Directory.CreateDirectory(printerDirectory);

        try
        {
            string tscRoot = Path.GetFullPath(Path.Combine(internalRoot, ".."));
            string normalizedRoot = tscRoot.Replace('\\', '/');
            string goMod =
                "module github.com/microsoft/TypeScript/tsc/printliteralsoracle\n\n" +
                "go 1.27\n\n" +
                "require github.com/microsoft/TypeScript/tsc v0.0.0\n\n" +
                "replace github.com/microsoft/TypeScript/tsc => " + JsonSerializer.Serialize(normalizedRoot) + "\n";
            File.WriteAllText(Path.Combine(temporaryDirectory, "go.mod"), goMod, new UTF8Encoding(false));
            File.Copy(Path.Combine(tscRoot, "go.sum"), Path.Combine(temporaryDirectory, "go.sum"));

            string escapeAndLiteralSource = ExtractLiteralUtilities(
                Path.Combine(internalRoot, "printer", "utilities.go"));
            File.WriteAllText(
                Path.Combine(printerDirectory, "literal_utilities.go"),
                escapeAndLiteralSource,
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

    private static string ExtractLiteralUtilities(string utilitiesPath)
    {
        string source = File.ReadAllText(utilitiesPath);
        const string startMarker = "type getLiteralTextFlags int";
        const string endMarker = "\nfunc isNotPrologueDirective(";
        int start = source.IndexOf(startMarker, StringComparison.Ordinal);
        int end = source.IndexOf(endMarker, StringComparison.Ordinal);
        if (start < 0 || end <= start)
        {
            throw new InvalidOperationException(
                "The locked upstream utilities.go no longer contains the expected escape/literal markers.");
        }

        string body = source[start..end].TrimEnd() + "\n";
        return
            "// Extracted unchanged at verification time from upstream printer/utilities.go.\n" +
            "package printer\n\n" +
            "import (\n" +
            "\t\"strconv\"\n" +
            "\t\"strings\"\n" +
            "\t\"unicode/utf8\"\n\n" +
            "\t\"github.com/microsoft/TypeScript/tsc/internal/ast\"\n" +
            "\t\"github.com/microsoft/TypeScript/tsc/internal/scanner\"\n" +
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
            string cachedToolchain = Path.Combine(
                moduleCache,
                "golang.org",
                $"toolchain@v0.0.1-{RequiredGoVersion}.{GetGoPlatform()}",
                "bin",
                OperatingSystem.IsWindows() ? "go.exe" : "go");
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

        if (!process.WaitForExit(180_000))
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException("The Go literal oracle exceeded 180 seconds.");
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

    private static void CompareTranscripts(IReadOnlyList<string> expectedLines, string actualTranscript)
    {
        string normalized = actualTranscript.Replace("\r\n", "\n", StringComparison.Ordinal);
        if (normalized.EndsWith('\n'))
        {
            normalized = normalized[..^1];
        }

        string[] actualLines = normalized.Length == 0 ? [] : normalized.Split('\n');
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

    private static int ByteIndexOf(string source, string needle)
    {
        byte[] sourceBytes = EncodeJSStringBytes(source);
        byte[] needleBytes = EncodeJSStringBytes(needle);
        for (int index = 0; index <= sourceBytes.Length - needleBytes.Length; index++)
        {
            if (sourceBytes.AsSpan(index, needleBytes.Length).SequenceEqual(needleBytes))
            {
                return index;
            }
        }

        throw new InvalidOperationException($"Substring '{needle}' was not found in source.");
    }

    private static int WTF8ByteLength(string value) => EncodeJSStringBytes(value).Length;

    internal static byte[] EncodeJSStringBytes(string value)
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

    internal static string HexUTF16(string value)
    {
        byte[] bytes = new byte[value.Length * 2];
        for (int index = 0; index < value.Length; index++)
        {
            ushort unit = value[index];
            bytes[index * 2] = (byte)(unit >> 8);
            bytes[(index * 2) + 1] = (byte)unit;
        }

        return Convert.ToHexString(bytes).ToLowerInvariant();
    }

    internal static string WireHex(string value)
    {
        return value.Length == 0
            ? "-"
            : Convert.ToHexString(EncodeJSStringBytes(value)).ToLowerInvariant();
    }

    internal static string BoolBit(bool value) => value ? "1" : "0";
}

internal sealed record ParsedCase(string Source, Kind Kind, int Ordinal = 0);

internal sealed record SyntheticCase
{
    internal SyntheticCase(
        Kind kind,
        string text,
        string rawText,
        TokenFlags tokenFlags = TokenFlags.None,
        TokenFlags templateFlags = TokenFlags.None,
        NodeFlags nodeFlags = NodeFlags.None,
        int locPos = -1,
        int locEnd = -1,
        int sourceMode = 0,
        string source = "")
    {
        Kind = kind;
        Text = text;
        RawText = rawText;
        TokenFlags = tokenFlags;
        TemplateFlags = templateFlags;
        NodeFlags = nodeFlags;
        LocPos = locPos;
        LocEnd = locEnd;
        SourceMode = sourceMode;
        Source = source;
    }

    internal Kind Kind { get; init; }

    internal string Text { get; init; }

    internal string RawText { get; init; }

    internal TokenFlags TokenFlags { get; init; }

    internal TokenFlags TemplateFlags { get; init; }

    internal NodeFlags NodeFlags { get; init; }

    internal int LocPos { get; init; }

    internal int LocEnd { get; init; }

    internal int SourceMode { get; init; }

    internal string Source { get; init; }

    internal SyntheticCase WithSourceMode(int sourceMode) => this with { SourceMode = sourceMode };
}

internal sealed class DifferentialSession
{
    private readonly NodeFactory _factory = new();

    internal List<string> WireLines { get; } = new();

    internal List<string> ExpectedLines { get; } = new();

    internal int ParsedCases { get; private set; }

    internal int SyntheticCases { get; private set; }

    internal int TextCases { get; private set; }

    internal int EmitCases { get; private set; }

    internal void NoteParsedCase() => ParsedCases++;

    internal void NoteSyntheticCase() => SyntheticCases++;

    private void Add(string wire, string expected)
    {
        WireLines.Add(wire);
        ExpectedLines.Add(expected);
    }

    internal void AddParsedCan(ParsedCase literalCase, int flags, int mutation)
    {
        Node node = SelectParsedNode(literalCase, mutation);
        bool result = LiteralText.CanUseOriginalText(node, (GetLiteralTextFlags)flags);
        TextCases++;
        Add(
            FormattableString.Invariant(
                $"can {flags} {Program.WireHex(literalCase.Source)} {(int)literalCase.Kind} {literalCase.Ordinal} {mutation}"),
            $"B|{Program.BoolBit(result)}");
    }

    internal void AddParsedText(ParsedCase literalCase, int flags, int mutation, int sourceMode)
    {
        SourceFile sourceFile = ParseSource(literalCase.Source);
        Node node = SelectParsedNode(sourceFile, literalCase.Kind, literalCase.Ordinal, mutation);
        SourceFile? sourceArgument = sourceMode == 0 ? sourceFile : null;
        string result = LiteralText.GetLiteralText(node, sourceArgument, (GetLiteralTextFlags)flags);
        TextCases++;
        Add(
            FormattableString.Invariant(
                $"text {flags} {Program.WireHex(literalCase.Source)} {(int)literalCase.Kind} {literalCase.Ordinal} {mutation} {sourceMode}"),
            $"T|{Program.HexUTF16(result)}");
    }

    internal void AddParsedNode(
        ParsedCase literalCase,
        int flags,
        int target,
        bool noAsciiEscaping,
        int sourceMode)
    {
        SourceFile sourceFile = ParseSource(literalCase.Source);
        Node node = SelectParsedNode(sourceFile, literalCase.Kind, literalCase.Ordinal, 0);
        SourceFile? sourceArgument = sourceMode == 0 ? sourceFile : null;
        string result = LiteralText.GetLiteralTextOfNode(
            node,
            sourceArgument,
            (GetLiteralTextFlags)flags,
            (ScriptTarget)target,
            noAsciiEscaping);
        TextCases++;
        Add(
            FormattableString.Invariant(
                $"node {flags} {target} {Program.BoolBit(noAsciiEscaping)} {Program.WireHex(literalCase.Source)} {(int)literalCase.Kind} {literalCase.Ordinal} 0 {sourceMode}"),
            $"P|{Program.HexUTF16(result)}");
    }

    internal void AddParsedEmit(
        ParsedCase literalCase,
        int target,
        bool neverAsciiEscape,
        bool terminateUnterminatedLiterals,
        bool noAsciiEscaping,
        int sourceMode)
    {
        SourceFile sourceFile = ParseSource(literalCase.Source);
        Node node = SelectParsedNode(sourceFile, literalCase.Kind, literalCase.Ordinal, 0);
        SourceFile? sourceArgument = sourceMode == 0 ? sourceFile : null;
        EmitTextWriter writer = WriterImpl.NewTextWriter("\n", 0);
        LiteralText.EmitLiteral(
            writer,
            node,
            sourceArgument,
            GetLiteralTextFlags.None,
            (ScriptTarget)target,
            neverAsciiEscape,
            terminateUnterminatedLiterals,
            noAsciiEscaping);
        EmitCases++;
        Add(
            FormattableString.Invariant(
                $"emit {target} {Program.BoolBit(neverAsciiEscape)} {Program.BoolBit(terminateUnterminatedLiterals)} {Program.BoolBit(noAsciiEscaping)} {Program.WireHex(literalCase.Source)} {(int)literalCase.Kind} {literalCase.Ordinal} 0 {sourceMode}"),
            $"P|{Program.HexUTF16(writer.ToString() ?? string.Empty)}");
    }

    internal void AddSynthetic(
        string operation,
        SyntheticCase descriptor,
        int flags,
        int target,
        bool neverAsciiEscape,
        bool terminateUnterminatedLiterals,
        bool noAsciiEscaping)
    {
        SourceFile sourceFile = ParseSource(descriptor.Source);
        Node node = CreateSynthetic(descriptor, sourceFile);
        SourceFile? sourceArgument = descriptor.SourceMode == 0 ? null : sourceFile;
        string expected;
        switch (operation)
        {
            case "synth":
                expected = $"B|{Program.BoolBit(LiteralText.CanUseOriginalText(node, (GetLiteralTextFlags)flags))}";
                TextCases++;
                break;
            case "stext":
                expected = $"T|{Program.HexUTF16(LiteralText.GetLiteralText(node, sourceArgument, (GetLiteralTextFlags)flags))}";
                TextCases++;
                break;
            case "snode":
                expected = $"P|{Program.HexUTF16(LiteralText.GetLiteralTextOfNode(node, sourceArgument, (GetLiteralTextFlags)flags, (ScriptTarget)target, noAsciiEscaping))}";
                TextCases++;
                break;
            case "semit":
                EmitTextWriter writer = WriterImpl.NewTextWriter("\n", 0);
                LiteralText.EmitLiteral(
                    writer,
                    node,
                    sourceArgument,
                    (GetLiteralTextFlags)flags,
                    (ScriptTarget)target,
                    neverAsciiEscape,
                    terminateUnterminatedLiterals,
                    noAsciiEscaping);
                expected = $"P|{Program.HexUTF16(writer.ToString() ?? string.Empty)}";
                EmitCases++;
                break;
            default:
                throw new InvalidOperationException($"Unknown synthetic operation '{operation}'.");
        }

        Add(
            FormattableString.Invariant(
                $"{operation} {flags} {target} {Program.BoolBit(neverAsciiEscape)} {Program.BoolBit(terminateUnterminatedLiterals)} {Program.BoolBit(noAsciiEscaping)} {(int)descriptor.Kind} {Program.WireHex(descriptor.Text)} {Program.WireHex(descriptor.RawText)} {(int)descriptor.TokenFlags} {(int)descriptor.TemplateFlags} {(uint)descriptor.NodeFlags} {descriptor.LocPos} {descriptor.LocEnd} {descriptor.SourceMode} {Program.WireHex(descriptor.Source)}"),
            expected);
    }

    internal void AddUnsupportedText()
    {
        SyntheticCase descriptor = new(Kind.Identifier, "id", string.Empty);
        SourceFile sourceFile = ParseSource(string.Empty);
        Node node = CreateSynthetic(descriptor, sourceFile);
        string expected = "ERR";
        try
        {
            _ = LiteralText.GetLiteralText(node, null, GetLiteralTextFlags.None);
            expected = "unexpected-success";
        }
        catch (InvalidOperationException)
        {
        }

        Add(
            FormattableString.Invariant(
                $"stext 0 0 0 0 0 {(int)descriptor.Kind} {Program.WireHex(descriptor.Text)} {Program.WireHex(descriptor.RawText)} 0 0 0 -1 -1 0 -"),
            expected);
    }

    private Node SelectParsedNode(ParsedCase literalCase, int mutation)
    {
        SourceFile sourceFile = ParseSource(literalCase.Source);
        return SelectParsedNode(sourceFile, literalCase.Kind, literalCase.Ordinal, mutation);
    }

    private static Node SelectParsedNode(SourceFile sourceFile, Kind kind, int ordinal, int mutation)
    {
        List<Node> nodes = [];
        void Collect(Node node)
        {
            if (node.Kind == kind)
            {
                nodes.Add(node);
            }

            node.ForEachChild(child =>
            {
                Collect(child);
                return false;
            });
        }

        Collect(sourceFile);
        if (ordinal < 0 || ordinal >= nodes.Count)
        {
            throw new InvalidOperationException(
                $"Literal ordinal {ordinal} was not found for {kind} in source: {sourceFile.Text}");
        }

        Node selected = nodes[ordinal];
        switch (mutation)
        {
            case 0:
                break;
            case 1:
                selected.Loc = new TextRange(-1, -1);
                break;
            case 2:
                selected.Parent = null;
                break;
            case 3:
                selected.Flags |= NodeFlags.Synthesized;
                break;
            case 4:
                selected.Flags |= NodeFlags.ReparserTransformedLiteral;
                break;
            case 5:
                selected.Loc = new TextRange(0, 0);
                break;
            case 6:
                selected.Loc = new TextRange(selected.Pos(), -1);
                break;
            default:
                throw new InvalidOperationException($"Unknown parsed-node mutation {mutation}.");
        }

        return selected;
    }

    private Node CreateSynthetic(SyntheticCase descriptor, SourceFile sourceFile)
    {
        TokenFlags tokenFlags = descriptor.TokenFlags;
        TokenFlags templateFlags = descriptor.TemplateFlags;
        Node node = descriptor.Kind switch
        {
            Kind.Identifier => _factory.NewIdentifier(descriptor.Text),
            Kind.StringLiteral => _factory.NewStringLiteral(descriptor.Text, tokenFlags),
            Kind.NumericLiteral => _factory.NewNumericLiteral(descriptor.Text, tokenFlags),
            Kind.BigIntLiteral => _factory.NewBigIntLiteral(descriptor.Text, tokenFlags),
            Kind.RegularExpressionLiteral => _factory.NewRegularExpressionLiteral(descriptor.Text, tokenFlags),
            Kind.NoSubstitutionTemplateLiteral => CreateNoSubstitutionTemplate(descriptor),
            Kind.TemplateHead => _factory.NewTemplateHead(descriptor.Text, descriptor.RawText, templateFlags),
            Kind.TemplateMiddle => _factory.NewTemplateMiddle(descriptor.Text, descriptor.RawText, templateFlags),
            Kind.TemplateTail => _factory.NewTemplateTail(descriptor.Text, descriptor.RawText, templateFlags),
            _ => throw new InvalidOperationException($"Unsupported synthetic kind {descriptor.Kind}."),
        };
        node.Flags = descriptor.NodeFlags;
        node.Loc = new TextRange(descriptor.LocPos, descriptor.LocEnd);
        if (descriptor.SourceMode == 1)
        {
            node.Parent = sourceFile;
        }
        else if (descriptor.SourceMode == 3)
        {
            node.Parent = FindFirstNode(sourceFile, Kind.LiteralType)
                ?? throw new InvalidOperationException("sourceMode 3 requires a LiteralType node.");
        }
        else
        {
            node.Parent = null;
        }

        return node;
    }

    private static Node? FindFirstNode(Node root, Kind kind)
    {
        if (root.Kind == kind)
        {
            return root;
        }

        Node? found = null;
        root.ForEachChild(child =>
        {
            found ??= FindFirstNode(child, kind);
            return found is not null;
        });
        return found;
    }

    private Node CreateNoSubstitutionTemplate(SyntheticCase descriptor)
    {
        Node node = _factory.NewNoSubstitutionTemplateLiteral(descriptor.Text, descriptor.TemplateFlags);
        ((NoSubstitutionTemplateLiteral)node).RawText = descriptor.RawText;
        return node;
    }

    private static SourceFile ParseSource(string source)
    {
        const string fileName = "/main.ts";
        return ParserClass.ParseSourceFile(
            new SourceFileParseOptions
            {
                FileName = new RootedFilePath(fileName),
                PathKey = new PathKey(fileName),
            },
            source,
            ScriptKind.TS);
    }
}
