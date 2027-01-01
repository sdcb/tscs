// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/checker.go,
// types.go, parser/parser.go, and ast/parseoptions.go.
// Apache-2.0 modifications: offline differential verifier for the TypeScriptCS
// checker type-node slice using real parsed source files and a temporary Go overlay.

using System.Diagnostics;
using System.Globalization;
using System.Text;
using TypeScriptCS.Ast;
using TypeScriptCS.Checker;
using TypeScriptCS.Core;
using TypeScriptCS.TsPath;
using CheckerType = TypeScriptCS.Checker.Type;
using InternalParser = TypeScriptCS.Parser.Parser;
using TsPathHelpers = TypeScriptCS.TsPath.TsPath;

namespace CheckTypeNodesVerifier;

internal static class Program
{
    private enum NodeSelector
    {
        Root,
        TupleFirstElement,
        FunctionReturn,
    }

    private readonly record struct Fixture(
        string Key,
        string Source,
        NodeSelector Selector = NodeSelector.Root);

    private static async Task<int> Main(string[] args)
    {
        try
        {
            Console.OutputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
            string upstreamInternal = ResolveUpstreamInternal(args);
            List<string> expected = BuildExpected();
            List<string> actual = await RunGoOracleAsync(upstreamInternal);
            Compare(expected, actual);
            int explicitFailures = VerifyUnsupportedFailures();

            Console.WriteLine(
                $"PASS checker type nodes: {expected.Count.ToString(CultureInfo.InvariantCulture)} " +
                "differential observations cover real ParseSourceFile spans, primitives, literals, " +
                "unions, intersections, parentheses, readonly, nullable/optional types, and predicates; " +
                $"{explicitFailures.ToString(CultureInfo.InvariantCulture)} unsupported families failed explicitly.");
            return 0;
        }
        catch (Exception exception) when (
            exception is ArgumentException
                or InvalidDataException
                or IOException
                or InvalidOperationException
                or NotSupportedException
                or UnauthorizedAccessException)
        {
            Console.Error.WriteLine(exception.Message);
            return 1;
        }
    }

    private static List<Fixture> Fixtures() =>
    [
        new("primitive.any", "type T = any;"),
        new("primitive.unknown", "type T = unknown;"),
        new("primitive.string", "type T = string;"),
        new("primitive.number", "type T = number;"),
        new("primitive.bigint", "type T = bigint;"),
        new("primitive.boolean", "type T = boolean;"),
        new("primitive.symbol", "type T = symbol;"),
        new("primitive.void", "type T = void;"),
        new("primitive.undefined", "type T = undefined;"),
        new("primitive.null", "type T = null;"),
        new("primitive.never", "type T = never;"),
        new("primitive.object", "type T = object;"),
        new("jsdoc.all", "type T = *;"),
        new("jsdoc.nonNullable", "type T = string!;"),
        new("nullable.prefix", "type T = ?string;"),
        new("nullable.postfix", "type T = string?;"),
        new("nullable.union", "type T = (string | number)?;"),
        new("nullable.member", "type T = number | string?;"),
        new("nullable.null", "type T = null?;"),
        new("optional.tuple", "type T = [string?];", NodeSelector.TupleFirstElement),
        new("readonly.string", "type T = readonly string;"),
        new("literal.string", "type T = \"hello\";"),
        new("literal.stringEscapes", "type T = \"a\\n\\t\\\"\\\\\\u{1F600}\\0\";"),
        new("literal.template", "type T = `hello\\n`;"),
        new("literal.number", "type T = 42;"),
        new("literal.decimal", "type T = 1.5;"),
        new("literal.exponent", "type T = 1e3;"),
        new("literal.hex", "type T = 0xff;"),
        new("literal.negativeNumber", "type T = -42;"),
        new("literal.negativeZero", "type T = -0;"),
        new("literal.negativeDecimal", "type T = -1.5;"),
        new("literal.bigint", "type T = 123n;"),
        new("literal.bigintHex", "type T = 0x10n;"),
        new("literal.negativeBigint", "type T = -0x10n;"),
        new("literal.negativeZeroBigint", "type T = -0n;"),
        new("literal.true", "type T = true;"),
        new("literal.false", "type T = false;"),
        new("literal.null", "type T = null;"),
        new("union.primitive", "type T = string | number;"),
        new("union.literals", "type T = \"b\" | \"a\" | 2 | 1 | null | undefined | true | false;"),
        new("union.redundant", "type T = string | \"x\" | number;"),
        new("union.nested", "type T = (string | number) | boolean;"),
        new("union.duplicate", "type T = string | string;"),
        new("union.never", "type T = never | string;"),
        new("union.nullableMember", "type T = number | string?;"),
        new("intersection.disjoint", "type T = string & number;"),
        new("intersection.narrowLeft", "type T = string & \"a\";"),
        new("intersection.narrowRight", "type T = \"a\" & string;"),
        new("intersection.distribute", "type T = (string | number) & (number | boolean);"),
        new("intersection.nested", "type T = (string & \"a\") & \"a\";"),
        new("intersection.disjointDistribution", "type T = (string | number) & (\"a\" | number);"),
        new("intersection.object", "type T = object & string;"),
        new("intersection.never", "type T = (string & number) & never;"),
        new("parenthesized.string", "type T = (string);"),
        new("parenthesized.double", "type T = ((string | number));"),
        new("predicate.type", "function f(x: any): x is string { return true; }", NodeSelector.FunctionReturn),
        new("predicate.asserts", "function f(x: any): asserts x is string { return; }", NodeSelector.FunctionReturn),
    ];

    private static List<string> BuildExpected()
    {
        var lines = new List<string>();
        void Emit(string key, object? value)
        {
            string text = value switch
            {
                bool boolean => boolean ? "true" : "false",
                IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
                _ => value?.ToString() ?? string.Empty,
            };
            lines.Add(key + "\t" + text);
        }

        void EmitType(string prefix, CheckerType type)
        {
            Emit(prefix + ".id", (uint)type.Id());
            Emit(prefix + ".flags", (uint)type.Flags());
            Emit(prefix + ".objectFlags", (uint)type.ObjectFlags());
            Emit(prefix + ".kind", (byte)type.Kind());
            switch (type.Kind())
            {
                case TypeKind.Intrinsic:
                    Emit(prefix + ".name", type.AsIntrinsicType().IntrinsicName());
                    break;
                case TypeKind.Literal:
                    Emit(prefix + ".value", type.AsLiteralType().ToString());
                    break;
                case TypeKind.Union:
                case TypeKind.Intersection:
                {
                    Emit(prefix + ".aliasNull", type.Alias() is null);
                    CheckerType[] constituents = type.Types() ?? [];
                    Emit(prefix + ".length", constituents.Length);
                    for (int index = 0; index < constituents.Length; index++)
                    {
                        Emit(prefix + $".{index}.id", (uint)constituents[index].Id());
                        Emit(prefix + $".{index}.flags", (uint)constituents[index].Flags());
                    }

                    break;
                }
            }
        }

        foreach (Fixture fixture in Fixtures())
        {
            SourceFile file = ParseSource(fixture.Source);
            Node typeNode = SelectTypeNode(file, fixture.Selector);
            Emit(fixture.Key + ".parse.kind", (short)typeNode.Kind);
            Emit(fixture.Key + ".parse.pos", typeNode.Pos());
            Emit(fixture.Key + ".parse.end", typeNode.End());

            foreach (bool strictNullChecks in new[] { true, false })
            {
                string prefix = fixture.Key + (strictNullChecks ? ".strict" : ".loose");
                var checker = new Checker
                {
                    StrictNullChecks = strictNullChecks,
                    ExactOptionalPropertyTypes = false,
                };
                checker.InitializePrimitiveTypes();
                Emit(prefix + ".baseCount", checker.TypeCount);

                CheckerType first = checker.GetTypeFromTypeNode(typeNode);
                Emit(prefix + ".count", checker.TypeCount);
                EmitType(prefix + ".type", first);

                CheckerType second = checker.GetTypeFromTypeNode(typeNode);
                Emit(prefix + ".repeat.identity", ReferenceEquals(first, second));
                Emit(prefix + ".repeat.count", checker.TypeCount);
            }
        }

        return lines;
    }

    private static SourceFile ParseSource(string source)
    {
        RootedFilePath filePath = TsPathHelpers.RootedFilePathFromNormalized("/oracle/type.ts");
        var options = new SourceFileParseOptions
        {
            FileName = filePath,
            PathKey = CaseSensitivity.CaseSensitive.PathKey(filePath.AsPath()),
        };
        return InternalParser.ParseSourceFile(options, source, ScriptKind.TS);
    }

    private static Node SelectTypeNode(SourceFile file, NodeSelector selector)
    {
        Node statement = file.Statements?.Nodes?[0]
            ?? throw new InvalidOperationException("Parsed fixture has no first statement.");
        return selector switch
        {
            NodeSelector.Root => NodeCasts.AsTypeAliasDeclaration(statement).Type
                ?? throw new InvalidOperationException("Type alias has no type node."),
            NodeSelector.TupleFirstElement => NodeCasts.AsTupleTypeNode(
                NodeCasts.AsTypeAliasDeclaration(statement).Type
                ?? throw new InvalidOperationException("Tuple alias has no type node."))
                .Elements?.Nodes?[0]
                ?? throw new InvalidOperationException("Tuple type has no first element."),
            NodeSelector.FunctionReturn => NodeCasts.AsFunctionDeclaration(statement).Type
                ?? throw new InvalidOperationException("Function has no return type."),
            _ => throw new InvalidOperationException("Unknown node selector."),
        };
    }

    private static int VerifyUnsupportedFailures()
    {
        (string Source, string ExpectedToken)[] cases =
        [
            ("type T = Missing;", "TypeReference"),
            ("type T = string[];", "ArrayType"),
            ("type T = [string];", "TupleType"),
            ("type T = { x: string };", "TypeLiteral"),
            ("type T = `a${string}`;", "TemplateLiteralType"),
            ("type T = keyof string;", "KeyOfKeyword"),
        ];

        foreach ((string source, string expectedToken) in cases)
        {
            SourceFile file = ParseSource(source);
            Node typeNode = SelectTypeNode(file, NodeSelector.Root);
            var checker = new Checker { StrictNullChecks = true };
            checker.InitializePrimitiveTypes();
            try
            {
                _ = checker.GetTypeFromTypeNode(typeNode);
            }
            catch (NotSupportedException exception) when (
                exception.Message.Contains(expectedToken, StringComparison.Ordinal))
            {
                continue;
            }

            throw new InvalidDataException(
                $"Expected explicit NotSupportedException containing '{expectedToken}' for: {source}");
        }

        SourceFile declarationFile = ParseSource("type T = string | number;");
        Node declaration = declarationFile.Statements?.Nodes?[0]
            ?? throw new InvalidOperationException("Declaration fixture has no statement.");
        var declarationChecker = new Checker { StrictNullChecks = true };
        declarationChecker.InitializePrimitiveTypes();
        CheckerType direct = declarationChecker.GetTypeFromTypeNode(
            NodeCasts.AsTypeAliasDeclaration(declaration).Type!);
        CheckerType? attached = declarationChecker.TryGetTypeFromTypeNode(declaration);
        if (!ReferenceEquals(direct, attached))
        {
            throw new InvalidDataException("TryGetTypeFromTypeNode did not preserve the declaration type identity.");
        }

        return cases.Length;
    }

    private static string ResolveUpstreamInternal(string[] args)
    {
        string? explicitPath = null;
        for (int index = 0; index < args.Length; index++)
        {
            if (args[index] == "--upstream" && index + 1 < args.Length)
            {
                explicitPath = args[++index];
            }
            else
            {
                throw new ArgumentException("Usage: --upstream <tsc/internal>");
            }
        }

        IEnumerable<string> candidates = explicitPath is not null
            ? [explicitPath]
            : [
                Path.Combine(Environment.CurrentDirectory, "..", "upstream", "tsc", "internal"),
                Path.Combine(Environment.CurrentDirectory, ".reference", "TypeScript", "tsc", "internal"),
            ];
        foreach (string candidate in candidates)
        {
            string fullPath = Path.GetFullPath(candidate);
            if (File.Exists(Path.Combine(fullPath, "checker", "types.go")) &&
                File.Exists(Path.Combine(fullPath, "checker", "checker.go")) &&
                File.Exists(Path.Combine(fullPath, "parser", "parser.go")))
            {
                return fullPath;
            }
        }

        throw new DirectoryNotFoundException(
            "Upstream internal directory not found. Pass --upstream <tsc/internal>; " +
            "for example --upstream .reference/TypeScript/tsc/internal.");
    }

    private static async Task<List<string>> RunGoOracleAsync(string upstreamInternal)
    {
        string upstreamRoot = Directory.GetParent(upstreamInternal)?.FullName
            ?? throw new InvalidDataException("Upstream internal directory has no parent.");
        string goSumPath = Path.Combine(upstreamRoot, "go.sum");
        string hookPath = Path.Combine(AppContext.BaseDirectory, "oracle_hook.go");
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
            "tscs-checktypenodes-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
        Directory.CreateDirectory(tempDirectory);
        try
        {
            string overlayDirectory = Path.Combine(tempDirectory, "overlay");
            Directory.CreateDirectory(overlayDirectory);
            string tempHookPath = Path.Combine(overlayDirectory, "oracle_hook.go");
            File.Copy(hookPath, tempHookPath);
            File.Copy(goSumPath, Path.Combine(tempDirectory, "go.sum"));
            await File.WriteAllTextAsync(
                Path.Combine(tempDirectory, "go.mod"),
                BuildGoModule(upstreamRoot),
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            await File.WriteAllTextAsync(
                Path.Combine(tempDirectory, "main.go"),
                BuildOracleMain(),
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            string virtualPath = Path.Combine(upstreamInternal, "checker", "zz_tscs_typenodes_oracle.go")
                .Replace('\\', '/');
            string backingPath = tempHookPath.Replace('\\', '/');
            await File.WriteAllTextAsync(
                Path.Combine(tempDirectory, "overlay.json"),
                "{\"Replace\":{\"" + EscapeJson(virtualPath) + "\":\"" + EscapeJson(backingPath) + "\"}}",
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

            string goCommand = Environment.GetEnvironmentVariable("TSCS_GO1274") is { Length: > 0 } resolvedGo
                ? resolvedGo
                : "go";
            string output = await RunProcessAsync(
                goCommand,
                ["run", "-mod=mod", "-overlay", "overlay.json", "."],
                tempDirectory,
                new Dictionary<string, string>
                {
                    ["GOTOOLCHAIN"] = "go1.27.4",
                    ["GOWORK"] = "off",
                    ["GOPROXY"] = "off",
                    ["GOSUMDB"] = "off",
                });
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
        "module github.com/microsoft/TypeScript/tsc/checktypenodesoracle\n\n" +
        "go 1.27\n\n" +
        "require github.com/microsoft/TypeScript/tsc v0.0.0\n\n" +
        $"replace github.com/microsoft/TypeScript/tsc => {upstreamRoot.Replace('\\', '/')}\n";

    private static string BuildOracleMain() =>
        "package main\n\n" +
        "import (\n" +
        "\t\"bufio\"\n" +
        "\t\"fmt\"\n" +
        "\t\"os\"\n\n" +
        "\t\"github.com/microsoft/TypeScript/tsc/internal/checker\"\n" +
        ")\n\n" +
        "func main() {\n" +
        "\tw := bufio.NewWriter(os.Stdout)\n" +
        "\tfor _, line := range checker.RunTSCSCheckTypeNodesOracle() {\n" +
        "\t\tfmt.Fprintln(w, line)\n" +
        "\t}\n" +
        "\tif err := w.Flush(); err != nil {\n" +
        "\t\tpanic(err)\n" +
        "\t}\n" +
        "}\n";

    private static void Compare(IReadOnlyList<string> expected, IReadOnlyList<string> actual)
    {
        int count = Math.Max(expected.Count, actual.Count);
        for (int index = 0; index < count; index++)
        {
            string? expectedLine = index < expected.Count ? expected[index] : null;
            string? actualLine = index < actual.Count ? actual[index] : null;
            if (!string.Equals(expectedLine, actualLine, StringComparison.Ordinal))
            {
                string expectedText = expectedLine ?? "<missing>";
                string actualText = actualLine ?? "<missing>";
                throw new InvalidDataException(
                    $"Go oracle mismatch at line {index + 1}.\nC#: {expectedText}\nGo: {actualText}");
            }
        }
    }

    private static string EscapeJson(string value) => value
        .Replace("\\", "\\\\", StringComparison.Ordinal)
        .Replace("\"", "\\\"", StringComparison.Ordinal);

    private static async Task<string> RunProcessAsync(
        string fileName,
        IEnumerable<string> arguments,
        string workingDirectory,
        IReadOnlyDictionary<string, string> environment)
    {
        var startInfo = new ProcessStartInfo(fileName)
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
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
