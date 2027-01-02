// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/flow.go and binder/binder.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: differential verifier for the TypeScriptCS checker flow slice.

using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using TypeScriptCS.Ast;
using TypeScriptCS.Binder;
using TypeScriptCS.Checker;
using TypeScriptCS.Core;
using TypeScriptCS.JsNum;
using TypeScriptCS.Parser;
using Type = TypeScriptCS.Checker.Type;

namespace CheckFlowVerifier;

internal static class Program
{
    private sealed record CaseSpec(string Name, bool Strict, string Source);

    private static readonly CaseSpec[] Cases =
    [
        new("assign_literal_number", true,
            "let x: string | number = \"initial\"; x = 1; x;"),
        new("assign_literal_string", true,
            "let x: string | number = 1; x = \"value\"; x;"),
        new("assign_outside_union_keeps_declared", true,
            "let x: string | number = \"initial\"; x = true; x;"),
        new("assign_nonunion_keeps_declared", true,
            "let x: string = \"a\"; x = \"b\"; x;"),
        new("assign_string_literal_union", true,
            "let x: \"a\" | \"b\" = \"a\"; x = \"b\"; x;"),
        new("assign_boolean_literal_union", true,
            "let x: true | false = true; x = false; x;"),
        new("assign_sequential_reassignment", true,
            "let x: string | number = \"a\"; x = 1; x = \"b\"; x;"),
        new("assign_skips_unrelated_variable", true,
            "let x: string | number = \"a\"; let y: string | number = 2; x = 1; x;"),
        new("declaration_initializer_union", true,
            "let x: string | number = \"a\"; x;"),
        new("declaration_initializer_literal", true,
            "let x: \"a\" | \"b\" = \"a\"; x;"),
        new("typeof_string_true", true,
            "let x: string | number; if (typeof x === \"string\") { x; }"),
        new("typeof_string_false", true,
            "let x: string | number; if (typeof x === \"string\") { 0; } else { x; }"),
        new("typeof_number_false", true,
            "let x: string | number; if (typeof x === \"number\") { 0; } else { x; }"),
        new("typeof_reversed_strict", true,
            "let x: string | number; if (\"string\" === typeof x) { x; }"),
        new("typeof_loose_not_equal_else", true,
            "let x: string | number; if (typeof x != \"string\") { 0; } else { x; }"),
        new("null_neq_true", true,
            "let x: string | null; if (x !== null) { x; }"),
        new("null_neq_false", true,
            "let x: string | null; if (x !== null) { 0; } else { x; }"),
        new("null_reversed_neq_true", true,
            "let x: string | null; if (null !== x) { x; }"),
        new("null_loose_neq_true", true,
            "let x: string | null; if (x != null) { x; }"),
        new("null_loose_eq_else", true,
            "let x: string | null; if (x == null) { 0; } else { x; }"),
        new("typeof_undefined_true", true,
            "let x: string | undefined; if (typeof x === \"undefined\") { x; }"),
        new("typeof_undefined_false", true,
            "let x: string | undefined; if (typeof x === \"undefined\") { 0; } else { x; }"),
        new("truthy_string", true,
            "let x: string | null | undefined; if (x) { x; }"),
        new("falsy_nullable", true,
            "let x: string | null | undefined; if (x) { 0; } else { x; }"),
        new("truthy_literal_union", true,
            "let x: \"a\" | \"b\" | \"\"; if (x) { x; }"),
        new("nonnull_parent_restores_declared", true,
            "let x: string | null; if (x === null) { x!; }"),
        new("if_else_merge_literals", true,
            "let x: \"a\" | \"b\" | \"c\"; if (typeof x === \"string\") { x = \"a\"; } else { x = \"b\"; } x;"),
        new("if_else_merge_same_number", true,
            "let x: string | number; if (typeof x === \"string\") { x = 1; } else { x = 2; } x;"),
        new("if_else_merge_declared_union", true,
            "let x: string | number; if (typeof x === \"string\") { x = \"b\"; } else { x = 1; } x;"),
        new("if_without_else_merge", true,
            "let x: string | number; if (typeof x === \"string\") { x = 1; } x;"),
        new("if_without_else_declared_fastpath", true,
            "let x: string | number; if (typeof x === \"string\") { 0; } x;"),
        new("logical_and_condition", true,
            "let x: string | number | undefined; if (x && typeof x === \"string\") { x; }"),
        new("logical_or_condition_true", true,
            "let x: string | number | boolean; if (typeof x === \"string\" || typeof x === \"number\") { x; }"),
        new("logical_or_condition_false", true,
            "let x: string | number | boolean; if (typeof x === \"string\" || typeof x === \"number\") { 0; } else { x; }"),
        new("nested_if_else", true,
            "let x: string | number | boolean; if (typeof x === \"string\") { 0; } else { if (typeof x === \"number\") { x; } }"),
        new("literal_equality_else", true,
            "let x: \"a\" | \"b\"; if (x === \"a\") { 0; } else { x; }"),
        new("compound_assignment_base_type", true,
            "let x: \"a\" | \"b\"; x += \"c\"; x;"),
        new("loose_null_branch_keeps_declared", false,
            "let x: string | null; if (x !== null) { 0; } else { x; }"),
    ];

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
                $"PASS checkflow: {expected.Count.ToString(CultureInfo.InvariantCulture)} differential observations " +
                "cover simple assignment/declaration narrowing, typeof/null/truthiness branches, logical conditions, " +
                "compound assignment, and if/else branch merging over real Binder flow nodes; " +
                $"{explicitFailures.ToString(CultureInfo.InvariantCulture)} unsupported branches failed explicitly.");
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

    private static List<string> BuildExpected()
    {
        var lines = new List<string>(Cases.Length);
        foreach (CaseSpec item in Cases)
        {
            lines.Add(item.Name + "\t" + EvaluateCase(item));
        }

        return lines;
    }

    private static string EvaluateCase(CaseSpec item)
    {
        try
        {
            (Checker checker, Node reference, Type declaredType) = BindCase(item.Source, item.Strict);
            Type result = checker.GetFlowTypeOfReference(reference, declaredType);
            return DescribeType(result);
        }
        catch (Exception exception) when (
            exception is InvalidOperationException or NotSupportedException or InvalidDataException)
        {
            throw new InvalidDataException($"C# case '{item.Name}': {exception.Message}", exception);
        }
    }

    private static (Checker Checker, Node Reference, Type DeclaredType) BindCase(string source, bool strict)
    {
        SourceFile file = Parser.ParseSourceFile(default, source, ScriptKind.TS);
        if (file.Diagnostics() is { Length: > 0 } diagnostics)
        {
            throw new InvalidDataException(
                $"Fixture produced {diagnostics.Length.ToString(CultureInfo.InvariantCulture)} parse diagnostic(s): {source}");
        }

        Binder.BindSourceFile(file);
        var checker = new Checker
        {
            StrictNullChecks = strict,
            ExactOptionalPropertyTypes = false,
        };
        checker.InitializePrimitiveTypes();
        checker.InitializeExpressionTypes();

        Node? declaration = null;
        Node? reference = null;
        var identifiers = new List<Node>();
        void Visit(Node node)
        {
            if (node.Kind == Kind.VariableDeclaration &&
                NodeAccessors.Name(node) is { Kind: Kind.Identifier } name &&
                NodeAccessors.Text(name) == "x" &&
                declaration is null)
            {
                declaration = node;
            }

            if (node.Kind == Kind.Identifier && NodeAccessors.Text(node) == "x")
            {
                identifiers.Add(node);
                reference = node;
            }

            node.ForEachChild(child =>
            {
                Visit(child);
                return false;
            });
        }

        Visit(file);
        bool isTrailingReference = reference?.Parent is not null &&
            (reference.Parent.Kind == Kind.ExpressionStatement ||
             (reference.Parent.Kind == Kind.NonNullExpression &&
              reference.Parent.Parent?.Kind == Kind.ExpressionStatement));
        if (declaration is null || reference is null || !isTrailingReference)
        {
            throw new InvalidDataException("Fixture is missing its x declaration or trailing x reference: " + source);
        }

        Symbol? symbol = NodeAccessors.DeclarationData(declaration)?.Symbol
            ?? throw new InvalidDataException("Bound x declaration has no symbol: " + source);
        foreach (Node identifier in identifiers)
        {
            checker.SymbolNodeLinks.Get(identifier).ResolvedSymbol = symbol;
        }

        Type declaredType = checker.TryGetTypeFromTypeNode(declaration)
            ?? throw new InvalidDataException("Fixture x declaration has no type annotation: " + source);
        return (checker, reference, declaredType);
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
            $"kind={(int)type.Kind()};flags={(uint)type.Flags()};objectFlags={(uint)type.ObjectFlags()};shape={shape}");
    }

    private static string DescribeLiteral(Type type)
    {
        string fresh = FormatBool(Checker.IsFreshLiteralType(type));
        if ((type.Flags() & TypeFlags.StringLiteral) != 0)
        {
            string value = Checker.GetStringLiteralValue(type);
            string hex = Convert.ToHexString(Encoding.UTF8.GetBytes(value));
            return $"string:{hex}:fresh={fresh}";
        }

        if ((type.Flags() & TypeFlags.NumberLiteral) != 0)
        {
            Number value = Checker.GetNumberLiteralValue(type);
            ulong bits = BitConverter.DoubleToUInt64Bits(value.Value);
            return $"number:{bits.ToString("X16", CultureInfo.InvariantCulture)}:fresh={fresh}";
        }

        if ((type.Flags() & TypeFlags.BigIntLiteral) != 0)
        {
            PseudoBigInt value = Checker.GetBigIntLiteralValue(type);
            return $"bigint:{FormatBool(value.Negative)}:{value.Base10Value}:fresh={fresh}";
        }

        if ((type.Flags() & TypeFlags.BooleanLiteral) != 0)
        {
            bool value = Checker.GetBooleanLiteralValue(type);
            return $"boolean:{FormatBool(value)}:fresh={fresh}";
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

    private static int VerifyUnsupportedFailures()
    {
        (string Name, string Source)[] cases =
        [
            ("switch clause", "let x: string | number; switch (x) { case \"a\": x; }"),
            ("loop label", "let x: string | number; while (x) { x; }"),
            ("call condition", "let x: string | number; if (f(x)) { x; }"),
            ("property condition", "let x: string | number; if (x.flag) { x; }"),
            ("array mutation", "let x: string | number; x[0] = \"a\"; x;"),
        ];

        int failures = 0;
        foreach ((string name, string source) in cases)
        {
            (Checker checker, Node reference, Type declaredType) = BindCase(source, strict: true);
            try
            {
                _ = checker.GetFlowTypeOfReference(reference, declaredType);
            }
            catch (NotSupportedException)
            {
                failures++;
                continue;
            }

            throw new InvalidDataException($"Unsupported flow case '{name}' did not fail explicitly.");
        }

        return failures;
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
            if (File.Exists(Path.Combine(fullPath, "checker", "flow.go")) &&
                File.Exists(Path.Combine(fullPath, "binder", "binder.go")) &&
                File.Exists(Path.Combine(fullPath, "parser", "parser.go")))
            {
                return fullPath;
            }
        }

        throw new DirectoryNotFoundException(
            "Upstream internal directory not found. Pass --upstream <tsc/internal>.");
    }

    private static async Task<List<string>> RunGoOracleAsync(string upstreamInternal)
    {
        string upstreamRoot = Directory.GetParent(upstreamInternal)?.FullName
            ?? throw new InvalidDataException("Upstream internal directory has no parent.");
        string goSumPath = Path.Combine(upstreamRoot, "go.sum");
        string hookPath = Path.Combine(AppContext.BaseDirectory, "oracle_hook.go");
        string mainPath = Path.Combine(AppContext.BaseDirectory, "oracle", "main.go");
        if (!File.Exists(goSumPath) || !File.Exists(hookPath) || !File.Exists(mainPath))
        {
            throw new FileNotFoundException("Oracle hook, main source, or upstream go.sum was not found.");
        }

        string tempDirectory = Path.Combine(
            Path.GetTempPath(),
            "tscs-checkflow-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
        Directory.CreateDirectory(tempDirectory);
        try
        {
            string overlayDirectory = Path.Combine(tempDirectory, "overlay");
            string goDirectory = Path.Combine(tempDirectory, "oracle");
            Directory.CreateDirectory(overlayDirectory);
            Directory.CreateDirectory(goDirectory);
            string tempHookPath = Path.Combine(overlayDirectory, "oracle_hook.go");
            File.Copy(hookPath, tempHookPath);
            File.Copy(mainPath, Path.Combine(goDirectory, "main.go"));
            File.Copy(goSumPath, Path.Combine(tempDirectory, "go.sum"));
            await File.WriteAllTextAsync(
                Path.Combine(tempDirectory, "go.mod"),
                BuildGoModule(upstreamRoot),
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

            string virtualPath = Path.Combine(upstreamInternal, "checker", "zz_tscs_checkflow_oracle.go")
                .Replace('\\', '/');
            string backingPath = tempHookPath.Replace('\\', '/');
            string overlayJson = "{\"Replace\":{" +
                JsonSerializer.Serialize(virtualPath) + ":" + JsonSerializer.Serialize(backingPath) + "}}";
            await File.WriteAllTextAsync(
                Path.Combine(tempDirectory, "overlay.json"),
                overlayJson,
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

            string request = JsonSerializer.Serialize(
                Cases,
                new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });
            string output = await RunProcessAsync(
                "go",
                ["run", "-mod=mod", "-overlay", "../overlay.json", "."],
                goDirectory,
                new Dictionary<string, string>
                {
                    ["GOTOOLCHAIN"] = "go1.27.4",
                    ["GOWORK"] = "off",
                    ["GOPROXY"] = "off",
                },
                request);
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
        "module github.com/microsoft/TypeScript/tsc/checkfloworacle\n\n" +
        "go 1.27\n\n" +
        "require github.com/microsoft/TypeScript/tsc v0.0.0\n\n" +
        $"replace github.com/microsoft/TypeScript/tsc => {upstreamRoot.Replace('\\', '/')}\n";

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

    private static string FormatBool(bool value) => value ? "true" : "false";
}
