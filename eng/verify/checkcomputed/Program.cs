// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/checker.go,
// checker/types.go, checker/utilities.go, binder/binder.go, and parser/parser.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: standalone differential verifier for the
// Checker computed-property symbol and late-binding slice. Curated fixtures
// exercise interface, class, type-literal, object-literal, computed index
// signature, accessor merging, duplicate conflict, and diagnostic paths against
// a temporary Go overlay of the pinned upstream checker.

using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using TypeScriptCS.Ast;
using TypeScriptCS.Binder;
using TypeScriptCS.Checker;
using TypeScriptCS.Core;
using TypeScriptCS.TsPath;
using AstApi = TypeScriptCS.Ast.Ast;
using CheckerType = TypeScriptCS.Checker.Type;
using Diagnostic = TypeScriptCS.Ast.Diagnostic;
using InternalParser = TypeScriptCS.Parser.Parser;
using TsPathHelpers = TypeScriptCS.TsPath.TsPath;

namespace CheckComputedVerifier;

internal static class Program
{
    private sealed record Fixture(
        string Key,
        string Source,
        string Container,
        string Target,
        int ObjectIndex = -1,
        bool IncludeTypes = true,
        bool IncludeExports = false);

    private sealed record OracleRequest(
        string Key,
        string Source,
        string Container,
        string Target,
        int ObjectIndex,
        bool Strict,
        bool IncludeTypes,
        bool IncludeExports,
        int ContainerIndex = -1);

    private sealed class CorpusReport
    {
        internal string Label = string.Empty;
        internal string Root = string.Empty;
        internal int Files;
        internal int Parsed;
        internal int Candidates;
        internal int Compared;
        internal int Skipped;
        internal readonly SortedDictionary<string, int> SkipReasons = new(StringComparer.Ordinal);
        internal readonly List<string> ComparedSamples = new();
    }

    private static Fixture[] Fixtures() =>
    [
        new("interface.literalEarly", "interface I { [\"lit\"]: number; [2]: string; plain: boolean; }", "interface", "I"),
        new("interface.identifierLiteral", "const key: \"a\" = \"a\"; interface I { [key]: number; }", "interface", "I"),
        new("interface.identifierNumeric", "const key: 2 = 2; interface I { [key]: string; }", "interface", "I"),
        new("interface.uniqueSymbol", "declare const sym: unique symbol; interface I { [sym]: number; }", "interface", "I"),
        new("interface.enumPropertyAccess", "enum E { A = 1, B = \"b\" } interface I { [E.A]: number; [E.B]: string; }", "interface", "I"),
        new("interface.multipleSameName", "declare const a: \"x\"; declare const b: \"x\"; interface I { [a]: number; [b]: string; }", "interface", "I"),
        new("interface.methodVsPropertyConflict", "enum E { X = \"x\" } interface I { [E.X](): void; [E.X]: number; }", "interface", "I", IncludeTypes: false),
        new("interface.indexString", "declare const key: string; interface I { [key]: number; a: number; b: string; }", "interface", "I"),
        new("interface.indexStringReadonly", "declare const key: string; interface I { readonly [key]: string; readonly a: \"lit\"; b: boolean; }", "interface", "I"),
        new("interface.indexNumber", "declare const key: number; interface I { [key]: string; num: number; }", "interface", "I"),
        new("interface.indexSymbol", "declare const key: symbol; interface I { [key]: boolean; }", "interface", "I"),
        new("interface.indexStringNumberUnion", "declare const key: string | number; interface I { [key]: boolean; a: number; b: string; }", "interface", "I"),
        new("interface.indexExplicitPriority", "declare const key: string; interface I { [k: string]: any; [key]: number; a: number; }", "interface", "I"),
        new("interface.indexAny", "let key: any; interface I { [key]: number; }", "interface", "I"),
        new("interface.indexUnknownDiagnostic", "let key: unknown; interface I { [key]: number; }", "interface", "I"),
        new("interface.computedInvalidBoolean", "let key: boolean = true; interface I { [key]: number; }", "interface", "I"),
        new("interface.computedNullable", "let key: string | null = null; interface I { [key]: number; }", "interface", "I"),
        new("interface.explicitUnionIndex", "interface I { [k: string | number]: boolean; }", "interface", "I"),
        new("class.instanceAndStatic", "enum E { X = \"x\" } class C { [E.X](): number { return 1; } static [E.X](): string { return \"s\"; } plain: boolean; static sp: number; }", "class", "C", IncludeTypes: true, IncludeExports: true),
        new("class.accessorMerge", "enum E { X = \"x\" } class C { get [E.X](): number { return 1; } set [E.X](v: number) {} }", "class", "C", IncludeTypes: false),
        new("class.mergedNamespaceStatic", "enum E { X = \"x\" } class C { static [E.X](): void {} } namespace C { export const y = 1; }", "class", "C", IncludeTypes: false, IncludeExports: true),
        new("interface.indexMultiple", "declare const a: string; declare const b: string; interface I { readonly [a]: number; [b]: string; x: number; }", "interface", "I"),
        new("interface.indexNumericAndString", "declare const s: string; declare const n: number; interface I { [s]: boolean; [n]: string; x: number; }", "interface", "I"),
        new("interface.invalidInExpression", "interface I { [x in y](): void; plain: number; }", "interface", "I"),
        new("typeLiteral.identifier", "const key: \"a\" = \"a\"; type T = { [key]: number; plain: string; };", "typeLiteral", ""),
        new("objectLiteral.literalAndIdentifier", "const key: \"a\" = \"a\"; const value = { [key]: 1, [\"b\"]: \"x\", plain: true };", "object", "", ObjectIndex: 0),
        new("objectLiteral.wideString", "declare const key: string; const value = { [key]: 1, plain: \"x\" };", "object", "", ObjectIndex: 0),
        new("objectLiteral.uniqueSymbol", "declare const sym: unique symbol; const value = { [sym]: 1, plain: \"x\" };", "object", "", ObjectIndex: 0),
    ];

    private static async Task<int> Main(string[] args)
    {
        try
        {
            Console.OutputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
            string? scanRoot = GetOptionValue(args, "--scan-corpus");
            if (scanRoot is not null)
            {
                ScanCorpus(scanRoot);
                return 0;
            }

            string upstreamInternal = ResolveUpstreamInternal(args);
            (List<string> expected, List<OracleRequest> requests) = BuildExpected();
            var corpusReports = new List<CorpusReport>();
            string? vueRoot = GetOptionValue(args, "--vue-root") ??
                NullIfEmpty(Environment.GetEnvironmentVariable("TSCS_COMPUTED_VUE_ROOT"));
            if (vueRoot is not null)
            {
                AddCorpusRequests("vue", vueRoot, expected, requests, corpusReports);
            }

            string? honoRoot = GetOptionValue(args, "--hono-root") ??
                NullIfEmpty(Environment.GetEnvironmentVariable("TSCS_COMPUTED_HONO_ROOT"));
            if (honoRoot is not null)
            {
                AddCorpusRequests("hono", honoRoot, expected, requests, corpusReports);
            }

            List<string> actual = await RunGoOracleAsync(upstreamInternal, requests);
            Compare(expected, actual);
            Console.WriteLine(
                $"PASS check computed: {expected.Count.ToString(CultureInfo.InvariantCulture)} Go differential observations " +
                $"across {requests.Count.ToString(CultureInfo.InvariantCulture)} strict/loose fixture requests cover late-bound " +
                "computed property symbols, computed index signatures, accessor merging, conflicts, and TS2464 diagnostics.");
            foreach (CorpusReport report in corpusReports)
            {
                Console.WriteLine(
                    $"REAL {report.Label}: files={report.Files.ToString(CultureInfo.InvariantCulture)} " +
                    $"parsed={report.Parsed.ToString(CultureInfo.InvariantCulture)} " +
                    $"containers={report.Candidates.ToString(CultureInfo.InvariantCulture)} " +
                    $"compared={report.Compared.ToString(CultureInfo.InvariantCulture)} " +
                    $"skipped={report.Skipped.ToString(CultureInfo.InvariantCulture)}");
                foreach ((string reason, int count) in report.SkipReasons)
                {
                    Console.WriteLine($"  skipped {count.ToString(CultureInfo.InvariantCulture)}: {reason}");
                }

                foreach (string sample in report.ComparedSamples)
                {
                    Console.WriteLine("  compared " + sample);
                }
            }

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
            Console.Error.WriteLine(exception.ToString());
            return 1;
        }
    }

    private static (List<string> Lines, List<OracleRequest> Requests) BuildExpected()
    {
        var lines = new List<string>();
        var requests = new List<OracleRequest>();
        foreach (bool strict in new[] { false, true })
        {
            string mode = strict ? "strict" : "loose";
            foreach (Fixture fixture in Fixtures())
            {
                string prefix = mode + "." + fixture.Key;
                lines.AddRange(RunFixture(prefix, fixture.Source, fixture.Container, fixture.Target, fixture.ObjectIndex, strict, fixture.IncludeTypes, fixture.IncludeExports));
                requests.Add(new OracleRequest(
                    prefix,
                    fixture.Source,
                    fixture.Container,
                    fixture.Target,
                    fixture.ObjectIndex,
                    strict,
                    fixture.IncludeTypes,
                    fixture.IncludeExports));
            }
        }

        return (lines, requests);
    }

    private static List<string> RunFixture(
        string prefix,
        string source,
        string container,
        string target,
        int objectIndex,
        bool strict,
        bool includeTypes,
        bool includeExports,
        int containerIndex = -1)
    {
        var lines = new List<string>();
        SourceFile file = ParseAndBind(source);
        Checker checker = NewChecker(strict, file);
        if (container == "object")
        {
            Node node = FindObjectLiteral(file, objectIndex);
            CheckerType result = checker.CheckExpression(node);
            Emit(lines, prefix + ".type", DescribeType(result));
            Symbol[]? properties = checker.GetPropertiesOfType(result);
            Emit(lines, prefix + ".properties.names", DescribeNames(properties));
            Emit(lines, prefix + ".properties.count", properties?.Length ?? 0);
            if (properties is not null)
            {
                for (int index = 0; index < properties.Length; index++)
                {
                    Symbol property = properties[index];
                    string item = prefix + ".property." + index.ToString(CultureInfo.InvariantCulture);
                    Emit(lines, item + ".name", Hex(NormalizeName(property.Name())));
                    Emit(lines, item + ".flags", (uint)property.Flags());
                    Emit(lines, item + ".checkFlags", (uint)property.CheckFlags());
                    Emit(lines, item + ".nameType", DescribeType(checker.ValueSymbolLinks.Get(property).GetNameType()));
                    Emit(lines, item + ".type", DescribeType(checker.GetTypeOfSymbol(property)));
                    Node? declaration = property.ValueDeclaration();
                    Emit(lines, item + ".declaration", DescribeNode(declaration));
                }
            }

            EmitIndexInfos(lines, prefix + ".index", checker.GetIndexInfosOfType(result));
        }
        else
        {
            Node containerNode = FindContainerNode(file, container, target, containerIndex);
            Symbol? rawContainerSymbol = NodeAccessors.DeclarationData(containerNode)?.Symbol;
            if (rawContainerSymbol is null)
            {
                throw new InvalidDataException($"Container '{container}' has no bound symbol.");
            }

            Symbol containerSymbol = rawContainerSymbol;
            Node[]? memberNodes = GetMemberNodes(containerNode);
            EmitEarlyLateBinding(lines, prefix + ".early", checker, memberNodes, containerSymbol);
            SymbolTable? members = checker.GetMembersOfSymbol(containerSymbol);
            EmitMembers(lines, prefix + ".members", checker, members, includeTypes);
            EmitIndexInfos(lines, prefix + ".index", checker.GetIndexInfosOfSymbol(containerSymbol));
            EmitComputedDeclarations(lines, prefix + ".computed", checker, memberNodes, containerSymbol);
            if (includeExports)
            {
                SymbolTable? exports = checker.GetExportsOfSymbol(containerSymbol);
                EmitMembers(lines, prefix + ".exports", checker, exports, includeTypes);
            }
        }

        Diagnostic[] diagnostics = checker.Diagnostics.GetDiagnostics();
        Emit(lines, prefix + ".diagnostics.count", diagnostics.Length);
        for (int index = 0; index < diagnostics.Length; index++)
        {
            Emit(lines, prefix + ".diagnostics." + index.ToString(CultureInfo.InvariantCulture), FormatDiagnostic(diagnostics[index], null));
        }

        return lines;
    }

    private static void EmitMembers(
        List<string> lines,
        string prefix,
        Checker checker,
        SymbolTable? members,
        bool includeTypes)
    {
        Emit(lines, prefix + ".null", members is null);
        if (members is null)
        {
            return;
        }

        Emit(lines, prefix + ".count", members.Len());
        int index = 0;
        foreach ((string key, Symbol? symbol) in members.All())
        {
            string item = prefix + "." + index.ToString(CultureInfo.InvariantCulture);
            Emit(lines, item + ".key", Hex(NormalizeName(key)));
            if (symbol is null)
            {
                Emit(lines, item + ".null", true);
                index++;
                continue;
            }

            Emit(lines, item + ".null", false);
            Emit(lines, item + ".name", Hex(NormalizeName(symbol.Name())));
            Emit(lines, item + ".flags", (uint)symbol.Flags());
            Emit(lines, item + ".checkFlags", (uint)symbol.CheckFlags());
            Emit(lines, item + ".declarations", symbol.Declarations()?.Length ?? 0);
            Emit(lines, item + ".valueDeclaration", DescribeNode(symbol.ValueDeclaration()));
            Symbol? parent = symbol.Parent();
            Emit(lines, item + ".parent", parent is null ? "<nil>" : Hex(NormalizeName(parent.Name())));
            Emit(lines, item + ".nameType", DescribeType(checker.ValueSymbolLinks.Get(symbol).GetNameType()));
            SymbolFlags flags = symbol.Flags();
            bool canDecodeValueType = (flags & SymbolFlags.Accessor) == 0 &&
                (flags & SymbolFlags.Prototype) == 0 &&
                (flags & (SymbolFlags.Property | SymbolFlags.Variable)) != 0;
            Emit(
                lines,
                item + ".type",
                includeTypes && canDecodeValueType
                    ? DescribeType(checker.GetTypeOfSymbol(symbol))
                    : "<skipped>");
            index++;
        }
    }

    private static void EmitComputedDeclarations(
        List<string> lines,
        string prefix,
        Checker checker,
        Node[]? members,
        Symbol containerSymbol)
    {
        int index = 0;
        if (members is null)
        {
            Emit(lines, prefix + ".count", 0);
            return;
        }

        foreach (Node member in members)
        {
            Node? name = NodeAccessors.Name(member);
            if (name is not { Kind: Kind.ComputedPropertyName })
            {
                continue;
            }

            string item = prefix + "." + index.ToString(CultureInfo.InvariantCulture);
            Symbol? rawSymbol = NodeAccessors.DeclarationData(member)?.Symbol;
            Symbol? lateSymbol = rawSymbol is null ? null : checker.GetLateBoundSymbol(rawSymbol);
            Emit(lines, item + ".memberKind", (int)member.Kind);
            Emit(lines, item + ".rawName", rawSymbol is null ? "<nil>" : Hex(NormalizeName(rawSymbol.Name())));
            Emit(lines, item + ".lateName", lateSymbol is null ? "<nil>" : Hex(NormalizeName(lateSymbol.Name())));
            Emit(lines, item + ".flags", lateSymbol is null ? 0u : (uint)lateSymbol.Flags());
            Emit(lines, item + ".checkFlags", lateSymbol is null ? 0u : (uint)lateSymbol.CheckFlags());
            Emit(lines, item + ".sameAsRaw", ReferenceEquals(lateSymbol, rawSymbol));
            Emit(lines, item + ".parentMatches", lateSymbol is not null && ReferenceEquals(lateSymbol.Parent(), containerSymbol));
            Emit(lines, item + ".hasLateBindableName", checker.HasLateBindableName(member));
            Emit(lines, item + ".hasLateBindableIndexSignature", checker.HasLateBindableIndexSignature(member));
            Emit(lines, item + ".computedType", DescribeType(checker.CheckComputedPropertyName(name)));
            Emit(lines, item + ".declarations", lateSymbol?.Declarations()?.Length ?? 0);
            Emit(lines, item + ".valueDeclaration", DescribeNode(lateSymbol?.ValueDeclaration()));
            Emit(lines, item + ".nameType", DescribeType(lateSymbol is null ? null : checker.ValueSymbolLinks.Get(lateSymbol).GetNameType()));
            index++;
        }

        Emit(lines, prefix + ".count", index);
    }

    private static void EmitEarlyLateBinding(
        List<string> lines,
        string prefix,
        Checker checker,
        Node[]? members,
        Symbol containerSymbol)
    {
        int index = 0;
        if (members is not null)
        {
            foreach (Node member in members)
            {
                if (NodeAccessors.Name(member) is not { Kind: Kind.ComputedPropertyName })
                {
                    continue;
                }

                string item = prefix + "." + index.ToString(CultureInfo.InvariantCulture);
                Symbol? rawSymbol = NodeAccessors.DeclarationData(member)?.Symbol;
                Symbol? lateSymbol = rawSymbol is null ? null : checker.GetLateBoundSymbol(rawSymbol);
                Emit(lines, item + ".lateName", lateSymbol is null ? "<nil>" : Hex(NormalizeName(lateSymbol.Name())));
                Emit(lines, item + ".flags", lateSymbol is null ? 0u : (uint)lateSymbol.Flags());
                Emit(lines, item + ".checkFlags", lateSymbol is null ? 0u : (uint)lateSymbol.CheckFlags());
                Emit(lines, item + ".sameAsRaw", ReferenceEquals(lateSymbol, rawSymbol));
                Emit(lines, item + ".parentMatches", lateSymbol is not null && ReferenceEquals(lateSymbol.Parent(), containerSymbol));
                Emit(lines, item + ".declarations", lateSymbol?.Declarations()?.Length ?? 0);
                EmitNameType(lines, item + ".nameType", checker, lateSymbol);
                index++;
            }
        }

        Emit(lines, prefix + ".count", index);
    }

    private static void EmitNameType(List<string> lines, string key, Checker checker, Symbol? symbol)
    {
        Emit(lines, key, DescribeType(symbol is null ? null : checker.ValueSymbolLinks.Get(symbol).GetNameType()));
    }

    private static void EmitIndexInfos(List<string> lines, string prefix, IndexInfo[]? indexInfos)
    {
        Emit(lines, prefix + ".null", indexInfos is null);
        if (indexInfos is null)
        {
            return;
        }

        Emit(lines, prefix + ".count", indexInfos.Length);
        for (int index = 0; index < indexInfos.Length; index++)
        {
            IndexInfo info = indexInfos[index];
            string item = prefix + "." + index.ToString(CultureInfo.InvariantCulture);
            Emit(lines, item + ".key", DescribeType(info.KeyTypeData));
            Emit(lines, item + ".value", DescribeType(info.ValueTypeData));
            Emit(lines, item + ".readonly", info.IsReadonlyData);
            Emit(lines, item + ".components", info.Components?.Length ?? 0);
            Emit(lines, item + ".declaration", DescribeNode(info.DeclarationData));
        }
    }

    private static Checker NewChecker(bool strictNullChecks, SourceFile file)
    {
        var checker = new Checker
        {
            StrictNullChecks = strictNullChecks,
            ExactOptionalPropertyTypes = false,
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
        if (!AstApi.IsExternalOrCommonJSModule(file) && file.Locals is not null)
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
        RootedFilePath filePath = TsPathHelpers.RootedFilePathFromNormalized("/oracle/computed.ts");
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

    private static Node FindContainerNode(SourceFile file, string container, string target, int containerIndex = -1)
    {
        Node? found = null;
        if (containerIndex >= 0)
        {
            Kind indexedKind = container switch
            {
                "interface" => Kind.InterfaceDeclaration,
                "class" => Kind.ClassDeclaration,
                "classExpression" => Kind.ClassExpression,
                "typeLiteral" => Kind.TypeLiteral,
                _ => throw new ArgumentException("Unknown indexed container kind: " + container, nameof(container)),
            };
            int seen = 0;
            bool VisitIndexed(Node node)
            {
                if (node.Kind == indexedKind)
                {
                    if (seen == containerIndex)
                    {
                        found = node;
                        return true;
                    }

                    seen++;
                }

                return node.ForEachChild(VisitIndexed);
            }

            file.AsNode().ForEachChild(VisitIndexed);
            return found ?? throw new InvalidDataException(
                $"Container '{container}' index {containerIndex.ToString(CultureInfo.InvariantCulture)} was not found.");
        }

        if (container == "typeLiteral")
        {
            bool VisitTypeLiteral(Node node)
            {
                if (node.Kind == Kind.TypeLiteral)
                {
                    found = node;
                    return true;
                }

                return node.ForEachChild(VisitTypeLiteral);
            }

            file.AsNode().ForEachChild(VisitTypeLiteral);
            return found ?? throw new InvalidDataException("TypeLiteral container was not found.");
        }

        Kind expectedKind = container switch
        {
            "interface" => Kind.InterfaceDeclaration,
            "class" => Kind.ClassDeclaration,
            "classExpression" => Kind.ClassExpression,
            _ => throw new ArgumentException("Unknown container kind: " + container, nameof(container)),
        };
        bool Visit(Node node)
        {
            if (node.Kind == expectedKind)
            {
                Node? name = NodeAccessors.Name(node);
                if (name is not null && NodeAccessors.Text(name) == target)
                {
                    found = node;
                    return true;
                }
            }

            return node.ForEachChild(Visit);
        }

        file.AsNode().ForEachChild(Visit);
        return found ?? throw new InvalidDataException($"Container '{container}' named '{target}' was not found.");
    }

    private static Node FindObjectLiteral(SourceFile file, int wantedIndex)
    {
        Node? found = null;
        int seen = 0;
        bool Visit(Node node)
        {
            if (node.Kind == Kind.ObjectLiteralExpression)
            {
                if (seen == wantedIndex)
                {
                    found = node;
                    return true;
                }

                seen++;
            }

            return node.ForEachChild(Visit);
        }

        file.ForEachChild(Visit);
        return found ?? throw new InvalidDataException($"Object literal index {wantedIndex.ToString(CultureInfo.InvariantCulture)} was not found.");
    }

    private static Node[]? GetMemberNodes(Node containerNode)
    {
        return containerNode.Kind switch
        {
            Kind.InterfaceDeclaration or Kind.ClassDeclaration or Kind.ClassExpression or Kind.TypeLiteral =>
                NodeAccessors.Members(containerNode),
            Kind.ObjectLiteralExpression => NodeAccessors.Properties(containerNode),
            _ => null,
        };
    }

    private static string DescribeType(CheckerType? type)
    {
        if (type is null)
        {
            return "<nil>";
        }

        var builder = new StringBuilder();
        builder.Append("kind=").Append(((byte)type.Kind()).ToString(CultureInfo.InvariantCulture));
        builder.Append(";flags=").Append(((uint)type.Flags()).ToString(CultureInfo.InvariantCulture));
        builder.Append(";objectFlags=").Append(((uint)type.ObjectFlags()).ToString(CultureInfo.InvariantCulture));
        Symbol? symbol = type.Symbol();
        if (symbol is null)
        {
            builder.Append(";symbolNull=1");
        }
        else
        {
            builder.Append(";symbolNull=0;symbol=").Append(Hex(NormalizeName(symbol.Name())));
        }

        if ((type.Flags() & TypeFlags.Union) != 0)
        {
            CheckerType[] unionTypes = type.Types() ?? [];
            builder.Append(";union=").Append(unionTypes.Length.ToString(CultureInfo.InvariantCulture));
            for (int index = 0; index < unionTypes.Length; index++)
            {
                builder.Append(";u").Append(index.ToString(CultureInfo.InvariantCulture)).Append('=');
                builder.Append(DescribeType(unionTypes[index]));
            }
        }

        if ((type.Flags() & TypeFlags.StringLiteral) != 0)
        {
            builder.Append(";str=").Append(Hex(Checker.GetStringLiteralValue(type)));
        }

        if ((type.Flags() & TypeFlags.NumberLiteral) != 0)
        {
            builder.Append(";num=").Append(Hex(Checker.GetNumberLiteralValue(type).ToString()));
        }

        if ((type.Flags() & TypeFlags.UniqueESSymbol) != 0)
        {
            builder.Append(";unique=1");
        }

        return builder.ToString();
    }

    private static string DescribeNames(Symbol[]? symbols)
    {
        if (symbols is null)
        {
            return "<null>";
        }

        return string.Join(',', symbols.Select(symbol => Hex(NormalizeName(symbol.Name()))));
    }

    private static string DescribeNode(Node? node)
    {
        return node is null
            ? "<nil>"
            : $"kind={(int)node.Kind};pos={node.Pos().ToString(CultureInfo.InvariantCulture)};end={node.End().ToString(CultureInfo.InvariantCulture)}";
    }

    private static void Emit(List<string> lines, string key, object? value)
    {
        string text = value switch
        {
            bool boolean => boolean ? "true" : "false",
            IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
            _ => value?.ToString() ?? "<nil>",
        };
        lines.Add(key + "\t" + text);
    }

    private static string FormatDiagnostic(Diagnostic diagnostic, Diagnostic? parent)
    {
        string args = string.Join('\u001f', diagnostic.MessageArgs() ?? []);
        string key = Convert.ToBase64String(Encoding.UTF8.GetBytes(diagnostic.MessageKey().Value));
        string encodedArgs = Convert.ToBase64String(Encoding.UTF8.GetBytes(args));
        string related = parent is null
            ? (diagnostic.RelatedInformation()?.Length ?? 0).ToString(CultureInfo.InvariantCulture)
            : "-";
        return string.Join(
            ';',
            "file=" + (diagnostic.File() is null ? "0" : "1"),
            "pos=" + diagnostic.Pos().ToString(CultureInfo.InvariantCulture),
            "end=" + diagnostic.End().ToString(CultureInfo.InvariantCulture),
            "code=" + diagnostic.Code().ToString(CultureInfo.InvariantCulture),
            "category=" + ((int)diagnostic.Category()).ToString(CultureInfo.InvariantCulture),
            "key=" + key,
            "args=" + encodedArgs,
            "related=" + related);
    }

    private static string NormalizeName(string name)
    {
        const char prefix = '\u00FE';
        if (name.Length >= 2 && name[0] == prefix && name[1] == '@')
        {
            string payload = name[2..];
            int separator = payload.LastIndexOf('@');
            if (separator > 0 && separator + 1 < payload.Length)
            {
                bool numeric = true;
                for (int index = separator + 1; index < payload.Length; index++)
                {
                    if (!char.IsAsciiDigit(payload[index]))
                    {
                        numeric = false;
                        break;
                    }
                }

                if (numeric)
                {
                    payload = payload[..separator];
                }
            }

            return "<unique:" + payload + ">";
        }

        return name;
    }

    private static string Hex(string value)
    {
        const char internalMarker = '\u00FE';
        if (!value.Contains(internalMarker))
        {
            return Convert.ToHexString(Encoding.UTF8.GetBytes(value)).ToLowerInvariant();
        }

        var bytes = new List<byte>(value.Length);
        int start = 0;
        for (int index = 0; index < value.Length; index++)
        {
            if (value[index] != internalMarker)
            {
                continue;
            }

            if (index > start)
            {
                bytes.AddRange(Encoding.UTF8.GetBytes(value[start..index]));
            }

            bytes.Add(0xFE);
            start = index + 1;
        }

        if (start < value.Length)
        {
            bytes.AddRange(Encoding.UTF8.GetBytes(value[start..]));
        }

        return Convert.ToHexString(bytes.ToArray()).ToLowerInvariant();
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
            else if (args[index] is "--vue-root" or "--hono-root" && index + 1 < args.Length)
            {
                index++;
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

    private static string? GetOptionValue(string[] args, string name)
    {
        for (int index = 0; index < args.Length; index++)
        {
            if (args[index] == name && index + 1 < args.Length)
            {
                return args[index + 1];
            }
        }

        return null;
    }

    private static string? NullIfEmpty(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value;

    private static void AddCorpusRequests(
        string label,
        string root,
        List<string> expected,
        List<OracleRequest> requests,
        List<CorpusReport> reports)
    {
        string fullRoot = Path.GetFullPath(root);
        if (!Directory.Exists(fullRoot))
        {
            throw new DirectoryNotFoundException($"Corpus root for '{label}' was not found.");
        }

        var files = new List<string>();
        CollectSourceFiles(fullRoot, files);
        files.Sort(StringComparer.Ordinal);
        var report = new CorpusReport
        {
            Label = label,
            Root = fullRoot,
            Files = files.Count,
        };
        foreach (string path in files)
        {
            string source = File.ReadAllText(path);
            string relativePath = Path.GetRelativePath(fullRoot, path).Replace('\\', '/');
            RootedFilePath filePath = TsPathHelpers.RootedFilePathFromNormalized(path.Replace('\\', '/'));
            SourceFile file = InternalParser.ParseSourceFile(
                new SourceFileParseOptions
                {
                    FileName = filePath,
                    PathKey = CaseSensitivity.CaseSensitive.PathKey(filePath.AsPath()),
                },
                source,
                path.EndsWith(".tsx", StringComparison.OrdinalIgnoreCase) ? ScriptKind.TSX : ScriptKind.TS);
            if (file.Diagnostics() is { Length: > 0 })
            {
                continue;
            }

            report.Parsed++;
            Binder.BindSourceFile(file);
            int[] ordinals = new int[5];

            void Visit(Node node)
            {
                int kindIndex = GetCandidateKindIndex(node.Kind);
                if (kindIndex >= 0)
                {
                    int ordinal = ordinals[kindIndex]++;
                    Node[]? members = GetMemberNodes(node);
                    if (members is not null &&
                        members.Any(member => NodeAccessors.Name(member) is { Kind: Kind.ComputedPropertyName }))
                    {
                        report.Candidates++;
                        string containerName = node.Kind switch
                        {
                            Kind.InterfaceDeclaration => "interface",
                            Kind.ClassDeclaration => "class",
                            Kind.ClassExpression => "classExpression",
                            Kind.TypeLiteral => "typeLiteral",
                            Kind.ObjectLiteralExpression => "object",
                            _ => throw new InvalidOperationException("Unknown candidate container kind."),
                        };
                        bool includeExports = containerName is "class" or "classExpression";
                        string prefix = label + "/" + relativePath + "#" +
                            ordinal.ToString(CultureInfo.InvariantCulture) + "." + containerName;
                        int objectIndex = containerName == "object" ? ordinal : -1;
                        int containerIndex = containerName == "object" ? -1 : ordinal;
                        try
                        {
                            List<string> lines = RunFixture(
                                prefix,
                                source,
                                containerName,
                                string.Empty,
                                objectIndex,
                                strict: true,
                                includeTypes: false,
                                includeExports: includeExports,
                                containerIndex: containerIndex);
                            expected.AddRange(lines);
                            requests.Add(new OracleRequest(
                                prefix,
                                source,
                                containerName,
                                string.Empty,
                                objectIndex,
                                Strict: true,
                                IncludeTypes: false,
                                IncludeExports: includeExports,
                                containerIndex));
                            report.Compared++;
                            report.ComparedSamples.Add(relativePath + " " + containerName + "#" + ordinal.ToString(CultureInfo.InvariantCulture));
                        }
                        catch (Exception exception) when (
                            exception is NotSupportedException or InvalidOperationException or InvalidCastException)
                        {
                            report.Skipped++;
                            string message = exception.Message;
                            int newline = message.IndexOf('\n');
                            if (newline >= 0)
                            {
                                message = message[..newline];
                            }

                            report.SkipReasons[message] = report.SkipReasons.TryGetValue(message, out int count) ? count + 1 : 1;
                        }
                    }
                }

                node.ForEachChild(child => { Visit(child); return false; });
            }

            file.ForEachChild(node => { Visit(node); return false; });
        }

        reports.Add(report);
    }

    private static int GetCandidateKindIndex(Kind kind) => kind switch
    {
        Kind.InterfaceDeclaration => 0,
        Kind.ClassDeclaration => 1,
        Kind.ClassExpression => 2,
        Kind.TypeLiteral => 3,
        Kind.ObjectLiteralExpression => 4,
        _ => -1,
    };

    private static void ScanCorpus(string root)
    {
        string fullRoot = Path.GetFullPath(root);
        var files = new List<string>();
        CollectSourceFiles(fullRoot, files);
        files.Sort(StringComparer.Ordinal);
        int parsedFiles = 0;
        int containers = 0;
        int passed = 0;
        var failures = new SortedDictionary<string, int>(StringComparer.Ordinal);
        var passedSamples = new List<string>();
        var failureSamples = new List<string>();
        foreach (string path in files)
        {
            string source = File.ReadAllText(path);
            RootedFilePath filePath = TsPathHelpers.RootedFilePathFromNormalized(path.Replace('\\', '/'));
            SourceFile file = InternalParser.ParseSourceFile(
                new SourceFileParseOptions
                {
                    FileName = filePath,
                    PathKey = CaseSensitivity.CaseSensitive.PathKey(filePath.AsPath()),
                },
                source,
                path.EndsWith(".tsx", StringComparison.OrdinalIgnoreCase) ? ScriptKind.TSX : ScriptKind.TS);
            if (file.Diagnostics() is { Length: > 0 })
            {
                continue;
            }

            parsedFiles++;
            Binder.BindSourceFile(file);
            var candidates = new List<Node>();
            void Visit(Node node)
            {
                if (node.Kind is Kind.InterfaceDeclaration or Kind.ClassDeclaration or Kind.ClassExpression or Kind.TypeLiteral or Kind.ObjectLiteralExpression)
                {
                    Node[]? members = GetMemberNodes(node);
                    if (members is not null && members.Any(member => NodeAccessors.Name(member) is { Kind: Kind.ComputedPropertyName }))
                    {
                        candidates.Add(node);
                    }
                }

                node.ForEachChild(child => { Visit(child); return false; });
            }

            file.ForEachChild(node => { Visit(node); return false; });
            foreach (Node candidate in candidates)
            {
                containers++;
                try
                {
                    Checker checker = NewChecker(strictNullChecks: true, file);
                    if (candidate.Kind == Kind.ObjectLiteralExpression)
                    {
                        CheckerType result = checker.CheckExpression(candidate);
                        _ = checker.GetPropertiesOfType(result);
                        _ = checker.GetIndexInfosOfType(result);
                    }
                    else
                    {
                        Symbol symbol = NodeAccessors.DeclarationData(candidate)?.Symbol
                            ?? throw new InvalidOperationException("Container has no symbol.");
                        _ = checker.GetMembersOfSymbol(symbol);
                        _ = checker.GetIndexInfosOfSymbol(symbol);
                        if (candidate.Kind == Kind.ClassDeclaration)
                        {
                            _ = checker.GetExportsOfSymbol(symbol);
                        }

                        foreach (Node member in GetMemberNodes(candidate) ?? [])
                        {
                            Node? name = NodeAccessors.Name(member);
                            if (name is { Kind: Kind.ComputedPropertyName })
                            {
                                _ = checker.CheckComputedPropertyName(name);
                            }
                        }
                    }

                    passed++;
                    if (passedSamples.Count < 12)
                    {
                        passedSamples.Add(Path.GetRelativePath(fullRoot, path).Replace('\\', '/') + " " + candidate.Kind);
                    }
                }
                catch (Exception exception) when (exception is NotSupportedException or InvalidOperationException or InvalidCastException)
                {
                    string message = exception.Message;
                    int newline = message.IndexOf('\n');
                    if (newline >= 0)
                    {
                        message = message[..newline];
                    }

                    failures[message] = failures.TryGetValue(message, out int count) ? count + 1 : 1;
                    if (failureSamples.Count < 80)
                    {
                        failureSamples.Add(Path.GetRelativePath(fullRoot, path).Replace('\\', '/') + " " + candidate.Kind + ": " + message);
                    }
                }
            }
        }

        Console.WriteLine($"SCAN {fullRoot}: files={files.Count} parsed={parsedFiles} containers={containers} passed={passed} failed={containers - passed}");
        foreach ((string message, int count) in failures)
        {
            Console.WriteLine($"  FAIL {count}: {message}");
        }

        foreach (string sample in passedSamples)
        {
            Console.WriteLine("  PASS-SAMPLE " + sample);
        }

        foreach (string sample in failureSamples)
        {
            Console.WriteLine("  FAIL-SAMPLE " + sample);
        }
    }

    private static void CollectSourceFiles(string directory, List<string> files)
    {
        foreach (string file in Directory.EnumerateFiles(directory))
        {
            if (file.EndsWith(".ts", StringComparison.OrdinalIgnoreCase) ||
                file.EndsWith(".tsx", StringComparison.OrdinalIgnoreCase) ||
                file.EndsWith(".mts", StringComparison.OrdinalIgnoreCase) ||
                file.EndsWith(".cts", StringComparison.OrdinalIgnoreCase))
            {
                files.Add(file);
            }
        }

        foreach (string child in Directory.EnumerateDirectories(directory))
        {
            string name = Path.GetFileName(child);
            if (name is "node_modules" or ".git")
            {
                continue;
            }

            CollectSourceFiles(child, files);
        }
    }

    private static async Task<List<string>> RunGoOracleAsync(
        string upstreamInternal,
        List<OracleRequest> requests)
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
            "tscs-checkcomputed-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
        Directory.CreateDirectory(tempDirectory);
        try
        {
            string overlayDirectory = Path.Combine(tempDirectory, "overlay");
            Directory.CreateDirectory(overlayDirectory);
            string tempHookPath = Path.Combine(overlayDirectory, "oracle_hook.go");
            File.Copy(hookPath, tempHookPath);
            File.Copy(goSumPath, Path.Combine(tempDirectory, "go.sum"));
            var utf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
            await File.WriteAllTextAsync(
                Path.Combine(tempDirectory, "go.mod"),
                BuildGoModule(upstreamRoot),
                utf8);
            await File.WriteAllTextAsync(
                Path.Combine(tempDirectory, "main.go"),
                BuildOracleMain(),
                utf8);
            string requestsPath = Path.Combine(tempDirectory, "requests.json");
            await File.WriteAllTextAsync(requestsPath, JsonSerializer.Serialize(requests), utf8);
            string virtualPath = Path.Combine(upstreamInternal, "checker", "zz_tscs_computed_oracle.go")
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
                    ["TSCS_COMPUTED_REQUESTS"] = requestsPath,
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
        "module github.com/microsoft/TypeScript/tsc/checkcomputedoracle\n\n" +
        "go 1.27\n\n" +
        "require github.com/microsoft/TypeScript/tsc v0.0.0\n\n" +
        $"replace github.com/microsoft/TypeScript/tsc => {upstreamRoot.Replace('\\', '/')}\n";

    private static string BuildOracleMain() => string.Join('\n',
    [
        "package main",
        "",
        "import (",
        "    \"bufio\"",
        "    \"encoding/json\"",
        "    \"fmt\"",
        "    \"os\"",
        "",
        "    \"github.com/microsoft/TypeScript/tsc/internal/checker\"",
        ")",
        "",
        "type request struct {",
        "    Key            string `json:\"Key\"`",
        "    Source         string `json:\"Source\"`",
        "    Container      string `json:\"Container\"`",
        "    Target         string `json:\"Target\"`",
        "    ObjectIndex    int    `json:\"ObjectIndex\"`",
        "    Strict         bool   `json:\"Strict\"`",
        "    IncludeTypes   bool   `json:\"IncludeTypes\"`",
        "    IncludeExports bool   `json:\"IncludeExports\"`",
        "    ContainerIndex int    `json:\"ContainerIndex\"`",
        "}",
        "",
        "func main() {",
        "    data, err := os.ReadFile(os.Getenv(\"TSCS_COMPUTED_REQUESTS\"))",
        "    if err != nil {",
        "        panic(err)",
        "    }",
        "    var requests []request",
        "    if err := json.Unmarshal(data, &requests); err != nil {",
        "        panic(err)",
        "    }",
        "    w := bufio.NewWriter(os.Stdout)",
        "    for _, req := range requests {",
        "        for _, line := range checker.RunTSCSCheckComputedOracle(req.Key, req.Source, req.Container, req.Target, req.ObjectIndex, req.Strict, req.IncludeTypes, req.IncludeExports, req.ContainerIndex) {",
        "            if _, err := fmt.Fprintln(w, line); err != nil {",
        "                panic(err)",
        "            }",
        "        }",
        "    }",
        "    if err := w.Flush(); err != nil {",
        "        panic(err)",
        "    }",
        "}",
    ]);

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
