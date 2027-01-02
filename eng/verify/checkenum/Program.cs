// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/checker/checker.go (enum functions),
// evaluator/evaluator.go, parser/parser.go, and binder/binder.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: offline differential verifier for the Checker/Enums
// and CheckerEnumResolver slice against the pinned Go package.

using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using TypeScriptCS.Ast;
using TypeScriptCS.Binder;
using TypeScriptCS.Checker;
using TypeScriptCS.Core;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.JsNum;
using TypeScriptCS.Printer.Emit;
using TypeScriptCS.Transformer.RuntimeTypeScript;
using TypeScriptCS.Transformer.TypeScript;
using TypeScriptCS.TsPath;
using AstApi = TypeScriptCS.Ast.Ast;
using CheckerType = TypeScriptCS.Checker.Type;
using ParserClass = TypeScriptCS.Parser.Parser;
using TsPathHelpers = TypeScriptCS.TsPath.TsPath;

namespace CheckerEnumsVerifier;

internal static class Program
{
    private sealed record Fixture(string Key, string[] Sources, bool IsolatedModules);

    private sealed record SourceFixture(
        string Key,
        string[] Sources,
        bool IsolatedModules = false,
        bool ErasableSyntaxOnly = false,
        ModuleKind Module = ModuleKind.None);

    private static async Task<int> Main(string[] args)
    {
        try
        {
            Console.OutputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
            string upstreamInternal = ResolveUpstreamInternal(args);
            Fixture[] fixtures = Fixtures();
            List<string> expected = BuildCandidate(fixtures, out int resolverChecks);
            List<string> actual = await RunGoOracleAsync(upstreamInternal);
            Compare(expected, actual);
            Console.WriteLine(
                $"PASS checker enums: {expected.Count.ToString(CultureInfo.InvariantCulture)} differential observations " +
                $"across {fixtures.Length.ToString(CultureInfo.InvariantCulture)} value fixtures, " +
                $"{SourceFixtures().Length.ToString(CultureInfo.InvariantCulture)} source fixtures, and " +
                $"{resolverChecks.ToString(CultureInfo.InvariantCulture)} runtime-resolver checks.");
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

    private static Fixture[] Fixtures() =>
    [
        new("numeric-basic", ["enum E { A, B, C = 10, D, Neg = -2.5, AfterNeg, Exp = 1e3, Next, Dup = 1, Dup2 = 1 }"], false),
        new("strings", ["enum S { A = \"a\", B = \"b\" + \"c\", C = `x${1}${'y'}z`, D = \"n\" + 2 }"], false),
        new("operators", ["enum Ops { Or = 5 | 2, And = 7 & 3, Xor = 6 ^ 3, Shl = 3 << 4, Sar = -8 >> 2, Shr = -1 >>> 30, Not = ~5, Add = 1 + 2 * 3, Sub = 10 - 3, Div = 7 / 2, Rem = 7 % 3, Pow = 2 ** 5, NegZero = -0, Paren = (1 + 2) * 3 }"], false),
        new("member-refs", ["enum Ref { A = 2, B = A + 3, C = Ref.A * 2, D = Ref[\"B\"] + C }"], false),
        new("cross-enum", ["enum Base { X = 5 } enum Uses { Y = Base.X + 1, Z = Base[\"X\"] + Y }"], false),
        new("forward-and-self", ["enum First { A = Second.B + 1, B = 4 } enum Second { A = 1, B = A + 2 } enum Self { A = B, B = 3 }"], false),
        new("const-vars", ["const Base = 4; const Label = \"k\"; enum E { A = Base * 3, B = Label + \"!\", C }"], false),
        new("ambient", ["declare enum E { A, B = 2, C } declare const enum CE { A, B }"], false),
        new("numeric-names", ["enum E { \"1\" = 1, [1] = 2, [foo] = 3, A = 4 }"], false),
        new("const-enum-errors", ["declare const enum CE { A = 1 === 1, B = 0 / 0, C = 1 / 0, D = 2 }"], false),
        new("computed-nonconst", ["enum E { A = 1 === 1, B = true }"], false),
        new("isolated-cross", ["const N = 2; const S = \"x\";", "enum E { A = N, B, C = S }"], true),
        new("unicode-offset", ["/*中文😀*/ enum U { A = \"é\" + \"x\", B = A, \"1\" = 4 }"], false),
        new("infinity-nan", ["enum I { P = Infinity, N = NaN, Neg = -Infinity, Auto = 5, After }"], false),
        new("single-union", ["enum One { Only = 7 }"], false),
        new("computed-only", ["enum Empty { [foo] = 1 }"], false),
        new("numeric-edge", ["enum N { Big = 9007199254740993, NegPow = (-2) ** 3, Two53 = 2 ** 53 + 1, Inf = 1e400, Small = 1e-7 }"], false),
        new("ambient-template", ["declare enum T { A = `x${missing}y`, B }"], false),
    ];

    private static SourceFixture[] SourceFixtures() =>
    [
        new("source-duplicates", ["enum Duplicates { A = 1, B = 1, C = 1 + 0, D = \"same\", E = \"sa\" + \"me\", F = -1, G = -1 }"],
            ErasableSyntaxOnly: true),
        new("source-ambient", ["declare const enum AmbientConst { A, B = 2 }"],
            ErasableSyntaxOnly: true),
        new("source-erasable", ["enum Runtime { A = 1 } declare enum Ambient { A = 1 } const enum Const { A = 1 }"],
            ErasableSyntaxOnly: true),
        new("source-member-errors", ["enum MemberErrors { A = missingName, B = 1 + 2, [computedName] = 4, \"1\" = 5 }"],
            ErasableSyntaxOnly: true),
        new("source-private-member", ["enum PrivateMembers { #hidden = 1 }"],
            ErasableSyntaxOnly: true),
        new("source-merged-auto", ["enum M { A, B = 2 }", "enum M { C = 3 }", "enum M { D, E = 5 }"]),
        new("source-merged-const", ["const enum Mix { A = 1 }", "enum Mix { B = 2 }"]),
        new("source-exports",
            ["enum LocalOrExport { A = 1 } export enum LocalOrExport { B = 2 } export enum Both { X = 1 } export enum Both { Y = 2 }"],
            Module: ModuleKind.ESNext),
        new("source-cjs-collision", ["export enum require { A = 1 } export enum Object { A = 2 }"],
            Module: ModuleKind.CommonJS),
        new("source-refs", ["enum Base { A = 2 } enum Uses { B = Base.A + 1, C = Base[\"A\"] + B }"],
            ErasableSyntaxOnly: true),
        new("source-multi-refs",
            ["const enum C { A = 1, B = A + 1 }", "enum Shared { X = C.B + 1 }", "enum Uses { Y = Shared.X + C[\"A\"] }"]),
        new("source-export-refs",
            ["export enum E { A = 1, B = A + 1 } export enum F { X = E.B + 1 }"],
            Module: ModuleKind.ESNext),
        new("source-merged-ref", ["enum M { A = 1 }", "enum M { B = M.A + 1 }"]),
    ];

    private static List<string> BuildCandidate(Fixture[] fixtures, out int resolverChecks)
    {
        var lines = new List<string>();
        var resolver = new ResolverCounter();
        void Emit(string key, object value)
        {
            string text = value switch
            {
                bool boolean => boolean ? "true" : "false",
                IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
                _ => value.ToString() ?? string.Empty,
            };
            lines.Add(key + "\t" + text);
        }

        void EmitValue(string prefix, object? value)
        {
            switch (value)
            {
                case null:
                    Emit(prefix + ".kind", "nil");
                    break;
                case Number number:
                    Emit(prefix + ".kind", "number");
                    Emit(prefix + ".bits", BitConverter.DoubleToUInt64Bits(number.Value).ToString("x16", CultureInfo.InvariantCulture));
                    Emit(prefix + ".text", number.ToString());
                    break;
                case string text:
                    Emit(prefix + ".kind", "string");
                    Emit(prefix + ".hex", Convert.ToHexString(Encoding.UTF8.GetBytes(text)).ToLowerInvariant());
                    break;
                default:
                    throw new InvalidDataException($"Unexpected enum value type {value.GetType().FullName}.");
            }
        }

        void EmitType(string prefix, CheckerType type)
        {
            Emit(prefix + ".flags", (uint)type.Flags());
            Emit(prefix + ".objectFlags", (uint)type.ObjectFlags());
            Emit(prefix + ".kind", (byte)type.Kind());
            Emit(prefix + ".symbol", type.SymbolValue?.Name() ?? "-");
            Emit(prefix + ".aliasSymbol", type.AliasValue?.SymbolValue?.Name() ?? "-");
            switch (type.Kind())
            {
                case TypeKind.Literal:
                {
                    LiteralType literal = type.AsLiteralType();
                    EmitValue(prefix + ".value", literal.ValueData);
                    Emit(prefix + ".freshNull", literal.FreshTypeData is null);
                    Emit(prefix + ".freshSelf", ReferenceEquals(literal.FreshTypeData, type));
                    if (literal.FreshTypeData is not null)
                    {
                        Emit(prefix + ".freshFlags", (uint)literal.FreshTypeData.Flags());
                    }

                    Emit(prefix + ".regularNull", literal.RegularTypeData is null);
                    Emit(prefix + ".regularSelf", ReferenceEquals(literal.RegularTypeData, type));
                    if (literal.RegularTypeData is not null)
                    {
                        Emit(prefix + ".regularFlags", (uint)literal.RegularTypeData.Flags());
                    }

                    break;
                }
                case TypeKind.Union:
                {
                    CheckerType[] constituents = type.Types() ?? [];
                    Emit(prefix + ".length", constituents.Length);
                    for (int index = 0; index < constituents.Length; index++)
                    {
                        CheckerType constituent = constituents[index];
                        string cp = prefix + "." + index.ToString(CultureInfo.InvariantCulture);
                        Emit(cp + ".flags", (uint)constituent.Flags());
                        Emit(cp + ".symbol", constituent.SymbolValue?.Name() ?? "-");
                        if (constituent.Kind() == TypeKind.Literal)
                        {
                            LiteralType literal = constituent.AsLiteralType();
                            EmitValue(cp + ".value", literal.ValueData);
                            Emit(cp + ".freshNonNull", literal.FreshTypeData is not null);
                            Emit(cp + ".freshSelf", ReferenceEquals(literal.FreshTypeData, constituent));
                        }
                        else
                        {
                            Emit(cp + ".kind", (byte)constituent.Kind());
                        }
                    }

                    break;
                }
            }
        }

        foreach (Fixture fixture in fixtures)
        {
            Emit("fixture", fixture.Key);
            SourceFile[] files = ParseAndBind(fixture.Sources);
            Checker checker = NewChecker(files, fixture.IsolatedModules);
            int enumIndex = 0;
            foreach (SourceFile file in files)
            {
                Node[]? statements = file.Statements?.Nodes;
                if (statements is null)
                {
                    continue;
                }

                foreach (Node statement in statements)
                {
                    if (statement is not EnumDeclaration declaration)
                    {
                        continue;
                    }

                    string pre = "enum." + enumIndex.ToString(CultureInfo.InvariantCulture);
                    Emit(pre + ".name", NodeAccessors.Text(declaration.Name!));
                    Node[] members = declaration.Members?.Nodes ?? [];
                    Emit(pre + ".members", members.Length);
                    for (int memberIndex = 0; memberIndex < members.Length; memberIndex++)
                    {
                        Node member = members[memberIndex];
                        string mp = pre + ".member." + memberIndex.ToString(CultureInfo.InvariantCulture);
                        EvaluatorResult result = checker.GetEnumMemberValue(member);
                        Emit(mp + ".pos", member.Pos());
                        Emit(mp + ".end", member.End());
                        EmitValue(mp + ".value", result.Value);
                        Emit(mp + ".synString", result.IsSyntacticallyString);
                        Emit(mp + ".otherFiles", result.ResolvedOtherFiles);
                        Emit(mp + ".external", result.HasExternalReferences);
                        uint countBefore = checker.TypeCount;
                        EvaluatorResult repeat = checker.GetEnumMemberValue(member);
                        Emit(mp + ".repeatTypeDelta", checker.TypeCount - countBefore);
                        Emit(mp + ".repeatSame", repeat == result);
                        Emit(mp + ".computedFlag",
                            (checker.NodeLinks.TryGet(declaration)?.Flags & NodeCheckFlags.EnumValuesComputed) != 0);
                        EnumMemberLinks? link = checker.EnumMemberLinks.TryGet(member);
                        Emit(mp + ".linkPresent", link is not null);
                        Emit(mp + ".linkSame", link is not null && link.Value == result);
                    }

                    Symbol enumSymbol = declaration.Symbol
                        ?? throw new InvalidOperationException("Enum declaration has no bound symbol.");
                    Emit(pre + ".enumReferenceKinds", (uint)checker.GetSymbolReferenceKinds(enumSymbol));
                    for (int memberIndex = 0; memberIndex < members.Length; memberIndex++)
                    {
                        Symbol memberSymbol = ((EnumMember)members[memberIndex]).Symbol
                            ?? throw new InvalidOperationException("Enum member has no bound symbol.");
                        Emit(
                            pre + ".member." + memberIndex.ToString(CultureInfo.InvariantCulture) + ".referenceKinds",
                            (uint)checker.GetSymbolReferenceKinds(memberSymbol));
                    }

                    uint countBeforeType = checker.TypeCount;
                    CheckerType enumType = checker.GetDeclaredTypeOfEnum(enumSymbol);
                    Emit(pre + ".declared.countDelta", checker.TypeCount - countBeforeType);
                    countBeforeType = checker.TypeCount;
                    CheckerType repeatedEnumType = checker.GetDeclaredTypeOfEnum(enumSymbol);
                    Emit(pre + ".declared.repeatCountDelta", checker.TypeCount - countBeforeType);
                    Emit(pre + ".declared.repeatSame", ReferenceEquals(repeatedEnumType, enumType));
                    EmitType(pre + ".declared.type", enumType);

                    for (int memberIndex = 0; memberIndex < members.Length; memberIndex++)
                    {
                        Node member = members[memberIndex];
                        string mp = pre + ".memberType." + memberIndex.ToString(CultureInfo.InvariantCulture);
                        Symbol memberSymbol = ((EnumMember)member).Symbol
                            ?? throw new InvalidOperationException("Enum member has no bound symbol.");
                        countBeforeType = checker.TypeCount;
                        CheckerType memberType = checker.GetDeclaredTypeOfEnumMember(memberSymbol);
                        Emit(mp + ".countDelta", checker.TypeCount - countBeforeType);
                        countBeforeType = checker.TypeCount;
                        CheckerType repeatedMemberType = checker.GetDeclaredTypeOfEnumMember(memberSymbol);
                        Emit(mp + ".repeatCountDelta", checker.TypeCount - countBeforeType);
                        Emit(mp + ".repeatSame", ReferenceEquals(repeatedMemberType, memberType));
                        EmitType(mp + ".type", memberType);

                        if (ReferenceEquals(fixture, fixtures[^1]) && memberIndex == 0)
                        {
                            VerifyResolver(checker, declaration, member, resolver);
                        }
                    }

                    enumIndex++;
                }
            }

            Diagnostic[] diagnostics = checker.Diagnostics.GetDiagnostics();
            Emit("diagnostics.count", diagnostics.Length);
            for (int index = 0; index < diagnostics.Length; index++)
            {
                Diagnostic diagnostic = diagnostics[index];
                string dp = "diagnostics." + index.ToString(CultureInfo.InvariantCulture);
                Emit(dp + ".code", diagnostic.Code());
                Emit(dp + ".pos", diagnostic.Loc().Pos);
                Emit(dp + ".len", diagnostic.Loc().End - diagnostic.Loc().Pos);
            }

            if (fixture.Key == "member-refs")
            {
                int identifierIndex = 0;
                void EmitIdentifiers(Node node)
                {
                    if (node.Kind == Kind.Identifier)
                    {
                        string prefix = "resolver.identifier." + identifierIndex.ToString(CultureInfo.InvariantCulture);
                        Emit(prefix + ".text", NodeAccessors.Text(node));
                        Emit(prefix + ".pos", node.Pos());
                        Emit(prefix + ".end", node.End());
                        foreach (bool prefixLocals in new[] { false, true })
                        {
                            Node? container = checker.EnumResolver.GetReferencedExportContainer(node, prefixLocals);
                            string label = prefix + ".prefixLocals." + (prefixLocals ? "true" : "false");
                            Emit(label, container is null
                                ? "-"
                                : container.KindString() + ":" + ContainerName(container));
                        }

                        identifierIndex++;
                    }

                    node.ForEachChild(child =>
                    {
                        EmitIdentifiers(child);
                        return false;
                    });
                }

                Node[] enumStatements = files[0].Statements?.Nodes ?? [];
                foreach (Node statement in enumStatements)
                {
                    if (statement is EnumDeclaration)
                    {
                        EmitIdentifiers(statement);
                    }
                }

                Emit("resolver.identifier.count", identifierIndex);
            }
        }

        // Adapter checks run on the member-reference fixture, whose initializer contains
        // both a local enum-member reference and a qualified enum access.
        VerifyResolverFixture(fixtures, resolver);
        VerifyRuntimeTransform(fixtures);
        resolverChecks = resolver.Count;

        foreach (SourceFixture fixture in SourceFixtures())
        {
            Emit("source.fixture", fixture.Key);
            SourceFile[] files = ParseAndBind(fixture.Sources);
            Checker checker = NewChecker(
                files,
                fixture.IsolatedModules,
                fixture.ErasableSyntaxOnly,
                fixture.Module);
            int declarationIndex = 0;
            foreach (SourceFile file in files)
            {
                Node[] statements = file.Statements?.Nodes ?? [];
                foreach (Node statement in statements)
                {
                    if (statement is not EnumDeclaration declaration)
                    {
                        continue;
                    }

                    checker.CheckEnumDeclaration(declaration);
                    string prefix = "source.enum." + declarationIndex.ToString(CultureInfo.InvariantCulture);
                    Emit(prefix + ".name", NodeAccessors.Text(declaration.Name!));
                    Symbol? enumSymbol = declaration.Symbol;
                    if (enumSymbol is not null)
                    {
                        Symbol merged = checker.GetMergedSymbol(enumSymbol)!;
                        Emit(prefix + ".declarations", merged.Declarations()?.Length ?? 0);
                        Emit(prefix + ".enumChecked",
                            checker.DeclaredTypeLinks.TryGet(merged)?.EnumChecked == true);
                    }

                    Node[] members = declaration.Members?.Nodes ?? [];
                    Emit(prefix + ".members", members.Length);
                    for (int memberIndex = 0; memberIndex < members.Length; memberIndex++)
                    {
                        Node member = members[memberIndex];
                        string mp = prefix + ".member." + memberIndex.ToString(CultureInfo.InvariantCulture);
                        EvaluatorResult result = checker.GetEnumMemberValue(member);
                        Emit(mp + ".pos", member.Pos());
                        Emit(mp + ".end", member.End());
                        EmitValue(mp + ".value", result.Value);
                        Emit(mp + ".synString", result.IsSyntacticallyString);
                        Emit(mp + ".otherFiles", result.ResolvedOtherFiles);
                        Emit(mp + ".external", result.HasExternalReferences);
                    }

                    declarationIndex++;
                }
            }

            checker.ProduceDeferredDiagnostics();
            Diagnostic[] diagnostics = checker.Diagnostics.GetDiagnostics();
            Emit("source.diagnostics.count", diagnostics.Length);
            for (int index = 0; index < diagnostics.Length; index++)
            {
                Diagnostic diagnostic = diagnostics[index];
                string dp = "source.diagnostics." + index.ToString(CultureInfo.InvariantCulture);
                Emit(dp + ".code", diagnostic.Code());
                Emit(dp + ".pos", diagnostic.Loc().Pos);
                Emit(dp + ".len", diagnostic.Loc().End - diagnostic.Loc().Pos);
            }
        }

        const string relationSource = """
            namespace N1 {
                export enum Target { A = 1, B = 2, S = "x" }
                export enum Different { A = 1, S = "x" }
                export enum Opaque {}
                export const enum ConstName { A = 1 }
            }
            namespace N2 {
                export enum Target { A = 1, B = 2, S = "x" }
                export const enum ConstName { A = 1 }
            }
            namespace N3 {
                export enum Target { A = 1, B = 3, S = "x" }
            }
            """;
        Emit("relation.fixture", "enum-relations");
        SourceFile relationFile = ParseAndBind([relationSource])[0];
        EnumDeclaration[] relationEnums = Descendants(relationFile).OfType<EnumDeclaration>().ToArray();
        if (relationEnums.Length != 7)
        {
            throw new InvalidDataException($"Expected 7 relation enums, found {relationEnums.Length}.");
        }

        Checker relationChecker = NewChecker([relationFile], isolatedModules: false);
        CheckerType EnumType(int enumIndex) =>
            relationChecker.GetDeclaredTypeOfEnum(relationEnums[enumIndex].Symbol!);
        CheckerType MemberType(int enumIndex, int memberIndex) =>
            relationChecker.GetDeclaredTypeOfEnumMember(
                ((EnumMember)relationEnums[enumIndex].Members!.Nodes![memberIndex]).Symbol!);

        CheckerType pair0A = MemberType(0, 0);
        CheckerType pair0B = MemberType(0, 1);
        CheckerType pair0S = MemberType(0, 2);
        CheckerType pair0Union = EnumType(0);
        CheckerType pair1A = MemberType(4, 0);
        CheckerType pair1B = MemberType(4, 1);
        CheckerType pair1S = MemberType(4, 2);
        CheckerType pair1Union = EnumType(4);
        CheckerType pair2A = MemberType(6, 0);
        CheckerType pair2Union = EnumType(6);
        CheckerType differentA = MemberType(1, 0);
        CheckerType opaque = EnumType(2);
        CheckerType constNameConstA = MemberType(3, 0);
        CheckerType constNameRegularA = MemberType(5, 0);
        CheckerType numberType = relationChecker.NumberType!;
        CheckerType stringType = relationChecker.StringType!;
        CheckerType number1 = relationChecker.GetNumberLiteralType(new Number(1));
        CheckerType number2 = relationChecker.GetNumberLiteralType(new Number(2));
        CheckerType stringX = relationChecker.GetStringLiteralType("x");
        CheckerType stringY = relationChecker.GetStringLiteralType("y");
        (string Name, CheckerType Source, CheckerType Target)[] relationPairs =
        [
            ("same-member", pair0A, pair0A),
            ("same-name-same-values", pair0A, pair1A),
            ("same-name-member-values-differ", pair0A, pair2A),
            ("same-value-different-enum", pair0A, differentA),
            ("enum-lit-to-number-lit-match", pair0A, number1),
            ("number-lit-to-enum-lit-match", number1, pair0A),
            ("enum-lit-to-number-lit-mismatch", pair0A, number2),
            ("enum-lit-to-number", pair0A, numberType),
            ("number-to-enum-lit", numberType, pair0A),
            ("number-to-computed-enum", numberType, opaque),
            ("computed-enum-to-number", opaque, numberType),
            ("computed-enum-to-member", opaque, pair0A),
            ("string-enum-to-string-lit", pair0S, stringX),
            ("string-lit-to-string-enum", stringX, pair0S),
            ("string-enum-to-string-mismatch", pair0S, stringY),
            ("string-enum-to-string", pair0S, stringType),
            ("enum-union-same-name-values", pair0Union, pair1Union),
            ("enum-union-same-name-differ", pair0Union, pair2Union),
            ("enum-union-to-member", pair0Union, pair0A),
            ("member-to-enum-union", pair0A, pair0Union),
            ("const-member-to-regular-member", constNameConstA, constNameRegularA),
            ("const-member-to-number-lit", constNameConstA, number1),
            ("computed-enum-self", opaque, opaque),
            ("member-b-self", pair0B, pair1B),
            ("string-member-self", pair0S, pair1S),
        ];
        foreach ((string name, CheckerType source, CheckerType target) in relationPairs)
        {
            string prefix = "relation." + name;
            Emit(prefix + ".identity", relationChecker.IsTypeIdenticalTo(source, target));
            Emit(prefix + ".subtype", relationChecker.IsTypeSubtypeOf(source, target));
            Emit(prefix + ".strictSubtype", relationChecker.IsTypeStrictSubtypeOf(source, target));
            Emit(prefix + ".assignable", relationChecker.IsTypeAssignableToRelation(source, target));
            Emit(prefix + ".comparable", relationChecker.IsTypeComparableTo(source, target));
        }
        return lines;
    }

    private static string ContainerName(Node container)
    {
        Node? name = NodeAccessors.Name(container);
        return name is null ? "-" : NodeAccessors.Text(name);
    }

    private static void VerifyResolverFixture(Fixture[] fixtures, ResolverCounter counter)
    {
        Fixture fixture = fixtures.Single(item => item.Key == "member-refs");
        SourceFile[] files = ParseAndBind(fixture.Sources);
        Checker checker = NewChecker(files, isolatedModules: false);
        EnumDeclaration declaration = files[0].Statements!.Nodes!.OfType<EnumDeclaration>().Single();
        Node[] members = declaration.Members!.Nodes!;
        for (int index = 0; index < members.Length; index++)
        {
            VerifyResolver(checker, declaration, members[index], counter);
        }

        Node[] identifiers = members
            .Skip(1)
            .SelectMany(member => Descendants(member).OfType<Identifier>())
            .ToArray();
        foreach (Identifier identifier in identifiers)
        {
            if (identifier.Parent is PropertyAccessExpression access && ReferenceEquals(access.Name, identifier))
            {
                continue;
            }

            Node? container = checker.EnumResolver.GetReferencedExportContainer(identifier, prefixLocals: false);
            if (!ReferenceEquals(container, declaration))
            {
                string text = NodeAccessors.Text(identifier);
                bool shouldResolve = text is "A" or "B" or "C" or "D";
                if (shouldResolve)
                {
                    throw new InvalidDataException($"Enum resolver lost export container for identifier '{text}'.");
                }
            }

            counter.Increment();
        }

        Identifier external = (Identifier)new NodeFactory().NewIdentifier("outside");
        if (checker.EnumResolver.GetReferencedExportContainer(external, prefixLocals: false) is not null)
        {
            throw new InvalidDataException("Unparented identifier unexpectedly has an export container.");
        }

        counter.Increment();
    }

    private static void VerifyRuntimeTransform(Fixture[] fixtures)
    {
        Fixture fixture = fixtures.Single(item => item.Key == "member-refs");
        SourceFile sourceFile = ParseAndBind(fixture.Sources)[0];
        Checker checker = NewChecker([sourceFile], isolatedModules: false);
        var compilerOptions = new CompilerOptions();
        EmitContext emitContext = EmitContext.NewEmitContext();
        var typeEraser = new TypeEraserTransformer(compilerOptions, emitContext);
        SourceFile erased = typeEraser.TransformSourceFile(sourceFile);
        var runtimeTransformer = new EnumRuntimeSyntaxTransformer(
            compilerOptions,
            checker.EnumResolver,
            emitContext);
        SourceFile transformed = runtimeTransformer.TransformSourceFile(erased);
        var printer = new Printer(
            new PrinterOptions
            {
                NewLine = NewLineKind.LF,
                RemoveComments = true,
            },
            new PrintHandlers(),
            emitContext);
        string emitted = printer.Emit(transformed.AsNode(), transformed);
        string[] expected =
        [
            "Ref[Ref[\"A\"] = 2] = \"A\"",
            "Ref[Ref[\"B\"] = 5] = \"B\"",
            "Ref[Ref[\"C\"] = 4] = \"C\"",
            "Ref[Ref[\"D\"] = 9] = \"D\"",
        ];
        foreach (string fragment in expected)
        {
            if (!emitted.Contains(fragment, StringComparison.Ordinal))
            {
                throw new InvalidDataException(
                    $"Runtime enum transform did not emit expected fragment: {fragment}\n{emitted}");
            }
        }
    }

    private static void VerifyResolver(
        Checker checker,
        EnumDeclaration declaration,
        Node member,
        ResolverCounter counter)
    {
        EvaluatorResult expected = checker.GetEnumMemberValue(member);
        RuntimeEnumMemberValue actual = checker.EnumResolver.GetEnumMemberValue(member);
        if (!Equals(expected.Value, actual.Value) ||
            expected.IsSyntacticallyString != actual.IsSyntacticallyString)
        {
            throw new InvalidDataException("CheckerEnumResolver.GetEnumMemberValue differs from the checker getter.");
        }

        if (Descendants(member).OfType<Identifier>().FirstOrDefault() is { } name &&
            checker.EnumResolver.GetReferencedExportContainer(name, prefixLocals: false) is not { } container)
        {
            throw new InvalidDataException("Enum resolver did not resolve a member initializer name.");
        }

        counter.Increment();
    }

    private static IEnumerable<Node> Descendants(Node node)
    {
        yield return node;
        var children = new List<Node>();
        node.ForEachChild(child =>
        {
            children.Add(child);
            return false;
        });
        foreach (Node child in children)
        {
            foreach (Node descendant in Descendants(child))
            {
                yield return descendant;
            }
        }
    }

    private static SourceFile[] ParseAndBind(string[] sources)
    {
        var files = new SourceFile[sources.Length];
        for (int index = 0; index < sources.Length; index++)
        {
            string path = "/oracle/check-enum-" + index.ToString(CultureInfo.InvariantCulture) + ".ts";
            RootedFilePath filePath = TsPathHelpers.RootedFilePathFromNormalized(path);
            var options = new SourceFileParseOptions
            {
                FileName = filePath,
                PathKey = CaseSensitivity.CaseSensitive.PathKey(filePath.AsPath()),
            };
            SourceFile file = ParserClass.ParseSourceFile(options, sources[index], ScriptKind.TS);
            Binder.BindSourceFile(file);
            files[index] = file;
        }

        return files;
    }

    private static Checker NewChecker(
        SourceFile[] files,
        bool isolatedModules,
        bool erasableSyntaxOnly = false,
        ModuleKind module = ModuleKind.None)
    {
        ModuleKind effectiveModule = module == ModuleKind.None ? ModuleKind.ESNext : module;
        var checker = new Checker
        {
            StrictNullChecks = true,
            ExactOptionalPropertyTypes = false,
            NoImplicitAny = false,
            UseUnknownInCatchVariables = false,
            CompilerOptions = new CompilerOptions(),
            Files = files,
            LanguageVersion = ScriptTarget.ESNext,
            ModuleKind = effectiveModule,
        };
        if (isolatedModules)
        {
            checker.CompilerOptions.IsolatedModules = Tristate.TSTrue;
        }
        if (erasableSyntaxOnly)
        {
            checker.CompilerOptions.ErasableSyntaxOnly = Tristate.TSTrue;
        }
        if (module != ModuleKind.None)
        {
            checker.CompilerOptions.Module = module;
        }

        checker.FileIndexMap = new Dictionary<SourceFile, int>(ReferenceEqualityComparer.Instance);
        for (int index = 0; index < files.Length; index++)
        {
            checker.FileIndexMap[files[index]] = index;
        }

        checker.InitializePrimitiveTypes();
        checker.InitializeExpressionTypes();
        foreach (SourceFile file in files)
        {
            if (file.Locals is null)
            {
                continue;
            }

            foreach ((_, Symbol? symbol) in file.Locals.All())
            {
                if (symbol is not null)
                {
                    checker.MergeGlobalSymbol(symbol);
                }
            }
        }

        foreach (string name in new[] { "Infinity", "NaN" })
        {
            checker.Globals.Set(name, checker.NewSymbol(SymbolFlags.BlockScopedVariable, name));
        }

        return checker;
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
                File.Exists(Path.Combine(fullPath, "evaluator", "evaluator.go")))
            {
                return fullPath;
            }

            string? parent = Directory.GetParent(fullPath)?.FullName;
            if (parent is not null &&
                File.Exists(Path.Combine(parent, "checker", "checker.go")) &&
                File.Exists(Path.Combine(parent, "evaluator", "evaluator.go")))
            {
                return parent;
            }
        }

        throw new FileNotFoundException("Upstream checker/checker.go and evaluator/evaluator.go were not found.");
    }

    private static async Task<List<string>> RunGoOracleAsync(string upstreamInternal)
    {
        string tscRoot = Directory.GetParent(upstreamInternal)?.FullName
            ?? throw new InvalidDataException("Upstream internal directory has no parent.");
        string goSumPath = Path.Combine(tscRoot, "go.sum");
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
            "tscs-checkenum-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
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
                BuildGoModule(tscRoot),
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            await File.WriteAllTextAsync(
                Path.Combine(tempDirectory, "main.go"),
                OracleMain,
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

            string virtualPath = Path.Combine(upstreamInternal, "checker", "zz_tscs_checkenum_oracle.go")
                .Replace('\\', '/');
            string backingPath = tempHookPath.Replace('\\', '/');
            string overlayJson = "{\"Replace\":{" +
                JsonSerializer.Serialize(virtualPath) + ":" + JsonSerializer.Serialize(backingPath) + "}}";
            await File.WriteAllTextAsync(
                Path.Combine(tempDirectory, "overlay.json"),
                overlayJson,
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

            string goExecutable = Environment.GetEnvironmentVariable("TSCS_GO1274") is { Length: > 0 } configuredGo
                ? configuredGo
                : "go";
            string output = await RunProcessAsync(
                goExecutable,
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
        "module github.com/microsoft/TypeScript/tsc/checkenumoracle\n\n" +
        "go 1.27\n\n" +
        "require github.com/microsoft/TypeScript/tsc v0.0.0\n\n" +
        "replace github.com/microsoft/TypeScript/tsc => " + upstreamRoot.Replace('\\', '/') + "\n";

    private const string OracleMain = """
        package main

        import (
            "bufio"
            "fmt"
            "os"

            "github.com/microsoft/TypeScript/tsc/internal/checker"
        )

        func main() {
            lines, err := checker.RunTSCSCheckEnumOracle()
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
                string expectedText = expectedLine ?? "<missing>";
                string actualText = actualLine ?? "<missing>";
                int contextStart = Math.Max(0, index - 6);
                int contextEnd = Math.Min(count - 1, index + 2);
                var context = new List<string>();
                for (int contextIndex = contextStart; contextIndex <= contextEnd; contextIndex++)
                {
                    string? csharpLine = contextIndex < expected.Count ? expected[contextIndex] : null;
                    string? goLine = contextIndex < actual.Count ? actual[contextIndex] : null;
                    string csharpText = csharpLine ?? "<missing>";
                    string goText = goLine ?? "<missing>";
                    context.Add($"  {contextIndex + 1}: C#={csharpText} | Go={goText}");
                }
                throw new InvalidDataException(
                    $"Go enum oracle mismatch at line {index + 1}.\nC#: {expectedText}\nGo: {actualText}\n" +
                    string.Join('\n', context));
            }
        }
    }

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
            CreateNoWindow = true,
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
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(120));
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException($"{fileName} exceeded 120 seconds.");
        }

        string stdout = await stdoutTask;
        string stderr = await stderrTask;
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException(
                $"{fileName} exited with {process.ExitCode.ToString(CultureInfo.InvariantCulture)}: {stderr}");
        }

        return stdout;
    }

    private sealed class ResolverCounter
    {
        internal int Count { get; private set; }
        internal void Increment() => Count++;
    }
}
