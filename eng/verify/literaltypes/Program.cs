// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// internal/checker/checker.go and internal/checker/relater.go.
// Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: differential verifier for literal-expression typing,
// signed unary literals, type identity, and independently checked primitive predicates.

using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using TypeScriptCS.Ast;
using TypeScriptCS.Checker;
using TypeScriptCS.Core;
using TypeScriptCS.JsNum;
using TypeScriptCS.Parser;
using Type = TypeScriptCS.Checker.Type;

namespace LiteralTypesVerifier;

internal static class Program
{
    private static readonly string[] ExpressionSourceLines =
    [
        "null;",
        "\"hello\";",
        "\"\";",
        "\"a\\nb\\t\\\"c\\\"\";",
        "'single';",
        "\"é😀\";",
        "`template`;",
        "`line\\nnext`;",
        "0;",
        "42;",
        "42;",
        "1.5;",
        "0x1_f;",
        "0b1010;",
        "0o17;",
        "1e3;",
        "1e999;",
        "9007199254740993;",
        "+0;",
        "-0;",
        "+0;",
        "-0;",
        "+42;",
        "-42;",
        "-42;",
        "-1e999;",
        "1n;",
        "0n;",
        "42n;",
        "0xFFn;",
        "1_000n;",
        "-42n;",
        "-0n;",
        "-0n;",
        "!0;",
        "!1;",
        "!2;",
        "!true;",
        "!false;",
        "!\"\";",
        "!\"x\";",
        "!null;",
        "!0n;",
        "!1n;",
        "~0;",
        "~1n;",
        "~true;",
        "+\"1\";",
        "-\"1\";",
        "+true;",
        "-true;",
        "(1);",
        "((true));",
        "(-1);",
        "-(42);",
        "- -42;",
        "-(42n);",
        "- -42n;",
        "+(-0);",
        "!~true;",
        "!~1n;",
        "!- -42;",
        "false ? \"a\" : 2;",
        "0 ? 1 : 2;",
        "null ? 1 : 2;",
        "0 ? true : false;",
        "0 ? \"x\" : \"y\";",
        "0 ? 1 : 1;",
        "0 ? 1 : - -1;",
        "0 ? \"x\" : -\"x\";",
        "0 ? null : 2;",
        "0 ? 42n : 1n;",
        "0 ? (0 ? \"a\" : 1) : 2;",
        "0 ? !0 : !1;",
        "0 ? typeof 1 : 0;",
        "typeof 1;",
        "typeof \"x\";",
        "typeof null;",
        "typeof true;",
        "typeof -1;",
        "typeof 1n;",
        "typeof (1 - -1);",
        "0 ? typeof 42 : typeof 0;",
        "null!;",
        "1!;",
        "42n!;",
        "\"x\"!;",
        "(0 ? null : 2)!;",
        "((0 ? 1 : 2))!;",
        "(0 ? null : null)!;",
        "typeof 1!;",
        "null!!;",
        "++1;",
        "--1;",
        "++1n;",
        "--1n;",
        "1++;",
        "1--;",
        "1n++;",
        "1n--;",
        "1 + 2;",
        "1 + \"x\";",
        "\"x\" + 1;",
        "true + \"x\";",
        "1n + 2n;",
        "1 - 2;",
        "1n - 2n;",
        "1 * 2;",
        "1 ** 2;",
        "1 / 0;",
        "1 % 2;",
        "1 << 2;",
        "1 >> 2;",
        "1 >>> 2;",
        "1 | 2;",
        "1 ^ 2;",
        "1 & 2;",
        "1 += 2;",
        "1n -= 2n;",
        "1 <<= 2;",
        "1 < 2;",
        "1 <= 2;",
        "1 > 2;",
        "1 >= 2;",
        "1n < 2n;",
        "1n >= 2n;",
        "\"a\" < \"b\";",
        "1 == 1;",
        "1 === 1;",
        "\"a\" != \"a\";",
        "true === true;",
        "null == null;",
        "0 && 2;",
        "\"\" && 2;",
        "false && 2;",
        "1 || 2;",
        "0 || 2;",
        "\"\" || \"x\";",
        "1n || 2n;",
        "true || 2;",
        "null ?? 2;",
        "1 ?? 2;",
        "\"x\" ?? \"y\";",
        "null ?? null;",
        "1 &&= 2;",
        "1 ||= 2;",
        "null ??= 2;",
        "1 = 2;",
        "1, 2;",
        "1 + 2 * 3;",
        "typeof (0 ? 1 : \"x\");",
        "0 ? (1 - 2) : (1 + 2);",
        "0 ? (0 ? 1n : 2n) : 3n;",
    ];

    private static string ExpressionSource => string.Join('\n', ExpressionSourceLines) + "\n";

    private static async Task<int> Main(string[] args)
    {
        try
        {
            Console.OutputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
            string upstreamInternal = ResolveUpstreamInternal(args);
            List<string> expected = BuildExpected();
            List<string> actual = await RunGoOracleAsync(upstreamInternal);
            Compare(expected, actual);

            Console.WriteLine(
                $"PASS literal expressions: {expected.Count} differential observations cover " +
                $"{ExpressionSourceLines.Length} parsed expressions (strict/loose), literals, signed numbers and bigints, " +
                "conditional/typeof/non-null/update/binary results, fresh/regular identity, non-nullable filtering, " +
                "primitive kind checks, assignability, and type facts.");
            return 0;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine(exception.Message);
            return 1;
        }
    }

    private static string ResolveUpstreamInternal(string[] args)
    {
        string? explicitPath = null;
        for (int index = 0; index < args.Length; index++)
        {
            if (args[index] == "--upstream" && index + 1 < args.Length && explicitPath is null)
            {
                explicitPath = args[++index];
            }
            else
            {
                throw new ArgumentException(
                    $"Unknown or incomplete argument '{args[index]}'. Usage: --upstream <tsc/internal>");
            }
        }

        string[] candidates = explicitPath is not null
            ? [explicitPath]
            :
            [
                Path.Combine(Environment.CurrentDirectory, "..", "upstream", "tsc", "internal"),
                Path.Combine(Environment.CurrentDirectory, ".reference", "TypeScript", "tsc", "internal"),
            ];
        foreach (string candidate in candidates)
        {
            string fullPath = Path.GetFullPath(candidate);
            if (File.Exists(Path.Combine(fullPath, "checker", "types.go")) &&
                File.Exists(Path.Combine(fullPath, "checker", "checker.go")) &&
                File.Exists(Path.Combine(fullPath, "checker", "relater.go")) &&
                File.Exists(Path.Combine(fullPath, "parser", "parser.go")))
            {
                return fullPath;
            }
        }

        throw new DirectoryNotFoundException(
            "Upstream internal directory not found. Pass --upstream <tsc/internal>; " +
            "for example --upstream .reference/TypeScript/tsc/internal.");
    }

    private static List<string> BuildExpected()
    {
        var lines = new List<string>();
        SourceFile sourceFile = Parser.ParseSourceFile(default, ExpressionSource, ScriptKind.TS);
        if (sourceFile.Diagnostics() is { Length: > 0 } parseDiagnostics)
        {
            throw new InvalidDataException(
                $"Expression matrix produced {parseDiagnostics.Length} unexpected parser diagnostic(s).");
        }

        Node[] statements = sourceFile.Statements?.Nodes
            ?? throw new InvalidDataException("Parsed expression source has no statement list.");
        var expressions = new List<Node>(statements.Length);
        foreach (Node statement in statements)
        {
            if (statement is not ExpressionStatement { Expression: not null } expressionStatement)
            {
                throw new InvalidDataException(
                    $"Expression matrix contains non-expression statement kind '{statement.Kind}'.");
            }

            expressions.Add(expressionStatement.Expression);
        }

        if (expressions.Count != ExpressionSourceLines.Length)
        {
            throw new InvalidDataException(
                $"Expected {ExpressionSourceLines.Length} expression statements, parsed {expressions.Count}.");
        }

        (string Name, bool Strict)[] modes = [("strict", true), ("loose", false)];
        foreach ((string modeName, bool strict) in modes)
        {
            Checker checker = CreateChecker(strict);
            for (int index = 0; index < expressions.Count; index++)
            {
                Type type = checker.CheckExpression(expressions[index]);
                lines.Add($"expr.{modeName}.{index:D2}\t{DescribeType(type)}");
            }

            lines.Add($"expr.{modeName}.typeCount\t{checker.TypeCount.ToString(CultureInfo.InvariantCulture)}");
        }

        foreach ((string modeName, bool strict) in modes)
        {
            BuildPrimitiveExpected(lines, modeName, strict);
        }

        return lines;
    }

    private static Checker CreateChecker(bool strict)
    {
        var checker = new Checker
        {
            StrictNullChecks = strict,
            ExactOptionalPropertyTypes = false,
        };
        checker.InitializePrimitiveTypes();
        checker.InitializeExpressionTypes();
        return checker;
    }

    private static void BuildPrimitiveExpected(List<string> lines, string modeName, bool strict)
    {
        Checker checker = CreateChecker(strict);
        (string Name, Type Type)[] scene = BuildPrimitiveScene(checker);
        (string Name, TypeFlags Flags)[] kinds =
        [
            ("numberLike", TypeFlags.NumberLike),
            ("bigIntLike", TypeFlags.BigIntLike),
            ("stringLike", TypeFlags.StringLike),
            ("booleanLike", TypeFlags.BooleanLike),
            ("esSymbolLike", TypeFlags.ESSymbolLike),
            ("voidLike", TypeFlags.VoidLike),
            ("primitive", TypeFlags.Primitive),
            ("definitelyFalsy", TypeFlags.DefinitelyFalsy),
            ("unit", TypeFlags.Unit),
            ("never", TypeFlags.Never),
        ];

        foreach ((string name, Type type) in scene)
        {
            lines.Add($"primitive.{modeName}.type.{name}\t{DescribeType(type)}");
        }

        foreach ((string name, Type type) in scene)
        {
            uint facts = (uint)checker.GetTypeFacts(type, TypeFacts.All);
            lines.Add($"primitive.{modeName}.facts.{name}\t{facts.ToString(CultureInfo.InvariantCulture)}");
        }

        foreach ((string name, Type type) in scene)
        {
            foreach ((string kindName, TypeFlags flags) in kinds)
            {
                lines.Add(
                    $"primitive.{modeName}.maybe.{name}.{kindName}\t" +
                    FormatBool(checker.MaybeTypeOfKind(type, flags)));
            }
        }

        foreach ((string name, Type type) in scene)
        {
            foreach ((string kindName, TypeFlags flags) in kinds)
            {
                lines.Add(
                    $"primitive.{modeName}.kindassign.{name}.{kindName}\t" +
                    FormatBool(checker.IsTypeAssignableToKind(type, flags)));
            }
        }

        foreach ((string sourceName, Type sourceType) in scene)
        {
            foreach ((string targetName, Type targetType) in scene)
            {
                lines.Add(
                    $"primitive.{modeName}.assign.{sourceName}.{targetName}\t" +
                    FormatBool(checker.IsTypeAssignableTo(sourceType, targetType)));
            }
        }

        foreach ((string name, Type type) in scene)
        {
            lines.Add(
                $"primitive.{modeName}.unary.{name}\t{DescribeType(checker.GetUnaryResultType(type))}");
        }

        foreach ((string name, Type type) in scene)
        {
            lines.Add(
                $"primitive.{modeName}.base.{name}\t{DescribeType(checker.GetBaseTypeOfLiteralTypeExpression(type))}");
            lines.Add(
                $"primitive.{modeName}.comparisonbase.{name}\t{DescribeType(checker.GetBaseTypeOfLiteralTypeForComparisonExpression(type))}");
            lines.Add(
                $"primitive.{modeName}.falsy.{name}\t{DescribeType(checker.ExtractDefinitelyFalsyTypes(type))}");
            lines.Add(
                $"primitive.{modeName}.truthy.{name}\t{DescribeType(checker.RemoveDefinitelyFalsyTypes(type))}");
        }

        foreach ((string name, Type type) in scene)
        {
            if (strict && (name == "any" || name == "unknown"))
            {
                continue;
            }

            lines.Add(
                $"primitive.{modeName}.nonnullable.{name}\t{DescribeType(checker.GetNonNullableType(type))}");
            lines.Add(
                $"primitive.{modeName}.nullable.{name}\t{FormatBool(checker.IsNullableType(type))}");
        }

        foreach ((string name, Type type) in scene)
        {
            lines.Add(
                $"primitive.{modeName}.nonnullableifneeded.{name}\t{DescribeType(checker.GetNonNullableTypeIfNeeded(type))}");
        }

        lines.Add($"primitive.{modeName}.typeCount\t{checker.TypeCount.ToString(CultureInfo.InvariantCulture)}");
    }

    private static (string Name, Type Type)[] BuildPrimitiveScene(Checker checker)
    {
        double negativeZeroBits = BitConverter.Int64BitsToDouble(unchecked((long)0x8000000000000000UL));
        return
        [
            ("any", checker.AnyType!),
            ("unknown", checker.UnknownType!),
            ("undefined", checker.UndefinedType!),
            ("null", checker.NullType!),
            ("string", checker.StringType!),
            ("number", checker.NumberType!),
            ("bigint", checker.BigIntType!),
            ("boolean", checker.BooleanType!),
            ("symbol", checker.ESSymbolType!),
            ("void", checker.VoidType!),
            ("never", checker.NeverType!),
            ("nonPrimitive", checker.NonPrimitiveType!),
            ("emptyString", checker.EmptyStringType!),
            ("hello", checker.GetStringLiteralType("hello")),
            ("zero", checker.ZeroType!),
            ("one", checker.GetNumberLiteralType(new Number(1))),
            ("negativeZero", checker.GetNumberLiteralType(new Number(negativeZeroBits))),
            ("infinity", checker.GetNumberLiteralType(Number.Inf(1))),
            ("nan", checker.GetNumberLiteralType(Number.NaN())),
            ("bigintZero", checker.ZeroBigIntType!),
            ("bigintOne", checker.GetBigIntLiteralType(PseudoBigInt.NewPseudoBigInt("1", negative: false))),
            ("bigintNegativeOne", checker.GetBigIntLiteralType(PseudoBigInt.NewPseudoBigInt("1", negative: true))),
            ("true", checker.TrueType!),
            ("false", checker.FalseType!),
            ("regularTrue", checker.RegularTrueType!),
            ("regularFalse", checker.RegularFalseType!),
            ("stringOrNumber", checker.GetUnionType([checker.StringType!, checker.NumberType!])),
            ("typeof", checker.TypeOfType!),
            ("stringOrNull", checker.GetUnionType([checker.StringType!, checker.NullType!])),
            ("helloOrNull", checker.GetUnionType([checker.GetStringLiteralType("hello"), checker.NullType!])),
            ("voidOrUndefined", checker.GetUnionType([checker.VoidType!, checker.UndefinedType!])),
            ("helloOrNullOrUndefined", checker.GetUnionType([
                checker.GetStringLiteralType("hello"),
                checker.NullType!,
                checker.UndefinedType!,
            ])),
        ];
    }

    private static string DescribeType(Type type)
    {
        string shape = type.Kind() switch
        {
            TypeKind.Intrinsic => "intrinsic:" + type.AsIntrinsicType().IntrinsicName(),
            TypeKind.Literal => DescribeLiteral(type),
            TypeKind.Union => DescribeUnion(type),
            TypeKind.Intersection => "intersection",
            _ => "other",
        };
        return FormattableString.Invariant(
            $"kind={(int)type.Kind()};flags={(uint)type.Flags()};objectFlags={(uint)type.ObjectFlags()};id={type.Id().Value};shape={shape}");
    }

    private static string DescribeLiteral(Type type)
    {
        string fresh = FormatBool(Checker.IsFreshLiteralType(type));
        uint regular = type.AsLiteralType().RegularType()!.Id().Value;
        if ((type.Flags() & TypeFlags.StringLiteral) != 0)
        {
            string value = Checker.GetStringLiteralValue(type);
            string hex = Convert.ToHexString(Encoding.UTF8.GetBytes(value));
            return $"string:{hex}:fresh={fresh}:regular={regular.ToString(CultureInfo.InvariantCulture)}";
        }

        if ((type.Flags() & TypeFlags.NumberLiteral) != 0)
        {
            Number value = Checker.GetNumberLiteralValue(type);
            ulong bits = BitConverter.DoubleToUInt64Bits(value.Value);
            return $"number:{bits.ToString("X16", CultureInfo.InvariantCulture)}:fresh={fresh}:" +
                   $"regular={regular.ToString(CultureInfo.InvariantCulture)}";
        }

        if ((type.Flags() & TypeFlags.BigIntLiteral) != 0)
        {
            PseudoBigInt value = Checker.GetBigIntLiteralValue(type);
            return $"bigint:{FormatBool(value.Negative)}:{value.Base10Value}:fresh={fresh}:" +
                   $"regular={regular.ToString(CultureInfo.InvariantCulture)}";
        }

        if ((type.Flags() & TypeFlags.BooleanLiteral) != 0)
        {
            bool value = Checker.GetBooleanLiteralValue(type);
            return $"boolean:{FormatBool(value)}:fresh={fresh}:regular={regular.ToString(CultureInfo.InvariantCulture)}";
        }

        return "literal:unknown";
    }

    private static string DescribeUnion(Type type)
    {
        Type[] constituents = type.Types() ?? [];
        var parts = new string[constituents.Length];
        for (int index = 0; index < constituents.Length; index++)
        {
            parts[index] = DescribeType(constituents[index]);
        }

        return "union:[" + string.Join(',', parts) + "]";
    }

    private static string FormatBool(bool value) => value ? "true" : "false";

    private static async Task<List<string>> RunGoOracleAsync(string upstreamInternal)
    {
        string upstreamRoot = Directory.GetParent(upstreamInternal)?.FullName
            ?? throw new InvalidDataException("Upstream internal directory has no parent.");
        string goSumPath = Path.Combine(upstreamRoot, "go.sum");
        string hookPath = Path.Combine(AppContext.BaseDirectory, "oracle.go");
        if (!File.Exists(goSumPath))
        {
            throw new FileNotFoundException("Upstream go.sum was not found.", goSumPath);
        }

        if (!File.Exists(hookPath))
        {
            throw new FileNotFoundException("Oracle hook source was not found.", hookPath);
        }

        string tempDirectory = Path.Combine(
            Path.GetTempPath(),
            "tscs-literaltypes-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
        Directory.CreateDirectory(tempDirectory);
        try
        {
            string overlayDirectory = Path.Combine(tempDirectory, "overlay");
            Directory.CreateDirectory(overlayDirectory);
            string tempHookPath = Path.Combine(overlayDirectory, "oracle.go");
            File.Copy(hookPath, tempHookPath);
            File.Copy(goSumPath, Path.Combine(tempDirectory, "go.sum"));
            await File.WriteAllTextAsync(
                Path.Combine(tempDirectory, "go.mod"),
                BuildGoModule(upstreamRoot),
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            await File.WriteAllTextAsync(
                Path.Combine(tempDirectory, "main.go"),
                OracleMain,
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

            string virtualPath = Path.Combine(upstreamInternal, "checker", "zz_tscs_literaltypes_oracle.go")
                .Replace('\\', '/');
            string backingPath = tempHookPath.Replace('\\', '/');
            string overlayJson = "{\"Replace\":{" +
                JsonSerializer.Serialize(virtualPath) + ":" + JsonSerializer.Serialize(backingPath) + "}}";
            await File.WriteAllTextAsync(
                Path.Combine(tempDirectory, "overlay.json"),
                overlayJson,
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

            string output = await RunProcessAsync(
                "go",
                ["run", "-mod=mod", "-overlay", "overlay.json", "."],
                tempDirectory,
                new Dictionary<string, string>
                {
                    ["GOTOOLCHAIN"] = "go1.27.4",
                    ["GOWORK"] = "off",
                    ["GOPROXY"] = "off",
                },
                JsonSerializer.Serialize(new { source = ExpressionSource }));
            return output.Replace("\r\n", "\n", StringComparison.Ordinal)
                .TrimEnd('\n')
                .Split('\n')
                .ToList();
        }
        finally
        {
            Directory.Delete(tempDirectory, recursive: true);
        }
    }

    private static string BuildGoModule(string upstreamRoot) =>
        "module github.com/microsoft/TypeScript/tsc/literaltypesoracle\n\n" +
        "go 1.27\n\n" +
        "require github.com/microsoft/TypeScript/tsc v0.0.0\n\n" +
        $"replace github.com/microsoft/TypeScript/tsc => {upstreamRoot.Replace('\\', '/')}\n";

    private const string OracleMain = """
        package main

        import (
            "bufio"
            "encoding/json"
            "fmt"
            "os"

            "github.com/microsoft/TypeScript/tsc/internal/checker"
        )

        type request struct {
            Source string `json:"source"`
        }

        func main() {
            var input request
            if err := json.NewDecoder(os.Stdin).Decode(&input); err != nil {
                fmt.Fprintln(os.Stderr, "decode request:", err)
                os.Exit(2)
            }
            lines, err := checker.RunLiteralTypesOracle(input.Source)
            if err != nil {
                fmt.Fprintln(os.Stderr, err)
                os.Exit(2)
            }
            w := bufio.NewWriter(os.Stdout)
            for _, line := range lines {
                fmt.Fprintln(w, line)
            }
            if err := w.Flush(); err != nil {
                fmt.Fprintln(os.Stderr, "flush output:", err)
                os.Exit(2)
            }
        }
        """;

    private static void Compare(IReadOnlyList<string> expected, IReadOnlyList<string> actual)
    {
        int count = Math.Max(expected.Count, actual.Count);
        for (int index = 0; index < count; index++)
        {
            string? expectedLine = index < expected.Count ? expected[index] : null;
            string? actualLine = index < actual.Count ? actual[index] : null;
            if (!string.Equals(expectedLine, actualLine, StringComparison.Ordinal))
            {
                throw new InvalidDataException(
                    $"Go oracle mismatch at line {index + 1}.\nC#: {expectedLine ?? "<missing>"}\nGo: {actualLine ?? "<missing>"}");
            }
        }
    }

    private static async Task<string> RunProcessAsync(
        string fileName,
        IEnumerable<string> arguments,
        string workingDirectory,
        IReadOnlyDictionary<string, string> environment,
        string standardInput)
    {
        var startInfo = new ProcessStartInfo(fileName)
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            StandardInputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (string argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        foreach ((string key, string value) in environment)
        {
            startInfo.Environment[key] = value;
        }

        using Process process = Process.Start(startInfo)
            ?? throw new InvalidOperationException("Failed to start " + fileName);
        Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync();
        Task<string> stderrTask = process.StandardError.ReadToEndAsync();
        await process.StandardInput.WriteAsync(standardInput);
        process.StandardInput.Close();
        await process.WaitForExitAsync();
        string stdout = await stdoutTask;
        string stderr = await stderrTask;
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException(
                $"{fileName} exited with {process.ExitCode.ToString(CultureInfo.InvariantCulture)}: {stderr}");
        }

        return stdout;
    }
}
