// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/checker.go,
// types.go, parser/parser.go, binder/binder.go, and ast/utilities.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: offline strict differential verifier for merged
// generic interface type parameters and TS2314 diagnostics over real parsed,
// bound, and globally merged script declarations.

using System.Diagnostics;
using System.Globalization;
using System.Text;
using TypeScriptCS.Ast;
using TypeScriptCS.Binder;
using TypeScriptCS.Checker;
using TypeScriptCS.Core;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.TsPath;
using AstApi = TypeScriptCS.Ast.Ast;
using CheckerType = TypeScriptCS.Checker.Type;
using InternalParser = TypeScriptCS.Parser.Parser;
using TsPathHelpers = TypeScriptCS.TsPath.TsPath;

namespace CheckMergedGenericsVerifier;

internal static class Program
{
    private readonly record struct FixtureSpec(
        string Id,
        string[] Scripts,
        string Target,
        string[] Names);

    private static async Task<int> Main(string[] args)
    {
        try
        {
            Console.OutputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
            string upstreamInternal = ResolveUpstreamInternal(args);
            List<string> actual = RunCSharp(upstreamInternal);
            List<string> expected = await RunGoOracleAsync(upstreamInternal);
            Compare(expected, actual);
            Console.WriteLine(
                "ALL PASSED: Checker/merged generic type parameters " +
                actual.Count.ToString(CultureInfo.InvariantCulture) +
                " observations matched Go, including TS2314 arity diagnostics and bundled Promise declarations");
            return 0;
        }
        catch (Exception exception) when (
            exception is ArgumentException
                or InvalidDataException
                or IOException
                or InvalidOperationException
                or NotSupportedException
                or TimeoutException
                or UnauthorizedAccessException)
        {
            Console.Error.WriteLine(exception);
            return 1;
        }
    }

    private static List<FixtureSpec> Fixtures(string upstreamInternal)
    {
        string libs = Path.Combine(upstreamInternal, "bundled", "libs");
        string[] libraryScripts =
        [
            ReadLibrary(libs, "lib.es5.d.ts"),
            ReadLibrary(libs, "lib.es2015.iterable.d.ts"),
            ReadLibrary(libs, "lib.es2015.symbol.wellknown.d.ts"),
            ReadLibrary(libs, "lib.es2018.promise.d.ts"),
        ];

        return
        [
            new(
                "merged.promise",
                [
                    "interface Promise<T> { readonly __brand: T; }",
                    "interface Promise<T> { then(onfulfilled: (value: T) => void): void; }",
                    "interface Promise<T> { catch(onrejected: (reason: unknown) => void): void; }",
                    "interface Promise<T> { finally(onfinally: () => void): void; }",
                ],
                "export type HtmlEscapedString = string;\n" +
                "export declare function use<T>(promise: Promise<T>): T;\n" +
                "declare let validPromise: Promise<HtmlEscapedString>;\n" +
                "declare let invalidArity: Promise<string, number>;\n" +
                "export function useBody<T>(promise: Promise<T>): T {\n" +
                "  let genericPromise: Promise<T>;\n" +
                "  return promise;\n" +
                "}",
                ["validPromise", "invalidArity", "genericPromise"]),
            new(
                "merged.pair",
                [
                    "interface Pair<T, U> { readonly left: T; }",
                    "interface Pair<T, U> { readonly right: U; }",
                ],
                "export {};\n" +
                "declare let validPair: Pair<string, number>;\n" +
                "declare let invalidPair: Pair<string>;",
                ["validPair", "invalidPair"]),
            new(
                "merged.renamed",
                [
                    "interface Renamed<T> { readonly first: T; }",
                    "interface Renamed<U> { readonly second: U; }",
                ],
                "export {};\n" +
                "declare let twoArguments: Renamed<string, number>;\n" +
                "declare let oneArgument: Renamed<string>;",
                ["twoArguments", "oneArgument"]),
            new(
                "merged.singleFile",
                [
                    "interface Local<T> { readonly value: T; }\n" +
                    "interface Local<T> { readonly second: T; }\n" +
                    "interface Local<T> {}\n" +
                    "interface Local<T> {}",
                ],
                "export {};\n" +
                "declare let validLocal: Local<string>;\n" +
                "declare let invalidLocal: Local<string, number>;",
                ["validLocal", "invalidLocal"]),
            new(
                "library.promise",
                libraryScripts,
                "export {};\n" +
                "declare let libraryPromise: Promise<string>;\n" +
                "declare let libraryPromiseWrong: Promise<string, number>;",
                ["libraryPromise", "libraryPromiseWrong"]),
        ];
    }

    private static string ReadLibrary(string libsDirectory, string fileName)
    {
        string path = Path.Combine(libsDirectory, fileName);
        return File.ReadAllText(path, Encoding.UTF8).Replace("\r\n", "\n", StringComparison.Ordinal);
    }

    private static List<string> RunCSharp(string upstreamInternal)
    {
        var lines = new List<string>();
        foreach (FixtureSpec fixture in Fixtures(upstreamInternal))
        {
            var scriptFiles = new List<SourceFile>(fixture.Scripts.Length);
            for (int index = 0; index < fixture.Scripts.Length; index++)
            {
                string scriptPath = "/oracle/" + fixture.Id + "/script" +
                    index.ToString(CultureInfo.InvariantCulture) + ".ts";
                scriptFiles.Add(ParseAndBind(scriptPath, fixture.Scripts[index]));
            }

            SourceFile targetFile = ParseAndBind("/oracle/" + fixture.Id + "/target.ts", fixture.Target);
            Checker checker = NewChecker(scriptFiles);
            foreach (string name in fixture.Names)
            {
                Node declaration = FindVariableDeclaration(targetFile, name);
                Node typeNode = NodeAccessors.Type(declaration)
                    ?? throw new InvalidOperationException("Variable has no type annotation: " + name);
                string prefix = fixture.Id + "." + name;
                CheckerType type;
                try
                {
                    type = checker.GetTypeFromTypeNode(typeNode);
                }
                catch (Exception exception)
                {
                    throw new InvalidOperationException(
                        "Failed resolving fixture '" + fixture.Id + "' variable '" + name + "'.",
                        exception);
                }

                Emit(lines, prefix + ".type", DescribeType(checker, type, 0));
                if ((type.ObjectFlags() & ObjectFlags.Reference) != 0)
                {
                    Emit(lines, prefix + ".resolvedArgs", DescribeTypes(checker, checker.GetTypeArguments(type)));
                }

                CheckerType[]? typeParameters = checker.GetTypeParametersForTypeReferenceOrImport(typeNode);
                if (typeParameters is { Length: > 0 })
                {
                    Emit(
                        lines,
                        prefix + ".min",
                        checker.GetMinTypeArgumentCount(typeParameters).ToString(CultureInfo.InvariantCulture));
                    Emit(
                        lines,
                        prefix + ".paramCount",
                        typeParameters.Length.ToString(CultureInfo.InvariantCulture));
                    for (int index = 0; index < typeParameters.Length; index++)
                    {
                        string parameterPrefix = prefix + ".param." +
                            index.ToString(CultureInfo.InvariantCulture);
                        Emit(lines, parameterPrefix + ".name", SymbolName(typeParameters[index].SymbolValue));
                        Emit(lines, parameterPrefix + ".type", DescribeType(checker, typeParameters[index], 0));
                    }

                    Emit(
                        lines,
                        prefix + ".effective",
                        DescribeTypes(checker, checker.GetEffectiveTypeArguments(typeNode, typeParameters)));
                }
                else
                {
                    Emit(lines, prefix + ".params", "none");
                }
            }

            Diagnostic[]? diagnostics = checker.GetDiagnosticsForFile(targetFile);
            Emit(
                lines,
                fixture.Id + ".diagnostics",
                (diagnostics?.Length ?? 0).ToString(CultureInfo.InvariantCulture));
            if (diagnostics is not null)
            {
                for (int index = 0; index < diagnostics.Length; index++)
                {
                    Diagnostic diagnostic = diagnostics[index];
                    string diagnosticPrefix = fixture.Id + ".diagnostic." +
                        index.ToString(CultureInfo.InvariantCulture);
                    Emit(lines, diagnosticPrefix + ".file", diagnostic.File()?.FileName.AsString() ?? "<nil>");
                    Emit(lines, diagnosticPrefix + ".code", diagnostic.Code().ToString(CultureInfo.InvariantCulture));
                    Emit(lines, diagnosticPrefix + ".pos", diagnostic.Pos().ToString(CultureInfo.InvariantCulture));
                    Emit(lines, diagnosticPrefix + ".end", diagnostic.End().ToString(CultureInfo.InvariantCulture));
                    Emit(
                        lines,
                        diagnosticPrefix + ".category",
                        ((int)diagnostic.Category()).ToString(CultureInfo.InvariantCulture));
                    Emit(lines, diagnosticPrefix + ".source", diagnostic.Source());
                    Emit(lines, diagnosticPrefix + ".messageKey", diagnostic.MessageKey().Value);
                    string[] messageArgs = diagnostic.MessageArgs() ?? [];
                    Emit(
                        lines,
                        diagnosticPrefix + ".messageArgCount",
                        messageArgs.Length.ToString(CultureInfo.InvariantCulture));
                    for (int argIndex = 0; argIndex < messageArgs.Length; argIndex++)
                    {
                        Emit(
                            lines,
                            diagnosticPrefix + ".messageArg." + argIndex.ToString(CultureInfo.InvariantCulture),
                            messageArgs[argIndex]);
                    }

                    Emit(lines, diagnosticPrefix + ".reportsUnnecessary", BoolText(diagnostic.ReportsUnnecessary()));
                    Emit(lines, diagnosticPrefix + ".reportsDeprecated", BoolText(diagnostic.ReportsDeprecated()));
                    Emit(lines, diagnosticPrefix + ".skippedOnNoEmit", BoolText(diagnostic.SkippedOnNoEmit()));
                    Emit(
                        lines,
                        diagnosticPrefix + ".messageChainCount",
                        (diagnostic.MessageChain()?.Length ?? 0).ToString(CultureInfo.InvariantCulture));
                    Emit(
                        lines,
                        diagnosticPrefix + ".relatedCount",
                        (diagnostic.RelatedInformation()?.Length ?? 0).ToString(CultureInfo.InvariantCulture));
                }
            }
        }

        return lines;
    }

    private static Checker NewChecker(IReadOnlyList<SourceFile> scriptFiles)
    {
        var checker = new Checker
        {
            StrictNullChecks = true,
            ExactOptionalPropertyTypes = false,
        };
        checker.InitializePrimitiveTypes();
        checker.EmptyObjectType ??= checker.NewObjectType(ObjectFlags.Anonymous, null);
        checker.SetStructuredTypeMembers(checker.EmptyObjectType, null, null, null, null);
        _ = checker.EnsureEmptyTypeLiteralType();
        checker.CompilerOptions ??= new CompilerOptions();
        checker.NoImplicitAny = false;
        for (int index = 0; index < scriptFiles.Count; index++)
        {
            SourceFile file = scriptFiles[index];
            if (!AstApi.IsExternalOrCommonJSModule(file) && file.Locals is not null)
            {
                foreach ((string _, Symbol? symbol) in file.Locals.All())
                {
                    if (symbol is not null)
                    {
                        checker.MergeGlobalSymbol(symbol);
                    }
                }
            }
        }

        return checker;
    }

    private static string DescribeTypes(Checker checker, CheckerType[]? types)
    {
        if (types is null || types.Length == 0)
        {
            return "[]";
        }

        var builder = new StringBuilder();
        builder.Append('[');
        for (int index = 0; index < types.Length; index++)
        {
            if (index > 0)
            {
                builder.Append(',');
            }

            builder.Append(DescribeType(checker, types[index], 0));
        }

        builder.Append(']');
        return builder.ToString();
    }

    private static string DescribeType(Checker checker, CheckerType? type, int depth)
    {
        if (type is null)
        {
            return "<nil>";
        }

        uint flags = (uint)type.Flags();
        if (depth >= 6)
        {
            return "D" + ((byte)type.Kind()).ToString(CultureInfo.InvariantCulture) + ":" +
                flags.ToString(CultureInfo.InvariantCulture);
        }

        switch (type.Kind())
        {
            case TypeKind.Intrinsic:
                return "I(" + type.AsIntrinsicType().IntrinsicName() + ";" +
                    flags.ToString(CultureInfo.InvariantCulture) + ")";
            case TypeKind.Literal:
                return "L(" + Escape(type.AsLiteralType().ToString()) + ";" +
                    flags.ToString(CultureInfo.InvariantCulture) + ")";
            case TypeKind.TypeParameter:
                return "TP(" + Escape(SymbolName(type.SymbolValue)) + ";" +
                    flags.ToString(CultureInfo.InvariantCulture) + ")";
            case TypeKind.TypeReference:
            {
                TypeReference reference = type.AsTypeReference()!;
                CheckerType[]? arguments = checker.GetTypeArguments(type);
                return "R(" + flags.ToString(CultureInfo.InvariantCulture) + ")<" +
                    Escape(SymbolName(reference.TargetData?.SymbolValue)) + ">[" +
                    JoinTypes(checker, arguments, depth + 1) + "]";
            }
            case TypeKind.Union:
            case TypeKind.Intersection:
            {
                string prefix = (type.Flags() & TypeFlags.Intersection) != 0 ? "X" : "U";
                return prefix + "(" + flags.ToString(CultureInfo.InvariantCulture) + ")[" +
                    JoinTypes(checker, type.Types(), depth + 1) + "]";
            }
            default:
                return "K(" + ((byte)type.Kind()).ToString(CultureInfo.InvariantCulture) + ";" +
                    flags.ToString(CultureInfo.InvariantCulture) + ")";
        }
    }

    private static string JoinTypes(Checker checker, CheckerType[]? types, int depth)
    {
        if (types is null || types.Length == 0)
        {
            return string.Empty;
        }

        var builder = new StringBuilder();
        for (int index = 0; index < types.Length; index++)
        {
            if (index > 0)
            {
                builder.Append(',');
            }

            builder.Append(DescribeType(checker, types[index], depth));
        }

        return builder.ToString();
    }

    private static string SymbolName(Symbol? symbol)
    {
        if (symbol is null)
        {
            return "<none>";
        }

        return symbol.Name().Replace(AstApi.InternalSymbolNamePrefix, "<internal>", StringComparison.Ordinal);
    }

    private static string Escape(string value) => value
        .Replace("\\", "\\\\", StringComparison.Ordinal)
        .Replace("\t", "\\t", StringComparison.Ordinal)
        .Replace("\n", "\\n", StringComparison.Ordinal)
        .Replace("\r", "\\r", StringComparison.Ordinal)
        .Replace(",", "\\,", StringComparison.Ordinal)
        .Replace("[", "\\[", StringComparison.Ordinal)
        .Replace("]", "\\]", StringComparison.Ordinal);

    private static string BoolText(bool value) => value ? "true" : "false";

    private static void Emit(List<string> lines, string key, string value)
    {
        lines.Add(key + "\t" + value);
    }

    private static SourceFile ParseAndBind(string path, string source)
    {
        RootedFilePath filePath = TsPathHelpers.RootedFilePathFromNormalized(path);
        var options = new SourceFileParseOptions
        {
            FileName = filePath,
            PathKey = CaseSensitivity.CaseSensitive.PathKey(filePath.AsPath()),
        };
        SourceFile file = InternalParser.ParseSourceFile(options, source, ScriptKind.TS);
        Binder.BindSourceFile(file);
        return file;
    }

    private static Node FindVariableDeclaration(SourceFile file, string name)
    {
        Node? found = null;
        bool Visit(Node node)
        {
            if (node.Kind == Kind.VariableDeclaration &&
                NodeAccessors.Name(node) is { Kind: Kind.Identifier } identifier &&
                NodeAccessors.Text(identifier) == name)
            {
                found = node;
                return true;
            }

            return node.ForEachChild(Visit);
        }

        _ = file.AsNode().ForEachChild(Visit);
        return found ?? throw new InvalidOperationException("Variable declaration not found: " + name);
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
            :
            [
                Path.Combine(Environment.CurrentDirectory, "..", "upstream", "tsc", "internal"),
                Path.Combine(Environment.CurrentDirectory, ".reference", "TypeScript", "tsc", "internal"),
            ];
        foreach (string candidate in candidates)
        {
            string fullPath = Path.GetFullPath(candidate);
            if (File.Exists(Path.Combine(fullPath, "checker", "checker.go")) &&
                File.Exists(Path.Combine(fullPath, "bundled", "libs", "lib.es5.d.ts")) &&
                File.Exists(Path.Combine(fullPath, "bundled", "libs", "lib.es2018.promise.d.ts")))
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
            "tscs-checkmergedgenerics-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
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
            string virtualPath = Path.Combine(upstreamInternal, "checker", "zz_tscs_merged_generics_oracle.go")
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
                ["run", "-mod=mod", "-overlay", "overlay.json", ".", upstreamInternal],
                tempDirectory,
                new Dictionary<string, string>
                {
                    ["GOTOOLCHAIN"] = Path.IsPathRooted(goCommand) ? "local" : "go1.27.4",
                    ["GOWORK"] = "off",
                    ["GOPROXY"] = "off",
                    ["GOSUMDB"] = "off",
                });
            var lines = output.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n').ToList();
            if (lines.Count > 0 && lines[^1].Length == 0)
            {
                lines.RemoveAt(lines.Count - 1);
            }

            return lines;
        }
        finally
        {
            Directory.Delete(tempDirectory, recursive: true);
        }
    }

    private static string BuildGoModule(string upstreamRoot) =>
        "module github.com/microsoft/TypeScript/tsc/checkmergedgenericsoracle\n\n" +
        "go 1.27\n\n" +
        "require github.com/microsoft/TypeScript/tsc v0.0.0\n\n" +
        "replace github.com/microsoft/TypeScript/tsc => " + upstreamRoot.Replace('\\', '/') + "\n";

    private static string BuildOracleMain() =>
        "package main\n\n" +
        "import (\n" +
        "\t\"bufio\"\n" +
        "\t\"fmt\"\n" +
        "\t\"os\"\n\n" +
        "\t\"github.com/microsoft/TypeScript/tsc/internal/checker\"\n" +
        ")\n\n" +
        "func main() {\n" +
        "\tif len(os.Args) != 2 { panic(\"usage: oracle <tsc/internal>\") }\n" +
        "\tw := bufio.NewWriter(os.Stdout)\n" +
        "\tfor _, line := range checker.RunTSCSCheckMergedGenericsOracle(os.Args[1]) {\n" +
        "\t\tfmt.Fprintln(w, line)\n" +
        "\t}\n" +
        "\tif err := w.Flush(); err != nil { panic(err) }\n" +
        "}\n";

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
            CreateNoWindow = true,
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
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(180));
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException("The Go merged-generics oracle exceeded 180 seconds.");
        }

        string stdout = await stdoutTask;
        string stderr = await stderrTask;
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException(
                "The Go merged-generics oracle exited with code " +
                process.ExitCode.ToString(CultureInfo.InvariantCulture) + ": " + stderr);
        }

        return stdout;
    }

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
                    "Go merged-generics oracle mismatch at line " +
                    (index + 1).ToString(CultureInfo.InvariantCulture) + ".\nGo: " +
                    (expectedLine ?? "<missing>") + "\nC#: " + (actualLine ?? "<missing>"));
            }
        }
    }
}
