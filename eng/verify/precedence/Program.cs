// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream paths: internal/ast/precedence.go, internal/ast/kind_generated.go, internal/parser/parser.go.
// Apache-2.0 modifications: extracts the real Go precedence and associativity functions into an offline oracle and compares the C# slice.

using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;
using TypeScriptCS.Ast;

namespace PrecedenceVerifier;

internal static class Program
{
    private const int MinimumMatrixPrecedence = -2;
    private const int MaximumMatrixPrecedence = 24;
    private const int MatrixPrecedenceCount = MaximumMatrixPrecedence - MinimumMatrixPrecedence + 1;
    private const int MatrixWordCount = 12;
    private const string HexDigits = "0123456789abcdef";

    private static readonly string[] PortedFunctions =
    [
        "GetBinaryOperatorPrecedence",
        "GetOperatorPrecedence",
    ];

    private static readonly string[] DeferredFunctions =
    [
        "getOperator",
        "GetExpressionPrecedence",
        "GetLeftmostExpression",
        "GetTypeNodePrecedence",
    ];

    private static readonly int[] FlagsCorpus =
    [
        0,
        1,
        2,
        3,
        1 << 30,
        (1 << 30) | 1,
        int.MinValue,
        -1,
    ];

    private static readonly Kind[] OperatorCorpus =
    [
        Kind.CommaToken,
        Kind.EqualsToken,
        Kind.PlusToken,
        Kind.AsteriskAsteriskToken,
        Kind.QuestionQuestionToken,
    ];

    private static readonly Kind[] MatrixOperators =
    [
        Kind.AsteriskAsteriskToken,
        Kind.PlusToken,
    ];

    private static readonly string[] MetaGoConstants =
    [
        "OperatorPrecedenceComma",
        "OperatorPrecedenceSpread",
        "OperatorPrecedenceYield",
        "OperatorPrecedenceAssignment",
        "OperatorPrecedenceConditional",
        "OperatorPrecedenceLogicalOR",
        "OperatorPrecedenceLogicalAND",
        "OperatorPrecedenceBitwiseOR",
        "OperatorPrecedenceBitwiseXOR",
        "OperatorPrecedenceBitwiseAND",
        "OperatorPrecedenceEquality",
        "OperatorPrecedenceRelational",
        "OperatorPrecedenceShift",
        "OperatorPrecedenceAdditive",
        "OperatorPrecedenceMultiplicative",
        "OperatorPrecedenceExponentiation",
        "OperatorPrecedenceUnary",
        "OperatorPrecedenceUpdate",
        "OperatorPrecedenceLeftHandSide",
        "OperatorPrecedenceOptionalChain",
        "OperatorPrecedenceMember",
        "OperatorPrecedencePrimary",
        "OperatorPrecedenceParentheses",
        "OperatorPrecedenceLowest",
        "OperatorPrecedenceHighest",
        "OperatorPrecedenceDisallowComma",
        "OperatorPrecedenceCoalesce",
        "OperatorPrecedenceInvalid",
        "TypePrecedenceConditional",
        "TypePrecedenceJSDoc",
        "TypePrecedenceFunction",
        "TypePrecedenceUnion",
        "TypePrecedenceIntersection",
        "TypePrecedenceTypeOperator",
        "TypePrecedencePostfix",
        "TypePrecedenceNonArray",
        "TypePrecedenceLowest",
        "TypePrecedenceHighest",
        "OperatorPrecedenceFlagsNone",
        "OperatorPrecedenceFlagsNewWithoutArguments",
        "OperatorPrecedenceFlagsOptionalChain",
    ];

    private static async Task<int> Main(string[] args)
    {
        try
        {
            VerifyWidths();
            string upstreamDirectory = ResolveUpstreamDirectory(args);
            string parserPath = Path.GetFullPath(Path.Combine(upstreamDirectory, "..", "parser", "parser.go"));
            VerifySourceInventory(upstreamDirectory, parserPath);
            string oracleSource = BuildOracleSource(upstreamDirectory, parserPath);
            string temporaryDirectory = Path.Combine(
                Path.GetTempPath(),
                "tscs-precedence-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));

            Directory.CreateDirectory(temporaryDirectory);
            try
            {
                string oraclePath = Path.Combine(temporaryDirectory, "oracle.go");
                await File.WriteAllTextAsync(oraclePath, oracleSource, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
                string output = await RunGoOracleAsync(temporaryDirectory, oraclePath);
                VerifyOracle(output);
            }
            finally
            {
                Directory.Delete(temporaryDirectory, recursive: true);
            }

            long comparisons = 65536L * 76L
                + (long)MatrixOperators.Length * MatrixPrecedenceCount * MatrixPrecedenceCount
                + MetaGoConstants.Length;
            await Console.Out.WriteLineAsync(
                $"PASS 65536 short Kind values x 76 operator/associativity queries + 1458 matrix + 41 enum values = {comparisons.ToString(CultureInfo.InvariantCulture)} comparisons");
            return 0;
        }
        catch (Exception exception)
        {
            await Console.Error.WriteLineAsync(exception.Message);
            return 1;
        }
    }

    private static void VerifyWidths()
    {
        Equal(4, Unsafe.SizeOf<OperatorPrecedence>(), nameof(OperatorPrecedence));
        Equal(4, Unsafe.SizeOf<TypePrecedence>(), nameof(TypePrecedence));
        Equal(4, Unsafe.SizeOf<OperatorPrecedenceFlags>(), nameof(OperatorPrecedenceFlags));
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

        foreach (string fileName in new[] { "kind_generated.go", "precedence.go" })
        {
            string path = Path.Combine(upstreamDirectory, fileName);
            if (!File.Exists(path))
            {
                throw new FileNotFoundException($"Upstream AST file not found: {path}");
            }
        }

        string parserPath = Path.GetFullPath(Path.Combine(upstreamDirectory, "..", "parser", "parser.go"));
        if (!File.Exists(parserPath))
        {
            throw new FileNotFoundException($"Upstream parser file not found: {parserPath}");
        }

        return upstreamDirectory;
    }

    private static void VerifySourceInventory(string upstreamDirectory, string parserPath)
    {
        string precedenceSource = NormalizeSource(File.ReadAllText(Path.Combine(upstreamDirectory, "precedence.go")));
        MatchCollection matches = Regex.Matches(
            precedenceSource,
            @"^func\s+([A-Za-z_][A-Za-z0-9_]*)\s*\(",
            RegexOptions.Multiline | RegexOptions.CultureInvariant);
        var discovered = matches
            .Select(match => match.Groups[1].Value)
            .ToHashSet(StringComparer.Ordinal);
        var ported = PortedFunctions.ToHashSet(StringComparer.Ordinal);
        var expected = PortedFunctions.Concat(DeferredFunctions).ToHashSet(StringComparer.Ordinal);

        string[] missing = expected.Except(discovered).Order(StringComparer.Ordinal).ToArray();
        string[] extra = discovered.Except(expected).Order(StringComparer.Ordinal).ToArray();
        if (missing.Length != 0 || extra.Length != 0)
        {
            throw new InvalidDataException(
                $"Precedence function inventory mismatch: missing=[{string.Join(", ", missing)}], extra=[{string.Join(", ", extra)}].");
        }

        if (!ported.IsSubsetOf(discovered))
        {
            throw new InvalidDataException("A required node-independent precedence function is missing.");
        }

        string parserSource = NormalizeSource(File.ReadAllText(parserPath));
        string helper = ExtractFunction(parserSource, "shouldConsumeBinaryOperator");
        if (!helper.Contains("KindAsteriskAsteriskToken", StringComparison.Ordinal)
            || !helper.Contains("currentPrecedence", StringComparison.Ordinal))
        {
            throw new InvalidDataException("The upstream binary operator associativity helper has an unexpected shape.");
        }
    }

    private static string BuildOracleSource(string upstreamDirectory, string parserPath)
    {
        string kindSource = NormalizeSource(File.ReadAllText(Path.Combine(upstreamDirectory, "kind_generated.go")));
        string precedenceSource = NormalizeSource(File.ReadAllText(Path.Combine(upstreamDirectory, "precedence.go")));
        string parserSource = NormalizeSource(File.ReadAllText(parserPath));

        const string packageDeclaration = "package ast";
        int packageIndex = kindSource.IndexOf(packageDeclaration, StringComparison.Ordinal);
        if (packageIndex < 0)
        {
            throw new InvalidDataException("kind_generated.go does not contain the ast package declaration.");
        }

        kindSource = kindSource[..packageIndex]
            + "package main\n\nimport (\n\t\"fmt\"\n\t\"strings\"\n)"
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

        builder.AppendLine(ExtractTypeAndConst(precedenceSource, "OperatorPrecedence"));
        builder.AppendLine();
        builder.AppendLine(ExtractTypeAndConst(precedenceSource, "OperatorPrecedenceFlags"));
        builder.AppendLine();
        builder.AppendLine(ExtractTypeAndConst(precedenceSource, "TypePrecedence"));
        builder.AppendLine();

        foreach (string functionName in PortedFunctions)
        {
            builder.AppendLine(ExtractFunction(precedenceSource, functionName));
            builder.AppendLine();
        }

        string associativityHelper = ExtractFunction(parserSource, "shouldConsumeBinaryOperator")
            .Replace("ast.", string.Empty, StringComparison.Ordinal);
        if (associativityHelper.Contains("ast.", StringComparison.Ordinal))
        {
            throw new InvalidDataException("Failed to remove the ast package qualifier from the parser helper.");
        }

        builder.AppendLine(associativityHelper);
        builder.AppendLine();
        builder.AppendLine("const hexDigits = \"0123456789abcdef\"");
        builder.AppendLine();
        builder.AppendLine("func appendCode(builder *strings.Builder, code int) {");
        builder.AppendLine("\tbuilder.WriteByte(hexDigits[code >> 4])");
        builder.AppendLine("\tbuilder.WriteByte(hexDigits[code & 0x0f])");
        builder.AppendLine("}");
        builder.AppendLine();
        AppendOracleMain(builder);
        return builder.ToString();
    }

    private static void AppendOracleMain(StringBuilder builder)
    {
        builder.AppendLine("func main() {");
        builder.Append("\tfmt.Printf(\"META");
        foreach (string _ in MetaGoConstants)
        {
            builder.Append(" %d");
        }

        builder.Append("\\n\"");
        foreach (string constant in MetaGoConstants)
        {
            builder.Append(", int(");
            builder.Append(constant);
            builder.Append(')');
        }

        builder.AppendLine(")");
        builder.AppendLine("\tflags := [...]OperatorPrecedenceFlags{0, 1, 2, 3, 1 << 30, (1 << 30) | 1, -1 << 31, -1}");
        builder.AppendLine("\toperators := [...]Kind{KindCommaToken, KindEqualsToken, KindPlusToken, KindAsteriskAsteriskToken, KindQuestionQuestionToken}");
        builder.AppendLine("\tfor raw := -32768; raw <= 32767; raw++ {");
        builder.AppendLine("\t\tkind := Kind(raw)");
        builder.AppendLine("\t\tbinaryCode := int(GetBinaryOperatorPrecedence(kind)) + 1");
        builder.AppendLine("\t\tvar flagBits uint64");
        builder.AppendLine("\t\tfor i, flag := range flags {");
        builder.AppendLine("\t\t\tcode := uint64(int(GetOperatorPrecedence(KindBinaryExpression, kind, flag)) + 1)");
        builder.AppendLine("\t\t\tflagBits |= code << (5 * i)");
        builder.AppendLine("\t\t}");
        builder.AppendLine("\t\tvar nodeHex strings.Builder");
        builder.AppendLine("\t\tnodeHex.Grow(80)");
        builder.AppendLine("\t\tfor _, op := range operators {");
        builder.AppendLine("\t\t\tfor _, flag := range flags {");
        builder.AppendLine("\t\t\t\tappendCode(&nodeHex, int(GetOperatorPrecedence(kind, op, flag)) + 1)");
        builder.AppendLine("\t\t\t}");
        builder.AppendLine("\t\t}");
        builder.AppendLine("\t\tbinaryPrecedence := GetBinaryOperatorPrecedence(kind)");
        builder.AppendLine("\t\tvar associationMask uint32");
        builder.AppendLine("\t\tfor current := -2; current <= 24; current++ {");
        builder.AppendLine("\t\t\tif shouldConsumeBinaryOperator(kind, binaryPrecedence, OperatorPrecedence(current)) {");
        builder.AppendLine("\t\t\t\tassociationMask |= uint32(1) << (current + 2)");
        builder.AppendLine("\t\t\t}");
        builder.AppendLine("\t\t}");
        builder.AppendLine("\t\tfmt.Printf(\"%02x %016x %s %07x\\n\", binaryCode, flagBits, nodeHex.String(), associationMask)");
        builder.AppendLine("\t}");
        builder.AppendLine("\tmatrixOperators := [...]Kind{KindAsteriskAsteriskToken, KindPlusToken}");
        builder.AppendLine("\tfmt.Print(\"MATRIX\")");
        builder.AppendLine("\tfor _, op := range matrixOperators {");
        builder.AppendLine("\t\tvar words [12]uint64");
        builder.AppendLine("\t\tbit := 0");
        builder.AppendLine("\t\tfor operatorPrecedence := -2; operatorPrecedence <= 24; operatorPrecedence++ {");
        builder.AppendLine("\t\t\tfor currentPrecedence := -2; currentPrecedence <= 24; currentPrecedence++ {");
        builder.AppendLine("\t\t\t\tif shouldConsumeBinaryOperator(op, OperatorPrecedence(operatorPrecedence), OperatorPrecedence(currentPrecedence)) {");
        builder.AppendLine("\t\t\t\t\twords[bit >> 6] |= uint64(1) << (bit & 63)");
        builder.AppendLine("\t\t\t\t}");
        builder.AppendLine("\t\t\t\tbit++");
        builder.AppendLine("\t\t\t}");
        builder.AppendLine("\t\t}");
        builder.AppendLine("\t\tfor _, word := range words {");
        builder.AppendLine("\t\t\tfmt.Printf(\" %016x\", word)");
        builder.AppendLine("\t\t}");
        builder.AppendLine("\t}");
        builder.AppendLine("\tfmt.Println()");
        builder.AppendLine("}");
    }

    private static string ExtractTypeAndConst(string source, string typeName)
    {
        string[] lines = source.Split('\n');
        string prefix = "type " + typeName + " ";
        int start = Array.FindIndex(lines, line => line.StartsWith(prefix, StringComparison.Ordinal));
        if (start < 0)
        {
            throw new InvalidDataException($"Upstream type '{typeName}' was not found.");
        }

        int constStart = -1;
        for (int index = start + 1; index < lines.Length; index++)
        {
            string trimmed = lines[index].Trim();
            if (trimmed.Length == 0 || trimmed.StartsWith("//", StringComparison.Ordinal))
            {
                continue;
            }

            if (trimmed == "const (")
            {
                constStart = index;
                break;
            }

            throw new InvalidDataException($"Upstream type '{typeName}' is not followed by a const block.");
        }

        if (constStart < 0)
        {
            throw new InvalidDataException($"Upstream const block for '{typeName}' was not found.");
        }

        for (int index = constStart + 1; index < lines.Length; index++)
        {
            if (lines[index].Trim() == ")")
            {
                return string.Join("\n", lines[start..(index + 1)]);
            }
        }

        throw new InvalidDataException($"Upstream const block for '{typeName}' was not terminated.");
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

            if (current is '\'' or '"' or '\u0060')
            {
                char quote = current;
                index++;
                while (index < source.Length)
                {
                    if (quote != '\u0060' && source[index] == '\\')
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

    private static void VerifyOracle(string goOutput)
    {
        string[] lines = NormalizeSource(goOutput).Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        const int expectedLineCount = 1 + 65536 + 1;
        if (lines.Length != expectedLineCount)
        {
            throw new InvalidDataException($"Go oracle returned {lines.Length} lines instead of {expectedLineCount}.");
        }

        VerifyMetaLine(lines[0]);
        VerifyMatrixLine(lines[^1]);

        int mismatchCount = 0;
        for (int offset = 0; offset < 65536; offset++)
        {
            int rawValue = short.MinValue + offset;
            var kind = (Kind)(short)rawValue;
            string expected = BuildExpectedLine(kind);
            if (string.Equals(lines[offset + 1], expected, StringComparison.Ordinal))
            {
                continue;
            }

            mismatchCount++;
            if (mismatchCount <= 20)
            {
                Console.Error.WriteLine(
                    $"Mismatch at Kind({rawValue.ToString(CultureInfo.InvariantCulture)}): oracle '{lines[offset + 1]}', actual '{expected}'.");
            }
        }

        if (mismatchCount != 0)
        {
            throw new InvalidDataException($"{mismatchCount} short Kind values differed from the Go oracle.");
        }
    }

    private static void VerifyMetaLine(string line)
    {
        string[] parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0 || parts[0] != "META")
        {
            throw new InvalidDataException("Go oracle did not emit the META line.");
        }

        int[] actual = ExpectedMetaValues();
        if (parts.Length - 1 != actual.Length)
        {
            throw new InvalidDataException($"META value count mismatch: oracle {parts.Length - 1}, actual {actual.Length}.");
        }

        for (int index = 0; index < actual.Length; index++)
        {
            int expected = int.Parse(parts[index + 1], NumberStyles.Integer, CultureInfo.InvariantCulture);
            if (actual[index] != expected)
            {
                throw new InvalidDataException(
                    $"Enum value mismatch for {MetaGoConstants[index]}: oracle {expected}, actual {actual[index]}.");
            }
        }
    }

    private static int[] ExpectedMetaValues()
    {
        return
        [
            (int)OperatorPrecedence.Comma,
            (int)OperatorPrecedence.Spread,
            (int)OperatorPrecedence.Yield,
            (int)OperatorPrecedence.Assignment,
            (int)OperatorPrecedence.Conditional,
            (int)OperatorPrecedence.LogicalOR,
            (int)OperatorPrecedence.LogicalAND,
            (int)OperatorPrecedence.BitwiseOR,
            (int)OperatorPrecedence.BitwiseXOR,
            (int)OperatorPrecedence.BitwiseAND,
            (int)OperatorPrecedence.Equality,
            (int)OperatorPrecedence.Relational,
            (int)OperatorPrecedence.Shift,
            (int)OperatorPrecedence.Additive,
            (int)OperatorPrecedence.Multiplicative,
            (int)OperatorPrecedence.Exponentiation,
            (int)OperatorPrecedence.Unary,
            (int)OperatorPrecedence.Update,
            (int)OperatorPrecedence.LeftHandSide,
            (int)OperatorPrecedence.OptionalChain,
            (int)OperatorPrecedence.Member,
            (int)OperatorPrecedence.Primary,
            (int)OperatorPrecedence.Parentheses,
            (int)OperatorPrecedence.Lowest,
            (int)OperatorPrecedence.Highest,
            (int)OperatorPrecedence.DisallowComma,
            (int)OperatorPrecedence.Coalesce,
            (int)OperatorPrecedence.Invalid,
            (int)TypePrecedence.Conditional,
            (int)TypePrecedence.JSDoc,
            (int)TypePrecedence.Function,
            (int)TypePrecedence.Union,
            (int)TypePrecedence.Intersection,
            (int)TypePrecedence.TypeOperator,
            (int)TypePrecedence.Postfix,
            (int)TypePrecedence.NonArray,
            (int)TypePrecedence.Lowest,
            (int)TypePrecedence.Highest,
            (int)OperatorPrecedenceFlags.None,
            (int)OperatorPrecedenceFlags.NewWithoutArguments,
            (int)OperatorPrecedenceFlags.OptionalChain,
        ];
    }

    private static void VerifyMatrixLine(string line)
    {
        var expected = new StringBuilder("MATRIX");
        foreach (Kind operatorKind in MatrixOperators)
        {
            var words = new ulong[MatrixWordCount];
            int bit = 0;
            for (int operatorPrecedence = MinimumMatrixPrecedence;
                operatorPrecedence <= MaximumMatrixPrecedence;
                operatorPrecedence++)
            {
                for (int currentPrecedence = MinimumMatrixPrecedence;
                    currentPrecedence <= MaximumMatrixPrecedence;
                    currentPrecedence++)
                {
                    if (Ast.ShouldConsumeBinaryOperator(
                        operatorKind,
                        (OperatorPrecedence)operatorPrecedence,
                        (OperatorPrecedence)currentPrecedence))
                    {
                        words[bit >> 6] |= 1UL << (bit & 63);
                    }

                    bit++;
                }
            }

            foreach (ulong word in words)
            {
                expected.Append(' ');
                expected.Append(word.ToString("x16", CultureInfo.InvariantCulture));
            }
        }

        if (!string.Equals(line, expected.ToString(), StringComparison.Ordinal))
        {
            throw new InvalidDataException("The associativity precedence matrix differed from the Go oracle.");
        }
    }

    private static string BuildExpectedLine(Kind kind)
    {
        int binaryCode = (int)Ast.GetBinaryOperatorPrecedence(kind) + 1;
        ulong flagBits = 0;
        for (int index = 0; index < FlagsCorpus.Length; index++)
        {
            int code = (int)Ast.GetOperatorPrecedence(
                Kind.BinaryExpression,
                kind,
                (OperatorPrecedenceFlags)FlagsCorpus[index]) + 1;
            flagBits |= (ulong)code << (5 * index);
        }

        var nodeHex = new StringBuilder(80);
        foreach (Kind operatorKind in OperatorCorpus)
        {
            foreach (int flags in FlagsCorpus)
            {
                int code = (int)Ast.GetOperatorPrecedence(
                    kind,
                    operatorKind,
                    (OperatorPrecedenceFlags)flags) + 1;
                AppendCode(nodeHex, code);
            }
        }

        OperatorPrecedence binaryPrecedence = Ast.GetBinaryOperatorPrecedence(kind);
        uint associationMask = 0;
        for (int current = MinimumMatrixPrecedence; current <= MaximumMatrixPrecedence; current++)
        {
            if (Ast.ShouldConsumeBinaryOperator(kind, binaryPrecedence, (OperatorPrecedence)current))
            {
                associationMask |= 1u << (current + 2);
            }
        }

        return string.Format(
            CultureInfo.InvariantCulture,
            "{0:x2} {1:x16} {2} {3:x7}",
            binaryCode,
            flagBits,
            nodeHex.ToString(),
            associationMask);
    }

    private static void AppendCode(StringBuilder builder, int code)
    {
        if ((uint)code >= 0x20u)
        {
            throw new InvalidDataException($"Precedence code {code} does not fit in two hexadecimal digits.");
        }

        builder.Append(HexDigits[code >> 4]);
        builder.Append(HexDigits[code & 0x0f]);
    }

    private static string NormalizeSource(string source) =>
        source.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');

    private static void Equal(int expected, int actual, string name)
    {
        if (expected != actual)
        {
            throw new InvalidDataException($"{name}: expected size {expected}, got {actual}.");
        }
    }
}
