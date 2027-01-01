// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream paths: tsc/internal/scanner/scanner.go and tsc/internal/parser/utilities.go.
// Apache-2.0 modifications: differential verifier for the C# comment-range iterator using Go functions
// extracted from the pinned upstream source at run time.

using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using TypeScriptCS.Ast;
using TypeScriptCS.Scanner;
using ScannerClass = TypeScriptCS.Scanner.Scanner;
using ScannerUTF8 = TypeScriptCS.Scanner.ScannerUTF8;

namespace TypeScriptCS.Comments.Verify;

internal static class Program
{
    private static async Task<int> Main(string[] args)
    {
        try
        {
            string upstreamDirectory = ResolveUpstreamDirectory(args);
            List<TestCase> cases = BuildCases();
            VerifyKnownRanges();

            string temporaryDirectory = Path.Combine(
                Path.GetTempPath(),
                "tscs-comments-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
            Directory.CreateDirectory(temporaryDirectory);
            try
            {
                Dictionary<string, string> project = BuildOracleProject(upstreamDirectory);
                WriteProject(temporaryDirectory, project);
                string input = JsonSerializer.Serialize(cases);
                string output = await RunGoOracleAsync(temporaryDirectory, input);
                VerifyAgainstOracle(output, cases);
            }
            finally
            {
                Directory.Delete(temporaryDirectory, recursive: true);
            }

            Console.WriteLine(
                $"Comment range verification passed: {cases.Count.ToString(CultureInfo.InvariantCulture)} Go differential cases and direct offset checks.");
            return 0;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine(exception);
            return 1;
        }
    }

    private static string ResolveUpstreamDirectory(string[] args)
    {
        string? upstreamDirectory = null;
        for (int index = 0; index < args.Length; index++)
        {
            if (args[index] == "--upstream" && index + 1 < args.Length)
            {
                upstreamDirectory = args[++index];
            }
            else
            {
                throw new ArgumentException($"Unknown argument '{args[index]}'.");
            }
        }

        upstreamDirectory ??= Path.Combine(
            Directory.GetCurrentDirectory(),
            ".reference",
            "TypeScript",
            "tsc",
            "internal");
        upstreamDirectory = Path.GetFullPath(upstreamDirectory);
        foreach (string relativePath in new[]
        {
            "scanner/scanner.go",
            "ast/ast.go",
            "ast/kind_stringer_generated.go",
            "core/text.go",
            "stringutil/util.go",
        })
        {
            if (!File.Exists(Path.Combine(upstreamDirectory, relativePath)))
            {
                throw new FileNotFoundException(
                    $"Missing upstream source '{relativePath}'. Pass --upstream <Go internal directory>.",
                    Path.Combine(upstreamDirectory, relativePath));
            }
        }

        return upstreamDirectory;
    }

    private static List<TestCase> BuildCases()
    {
        var cases = new List<TestCase>();

        void Add(string label, string text, int pos, bool trailing, int limit = 0)
        {
            cases.Add(new TestCase(label, text, pos, trailing, limit));
        }

        void AddBytes(string label, byte[] bytes, int pos, bool trailing, int limit = 0)
        {
            cases.Add(new TestCase(label, string.Empty, pos, trailing, limit, Convert.ToBase64String(bytes)));
        }

        Add("int-min leading", "//a", int.MinValue, trailing: false);
        Add("int-max trailing", "//a", int.MaxValue, trailing: true);
        Add("past-eof leading", string.Empty, 1, trailing: false);
        Add("past-eof trailing", "//a", 4, trailing: true);

        string[] corpus =
        [
            string.Empty,
            "//",
            "//abc",
            "//a\n//b",
            "//a\r\n//b",
            "//a\r//b",
            "//a\u2028/*b*/\u2029//c",
            "/*",
            "/*/",
            "/**/",
            "/*a**/",
            "/*a*/b*/",
            "/*a\nb*/",
            "/*a*/\n/*b*/",
            "a//b",
            "a /*b*/ c",
            " //a",
            " \t\v\f//a /*b*/",
            "\u00A0\u1680\u2000\u200B\u202F\u205F\u3000\uFEFF//a\u0085/*b*/",
            "\u200D//a",
            "\u0085//a",
            "\r\n//a",
            "\n//a",
            "\r//a",
            "#!",
            "#",
            "#!node",
            "#!node\n//a",
            "#!node\r\n//a",
            "#!node\r//a",
            "#! \u4E16\u754C\u2028//a",
            "#!node\u2029/*a*/",
            "x\n //a\n/*b*/",
            "//a\u00A0/*b*/",
            "//a\0/*b*/",
            "/x//a",
            "a\U0001F600//x",
            "\uD800//a",
            "//a ///*b*/ /*c*/",
            "/*a*///b/*c*/",
            " //ignored\n //kept\n/*also*/",
        ];

        for (int corpusIndex = 0; corpusIndex < corpus.Length; corpusIndex++)
        {
            string text = corpus[corpusIndex];
            int length = ScannerUTF8.Encode(text).Length;
            for (int pos = -1; pos <= length; pos++)
            {
                Add($"corpus[{corpusIndex}] pos={pos}", text, pos, trailing: false);
                Add($"corpus[{corpusIndex}] pos={pos}", text, pos, trailing: true);
            }
            Add($"corpus[{corpusIndex}] after-eof", text, length + 1, trailing: true);
        }

        string[] tokens =
        [
            "/", "*", " ", "\t", "\v", "\f", "\r", "\n", "a", "x", "\0",
            "\u00A0", "\u2028", "\u2029", "\u3000", "\uFEFF", "\U0001F600", "\uD800",
            "//", "/*", "*/", "#!",
        ];
        var random = new Random(0x715A8BF8);
        var builder = new StringBuilder();
        for (int sample = 0; sample < 128; sample++)
        {
            builder.Clear();
            int tokenCount = random.Next(0, 13);
            for (int tokenIndex = 0; tokenIndex < tokenCount; tokenIndex++)
            {
                builder.Append(tokens[random.Next(tokens.Length)]);
            }

            string text = builder.ToString();
            int length = ScannerUTF8.Encode(text).Length;
            for (int pos = -1; pos <= length; pos++)
            {
                Add($"random[{sample}] pos={pos}", text, pos, trailing: false);
                Add($"random[{sample}] pos={pos}", text, pos, trailing: true);
            }
        }

        Add("early-stop leading one", "//a\n//b\n/*c*/", 0, trailing: false, limit: 1);
        Add("early-stop leading two", "//a\n//b\n/*c*/", 0, trailing: false, limit: 2);
        Add("early-stop trailing one", " //a\r\n//b", 1, trailing: true, limit: 1);
        Add("early-stop adjacent block", "/*a*///b/*c*/", 0, trailing: false, limit: 2);

        byte[][] byteCorpus =
        [
            new byte[] { (byte)' ', 0xFF, (byte)'/', (byte)'/', (byte)'a', 0xFF, (byte)'\n', (byte)'/', (byte)'*', 0x80, (byte)'*', (byte)'/' },
            new byte[] { (byte)'#', (byte)'!', (byte)'n', (byte)'o', (byte)'d', (byte)'e', 0xFF, (byte)'\r', (byte)'\n', (byte)'/', (byte)'/', (byte)'x' },
            new byte[] { 0xE2, 0x82, (byte)'/', (byte)'/', (byte)'a' },
            new byte[] { 0xF0, 0x9F, 0x98, 0x80, (byte)'/', (byte)'/', (byte)'x' },
            new byte[] { (byte)'/', (byte)'/', (byte)'a', (byte)'\r', (byte)'\n', 0xC0, 0xAF, (byte)'/', (byte)'*', (byte)'b', (byte)'*', (byte)'/' },
        ];
        for (int byteCaseIndex = 0; byteCaseIndex < byteCorpus.Length; byteCaseIndex++)
        {
            byte[] bytes = byteCorpus[byteCaseIndex];
            for (int pos = -1; pos <= bytes.Length + 1; pos++)
            {
                AddBytes($"byte-corpus[{byteCaseIndex}] pos={pos}", bytes, pos, trailing: false);
                AddBytes($"byte-corpus[{byteCaseIndex}] pos={pos}", bytes, pos, trailing: true);
            }
        }

        AddBytes("raw-byte early-stop adjacent", byteCorpus[0], 2, trailing: false, limit: 1);
        return cases;
    }

    private static void VerifyKnownRanges()
    {
        var factory = new NodeFactory();
        const string mixed = "  // a\r\n/*b*/\u2028//c";
        CheckRanges(
            "known leading comments and trailing-newline flags",
            ScannerClass.GetLeadingCommentRanges(factory, mixed, 0),
            new CommentRange(Kind.SingleLineCommentTrivia, 2, 6, true),
            new CommentRange(Kind.MultiLineCommentTrivia, 8, 13, true),
            new CommentRange(Kind.SingleLineCommentTrivia, 16, 19, false));
        CheckRanges(
            "known trailing mode stops at CRLF",
            ScannerClass.GetTrailingCommentRanges(factory, mixed, 2),
            new CommentRange(Kind.SingleLineCommentTrivia, 2, 6, true));

        const string shebang = "#!node\r\n//x";
        CheckRanges(
            "known shebang is skipped for leading ranges at zero",
            ScannerClass.GetLeadingCommentRanges(factory, shebang, 0),
            new CommentRange(Kind.SingleLineCommentTrivia, 8, 11, false));
        CheckRanges(
            "known trailing range at zero stops on the shebang newline",
            ScannerClass.GetTrailingCommentRanges(factory, shebang, 0));

        const string emoji = "a\U0001F600//x";
        CheckRanges(
            "known astral character uses four UTF-8 bytes",
            ScannerClass.GetTrailingCommentRanges(factory, emoji, 5),
            new CommentRange(Kind.SingleLineCommentTrivia, 5, 8, false));
        CheckRanges(
            "known leading mode ignores comments before a newline",
            ScannerClass.GetLeadingCommentRanges(factory, emoji, 5));

        CheckRanges(
            "known leading mode at nonzero position before first newline",
            ScannerClass.GetLeadingCommentRanges(factory, " //a", 1));
        CheckRanges(
            "known trailing mode at nonzero position collects immediately",
            ScannerClass.GetTrailingCommentRanges(factory, " //a", 1),
            new CommentRange(Kind.SingleLineCommentTrivia, 1, 4, false));

        CheckRanges(
            "known Unicode line separator does not stop trailing mode",
            ScannerClass.GetTrailingCommentRanges(factory, "//a\u2028//b", 0),
            new CommentRange(Kind.SingleLineCommentTrivia, 0, 3, true),
            new CommentRange(Kind.SingleLineCommentTrivia, 6, 9, false));

        byte[] invalidComment = [(byte)'/', (byte)'/', (byte)'a', 0xFF, (byte)'\n'];
        SourceTextBytes invalidView = SourceTextBytes.CopyFrom(invalidComment);
        CheckRanges(
            "known raw invalid bytes keep trailing comment offsets",
            ScannerClass.GetLeadingCommentRanges(factory, invalidView, 0),
            new CommentRange(Kind.SingleLineCommentTrivia, 0, 4, true));
        CheckRanges(
            "known raw invalid bytes in trailing mode",
            ScannerClass.GetTrailingCommentRanges(factory, invalidView, 0),
            new CommentRange(Kind.SingleLineCommentTrivia, 0, 4, true));
    }

    private static void CheckRanges(string label, IEnumerable<CommentRange> actual, params CommentRange[] expected)
    {
        var actualList = new List<CommentRange>();
        foreach (CommentRange range in actual)
        {
            actualList.Add(range);
        }

        if (actualList.Count != expected.Length)
        {
            throw new InvalidDataException($"{label}: expected {expected.Length} ranges but found {actualList.Count}.");
        }

        for (int index = 0; index < expected.Length; index++)
        {
            CommentRange left = expected[index];
            CommentRange right = actualList[index];
            if (left.Kind != right.Kind ||
                left.Pos != right.Pos ||
                left.End != right.End ||
                left.HasTrailingNewLine != right.HasTrailingNewLine)
            {
                throw new InvalidDataException(
                    $"{label}: range {index} expected {FormatRange(left)} but found {FormatRange(right)}.");
            }
        }
    }

    private static string FormatRange(CommentRange range)
    {
        return string.Create(
            CultureInfo.InvariantCulture,
            $"{range.Kind}[{range.Pos},{range.End}) newline={range.HasTrailingNewLine}");
    }

    private static Dictionary<string, string> BuildOracleProject(string upstreamDirectory)
    {
        string scannerSource = File.ReadAllText(Path.Combine(upstreamDirectory, "scanner", "scanner.go"));
        string astSource = File.ReadAllText(Path.Combine(upstreamDirectory, "ast", "ast.go"));
        string kindStringerSource = File.ReadAllText(
            Path.Combine(upstreamDirectory, "ast", "kind_stringer_generated.go"));
        string stringUtilSource = File.ReadAllText(
            Path.Combine(upstreamDirectory, "stringutil", "util.go"));
        string coreTextSource = File.ReadAllText(Path.Combine(upstreamDirectory, "core", "text.go"));

        if (!kindStringerSource.Contains("_ = x[KindSingleLineCommentTrivia-2]", StringComparison.Ordinal) ||
            !kindStringerSource.Contains("_ = x[KindMultiLineCommentTrivia-3]", StringComparison.Ordinal))
        {
            throw new InvalidDataException("Pinned upstream comment trivia Kind values are not 2 and 3.");
        }

        string iterate = ExtractFunction(scannerSource, "iterateCommentRanges");
        if (!iterate.Contains("stringutil.IsLineBreak", StringComparison.Ordinal) ||
            !iterate.Contains("stringutil.IsWhiteSpaceLike", StringComparison.Ordinal) ||
            !iterate.Contains("f.NewCommentRange", StringComparison.Ordinal))
        {
            throw new InvalidDataException("Extracted upstream iterateCommentRanges is missing expected calls.");
        }

        var mainSource = new StringBuilder();
        mainSource.Append(
            """
            package main

            import (
                "encoding/base64"
                "encoding/json"
                "fmt"
                "iter"
                "os"
                "strings"
                "unicode"
                "unicode/utf8"

                "tscscommentsoracle/ast"
                "tscscommentsoracle/stringutil"
            )

            type testCase struct {
                Text        string `json:"text"`
                Pos         int    `json:"pos"`
                Trailing    bool   `json:"trailing"`
                Limit       int    `json:"limit"`
                BytesBase64 string `json:"bytesBase64"`
            }

            type rangeResult struct {
                Kind               int16 `json:"kind"`
                Pos                int   `json:"pos"`
                End                int   `json:"end"`
                HasTrailingNewLine bool  `json:"hasTrailingNewLine"`
            }

            func main() {
                var cases []testCase
                if err := json.NewDecoder(os.Stdin).Decode(&cases); err != nil {
                    fmt.Fprint(os.Stderr, err)
                    os.Exit(2)
                }

                factory := &ast.NodeFactory{}
                results := make([][]rangeResult, len(cases))
                for index, tc := range cases {
                    text := tc.Text
                    if tc.BytesBase64 != "" {
                        rawBytes, err := base64.StdEncoding.DecodeString(tc.BytesBase64)
                        if err != nil {
                            fmt.Fprintf(os.Stderr, "decode case %d bytes: %v\n", index, err)
                            os.Exit(2)
                        }
                        text = string(rawBytes)
                    }
                    var sequence iter.Seq[ast.CommentRange]
                    if tc.Trailing {
                        sequence = GetTrailingCommentRanges(factory, text, tc.Pos)
                    } else {
                        sequence = GetLeadingCommentRanges(factory, text, tc.Pos)
                    }

                    row := make([]rangeResult, 0)
                    for commentRange := range sequence {
                        row = append(row, rangeResult{
                            Kind:               int16(commentRange.Kind),
                            Pos:                commentRange.Pos(),
                            End:                commentRange.End(),
                            HasTrailingNewLine: commentRange.HasTrailingNewLine,
                        })
                        if tc.Limit > 0 && len(row) >= tc.Limit {
                            break
                        }
                    }
                    results[index] = row
                }

                if err := json.NewEncoder(os.Stdout).Encode(results); err != nil {
                    fmt.Fprint(os.Stderr, err)
                    os.Exit(2)
                }
            }

            """);

        foreach (string functionName in new[]
        {
            "isShebangTrivia",
            "scanShebangTrivia",
            "GetLeadingCommentRanges",
            "GetTrailingCommentRanges",
            "iterateCommentRanges",
        })
        {
            mainSource.AppendLine(ExtractFunction(scannerSource, functionName));
            mainSource.AppendLine();
        }

        var astBuilder = new StringBuilder();
        astBuilder.Append(
            """
            package ast

            import "tscscommentsoracle/core"

            type Kind int16

            const (
                KindSingleLineCommentTrivia Kind = 2
                KindMultiLineCommentTrivia  Kind = 3
            )

            type NodeFactory struct{}

            """);
        astBuilder.AppendLine(ExtractStruct(astSource, "CommentRange"));
        astBuilder.AppendLine();
        astBuilder.AppendLine(ExtractMethod(astSource, "func (f *NodeFactory) NewCommentRange("));

        var stringUtilBuilder = new StringBuilder("package stringutil\n\n");
        foreach (string functionName in new[] { "IsWhiteSpaceLike", "IsWhiteSpaceSingleLine", "IsLineBreak" })
        {
            stringUtilBuilder.AppendLine(ExtractFunction(stringUtilSource, functionName));
            stringUtilBuilder.AppendLine();
        }

        return new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["go.mod"] = "module tscscommentsoracle\n\ngo 1.23\n",
            ["main.go"] = mainSource.ToString(),
            ["ast/ast.go"] = astBuilder.ToString(),
            ["core/text.go"] = coreTextSource,
            ["stringutil/stringutil.go"] = stringUtilBuilder.ToString(),
        };
    }

    private static void WriteProject(string directory, Dictionary<string, string> files)
    {
        var utf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
        foreach ((string relativePath, string content) in files)
        {
            string path = Path.Combine(directory, relativePath);
            string? parent = Path.GetDirectoryName(path);
            if (parent is not null)
            {
                Directory.CreateDirectory(parent);
            }
            File.WriteAllText(path, content, utf8);
        }
    }

    private static string ExtractFunction(string source, string functionName)
    {
        return ExtractDeclaration(source, $"\nfunc {functionName}(", "function");
    }

    private static string ExtractMethod(string source, string marker)
    {
        return ExtractDeclaration(source, "\n" + marker, "method");
    }

    private static string ExtractStruct(string source, string typeName)
    {
        return ExtractDeclaration(source, $"\ntype {typeName} struct {{", "struct type");
    }

    private static string ExtractDeclaration(string source, string marker, string description)
    {
        int markerIndex = source.IndexOf(marker, StringComparison.Ordinal);
        if (markerIndex < 0)
        {
            throw new InvalidDataException($"Upstream {description} marker '{marker.Trim()}' was not found.");
        }

        int start = markerIndex + 1;
        int openBrace = source.IndexOf('{', start);
        if (openBrace < 0)
        {
            throw new InvalidDataException($"Upstream {description} has no body.");
        }

        int end = FindClosingBrace(source, openBrace);
        return source[start..(end + 1)];
    }

    private static int FindClosingBrace(string source, int openBrace)
    {
        int depth = 0;
        for (int index = openBrace; index < source.Length; index++)
        {
            char current = source[index];
            if (current == '/' && index + 1 < source.Length)
            {
                if (source[index + 1] == '/')
                {
                    index += 2;
                    while (index < source.Length && source[index] != '\n')
                    {
                        index++;
                    }
                    continue;
                }

                if (source[index + 1] == '*')
                {
                    int commentEnd = source.IndexOf("*/", index + 2, StringComparison.Ordinal);
                    if (commentEnd < 0)
                    {
                        throw new InvalidDataException("Unterminated Go block comment during extraction.");
                    }
                    index = commentEnd + 1;
                    continue;
                }
            }

            if (current is '\'' or '"' or '`')
            {
                char quote = current;
                index++;
                while (index < source.Length)
                {
                    if (quote != '`' && source[index] == '\\')
                    {
                        index += 2;
                        continue;
                    }
                    if (source[index] == quote)
                    {
                        break;
                    }
                    index++;
                }
                if (index >= source.Length)
                {
                    throw new InvalidDataException("Unterminated Go literal during extraction.");
                }
                continue;
            }

            if (current == '{')
            {
                depth++;
            }
            else if (current == '}')
            {
                depth--;
                if (depth == 0)
                {
                    return index;
                }
            }
        }

        throw new InvalidDataException("Unterminated Go declaration body during extraction.");
    }

    private static async Task<string> RunGoOracleAsync(string projectDirectory, string inputJson)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = "go",
            WorkingDirectory = projectDirectory,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        startInfo.ArgumentList.Add("run");
        startInfo.ArgumentList.Add(".");
        startInfo.Environment["CGO_ENABLED"] = "0";
        startInfo.Environment["GO111MODULE"] = "on";
        startInfo.Environment["GOCACHE"] = Path.Combine(projectDirectory, ".gocache");
        startInfo.Environment["GOMODCACHE"] = Path.Combine(projectDirectory, ".gomodcache");
        startInfo.Environment["GOPROXY"] = "off";
        startInfo.Environment["GOSUMDB"] = "off";
        startInfo.Environment["GOTOOLCHAIN"] = "local";
        startInfo.Environment["GOWORK"] = "off";

        using var process = new Process { StartInfo = startInfo };
        if (!process.Start())
        {
            throw new InvalidOperationException("Failed to start the Go oracle process.");
        }

        Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync();
        Task<string> stderrTask = process.StandardError.ReadToEndAsync();
        Task writeTask = Task.Run(async () =>
        {
            await process.StandardInput.WriteAsync(inputJson);
            process.StandardInput.Close();
        });

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        try
        {
            await Task.WhenAll(writeTask, process.WaitForExitAsync(timeout.Token));
        }
        catch (OperationCanceledException)
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
            throw new TimeoutException("The Go oracle did not finish within 60 seconds.");
        }
        catch
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
            string failure = await stderrTask;
            throw new InvalidOperationException($"Failed to communicate with the Go oracle: {failure}");
        }

        string stdout = await stdoutTask;
        string stderr = await stderrTask;
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException($"Go oracle failed with exit code {process.ExitCode}:{Environment.NewLine}{stderr}");
        }
        if (stderr.Length != 0)
        {
            throw new InvalidOperationException($"Go oracle wrote unexpected diagnostics: {stderr}");
        }

        return stdout;
    }

    private static void VerifyAgainstOracle(string goOutput, List<TestCase> cases)
    {
        List<List<OracleRange>>? expected =
            JsonSerializer.Deserialize<List<List<OracleRange>>>(goOutput);
        if (expected is null)
        {
            throw new InvalidDataException("Go oracle returned a null result payload.");
        }
        if (expected.Count != cases.Count)
        {
            throw new InvalidDataException(
                $"Go oracle returned {expected.Count} result rows for {cases.Count} cases.");
        }

        var factory = new NodeFactory();
        for (int caseIndex = 0; caseIndex < cases.Count; caseIndex++)
        {
            TestCase testCase = cases[caseIndex];
            IEnumerable<CommentRange> sequence;
            if (testCase.BytesBase64 is not null)
            {
                SourceTextBytes bytes = SourceTextBytes.CopyFrom(Convert.FromBase64String(testCase.BytesBase64));
                sequence = testCase.Trailing
                    ? ScannerClass.GetTrailingCommentRanges(factory, bytes, testCase.Pos)
                    : ScannerClass.GetLeadingCommentRanges(factory, bytes, testCase.Pos);
            }
            else
            {
                sequence = testCase.Trailing
                    ? ScannerClass.GetTrailingCommentRanges(factory, testCase.Text, testCase.Pos)
                    : ScannerClass.GetLeadingCommentRanges(factory, testCase.Text, testCase.Pos);
            }

            var actual = new List<OracleRange>();
            foreach (CommentRange range in sequence)
            {
                actual.Add(new OracleRange(
                    (short)range.Kind,
                    range.Pos,
                    range.End,
                    range.HasTrailingNewLine));
                if (testCase.Limit > 0 && actual.Count >= testCase.Limit)
                {
                    break;
                }
            }

            List<OracleRange> expectedRow = expected[caseIndex];
            if (!actual.SequenceEqual(expectedRow))
            {
                throw new InvalidDataException(
                    $"Mismatch for case {caseIndex} ({testCase.Label}, text={JsonSerializer.Serialize(testCase.Text)}, " +
                    $"bytesBase64={testCase.BytesBase64 ?? "<none>"}, " +
                    $"pos={testCase.Pos}, trailing={testCase.Trailing}, limit={testCase.Limit}): " +
                    $"Go {FormatRanges(expectedRow)}; C# {FormatRanges(actual)}.");
            }
        }
    }

    private static string FormatRanges(IReadOnlyList<OracleRange> ranges)
    {
        if (ranges.Count == 0)
        {
            return "[]";
        }
        return "[" + string.Join(", ", ranges.Select(static range =>
            $"{range.Kind}[{range.Pos},{range.End}) newline={range.HasTrailingNewLine}")) + "]";
    }

    private sealed record TestCase(
        [property: JsonPropertyName("label")] string Label,
        [property: JsonPropertyName("text")] string Text,
        [property: JsonPropertyName("pos")] int Pos,
        [property: JsonPropertyName("trailing")] bool Trailing,
        [property: JsonPropertyName("limit")] int Limit,
        [property: JsonPropertyName("bytesBase64")] string? BytesBase64 = null);

    private sealed record OracleRange(
        [property: JsonPropertyName("kind")] short Kind,
        [property: JsonPropertyName("pos")] int Pos,
        [property: JsonPropertyName("end")] int End,
        [property: JsonPropertyName("hasTrailingNewLine")] bool HasTrailingNewLine);
}
