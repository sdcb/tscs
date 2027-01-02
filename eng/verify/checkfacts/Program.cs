// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/checker.go
// (getTypeFacts, getTypeFactsWorker, hasTypeFacts, isEmptyObjectType, and
// isFunctionObjectType).
// Apache-2.0 modifications: offline differential verifier for object type facts
// and their structured-member resolution gates.

using System.Diagnostics;
using System.Globalization;
using System.Text;
using TypeScriptCS.Ast;
using TypeScriptCS.Checker;
using Type = TypeScriptCS.Checker.Type;

namespace CheckFactsVerifier;

internal static class Program
{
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
                $"PASS check facts: {expected.Count} differential observations cover object fact " +
                "selection, structured-member resolution gating, function detection, bind subtyping, " +
                "strict/non-strict modes, masked queries, and object unions.");
            return 0;
        }
        catch (Exception exception) when (
            exception is ArgumentException
            or InvalidDataException
            or IOException
            or InvalidOperationException
            or UnauthorizedAccessException)
        {
            Console.Error.WriteLine(exception.Message);
            return 1;
        }
    }

    private static List<string> BuildExpected()
    {
        var lines = new List<string>();
        EmitSuite(lines, strictNullChecks: false);
        EmitSuite(lines, strictNullChecks: true);
        return lines;
    }

    private static void EmitSuite(List<string> lines, bool strictNullChecks)
    {
        string prefix = strictNullChecks ? "strict" : "loose";
        Checker checker = NewChecker(strictNullChecks);

        TypeFacts expectedObjectFacts = strictNullChecks
            ? TypeFacts.ObjectStrictFacts
            : TypeFacts.ObjectFacts;
        TypeFacts expectedEmptyObjectFacts = strictNullChecks
            ? TypeFacts.EmptyObjectStrictFacts
            : TypeFacts.EmptyObjectFacts;
        TypeFacts expectedFunctionFacts = strictNullChecks
            ? TypeFacts.FunctionStrictFacts
            : TypeFacts.FunctionFacts;

        EmitFacts(lines, prefix + ".control.string", checker.GetTypeFacts(checker.StringType!, TypeFacts.All));
        EmitFacts(lines, prefix + ".control.nonPrimitive", checker.GetTypeFacts(checker.NonPrimitiveType!, TypeFacts.All));

        Type empty = MakeAnonymous(checker, "EmptyLiteral");
        EmitFlag(lines, prefix + ".empty.before", IsResolved(empty));
        EmitFacts(lines, prefix + ".empty.earlyMask", checker.GetTypeFacts(empty, TypeFacts.IsUndefinedOrNull));
        EmitFlag(lines, prefix + ".empty.afterEarlyMask", IsResolved(empty));
        Must(!IsResolved(empty), prefix + ".empty.earlyMask.didNotResolve");
        TypeFacts emptyFull = checker.GetTypeFacts(empty, TypeFacts.All);
        EmitFacts(lines, prefix + ".empty.full", emptyFull);
        EmitFlag(lines, prefix + ".empty.afterFull", IsResolved(empty));
        Must(emptyFull == expectedEmptyObjectFacts, prefix + ".empty.full.expected");
        Must(IsResolved(empty), prefix + ".empty.full.resolved");
        EmitFlag(lines, prefix + ".empty.hasFunction", checker.HasTypeFacts(empty, TypeFacts.TypeofEQFunction));
        EmitFlag(lines, prefix + ".empty.hasObject", checker.HasTypeFacts(empty, TypeFacts.TypeofEQObject));
        EmitFacts(lines, prefix + ".empty.maskedFunction", checker.GetTypeFacts(empty, TypeFacts.TypeofEQFunction));

        Type plain = MakeAnonymous(
            checker,
            "PlainLiteral",
            MakeProperty(checker, "value", checker.NumberType!, SymbolFlags.Property, CheckFlags.None));
        EmitFlag(lines, prefix + ".plain.before", IsResolved(plain));
        EmitFacts(lines, prefix + ".plain.earlyMask", checker.GetTypeFacts(plain, TypeFacts.IsUndefinedOrNull));
        EmitFlag(lines, prefix + ".plain.afterEarlyMask", IsResolved(plain));
        Must(!IsResolved(plain), prefix + ".plain.earlyMask.didNotResolve");
        TypeFacts plainFull = checker.GetTypeFacts(plain, TypeFacts.All);
        EmitFacts(lines, prefix + ".plain.full", plainFull);
        EmitFlag(lines, prefix + ".plain.afterFull", IsResolved(plain));
        Must(plainFull == expectedObjectFacts, prefix + ".plain.full.expected");
        Must(IsResolved(plain), prefix + ".plain.full.resolved");
        EmitFlag(lines, prefix + ".plain.hasFunction", checker.HasTypeFacts(plain, TypeFacts.TypeofEQFunction));
        EmitFlag(lines, prefix + ".plain.hasObject", checker.HasTypeFacts(plain, TypeFacts.TypeofEQObject));

        Type plainForFalsy = MakeAnonymous(
            checker,
            "PlainFalsy",
            MakeProperty(checker, "value", checker.StringType!, SymbolFlags.Property, CheckFlags.None));
        EmitFacts(lines, prefix + ".falsy.mask", checker.GetTypeFacts(plainForFalsy, TypeFacts.Falsy));
        EmitFlag(lines, prefix + ".falsy.resolved", IsResolved(plainForFalsy));
        Must(IsResolved(plainForFalsy), prefix + ".falsy.resolvedInvariant");

        Signature interfaceCall = NewSignature(checker);
        Type emptyInterface = MakeResolvedInterface(checker, "EmptyInterface", null, null, null);
        Type callableInterface = MakeResolvedInterface(
            checker,
            "CallableInterface",
            [interfaceCall],
            null,
            null);
        EmitFacts(lines, prefix + ".interface.empty", checker.GetTypeFacts(emptyInterface, TypeFacts.All));
        EmitFacts(lines, prefix + ".interface.callable", checker.GetTypeFacts(callableInterface, TypeFacts.All));
        Must(checker.GetTypeFacts(emptyInterface, TypeFacts.All) == expectedObjectFacts, prefix + ".interface.empty.expected");
        Must(checker.GetTypeFacts(callableInterface, TypeFacts.All) == expectedFunctionFacts, prefix + ".interface.callable.expected");

        Type indexOnly = NewResolvedAnonymous(
            checker,
            null,
            null,
            null,
            [IndexInfo.NewIndexInfo(checker.StringType!, checker.NumberType!, false, null)]);
        EmitFacts(lines, prefix + ".indexOnly.full", checker.GetTypeFacts(indexOnly, TypeFacts.All));
        Must(checker.GetTypeFacts(indexOnly, TypeFacts.All) == expectedObjectFacts, prefix + ".indexOnly.expected");

        Signature callSignature = NewSignature(checker);
        Type callable = NewResolvedAnonymous(checker, null, [callSignature], null, null);
        Signature constructSignature = NewSignature(checker);
        Type constructable = NewResolvedAnonymous(checker, null, null, [constructSignature], null);
        Signature bothCall = NewSignature(checker);
        Signature bothConstruct = NewSignature(checker);
        Type bothCallable = NewResolvedAnonymous(checker, null, [bothCall], [bothConstruct], null);
        EmitFacts(lines, prefix + ".signature.call", checker.GetTypeFacts(callable, TypeFacts.All));
        EmitFacts(lines, prefix + ".signature.construct", checker.GetTypeFacts(constructable, TypeFacts.All));
        EmitFacts(lines, prefix + ".signature.both", checker.GetTypeFacts(bothCallable, TypeFacts.All));
        Must(checker.GetTypeFacts(callable, TypeFacts.All) == expectedFunctionFacts, prefix + ".signature.call.expected");
        Must(checker.GetTypeFacts(constructable, TypeFacts.All) == expectedFunctionFacts, prefix + ".signature.construct.expected");
        Must(checker.GetTypeFacts(bothCallable, TypeFacts.All) == expectedFunctionFacts, prefix + ".signature.both.expected");
        EmitFacts(lines, prefix + ".signature.call.functionMask", checker.GetTypeFacts(callable, TypeFacts.TypeofEQFunction));
        EmitFacts(lines, prefix + ".signature.call.objectMask", checker.GetTypeFacts(callable, TypeFacts.TypeofEQObject));
        EmitFlag(lines, prefix + ".signature.construct.hasFunction", checker.HasTypeFacts(constructable, TypeFacts.TypeofEQFunction));
        EmitFlag(lines, prefix + ".signature.construct.hasObject", checker.HasTypeFacts(constructable, TypeFacts.TypeofEQObject));

        Type evolving = checker.NewObjectType(ObjectFlags.EvolvingArray, null);
        EmitFlag(lines, prefix + ".evolving.before", IsResolved(evolving));
        EmitFacts(lines, prefix + ".evolving.full", checker.GetTypeFacts(evolving, TypeFacts.All));
        EmitFlag(lines, prefix + ".evolving.after", IsResolved(evolving));
        Must(!IsResolved(evolving), prefix + ".evolving.notResolved");
        Must(checker.GetTypeFacts(evolving, TypeFacts.All) == expectedObjectFacts, prefix + ".evolving.expected");
        Signature evolvingSignature = NewSignature(checker);
        Type evolvingCallable = checker.NewObjectType(ObjectFlags.EvolvingArray, null);
        checker.SetStructuredTypeMembers(evolvingCallable, null, [evolvingSignature], null, null);
        EmitFacts(lines, prefix + ".evolving.callable", checker.GetTypeFacts(evolvingCallable, TypeFacts.All));
        Must(checker.GetTypeFacts(evolvingCallable, TypeFacts.All) == expectedObjectFacts, prefix + ".evolving.callable.expected");

        Type anyFunctionLike = MakeAnonymous(checker, "AnyFunctionLike");
        Type? savedAnyFunctionType = checker.AnyFunctionType;
        checker.AnyFunctionType = anyFunctionLike;
        EmitFacts(lines, prefix + ".anyFunction.full", checker.GetTypeFacts(anyFunctionLike, TypeFacts.All));
        EmitFlag(lines, prefix + ".anyFunction.resolved", IsResolved(anyFunctionLike));
        Must(checker.GetTypeFacts(anyFunctionLike, TypeFacts.All) == expectedObjectFacts, prefix + ".anyFunction.expected");
        Must(IsResolved(anyFunctionLike), prefix + ".anyFunction.resolvedInvariant");
        checker.AnyFunctionType = savedAnyFunctionType;

        Type bindOnly = MakeAnonymous(
            checker,
            "BindOnly",
            MakeProperty(checker, "bind", checker.StringType!, SymbolFlags.Property, CheckFlags.None));
        Type bindAndApply = MakeAnonymous(
            checker,
            "BindAndApply",
            MakeProperty(checker, "bind", checker.StringType!, SymbolFlags.Property, CheckFlags.None),
            MakeProperty(checker, "apply", checker.StringType!, SymbolFlags.Property, CheckFlags.None));
        Type bindWrongApply = MakeAnonymous(
            checker,
            "BindWrongApply",
            MakeProperty(checker, "bind", checker.StringType!, SymbolFlags.Property, CheckFlags.None),
            MakeProperty(checker, "apply", checker.NumberType!, SymbolFlags.Property, CheckFlags.None));
        Type applyOnly = MakeAnonymous(
            checker,
            "ApplyOnly",
            MakeProperty(checker, "apply", checker.StringType!, SymbolFlags.Property, CheckFlags.None));
        EmitFacts(lines, prefix + ".bind.only", checker.GetTypeFacts(bindOnly, TypeFacts.All));
        EmitFacts(lines, prefix + ".bind.match", checker.GetTypeFacts(bindAndApply, TypeFacts.All));
        EmitFacts(lines, prefix + ".bind.wrong", checker.GetTypeFacts(bindWrongApply, TypeFacts.All));
        EmitFacts(lines, prefix + ".bind.applyOnly", checker.GetTypeFacts(applyOnly, TypeFacts.All));
        EmitFlag(lines, prefix + ".bind.onlyResolved", IsResolved(bindOnly));
        EmitFlag(lines, prefix + ".bind.matchResolved", IsResolved(bindAndApply));
        EmitFlag(lines, prefix + ".bind.wrongResolved", IsResolved(bindWrongApply));
        Must(checker.GetTypeFacts(bindOnly, TypeFacts.All) == expectedObjectFacts, prefix + ".bind.only.expected");
        Must(checker.GetTypeFacts(bindAndApply, TypeFacts.All) == expectedFunctionFacts, prefix + ".bind.match.expected");
        Must(checker.GetTypeFacts(bindWrongApply, TypeFacts.All) == expectedObjectFacts, prefix + ".bind.wrong.expected");
        Must(checker.GetTypeFacts(applyOnly, TypeFacts.All) == expectedObjectFacts, prefix + ".bind.applyOnly.expected");
        Must(IsResolved(bindOnly) && IsResolved(bindAndApply) && IsResolved(bindWrongApply), prefix + ".bind.resolved");

        Type savedGlobalFunctionType = checker.GlobalFunctionType!;
        checker.GlobalFunctionType = NewResolvedObject(checker);
        Type bindEmptyGlobal = MakeAnonymous(
            checker,
            "BindEmptyGlobal",
            MakeProperty(checker, "bind", checker.StringType!, SymbolFlags.Property, CheckFlags.None));
        EmitFacts(lines, prefix + ".bind.emptyGlobal", checker.GetTypeFacts(bindEmptyGlobal, TypeFacts.All));
        Must(checker.GetTypeFacts(bindEmptyGlobal, TypeFacts.All) == expectedFunctionFacts, prefix + ".bind.emptyGlobal.expected");
        checker.GlobalFunctionType = savedGlobalFunctionType;

        Type unionEmpty = MakeAnonymous(checker, "UnionEmpty");
        Type unionPlain = MakeAnonymous(
            checker,
            "UnionPlain",
            MakeProperty(checker, "item", checker.BooleanType!, SymbolFlags.Property, CheckFlags.None));
        Type objectUnion = checker.NewUnionType(ObjectFlags.None, [unionEmpty, unionPlain]);
        EmitFlag(lines, prefix + ".union.beforeEmpty", IsResolved(unionEmpty));
        EmitFlag(lines, prefix + ".union.beforePlain", IsResolved(unionPlain));
        EmitFacts(lines, prefix + ".union.objects", checker.GetTypeFacts(objectUnion, TypeFacts.All));
        EmitFlag(lines, prefix + ".union.afterEmpty", IsResolved(unionEmpty));
        EmitFlag(lines, prefix + ".union.afterPlain", IsResolved(unionPlain));
        Must(IsResolved(unionEmpty) && IsResolved(unionPlain), prefix + ".union.objects.resolved");

        Type earlyEmpty = MakeAnonymous(checker, "UnionEarlyEmpty");
        Type earlyPlain = MakeAnonymous(
            checker,
            "UnionEarlyPlain",
            MakeProperty(checker, "item", checker.StringType!, SymbolFlags.Property, CheckFlags.None));
        Type earlyUnion = checker.NewUnionType(ObjectFlags.None, [earlyEmpty, earlyPlain]);
        EmitFacts(lines, prefix + ".union.earlyMask", checker.GetTypeFacts(earlyUnion, TypeFacts.IsUndefinedOrNull));
        EmitFlag(lines, prefix + ".union.earlyAfterEmpty", IsResolved(earlyEmpty));
        EmitFlag(lines, prefix + ".union.earlyAfterPlain", IsResolved(earlyPlain));
        Must(!IsResolved(earlyEmpty) && !IsResolved(earlyPlain), prefix + ".union.earlyMask.didNotResolve");

        Type unionStringObject = MakeAnonymous(
            checker,
            "UnionStringObject",
            MakeProperty(checker, "item", checker.NumberType!, SymbolFlags.Property, CheckFlags.None));
        Type stringUnion = checker.NewUnionType(ObjectFlags.None, [unionStringObject, checker.StringType!]);
        EmitFacts(lines, prefix + ".union.string", checker.GetTypeFacts(stringUnion, TypeFacts.All));
        EmitFlag(lines, prefix + ".union.stringObjectResolved", IsResolved(unionStringObject));
        Must(IsResolved(unionStringObject), prefix + ".union.stringObject.resolved");

        Signature unionCall = NewSignature(checker);
        Type unionCallable = NewResolvedAnonymous(checker, null, [unionCall], null, null);
        Type unionFnPlain = MakeAnonymous(
            checker,
            "UnionFunctionPlain",
            MakeProperty(checker, "item", checker.NumberType!, SymbolFlags.Property, CheckFlags.None));
        Type functionUnion = checker.NewUnionType(ObjectFlags.None, [unionCallable, unionFnPlain]);
        EmitFacts(lines, prefix + ".union.functionMask", checker.GetTypeFacts(functionUnion, TypeFacts.TypeofEQFunction));
        EmitFlag(lines, prefix + ".union.functionHas", checker.HasTypeFacts(functionUnion, TypeFacts.TypeofEQFunction));
        EmitFlag(lines, prefix + ".union.functionPlainResolved", IsResolved(unionFnPlain));
        Must(IsResolved(unionFnPlain), prefix + ".union.functionPlain.resolved");

        Type unionNullObject = MakeAnonymous(
            checker,
            "UnionNullObject",
            MakeProperty(checker, "item", checker.NumberType!, SymbolFlags.Property, CheckFlags.None));
        Type nullUnion = checker.NewUnionType(ObjectFlags.None, [unionNullObject, checker.NullType!]);
        EmitFacts(lines, prefix + ".union.null", checker.GetTypeFacts(nullUnion, TypeFacts.All));
        EmitFlag(lines, prefix + ".union.nullObjectResolved", IsResolved(unionNullObject));
        Must(IsResolved(unionNullObject), prefix + ".union.nullObject.resolved");
    }

    private static Checker NewChecker(bool strictNullChecks)
    {
        var checker = new Checker { StrictNullChecks = strictNullChecks };
        checker.InitializePrimitiveTypes();

        Type empty = checker.NewObjectType(ObjectFlags.Anonymous, null);
        checker.SetStructuredTypeMembers(empty, null, null, null, null);
        checker.EmptyObjectType = empty;
        checker.GlobalObjectType = NewResolvedObject(
            checker,
            MakeProperty(checker, "toString", checker.StringType!, SymbolFlags.Property, CheckFlags.None));
        checker.GlobalFunctionType = NewResolvedObject(
            checker,
            MakeProperty(checker, "apply", checker.StringType!, SymbolFlags.Property, CheckFlags.None));
        checker.GlobalCallableFunctionType = NewResolvedObject(
            checker,
            MakeProperty(checker, "call", checker.StringType!, SymbolFlags.Property, CheckFlags.None));
        checker.GlobalNewableFunctionType = NewResolvedObject(
            checker,
            MakeProperty(checker, "construct", checker.StringType!, SymbolFlags.Property, CheckFlags.None));
        checker.GlobalStringType = NewResolvedObject(checker);
        checker.GlobalNumberType = NewResolvedObject(checker);
        checker.GlobalBigIntType = NewResolvedObject(checker);
        checker.GlobalBooleanType = NewResolvedObject(checker);
        checker.GlobalESSymbolType = NewResolvedObject(checker);
        checker.AnyBaseTypeIndexInfo = IndexInfo.NewIndexInfo(
            checker.UnknownType!,
            checker.AnyType!,
            isReadonly: false,
            declaration: null);
        return checker;
    }

    private static Type NewResolvedObject(Checker checker, params Symbol[] properties)
    {
        Type type = checker.NewObjectType(ObjectFlags.Anonymous, null);
        SymbolTable? members = properties.Length == 0 ? null : MakeTable(checker, properties);
        checker.SetStructuredTypeMembers(type, members, null, null, null);
        return type;
    }

    private static Type NewResolvedAnonymous(
        Checker checker,
        SymbolTable? members,
        Signature[]? callSignatures,
        Signature[]? constructSignatures,
        IndexInfo[]? indexInfos)
    {
        Type type = checker.NewObjectType(ObjectFlags.Anonymous, null);
        checker.SetStructuredTypeMembers(type, members, callSignatures, constructSignatures, indexInfos);
        return type;
    }

    private static Type MakeAnonymous(Checker checker, string name, params Symbol[] properties)
    {
        Symbol symbol = checker.NewSymbol(SymbolFlags.TypeLiteral, name);
        SetMembers(symbol, MakeTable(checker, properties));
        return checker.NewObjectType(ObjectFlags.Anonymous, symbol);
    }

    private static Type MakeResolvedInterface(
        Checker checker,
        string name,
        Signature[]? callSignatures,
        Signature[]? constructSignatures,
        IndexInfo[]? indexInfos)
    {
        Symbol symbol = checker.NewSymbol(SymbolFlags.Interface, name);
        SymbolTable members = MakeTable(checker);
        SetMembers(symbol, members);
        Type type = checker.NewObjectType(ObjectFlags.Interface, symbol);
        InterfaceType data = type.AsInterfaceType()!;
        data.BaseTypesResolved = true;
        data.DeclaredMembersResolved = true;
        data.DeclaredMembers = members;
        data.DeclaredCallSignatures = callSignatures;
        data.DeclaredConstructSignatures = constructSignatures;
        data.DeclaredIndexInfos = indexInfos;
        data.Instantiations = new Dictionary<CacheHashKey, Type>();
        checker.SetStructuredTypeMembers(type, members, callSignatures, constructSignatures, indexInfos);
        return type;
    }

    private static Signature NewSignature(Checker checker) =>
        checker.NewSignature(
            SignatureFlags.None,
            declaration: null,
            typeParameters: null,
            thisParameter: null,
            parameters: null,
            resolvedReturnType: checker.StringType,
            resolvedTypePredicate: null,
            minArgumentCount: 0);

    private static Symbol MakeProperty(
        Checker checker,
        string name,
        Type type,
        SymbolFlags flags,
        CheckFlags checkFlags)
    {
        Symbol symbol = checker.NewSymbolEx(flags, name, checkFlags);
        checker.ValueSymbolLinks.Get(symbol).ResolvedType = type;
        return symbol;
    }

    private static SymbolTable MakeTable(Checker checker, params Symbol[] symbols)
    {
        SymbolTable table = SymbolTable.NewSymbolTableWithCapacity(symbols.Length);
        for (int index = 0; index < symbols.Length; index++)
        {
            Symbol symbol = symbols[index];
            table.Set(symbol.Name(), symbol);
        }

        return table;
    }

    private static void SetMembers(Symbol symbol, SymbolTable members) =>
        symbol.SetMembers(members, new SymbolExtraArena());

    private static bool IsResolved(Type type) =>
        (type.ObjectFlags() & ObjectFlags.MembersResolved) != 0;

    private static void EmitFacts(List<string> lines, string key, TypeFacts facts) =>
        Emit(lines, key, (uint)facts);

    private static void EmitFlag(List<string> lines, string key, bool value) =>
        Emit(lines, key, value ? 1u : 0u);

    private static void Emit(List<string> lines, string key, uint value) =>
        lines.Add(key + "\t" + value.ToString(CultureInfo.InvariantCulture));

    private static void Must(bool condition, string key)
    {
        if (!condition)
        {
            throw new InvalidDataException($"C# fixture invariant failed: {key}");
        }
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
                File.Exists(Path.Combine(fullPath, "checker", "utilities.go")))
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
            "tscs-checkfacts-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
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
            string virtualPath = Path.Combine(upstreamInternal, "checker", "zz_tscs_facts_oracle.go")
                .Replace('\\', '/');
            string backingPath = tempHookPath.Replace('\\', '/');
            await File.WriteAllTextAsync(
                Path.Combine(tempDirectory, "overlay.json"),
                "{\"Replace\":{\"" + EscapeJson(virtualPath) + "\":\"" + EscapeJson(backingPath) + "\"}}",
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
        "module github.com/microsoft/TypeScript/tsc/checkfactsoracle\n\n" +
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
        "\tfor _, line := range checker.RunTSCSFactsOracle() {\n" +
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
                throw new InvalidDataException(
                    $"Go oracle mismatch at line {index + 1}.\nC#: {expectedLine ?? "<missing>"}\nGo: {actualLine ?? "<missing>"}");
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
