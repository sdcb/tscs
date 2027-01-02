// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/checker.go,
// checker/types.go, parser/parser.go, binder/binder.go, and compiler/program.go.
// Apache-2.0 modifications: offline differential verifier for object-literal,
// union, nested-property, and index-signature widening over the real Core project.

using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using TypeScriptCS.Ast;
using TypeScriptCS.Binder;
using TypeScriptCS.Checker;
using TypeScriptCS.Core;
using TypeScriptCS.TsPath;
using CheckerType = TypeScriptCS.Checker.Type;
using InternalParser = TypeScriptCS.Parser.Parser;
using TsPathHelpers = TypeScriptCS.TsPath.TsPath;

namespace CheckWidenVerifier;

internal static class Program
{
    private sealed record Fixture(
        string Key,
        string Source,
        string Selector,
        int Index,
        bool Strict = true,
        bool Exact = false,
        string Mode = "",
        int[]? Indices = null);

    private sealed record OracleRequest(
        string Key,
        string Source,
        string Selector,
        int Index,
        bool Strict,
        bool Exact,
        string Mode,
        int[] Indices);

    private static readonly Fixture[] Fixtures =
    [
        new(
            "object.primitives",
            "({ count: 1, label: \"ok\", flag: true });",
            "object",
            0),
        new(
            "object.nested",
            "({ outer: { inner: \"keep\", count: 3 }, tail: 4 });",
            "object",
            0),
        new(
            "object.nestedContext",
            "({ outer: { inner: \"keep\", count: 3 }, tail: 4 });",
            "object",
            0,
            Mode: "context"),
        new(
            "object.duplicateNumeric",
            "({ 2: \"two\", a: 1, a: 2 });",
            "object",
            0),
        new(
            "object.shorthandNonFresh",
            "const n: number = 1; ({ n, fresh: \"x\" });",
            "object",
            0),
        new(
            "object.indexString",
            "let key: string = \"a\"; ({ [key]: 1, plain: \"ok\" });",
            "object",
            0),
        new(
            "object.indexNumber",
            "let key: number = 1; ({ [key]: \"v\", plain: 1 });",
            "object",
            0),
        new(
            "object.spread",
            "const base = { x: 1, hidden: \"h\" }; ({ ...base, y: \"ok\" });",
            "object",
            0),
        new(
            "object.retainFlags",
            "({ js: 1, nested: { x: \"y\" } });",
            "object",
            0,
            Mode: "retainFlags"),
        new(
            "union.basic",
            "({ a: 1, shared: \"x\" }); ({ b: true, shared: 2 });",
            "object",
            0,
            Mode: "union",
            Indices: [0, 1]),
        new(
            "union.nested",
            "({ nested: { a: 1, common: \"x\" } }); " +
            "({ nested: { b: \"y\", common: 2 } });",
            "object",
            0,
            Mode: "union",
            Indices: [0, 2]),
        new(
            "union.threeUndefinedCache",
            "({ a: 1 }); ({ b: 2 }); ({ c: \"z\" });",
            "object",
            0,
            Mode: "sharedUndefined",
            Indices: [0, 1, 2]),
        new(
            "union.nullable",
            "({ a: 1 });",
            "object",
            0,
            Mode: "unionWithNull",
            Indices: [0]),
        new(
            "union.emptyWithObject",
            "({}); ({ a: 1 });",
            "object",
            0,
            Mode: "union",
            Indices: [0, 1]),
        new(
            "union.emptyWithPrimitive",
            "({});",
            "object",
            0,
            Mode: "unionWithNumber",
            Indices: [0]),
        new(
            "union.emptyWithNull",
            "({});",
            "object",
            0,
            Mode: "unionWithNull",
            Indices: [0]),
        new(
            "union.spreadSibling",
            "({ ...{ secret: 1 }, z: \"x\" }); ({ a: 1 });",
            "object",
            0,
            Mode: "union",
            Indices: [0, 2]),
        new(
            "object.looseNull",
            "({ a: 1, b: null });",
            "object",
            0,
            Strict: false),
        new(
            "union.exactOptional",
            "({ a: 1 }); ({ b: 2 });",
            "object",
            0,
            Strict: true,
            Exact: true,
            Mode: "union",
            Indices: [0, 1]),
    ];

    private static async Task<int> Main(string[] args)
    {
        try
        {
            Console.OutputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
            string upstreamInternal = ResolveUpstreamInternal(args);
            (List<string> expected, List<OracleRequest> requests) = BuildExpected();
            List<string> actual = await RunGoOracleAsync(upstreamInternal, requests);
            Compare(expected, actual);

            int identityChecks = VerifyIdentityCaching();
            Console.WriteLine(
                $"PASS check widen: {expected.Count.ToString(CultureInfo.InvariantCulture)} " +
                "Go differential observations cover root and nested object-literal widening, " +
                "union sibling properties, optional omitted properties, nullable constituents, " +
                "empty-object union reduction, computed index signatures, spread exclusions, " +
                "retained flags, strict/exact/loose modes, and root/child identity caching; " +
                $"{identityChecks.ToString(CultureInfo.InvariantCulture)} direct identity checks passed.");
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

    private static (List<string> Lines, List<OracleRequest> Requests) BuildExpected()
    {
        var lines = new List<string>();
        var requests = new List<OracleRequest>();
        foreach (Fixture fixture in Fixtures)
        {
            try
            {
                lines.AddRange(RunFixture(fixture.Key, fixture));
            }
            catch (Exception exception) when (
                exception is InvalidOperationException
                or InvalidDataException
                or NotSupportedException)
            {
                throw new InvalidDataException(
                    $"Fixture '{fixture.Key}' failed: {exception.Message}",
                    exception);
            }

            requests.Add(new OracleRequest(
                fixture.Key,
                fixture.Source,
                fixture.Selector,
                fixture.Index,
                fixture.Strict,
                fixture.Exact,
                fixture.Mode,
                fixture.Indices ?? []));
        }

        return (lines, requests);
    }

    private static List<string> RunFixture(string prefix, Fixture fixture)
    {
        var lines = new List<string>();
        void Emit(string key, object? value)
        {
            string formatted = value switch
            {
                bool boolean => boolean ? "true" : "false",
                IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
                _ => value?.ToString() ?? "<nil>",
            };
            lines.Add(prefix + "." + key + "\t" + formatted);
        }

        SourceFile file = ParseAndBind(fixture.Source);
        Checker checker = NewChecker(fixture.Strict, fixture.Exact, file);
        CheckerType raw;
        if (fixture.Indices is { Length: > 0 } indices)
        {
            var constituents = new List<CheckerType>(indices.Length + 1);
            foreach (int objectIndex in indices)
            {
                constituents.Add(
                    checker.CheckExpression(FindNode(file, "object", objectIndex)));
            }

            if (fixture.Mode == "unionWithNull")
            {
                constituents.Add(checker.NullType!);
            }
            else if (fixture.Mode == "unionWithNumber")
            {
                constituents.Add(checker.NumberType!);
            }

            raw = constituents.Count == 1
                ? constituents[0]
                : checker.GetUnionType([.. constituents]);
        }
        else
        {
            Node node = FindNode(file, fixture.Selector, fixture.Index);
            raw = checker.CheckExpression(node);
        }

        if (fixture.Mode == "retainFlags")
        {
            raw.ObjectFlagsValue |= ObjectFlags.JSLiteral;
        }

        CheckerType widened = checker.GetWidenedType(raw);
        CheckerType repeated = checker.GetWidenedType(raw);
        CheckerType idempotent = checker.GetWidenedType(widened);

        AppendTypeDetails(lines, checker, prefix + ".raw", raw);
        AppendTypeDetails(lines, checker, prefix + ".widened", widened);
        Emit("widened.cacheIdentity", ReferenceEquals(widened, repeated));
        Emit("widened.idempotentIdentity", ReferenceEquals(widened, idempotent));
        CheckerType numberType = checker.NumberType!;
        Emit("primitive.identity", ReferenceEquals(checker.GetWidenedType(numberType), numberType));

        foreach (Symbol prop in checker.GetPropertiesOfObjectType(raw) ?? [])
        {
            string name = Hex(prop.Name());
            Symbol? widenedProp = checker.GetPropertyOfObjectType(widened, prop.Name());
            Emit("symbol." + name + ".same", ReferenceEquals(widenedProp, prop));
        }

        switch (fixture.Mode)
        {
            case "retainFlags":
                Emit("retained.jsLiteral", (widened.ObjectFlags() & ObjectFlags.JSLiteral) != 0);
                Emit(
                    "retained.nonInferrable",
                    (widened.ObjectFlags() & ObjectFlags.NonInferrableType) != 0);
                Emit(
                    "retained.objectLiteral",
                    (widened.ObjectFlags() & ObjectFlags.ObjectLiteral) != 0);
                Emit(
                    "retained.requiresWidening",
                    (widened.ObjectFlags() & ObjectFlags.RequiresWidening) != 0);
                break;
            case "context":
                var root = new WideningContext { Siblings = [raw] };
                CheckerType first = checker.GetWidenedTypeWithContext(raw, root);
                CheckerType second = checker.GetWidenedTypeWithContext(raw, root);
                Emit("context.rootSame", ReferenceEquals(first, second));
                Emit("context.rootCacheAbsent", root.WidenedTypes is null);
                WideningContext child = root.GetChildContext("outer");
                Emit(
                    "context.childReused",
                    ReferenceEquals(child, root.GetChildContext("outer")));
                CheckerType childFirst = checker.GetWidenedTypeWithContext(raw, child);
                CheckerType childSecond = checker.GetWidenedTypeWithContext(raw, child);
                Emit("context.childSame", ReferenceEquals(childFirst, childSecond));
                bool childCached =
                    child.WidenedTypes is not null &&
                    child.WidenedTypes.TryGetValue(raw, out CheckerType? cached) &&
                    ReferenceEquals(cached, childFirst);
                Emit("context.childCached", childCached);
                break;
            case "sharedUndefined":
                var missing = new List<Symbol>();
                foreach (CheckerType member in widened.Types() ?? [])
                {
                    if ((member.Flags() & TypeFlags.Object) == 0)
                    {
                        continue;
                    }

                    Symbol? prop = checker.GetPropertyOfObjectType(member, "c");
                    if (prop is not null && (prop.Flags() & SymbolFlags.Optional) != 0)
                    {
                        missing.Add(prop);
                    }
                }

                bool allSame = missing.Count >= 2;
                for (int index = 1; index < missing.Count; index++)
                {
                    if (!ReferenceEquals(missing[index], missing[0]))
                    {
                        allSame = false;
                        break;
                    }
                }

                Emit("sharedUndefined.count", missing.Count);
                Emit("sharedUndefined.same", allSame);
                break;
        }

        return lines;
    }

    private static void AppendTypeDetails(
        List<string> lines,
        Checker checker,
        string prefix,
        CheckerType type)
    {
        void Emit(string key, object? value)
        {
            string formatted = value switch
            {
                bool boolean => boolean ? "true" : "false",
                IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
                _ => value?.ToString() ?? "<nil>",
            };
            lines.Add(prefix + "." + key + "\t" + formatted);
        }

        Emit("type", DescribeType(checker, type, 0));
        bool composite = (type.Flags() & TypeFlags.UnionOrIntersection) != 0;
        Symbol[]? properties = composite ? null : checker.GetPropertiesOfType(type);
        Emit("property.count", composite || properties is null ? -1 : properties.Length);
        if (!composite && properties is not null)
        {
            for (int index = 0; index < properties.Length; index++)
            {
                Symbol property = properties[index];
                string item = "property." + index.ToString(CultureInfo.InvariantCulture);
                Emit(item + ".name", Hex(property.Name()));
                Emit(item + ".flags", (uint)property.Flags());
                Emit(item + ".checkFlags", (uint)property.CheckFlags());
                Emit(item + ".type", DescribeType(checker, checker.GetTypeOfSymbol(property), 0));
            }
        }

        IndexInfo[]? indexInfos = composite ? null : checker.GetIndexInfosOfType(type);
        Emit("index.count", composite || indexInfos is null ? -1 : indexInfos.Length);
        if (!composite && indexInfos is not null)
        {
            for (int index = 0; index < indexInfos.Length; index++)
            {
                IndexInfo info = indexInfos[index];
                string item = "index." + index.ToString(CultureInfo.InvariantCulture);
                Emit(item + ".key", DescribeType(checker, info.KeyTypeData!, 0));
                Emit(item + ".value", DescribeType(checker, info.ValueTypeData!, 0));
                Emit(item + ".readonly", info.IsReadonlyData);
                Emit(item + ".components", info.Components?.Length ?? 0);
            }
        }
    }

    private static string DescribeType(Checker checker, CheckerType type, int depth)
    {
        var builder = new StringBuilder();
        builder.Append("type(flags=")
            .Append(((uint)type.Flags()).ToString(CultureInfo.InvariantCulture))
            .Append(",obj=")
            .Append(((uint)type.ObjectFlags()).ToString(CultureInfo.InvariantCulture));
        if ((type.Flags() & TypeFlags.Freshable) != 0)
        {
            builder.Append(",fresh=").Append(Bool(Checker.IsFreshLiteralType(type)));
        }

        if ((type.Flags() & TypeFlags.Union) != 0)
        {
            builder.Append(",members=[");
            CheckerType[] members = type.Types() ?? [];
            for (int index = 0; index < members.Length; index++)
            {
                if (index != 0)
                {
                    builder.Append('|');
                }

                builder.Append(DescribeType(checker, members[index], depth + 1));
            }

            builder.Append(']');
        }
        else if ((type.Flags() & TypeFlags.Intersection) != 0)
        {
            builder.Append(",members=[");
            CheckerType[] members = type.Types() ?? [];
            for (int index = 0; index < members.Length; index++)
            {
                if (index != 0)
                {
                    builder.Append('&');
                }

                builder.Append(DescribeType(checker, members[index], depth + 1));
            }

            builder.Append(']');
        }
        else if ((type.Flags() & TypeFlags.Object) != 0)
        {
            if ((type.ObjectFlags() & ObjectFlags.Reference) != 0)
            {
                ObjectFlags targetObjectFlags = type.Target()?.ObjectFlags() ?? ObjectFlags.None;
                builder.Append(",targetObj=")
                    .Append(((uint)targetObjectFlags).ToString(CultureInfo.InvariantCulture))
                    .Append(",args=[");
                CheckerType[] arguments = checker.GetTypeArguments(type) ?? [];
                for (int index = 0; index < arguments.Length; index++)
                {
                    if (index != 0)
                    {
                        builder.Append('|');
                    }

                    builder.Append(DescribeType(checker, arguments[index], depth + 1));
                }

                builder.Append(']');
            }

            if (depth < 2)
            {
                builder.Append(",properties=")
                    .Append(DescribeProperties(checker, type, depth + 1))
                    .Append(",indexInfos=")
                    .Append(DescribeIndexInfos(checker, type, depth + 1));
            }
        }

        builder.Append(')');
        return builder.ToString();
    }

    private static string DescribeProperties(Checker checker, CheckerType type, int depth)
    {
        Symbol[]? properties = checker.GetPropertiesOfType(type);
        if (properties is null)
        {
            return "nil";
        }

        var builder = new StringBuilder();
        builder.Append('[');
        for (int index = 0; index < properties.Length; index++)
        {
            if (index != 0)
            {
                builder.Append(';');
            }

            Symbol property = properties[index];
            builder.Append(Hex(property.Name()))
                .Append(':')
                .Append(((uint)property.Flags()).ToString(CultureInfo.InvariantCulture))
                .Append(':')
                .Append(((uint)property.CheckFlags()).ToString(CultureInfo.InvariantCulture))
                .Append(':')
                .Append(DescribeType(checker, checker.GetTypeOfSymbol(property), depth));
        }

        builder.Append(']');
        return builder.ToString();
    }

    private static string DescribeIndexInfos(Checker checker, CheckerType type, int depth)
    {
        IndexInfo[]? indexInfos = checker.GetIndexInfosOfType(type);
        if (indexInfos is null)
        {
            return "nil";
        }

        var builder = new StringBuilder();
        builder.Append('[');
        for (int index = 0; index < indexInfos.Length; index++)
        {
            if (index != 0)
            {
                builder.Append(';');
            }

            IndexInfo info = indexInfos[index];
            builder.Append(DescribeType(checker, info.KeyTypeData!, depth))
                .Append(':')
                .Append(DescribeType(checker, info.ValueTypeData!, depth))
                .Append(':')
                .Append(Bool(info.IsReadonlyData))
                .Append(':')
                .Append((info.Components?.Length ?? 0).ToString(CultureInfo.InvariantCulture));
        }

        builder.Append(']');
        return builder.ToString();
    }

    private static int VerifyIdentityCaching()
    {
        SourceFile file = ParseAndBind("({ a: 1 });");
        Checker checker = NewChecker(strictNullChecks: true, exactOptional: false, file);
        Node node = FindNode(file, "object", 0);
        CheckerType raw = checker.CheckExpression(node);
        CheckerType first = checker.GetWidenedType(raw);
        CheckerType second = checker.GetWidenedType(raw);
        if (!ReferenceEquals(first, second) ||
            (first.ObjectFlags() & ObjectFlags.RequiresWidening) != 0)
        {
            throw new InvalidDataException(
                "Root widening did not return one cached type without RequiresWidening.");
        }

        CheckerType numberType = checker.NumberType!;
        if (!ReferenceEquals(checker.GetWidenedType(numberType), numberType))
        {
            throw new InvalidDataException("Non-widening primitive changed identity.");
        }

        return 2;
    }

    private static Checker NewChecker(bool strictNullChecks, bool exactOptional, SourceFile file)
    {
        var checker = new Checker
        {
            StrictNullChecks = strictNullChecks,
            ExactOptionalPropertyTypes = exactOptional,
            NoImplicitAny = false,
            UseUnknownInCatchVariables = false,
            LanguageVersion = ScriptTarget.ESNext,
            CompilerOptions = new CompilerOptions(),
        };
        checker.InitializePrimitiveTypes();
        checker.InitializeExpressionTypes();
        checker.InitializeObjectLiteralTypes();
        checker.GlobalObjectType = checker.NewAnonymousType(null, null, null, null, null);
        checker.GlobalFunctionType = checker.NewAnonymousType(null, null, null, null, null);
        checker.GlobalCallableFunctionType = checker.NewAnonymousType(null, null, null, null, null);
        checker.GlobalNewableFunctionType = checker.NewAnonymousType(null, null, null, null, null);
        checker.GlobalStringType = checker.NewAnonymousType(null, null, null, null, null);
        checker.GlobalNumberType = checker.NewAnonymousType(null, null, null, null, null);
        checker.GlobalBigIntType = checker.NewAnonymousType(null, null, null, null, null);
        checker.GlobalBooleanType = checker.NewAnonymousType(null, null, null, null, null);
        checker.GlobalESSymbolType = checker.NewAnonymousType(null, null, null, null, null);
        if (!Ast.IsExternalOrCommonJSModule(file) && file.Locals is not null)
        {
            foreach ((_, Symbol? symbol) in file.Locals.All())
            {
                if (symbol is not null)
                {
                    checker.MergeGlobalSymbol(symbol);
                }
            }
        }

        return checker;
    }

    private static SourceFile ParseAndBind(string source)
    {
        RootedFilePath filePath = TsPathHelpers.RootedFilePathFromNormalized("/oracle/widen.ts");
        var options = new SourceFileParseOptions
        {
            FileName = filePath,
            PathKey = CaseSensitivity.CaseSensitive.PathKey(filePath.AsPath()),
        };
        SourceFile file = InternalParser.ParseSourceFile(options, source, ScriptKind.TS);
        if (file.Diagnostics() is { Length: > 0 } diagnostics)
        {
            throw new InvalidDataException(
                $"Fixture produced {diagnostics.Length.ToString(CultureInfo.InvariantCulture)} parse diagnostics: {source}");
        }

        Binder.BindSourceFile(file);
        return file;
    }

    private static Node FindNode(SourceFile file, string selector, int index)
    {
        Kind kind = selector switch
        {
            "object" => Kind.ObjectLiteralExpression,
            "conditional" => Kind.ConditionalExpression,
            _ => throw new ArgumentException(
                "Unknown node selector '" + selector + "'.",
                nameof(selector)),
        };
        int seen = 0;
        Node? found = null;
        bool Visit(Node current)
        {
            if (current.Kind == kind)
            {
                if (seen == index)
                {
                    found = current;
                    return true;
                }

                seen++;
            }

            return current.ForEachChild(Visit);
        }

        file.AsNode().ForEachChild(Visit);
        return found ?? throw new InvalidDataException(
            $"Selector '{selector}' index {index.ToString(CultureInfo.InvariantCulture)} did not find a node.");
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
            if (File.Exists(Path.Combine(fullPath, "checker", "checker.go")) &&
                File.Exists(Path.Combine(fullPath, "checker", "types.go")) &&
                File.Exists(Path.Combine(fullPath, "binder", "binder.go")))
            {
                return fullPath;
            }
        }

        throw new DirectoryNotFoundException(
            "Upstream internal directory not found. Pass --upstream <tsc/internal>; " +
            "for example --upstream .reference/TypeScript/tsc/internal.");
    }

    private static async Task<List<string>> RunGoOracleAsync(
        string upstreamInternal,
        List<OracleRequest> requests)
    {
        string upstreamRoot = Directory.GetParent(upstreamInternal)?.FullName
            ?? throw new InvalidDataException("Upstream internal directory has no parent.");
        string goSumPath = Path.Combine(upstreamRoot, "go.sum");
        string hookPath = Path.Combine(AppContext.BaseDirectory, "oracle_hook.go");
        string oracleMainPath = Path.Combine(AppContext.BaseDirectory, "oracle", "main.go");
        if (!File.Exists(goSumPath))
        {
            throw new FileNotFoundException("Upstream go.sum was not found.", goSumPath);
        }

        if (!File.Exists(hookPath))
        {
            throw new FileNotFoundException("Oracle hook source was not found.", hookPath);
        }

        if (!File.Exists(oracleMainPath))
        {
            throw new FileNotFoundException("Oracle main source was not found.", oracleMainPath);
        }

        string tempDirectory = Path.Combine(
            Path.GetTempPath(),
            "tscs-checkwiden-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
        Directory.CreateDirectory(tempDirectory);
        try
        {
            string overlayDirectory = Path.Combine(tempDirectory, "overlay");
            Directory.CreateDirectory(overlayDirectory);
            string tempHookPath = Path.Combine(overlayDirectory, "oracle_hook.go");
            File.Copy(hookPath, tempHookPath);
            File.Copy(goSumPath, Path.Combine(tempDirectory, "go.sum"));
            File.Copy(oracleMainPath, Path.Combine(tempDirectory, "main.go"));
            var utf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
            await File.WriteAllTextAsync(
                Path.Combine(tempDirectory, "go.mod"),
                BuildGoModule(upstreamRoot),
                utf8);
            string requestsPath = Path.Combine(tempDirectory, "requests.json");
            await File.WriteAllTextAsync(
                requestsPath,
                JsonSerializer.Serialize(requests),
                utf8);
            string virtualPath = Path.Combine(upstreamInternal, "checker", "zz_tscs_widen_oracle.go")
                .Replace('\\', '/');
            string backingPath = tempHookPath.Replace('\\', '/');
            await File.WriteAllTextAsync(
                Path.Combine(tempDirectory, "overlay.json"),
                "{\"Replace\":{\"" + EscapeJson(virtualPath) + "\":\"" + EscapeJson(backingPath) + "\"}}",
                utf8);

            string output = await RunProcessAsync(
                "go",
                ["run", "-mod=mod", "-overlay", "overlay.json", "."],
                tempDirectory,
                new Dictionary<string, string>
                {
                    ["GOTOOLCHAIN"] = "go1.27.4",
                    ["GOWORK"] = "off",
                    ["GOPROXY"] = "off",
                    ["TSCS_WIDEN_REQUESTS"] = requestsPath,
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
        "module github.com/microsoft/TypeScript/tsc/checkwidenoracle\n\n" +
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
                throw new InvalidDataException(
                    $"Go oracle mismatch at line {(index + 1).ToString(CultureInfo.InvariantCulture)}.\n" +
                    $"C#: {expectedLine ?? "<missing>"}\n" +
                    $"Go: {actualLine ?? "<missing>"}");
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

    private static string Hex(string value) =>
        Convert.ToHexString(Encoding.UTF8.GetBytes(value)).ToLowerInvariant();

    private static string Bool(bool value) => value ? "true" : "false";
}
