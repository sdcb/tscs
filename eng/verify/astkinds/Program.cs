// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream paths: internal/ast/utilities.go, internal/ast/ast_generated.go, internal/ast/kind_generated.go, internal/ast/flow.go.
// Apache-2.0 modifications: extracts the Go Kind-only predicates into a temporary oracle and compares every short Kind value.

using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using TypeScriptCS.Ast;

namespace AstKindVerifier;

internal static class Program
{
    private static readonly HashSet<string> DeferredModifierPredicates =
        new(StringComparer.Ordinal)
        {
            "IsClassMemberModifier",
            "IsParameterPropertyModifier",
        };

    private static readonly Predicate[] Predicates =
    [
        new("IsCompoundAssignment", nameof(Ast.IsCompoundAssignment), Ast.IsCompoundAssignment, "utilities.go"),
        new("IsLogicalBinaryOperator", nameof(Ast.IsLogicalBinaryOperator), Ast.IsLogicalBinaryOperator, "utilities.go"),
        new("IsLogicalOrCoalescingBinaryOperator", nameof(Ast.IsLogicalOrCoalescingBinaryOperator), Ast.IsLogicalOrCoalescingBinaryOperator, "utilities.go"),
        new("isLeftHandSideExpressionKind", nameof(Ast.IsLeftHandSideExpressionKind), Ast.IsLeftHandSideExpressionKind, "utilities.go"),
        new("isUnaryExpressionKind", nameof(Ast.IsUnaryExpressionKind), Ast.IsUnaryExpressionKind, "utilities.go"),
        new("isExpressionKind", nameof(Ast.IsExpressionKind), Ast.IsExpressionKind, "utilities.go"),
        new("isFunctionLikeDeclarationKind", nameof(Ast.IsFunctionLikeDeclarationKind), Ast.IsFunctionLikeDeclarationKind, "utilities.go"),
        new("IsFunctionLikeKind", nameof(Ast.IsFunctionLikeKind), Ast.IsFunctionLikeKind, "utilities.go"),
        new("isDeclarationStatementKind", nameof(Ast.IsDeclarationStatementKind), Ast.IsDeclarationStatementKind, "utilities.go"),
        new("isStatementKindButNotDeclarationKind", nameof(Ast.IsStatementKindButNotDeclarationKind), Ast.IsStatementKindButNotDeclarationKind, "utilities.go"),
        new("IsTypeNodeKind", nameof(Ast.IsTypeNodeKind), Ast.IsTypeNodeKind, "utilities.go"),
        new("IsJSDocKind", nameof(Ast.IsJSDocKind), Ast.IsJSDocKind, "utilities.go"),
        new("IsContextualKeyword", nameof(Ast.IsContextualKeyword), Ast.IsContextualKeyword, "utilities.go"),
        new("IsTemplateLiteralKind", nameof(Ast.IsTemplateLiteralKind), Ast.IsTemplateLiteralKind, "utilities.go"),
        new("IsTrivia", nameof(Ast.IsTrivia), Ast.IsTrivia, "utilities.go"),
        new("hasComment", nameof(Ast.HasComment), Ast.HasComment, "utilities.go"),
        new("IsKeyword", nameof(Ast.IsKeyword), Ast.IsKeyword, "utilities.go"),
        new("IsNonContextualKeyword", nameof(Ast.IsNonContextualKeyword), Ast.IsNonContextualKeyword, "utilities.go"),
        new("IsTriviaKind", nameof(Ast.IsTriviaKind), Ast.IsTriviaKind, "ast_generated.go"),
        new("IsLiteralKind", nameof(Ast.IsLiteralKind), Ast.IsLiteralKind, "ast_generated.go"),
        new("IsPseudoLiteralKind", nameof(Ast.IsPseudoLiteralKind), Ast.IsPseudoLiteralKind, "ast_generated.go"),
        new("IsPunctuationKind", nameof(Ast.IsPunctuationKind), Ast.IsPunctuationKind, "ast_generated.go"),
        new("IsKeywordKind", nameof(Ast.IsKeywordKind), Ast.IsKeywordKind, "ast_generated.go"),
        new("IsModifierKind", nameof(Ast.IsModifierKind), Ast.IsModifierKind, "ast_generated.go"),
        new("IsKeywordTypeKind", nameof(Ast.IsKeywordTypeKind), Ast.IsKeywordTypeKind, "ast_generated.go"),
        new("IsKeywordExpressionKind", nameof(Ast.IsKeywordExpressionKind), Ast.IsKeywordExpressionKind, "ast_generated.go"),
        new("IsTokenKind", nameof(Ast.IsTokenKind), Ast.IsTokenKind, "ast_generated.go"),
        new("IsJsxTokenKind", nameof(Ast.IsJsxTokenKind), Ast.IsJsxTokenKind, "ast_generated.go"),
        new("IsJSDocNodeKind", nameof(Ast.IsJSDocNodeKind), Ast.IsJSDocNodeKind, "ast_generated.go"),
        new("IsImportPhaseModifierKind", nameof(Ast.IsImportPhaseModifierKind), Ast.IsImportPhaseModifierKind, "ast_generated.go"),
        new("IsPostfixUnaryOperator", nameof(Ast.IsPostfixUnaryOperator), Ast.IsPostfixUnaryOperator, "ast_generated.go"),
        new("IsPrefixUnaryOperator", nameof(Ast.IsPrefixUnaryOperator), Ast.IsPrefixUnaryOperator, "ast_generated.go"),
        new("IsAssignmentOperator", nameof(Ast.IsAssignmentOperator), Ast.IsAssignmentOperator, "ast_generated.go"),
        new("IsBinaryOperator", nameof(Ast.IsBinaryOperator), Ast.IsBinaryOperator, "ast_generated.go"),
        new("IsExponentiationOperator", nameof(Ast.IsExponentiationOperator), Ast.IsExponentiationOperator, "ast_generated.go"),
        new("IsMultiplicativeOperator", nameof(Ast.IsMultiplicativeOperator), Ast.IsMultiplicativeOperator, "ast_generated.go"),
        new("IsMultiplicativeOperatorOrHigher", nameof(Ast.IsMultiplicativeOperatorOrHigher), Ast.IsMultiplicativeOperatorOrHigher, "ast_generated.go"),
        new("IsAdditiveOperator", nameof(Ast.IsAdditiveOperator), Ast.IsAdditiveOperator, "ast_generated.go"),
        new("IsAdditiveOperatorOrHigher", nameof(Ast.IsAdditiveOperatorOrHigher), Ast.IsAdditiveOperatorOrHigher, "ast_generated.go"),
        new("IsShiftOperator", nameof(Ast.IsShiftOperator), Ast.IsShiftOperator, "ast_generated.go"),
        new("IsShiftOperatorOrHigher", nameof(Ast.IsShiftOperatorOrHigher), Ast.IsShiftOperatorOrHigher, "ast_generated.go"),
        new("IsRelationalOperator", nameof(Ast.IsRelationalOperator), Ast.IsRelationalOperator, "ast_generated.go"),
        new("IsRelationalOperatorOrHigher", nameof(Ast.IsRelationalOperatorOrHigher), Ast.IsRelationalOperatorOrHigher, "ast_generated.go"),
        new("IsEqualityOperator", nameof(Ast.IsEqualityOperator), Ast.IsEqualityOperator, "ast_generated.go"),
        new("IsEqualityOperatorOrHigher", nameof(Ast.IsEqualityOperatorOrHigher), Ast.IsEqualityOperatorOrHigher, "ast_generated.go"),
        new("IsBitwiseOperator", nameof(Ast.IsBitwiseOperator), Ast.IsBitwiseOperator, "ast_generated.go"),
        new("IsBitwiseOperatorOrHigher", nameof(Ast.IsBitwiseOperatorOrHigher), Ast.IsBitwiseOperatorOrHigher, "ast_generated.go"),
        new("IsLogicalOperator", nameof(Ast.IsLogicalOperator), Ast.IsLogicalOperator, "ast_generated.go"),
        new("IsLogicalOperatorOrHigher", nameof(Ast.IsLogicalOperatorOrHigher), Ast.IsLogicalOperatorOrHigher, "ast_generated.go"),
        new("IsCompoundAssignmentOperator", nameof(Ast.IsCompoundAssignmentOperator), Ast.IsCompoundAssignmentOperator, "ast_generated.go"),
        new("IsAssignmentOperatorOrHigher", nameof(Ast.IsAssignmentOperatorOrHigher), Ast.IsAssignmentOperatorOrHigher, "ast_generated.go"),
        new("IsLogicalOrCoalescingAssignmentOperator", nameof(Ast.IsLogicalOrCoalescingAssignmentOperator), Ast.IsLogicalOrCoalescingAssignmentOperator, "ast_generated.go"),
    ];

    private static async Task<int> Main(string[] args)
    {
        try
        {
            string upstreamDirectory = ResolveUpstreamDirectory(args);
            VerifyPredicateInventory(upstreamDirectory);
            string oracleSource = BuildOracleSource(upstreamDirectory);
            string temporaryDirectory = Path.Combine(
                Path.GetTempPath(),
                "tscs-astkinds-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));

            Directory.CreateDirectory(temporaryDirectory);
            try
            {
                string oraclePath = Path.Combine(temporaryDirectory, "oracle.go");
                await File.WriteAllTextAsync(oraclePath, oracleSource, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
                string output = await RunGoOracleAsync(temporaryDirectory, oraclePath);
                VerifyAllValues(output);
            }
            finally
            {
                Directory.Delete(temporaryDirectory, recursive: true);
            }

            await Console.Out.WriteLineAsync(
                $"PASS {Predicates.Length} predicates x 65536 short Kind values = {(long)Predicates.Length * 65536L} comparisons");
            return 0;
        }
        catch (Exception exception)
        {
            await Console.Error.WriteLineAsync(exception.Message);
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
                throw new ArgumentException($"Unknown argument '{args[index]}'. Usage: --upstream <tsc/internal/ast>");
            }
        }

        upstreamDirectory ??= Path.Combine(Directory.GetCurrentDirectory(), "..", "upstream", "tsc", "internal", "ast");
        upstreamDirectory = Path.GetFullPath(upstreamDirectory);

        foreach (string fileName in new[] { "ast_generated.go", "flow.go", "kind_generated.go", "utilities.go" })
        {
            string path = Path.Combine(upstreamDirectory, fileName);
            if (!File.Exists(path))
            {
                throw new FileNotFoundException($"Upstream AST file not found: {path}");
            }
        }

        return upstreamDirectory;
    }

    private static void VerifyPredicateInventory(string upstreamDirectory)
    {
        foreach (string sourceFile in new[] { "utilities.go", "ast_generated.go" })
        {
            string source = File.ReadAllText(Path.Combine(upstreamDirectory, sourceFile));
            MatchCollection matches = Regex.Matches(
                source,
                @"^func\s+([A-Za-z_][A-Za-z0-9_]*)\((?:kind|token) Kind\) bool\s*\{",
                RegexOptions.Multiline | RegexOptions.CultureInvariant);
            var discovered = matches
                .Select(match => match.Groups[1].Value)
                .Where(name => !DeferredModifierPredicates.Contains(name))
                .ToHashSet(StringComparer.Ordinal);
            var registered = Predicates
                .Where(predicate => predicate.SourceFile == sourceFile)
                .Select(predicate => predicate.GoName)
                .ToHashSet(StringComparer.Ordinal);

            string[] missing = discovered.Except(registered).Order(StringComparer.Ordinal).ToArray();
            string[] extra = registered.Except(discovered).Order(StringComparer.Ordinal).ToArray();
            if (missing.Length != 0 || extra.Length != 0)
            {
                throw new InvalidDataException(
                    $"Predicate inventory mismatch in {sourceFile}: missing=[{string.Join(", ", missing)}], extra=[{string.Join(", ", extra)}].");
            }
        }
    }

    private static string BuildOracleSource(string upstreamDirectory)
    {
        var sources = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["utilities.go"] = File.ReadAllText(Path.Combine(upstreamDirectory, "utilities.go")),
            ["ast_generated.go"] = File.ReadAllText(Path.Combine(upstreamDirectory, "ast_generated.go")),
        };

        string kindSource = File.ReadAllText(Path.Combine(upstreamDirectory, "kind_generated.go"));
        const string packageDeclaration = "package ast";
        int packageIndex = kindSource.IndexOf(packageDeclaration, StringComparison.Ordinal);
        if (packageIndex < 0)
        {
            throw new InvalidDataException("kind_generated.go does not contain the ast package declaration.");
        }

        kindSource = kindSource[..packageIndex]
            + "package main\n\nimport \"fmt\""
            + kindSource[(packageIndex + packageDeclaration.Length)..];

        var builder = new StringBuilder();
        builder.Append(kindSource);
        builder.AppendLine();
        builder.AppendLine();
        builder.AppendLine("const (");
        builder.AppendLine("\tkindFlowSwitchClauseData Kind = KindCount + 1 + iota");
        builder.AppendLine("\tkindFlowReduceLabelData");
        builder.AppendLine(")");
        builder.AppendLine();

        foreach (Predicate predicate in Predicates)
        {
            builder.AppendLine(ExtractFunction(sources[predicate.SourceFile], predicate.GoName));
            builder.AppendLine();
        }

        builder.AppendLine("func main() {");
        builder.AppendLine("\tfor i := -32768; i <= 32767; i++ {");
        builder.AppendLine("\t\tkind := Kind(i)");
        builder.AppendLine("\t\tvar bits uint64");
        for (int index = 0; index < Predicates.Length; index++)
        {
            builder.AppendLine(
                $"\t\tif {Predicates[index].GoName}(kind) {{ bits |= uint64(1) << {index.ToString(CultureInfo.InvariantCulture)} }}");
        }

        builder.AppendLine("\t\tfmt.Printf(\"%016x\\n\", bits)");
        builder.AppendLine("\t}");
        builder.AppendLine("}");
        return builder.ToString();
    }

    private static string ExtractFunction(string source, string functionName)
    {
        string marker = "func " + functionName + "(";
        int searchIndex = 0;
        while (true)
        {
            int start = source.IndexOf(marker, searchIndex, StringComparison.Ordinal);
            if (start < 0)
            {
                throw new InvalidDataException($"Upstream function '{functionName}' was not found.");
            }

            if (start == 0 || source[start - 1] == '\n')
            {
                int openBrace = source.IndexOf('{', start + marker.Length);
                if (openBrace < 0)
                {
                    throw new InvalidDataException($"Upstream function '{functionName}' has no body.");
                }

                int end = FindClosingBrace(source, openBrace);
                return source[start..(end + 1)];
            }

            searchIndex = start + marker.Length;
        }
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
                        throw new InvalidDataException("Unterminated Go block comment.");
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
                    throw new InvalidDataException("Unterminated Go literal while extracting a function.");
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

        throw new InvalidDataException("Unterminated Go function body.");
    }

    private static async Task<string> RunGoOracleAsync(string temporaryDirectory, string oraclePath)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = "go",
            WorkingDirectory = temporaryDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        startInfo.ArgumentList.Add("run");
        startInfo.ArgumentList.Add(oraclePath);
        startInfo.Environment["GO111MODULE"] = "off";
        startInfo.Environment["GOCACHE"] = Path.Combine(temporaryDirectory, "gocache");
        startInfo.Environment["GOMODCACHE"] = Path.Combine(temporaryDirectory, "gomodcache");
        startInfo.Environment["GOPROXY"] = "off";
        startInfo.Environment["GOTOOLCHAIN"] = "local";
        startInfo.Environment["GOWORK"] = "off";

        using var process = new Process { StartInfo = startInfo };
        if (!process.Start())
        {
            throw new InvalidOperationException("Failed to start the Go oracle process.");
        }

        Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync();
        Task<string> stderrTask = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException("The Go oracle did not finish within 60 seconds.");
        }

        string stdout = await stdoutTask;
        string stderr = await stderrTask;
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException($"Go oracle failed with exit code {process.ExitCode}:{Environment.NewLine}{stderr}");
        }

        return stdout;
    }

    private static void VerifyAllValues(string goOutput)
    {
        string[] lines = goOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (lines.Length != 65536)
        {
            throw new InvalidDataException($"Go oracle returned {lines.Length} results instead of 65536.");
        }

        int mismatchCount = 0;
        for (int offset = 0; offset < lines.Length; offset++)
        {
            int rawValue = short.MinValue + offset;
            var kind = (Kind)(short)rawValue;
            ulong actual = 0;
            for (int predicateIndex = 0; predicateIndex < Predicates.Length; predicateIndex++)
            {
                if (Predicates[predicateIndex].Invoke(kind))
                {
                    actual |= 1UL << predicateIndex;
                }
            }

            ulong expected = ulong.Parse(lines[offset], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture);
            if (actual == expected)
            {
                continue;
            }

            mismatchCount++;
            if (mismatchCount <= 20)
            {
                ulong difference = actual ^ expected;
                var mismatchedPredicates = new List<string>();
                for (int predicateIndex = 0; predicateIndex < Predicates.Length; predicateIndex++)
                {
                    if ((difference & (1UL << predicateIndex)) != 0)
                    {
                        mismatchedPredicates.Add(Predicates[predicateIndex].CsName);
                    }
                }

                Console.Error.WriteLine(
                    $"Mismatch at Kind({rawValue.ToString(CultureInfo.InvariantCulture)}): {string.Join(", ", mismatchedPredicates)} (oracle mask {expected:x16}, actual mask {actual:x16}).");
            }
        }

        if (mismatchCount != 0)
        {
            throw new InvalidDataException($"{mismatchCount} Kind values differed from the Go oracle.");
        }
    }

    private sealed record Predicate(
        string GoName,
        string CsName,
        Func<Kind, bool> Invoke,
        string SourceFile);
}
