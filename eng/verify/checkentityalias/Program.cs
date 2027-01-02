// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/checker.go,
// .reference/TypeScript/tsc/internal/compiler/program.go, and
// .reference/TypeScript/tsc/internal/checker/nodebuilderimpl.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: real multi-file Go differential verifier for the
// Checker/Symbols entity-name resolution slice, including alias targets,
// qualified names, declared type references, diagnostics, and error fallbacks.

using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using TypeScriptCS.Ast;
using TypeScriptCS.Compiler.Graph;
using TypeScriptCS.Core;
using TypeScriptCS.Vfs.OsVfs;
using AstApi = TypeScriptCS.Ast.Ast;
using CheckerApi = TypeScriptCS.Checker.Checker;
using CheckerProgram = TypeScriptCS.Checker.Program;
using CheckerType = TypeScriptCS.Checker.Type;
using Diagnostic = TypeScriptCS.Ast.Diagnostic;
using TsPathHelpers = TypeScriptCS.TsPath.TsPath;

namespace CheckEntityAliasVerifier;

internal sealed record EntityProbe(
    string Id,
    string File,
    int Kind,
    string Text,
    int Occurrence,
    string Mode,
    uint Meaning,
    bool IgnoreErrors,
    bool DontResolveAlias,
    bool CheckDiagnostics);

internal static class Program
{
    private static readonly (string Path, string Source)[] FixtureFiles =
    [
        ("leaf.ts", """
            /* 叶子😀 */
            export interface Leaf { field: string; }
            export type LeafAlias = Leaf;
            export const value: number = 1;
            export namespace Inner {
              export interface Deep { flag: boolean; }
              export const member: number = 2;
            }
            export interface One { a: number; }
            """),
        ("default.ts", """
            /* 默认😀 */
            export default interface DefaultShape { size: number; }
            """),
        ("reexport.ts", """
            /* 桥接😀 */
            export { Leaf as MidLeaf, value as midValue, Inner as MidInner } from "./leaf";
            export { default as MidDefault } from "./default";
            export type { LeafAlias as MidAlias } from "./leaf";
            """),
        ("star.ts", """
            /* 星号导出😀 */
            export * from "./leaf";
            """),
        ("main.ts", """
            /* 主文件😀 */
            import * as api from "./leaf";
            import DefaultShape from "./default";
            import { Leaf as ImportedLeaf, Inner as ImportedNs, value as importedValue, One as ImportedOne } from "./leaf";
            import { MidLeaf, MidInner, midValue, MidDefault, MidAlias } from "./reexport";
            import type { MidLeaf as TypeOnlyLeaf } from "./reexport";
            import { Leaf as StarLeaf } from "./star";

            export type ApiLeaf = api.Leaf;
            export type ApiDeep = api.Inner.Deep;
            export type ApiValueType = typeof api.value;
            export type ApiMemberType = typeof api.Inner.member;
            export type ImportedLeafAlias = ImportedLeaf;
            export type ImportedDeepAlias = ImportedNs.Deep;
            export type MidLeafAlias = MidLeaf;
            export type MidDeepAlias = MidInner.Deep;
            export type DefaultShapeAlias = DefaultShape;
            export type MidDefaultAlias = MidDefault;
            export type MidAliasAlias = MidAlias;
            export type TypeOnlyLeafAlias = TypeOnlyLeaf;
            export type StarLeafAlias = StarLeaf;
            export interface Holder {
              one: ImportedLeaf;
              two: MidLeaf;
              three: DefaultShape;
              four: TypeOnlyLeaf;
            }
            export const selectedValue: number = importedValue;
            export const selectedMidValue: number = midValue;
            export const selectedQualified: number = api.value;
            export const selectedDeep: number = api.Inner.member;
            """),
        ("globals.ts", """
            /* 全局😀 */
            namespace GlobalNs {
              export interface Item { id: number; }
              export namespace Deep {
                export interface Node2 { name: string; }
              }
              export const count: number = 2;
            }
            type GlobalItemAlias = GlobalNs.Item;
            type GlobalNodeAlias = GlobalNs.Deep.Node2;
            type GlobalMissingAlias = GlobalNs.DoesNotExist;
            type GlobalUnknownAlias = UnknownRoot.Child;
            type GlobalCount = typeof GlobalNs.count;
            const globalValueUse: number = GlobalNs.count;
            """),
        ("cross-global.ts", """
            /* 全局跨文件😀 */
            type CrossFileGlobal = GlobalNs.Item;
            type CrossFileDeep = GlobalNs.Deep.Node2;
            """),
        ("unresolved.ts", """
            /* 未解析😀 */
            type MissingOne = Ghost.Left.Value;
            type MissingOneAgain = Ghost.Left.Value;
            type MissingRootAgain = Ghost.Left.Value;
            type MissingOtherLeft = Ghost.Right.Value;
            type MissingNested = Ghost.Left.Deep.Leaf;
            type JustMissing = UnknownLeaf;
            type JustMissingAgain = UnknownLeaf;
            type Ignored = CompletelyMissingIgnore;
            """),
        ("missing-alias.ts", """
            /* 缺失别名😀 */
            import { missing as missingImport, One as present } from "./leaf";
            import MissingDefault from "./does-not-exist";
            export type UseMissingImport = missingImport;
            export type UseMissingDefault = MissingDefault;
            export type UsePresent = present;
            """),
        ("errors.ts", """
            /* 错误😀 */
            import * as leafNs from "./leaf";
            type GoodErrorProbe = leafNs.Leaf;
            type TypoErrorProbe = leafNs.Leaff;
            type InnerTypoErrorProbe = leafNs.Inne;
            type NotNamespaceProbe = leafNs.Leaf.Member;
            type MissingMemberProbe = leafNs.NoSuchMember;
            type MissingIdentifierProbe = CompletelyMissing;
            type MissingNamespaceProbe = CompletelyMissingNs.Member;
            type ValueMemberProbe = leafNs.value.Inner;
            """),
        ("cycle-a.ts", """
            /* 循环A😀 */
            export { cycleB as cycleA } from "./cycle-b";
            """),
        ("cycle-b.ts", """
            /* 循环B😀 */
            export { cycleA as cycleB } from "./cycle-a";
            """),
        ("cycle-main.ts", """
            /* 循环入口😀 */
            import { cycleA } from "./cycle-a";
            export type UseCycle = cycleA;
            """),
    ];

    private sealed record ProbeRun(
        EntityProbe Probe,
        string File,
        Node Node,
        Symbol? Symbol,
        CheckerType? Type,
        Node? TypeOnly,
        Diagnostic[] Diagnostics);

    private static async Task<int> Main(string[] args)
    {
        try
        {
            Console.OutputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
            string upstreamInternal = ResolveUpstreamInternal(args);
            string fixtureRoot = Path.Combine(
                Path.GetTempPath(),
                "tscs-checkentityalias-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
            Directory.CreateDirectory(fixtureRoot);
            try
            {
                List<EntityProbe> probes = WriteFixture(fixtureRoot);
                List<string> actual = RunCSharpProbes(
                    fixtureRoot,
                    probes,
                    out Dictionary<string, ProbeRun> runs,
                    out CheckerApi checker);
                List<string> oracle = await RunGoOracleAsync(upstreamInternal, fixtureRoot);
                Compare(oracle, actual);
                VerifyIdentityAndDiagnostics(runs, checker);
                Console.WriteLine(
                    "ALL PASSED: Checker/Symbols entity and alias resolution matched Go on " +
                    probes.Count.ToString(CultureInfo.InvariantCulture) + " multi-file probes");
                return 0;
            }
            finally
            {
                Directory.Delete(fixtureRoot, recursive: true);
            }
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine(exception);
            return 1;
        }
    }

    private static EntityProbe E(
        string id,
        string file,
        Kind kind,
        string text,
        int occurrence,
        SymbolFlags meaning,
        bool ignoreErrors = false,
        bool dontResolveAlias = false,
        bool checkDiagnostics = true) =>
        new(
            id,
            file,
            (int)kind,
            text,
            occurrence,
            "entity",
            (uint)meaning,
            ignoreErrors,
            dontResolveAlias,
            checkDiagnostics);

    private static EntityProbe TR(
        string id,
        string file,
        string text,
        int occurrence = 0,
        bool ignoreErrors = false,
        bool checkDiagnostics = true) =>
        new(
            id,
            file,
            (int)Kind.TypeReference,
            text,
            occurrence,
            "typeref",
            (uint)SymbolFlags.Type,
            ignoreErrors,
            DontResolveAlias: false,
            checkDiagnostics);

    private static EntityProbe T(string id, string file, string text, int occurrence = 0) =>
        new(
            id,
            file,
            (int)Kind.TypeReference,
            text,
            occurrence,
            "type",
            (uint)SymbolFlags.Type,
            IgnoreErrors: false,
            DontResolveAlias: false,
            CheckDiagnostics: true);

    private static EntityProbe AT(
        string id,
        string file,
        string text,
        int occurrence = 0,
        bool checkDiagnostics = true) =>
        new(
            id,
            file,
            (int)Kind.Identifier,
            text,
            occurrence,
            "symboltype",
            (uint)SymbolFlags.Alias,
            IgnoreErrors: false,
            DontResolveAlias: true,
            CheckDiagnostics: checkDiagnostics);

    private static List<EntityProbe> WriteFixture(string root)
    {
        foreach ((string path, string source) in FixtureFiles)
        {
            File.WriteAllText(
                Path.Combine(root, path),
                source.Replace("\r\n", "\n", StringComparison.Ordinal),
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        }

        File.WriteAllText(
            Path.Combine(root, "tsconfig.json"),
            """
            {
              "compilerOptions": {
                "target": "es2022",
                "module": "esnext",
                "moduleResolution": "bundler",
                "strict": true,
                "noLib": true,
                "noEmit": true
              },
              "include": ["*.ts"]
            }
            """,
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

        var probes = new List<EntityProbe>
        {
            E("leaf.leaf-decl", "leaf.ts", Kind.Identifier, "Leaf", 0, SymbolFlags.Type, checkDiagnostics: false),
            E("leaf.alias-decl", "leaf.ts", Kind.Identifier, "LeafAlias", 0, SymbolFlags.Type, checkDiagnostics: false),
            E("leaf.value-decl", "leaf.ts", Kind.Identifier, "value", 0, SymbolFlags.Value, checkDiagnostics: false),
            E("leaf.deep-decl", "leaf.ts", Kind.Identifier, "Deep", 0, SymbolFlags.Type, checkDiagnostics: false),
            E("leaf.member-decl", "leaf.ts", Kind.Identifier, "member", 0, SymbolFlags.Value, checkDiagnostics: false),
            E("default.default-decl", "default.ts", Kind.Identifier, "DefaultShape", 0, SymbolFlags.Type, checkDiagnostics: false),

            E("main.imported-leaf", "main.ts", Kind.Identifier, "ImportedLeaf", 1, SymbolFlags.Type),
            E("main.imported-leaf-dont", "main.ts", Kind.Identifier, "ImportedLeaf", 1, SymbolFlags.Type, dontResolveAlias: true),
            E("main.type-only-dont", "main.ts", Kind.Identifier, "TypeOnlyLeaf", 1, SymbolFlags.Type, dontResolveAlias: true),
            E("main.default-shape", "main.ts", Kind.Identifier, "DefaultShape", 1, SymbolFlags.Type),
            E("main.mid-leaf", "main.ts", Kind.Identifier, "MidLeaf", 1, SymbolFlags.Type),
            E("main.mid-alias", "main.ts", Kind.Identifier, "MidAlias", 1, SymbolFlags.Type),
            E("main.star-leaf", "main.ts", Kind.Identifier, "StarLeaf", 1, SymbolFlags.Type),
            E("main.namespace-alias", "main.ts", Kind.Identifier, "api", 1, SymbolFlags.Namespace),
            E("main.imported-value", "main.ts", Kind.Identifier, "importedValue", 1, SymbolFlags.Value),
            E("main.mid-value", "main.ts", Kind.Identifier, "midValue", 1, SymbolFlags.Value),

            E("main.api-leaf-q", "main.ts", Kind.QualifiedName, "api.Leaf", 0, SymbolFlags.Type),
            E("main.api-deep-q", "main.ts", Kind.QualifiedName, "api.Inner.Deep", 0, SymbolFlags.Type),
            E("main.mid-deep-q", "main.ts", Kind.QualifiedName, "MidInner.Deep", 0, SymbolFlags.Type),
            E("main.api-value-typeq", "main.ts", Kind.QualifiedName, "api.value", 0, SymbolFlags.Value),
            E("main.api-member-typeq", "main.ts", Kind.QualifiedName, "api.Inner.member", 0, SymbolFlags.Value),
            E("main.api-value-pa", "main.ts", Kind.PropertyAccessExpression, "api.value", 0, SymbolFlags.Value),
            E("main.api-deep-pa", "main.ts", Kind.PropertyAccessExpression, "api.Inner.member", 0, SymbolFlags.Value),

            TR("main.api-leaf-tr", "main.ts", "api.Leaf"),
            TR("main.api-deep-tr", "main.ts", "api.Inner.Deep"),
            TR("main.imported-leaf-tr", "main.ts", "ImportedLeaf"),
            TR("main.imported-deep-tr", "main.ts", "ImportedNs.Deep"),
            TR("main.mid-leaf-tr", "main.ts", "MidLeaf"),
            TR("main.mid-deep-tr", "main.ts", "MidInner.Deep"),
            TR("main.default-shape-tr", "main.ts", "DefaultShape"),
            TR("main.mid-default-tr", "main.ts", "MidDefault"),
            TR("main.mid-alias-tr", "main.ts", "MidAlias"),
            TR("main.typeonly-tr", "main.ts", "TypeOnlyLeaf"),
            TR("main.star-tr", "main.ts", "StarLeaf"),

            T("main.api-leaf-type", "main.ts", "api.Leaf"),
            T("main.api-deep-type", "main.ts", "api.Inner.Deep"),
            T("main.imported-leaf-type", "main.ts", "ImportedLeaf"),
            T("main.imported-deep-type", "main.ts", "ImportedNs.Deep"),
            T("main.mid-leaf-type", "main.ts", "MidLeaf"),
            T("main.mid-alias-type", "main.ts", "MidAlias"),
            T("main.default-shape-type", "main.ts", "DefaultShape"),
            T("main.typeonly-type", "main.ts", "TypeOnlyLeaf"),
            T("main.star-type", "main.ts", "StarLeaf"),

            E("global.ns-decl", "globals.ts", Kind.Identifier, "GlobalNs", 0, SymbolFlags.Namespace, checkDiagnostics: false),
            E("global.item-decl", "globals.ts", Kind.Identifier, "Item", 0, SymbolFlags.Type, checkDiagnostics: false),
            E("global.qualified", "globals.ts", Kind.QualifiedName, "GlobalNs.Item", 0, SymbolFlags.Type),
            E("global.deep-q", "globals.ts", Kind.QualifiedName, "GlobalNs.Deep.Node2", 0, SymbolFlags.Type),
            E("global.count-typeq", "globals.ts", Kind.QualifiedName, "GlobalNs.count", 0, SymbolFlags.Value),
            E("global.count-pa", "globals.ts", Kind.PropertyAccessExpression, "GlobalNs.count", 0, SymbolFlags.Value),
            TR("global.item-tr", "globals.ts", "GlobalNs.Item"),
            TR("global.deep-tr", "globals.ts", "GlobalNs.Deep.Node2"),
            TR("global.cross-tr", "cross-global.ts", "GlobalNs.Item"),
            TR("global.cross-deep-tr", "cross-global.ts", "GlobalNs.Deep.Node2"),
            TR("global.missing-tr", "globals.ts", "GlobalNs.DoesNotExist"),
            TR("global.unknown-tr", "globals.ts", "UnknownRoot.Child"),

            TR("unresolved.left-a-tr", "unresolved.ts", "Ghost.Left.Value", 0),
            TR("unresolved.left-b-tr", "unresolved.ts", "Ghost.Left.Value", 1),
            TR("unresolved.left-c-tr", "unresolved.ts", "Ghost.Left.Value", 2),
            TR("unresolved.right-tr", "unresolved.ts", "Ghost.Right.Value", 0),
            TR("unresolved.deep-tr", "unresolved.ts", "Ghost.Left.Deep.Leaf", 0),
            TR("unresolved.just-a-tr", "unresolved.ts", "UnknownLeaf", 0),
            TR("unresolved.just-b-tr", "unresolved.ts", "UnknownLeaf", 1),
            TR("unresolved.missing-ignore-tr", "unresolved.ts", "CompletelyMissingIgnore", 0, ignoreErrors: true),
            T("unresolved.left-a-type", "unresolved.ts", "Ghost.Left.Value", 0),
            T("unresolved.just-a-type", "unresolved.ts", "UnknownLeaf", 0),

            TR("missing.missing-import-tr", "missing-alias.ts", "missingImport", checkDiagnostics: false),
            TR("missing.missing-default-tr", "missing-alias.ts", "MissingDefault", checkDiagnostics: false),
            TR("missing.present-tr", "missing-alias.ts", "present"),
            E("missing.missing-import-dont", "missing-alias.ts", Kind.Identifier, "missingImport", 1, SymbolFlags.Type, dontResolveAlias: true, checkDiagnostics: false),
            E("missing.missing-import-entity", "missing-alias.ts", Kind.Identifier, "missingImport", 1, SymbolFlags.Type, checkDiagnostics: false),

            E("cycle.cycle-a-entity", "cycle-main.ts", Kind.Identifier, "cycleA", 1, SymbolFlags.Type, checkDiagnostics: false),
            TR("cycle.cycle-a-tr", "cycle-main.ts", "cycleA", checkDiagnostics: false),

            E("errors.good-q", "errors.ts", Kind.QualifiedName, "leafNs.Leaf", 0, SymbolFlags.Type),
            E("errors.namespace-alias", "errors.ts", Kind.Identifier, "leafNs", 1, SymbolFlags.Namespace),
            TR("errors.typo-tr", "errors.ts", "leafNs.Leaff"),
            TR("errors.inner-typo-tr", "errors.ts", "leafNs.Inne"),
            TR("errors.not-namespace-tr", "errors.ts", "leafNs.Leaf.Member"),
            TR("errors.missing-member-tr", "errors.ts", "leafNs.NoSuchMember"),
            TR("errors.missing-identifier-tr", "errors.ts", "CompletelyMissing"),
            TR("errors.missing-namespace-tr", "errors.ts", "CompletelyMissingNs.Member"),
            TR("errors.value-member-tr", "errors.ts", "leafNs.value.Inner"),
            T("errors.good-type", "errors.ts", "leafNs.Leaf"),

            AT("alias.type.imported-value", "main.ts", "importedValue", 1),
            AT("alias.type.mid-value", "main.ts", "midValue", 1),
            AT("alias.type.namespace", "main.ts", "api", 1),
            AT("alias.type.imported-ns", "main.ts", "ImportedNs", 1),
            AT("alias.type.reexport-ns", "main.ts", "MidInner", 1),
            AT("alias.type.interface", "main.ts", "ImportedLeaf", 1),
            AT("alias.type.type-only", "main.ts", "TypeOnlyLeaf", 1),
            AT("alias.type.type-alias-target", "main.ts", "MidAlias", 1),
            AT("alias.type.default-interface", "main.ts", "MidDefault", 1),
            AT("alias.type.default-shape", "main.ts", "DefaultShape", 1),
            AT("alias.type.missing", "missing-alias.ts", "missingImport", 1, checkDiagnostics: false),
            AT("alias.type.cycle", "cycle-main.ts", "cycleA", 1, checkDiagnostics: false),
        };

        File.WriteAllText(
            Path.Combine(root, "probes.json"),
            JsonSerializer.Serialize(probes, new JsonSerializerOptions { WriteIndented = true }),
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        return probes;
    }

    private static List<string> RunCSharpProbes(
        string root,
        List<EntityProbe> probes,
        out Dictionary<string, ProbeRun> runs,
        out CheckerApi checker)
    {
        var rootDirectory = TsPathHelpers.RootedDirectoryPathFromAbsolute(root);
        ProgramGraph graph = ProgramGraphLoader.LoadFromConfigFile(
            rootDirectory.ResolveFile("tsconfig.json"),
            OsVfs.FS());
        var program = new CheckerProgram(graph);
        checker = program.GetTypeChecker();

        var files = new Dictionary<string, SourceFile>(StringComparer.OrdinalIgnoreCase);
        foreach (ProgramGraphNode node in graph.Files)
        {
            files[Normalize(node.SourceFile.FileName.AsString(), root)] = node.SourceFile;
        }

        runs = new Dictionary<string, ProbeRun>(StringComparer.Ordinal);
        var lines = new List<string>(probes.Count * 8);
        foreach (EntityProbe probe in probes)
        {
            string fileKey = Normalize(rootDirectory.ResolveFile(probe.File).AsString(), root);
            if (!files.TryGetValue(fileKey, out SourceFile? file))
            {
                throw new InvalidDataException("Source file not found: " + probe.File);
            }

            Node node = SelectProbeNode(file.AsNode(), probe)
                ?? throw new InvalidDataException(
                    "Probe node not found: " + probe.Id + " (" +
                    probe.Kind.ToString(CultureInfo.InvariantCulture) + " " + probe.Text +
                    "[" + probe.Occurrence.ToString(CultureInfo.InvariantCulture) + "])");

            checker.Diagnostics = new DiagnosticsCollection();
            Symbol? symbol = null;
            CheckerType? type = null;
            switch (probe.Mode)
            {
                case "entity":
                    symbol = checker.ResolveEntityName(
                        node,
                        (SymbolFlags)probe.Meaning,
                        probe.IgnoreErrors,
                        probe.DontResolveAlias,
                        location: null);
                    break;
                case "typeref":
                    symbol = checker.ResolveTypeReferenceName(
                        node,
                        (SymbolFlags)probe.Meaning,
                        probe.IgnoreErrors);
                    break;
                case "type":
                    type = checker.GetTypeFromTypeNode(node);
                    break;
                case "symboltype":
                    symbol = checker.ResolveEntityName(
                        node,
                        (SymbolFlags)probe.Meaning,
                        probe.IgnoreErrors,
                        probe.DontResolveAlias,
                        location: null);
                    if (symbol is not null)
                    {
                        type = checker.GetTypeOfSymbol(symbol);
                    }

                    break;
                default:
                    throw new InvalidDataException("Unknown probe mode: " + probe.Mode);
            }

            Diagnostic[] diagnostics = probe.CheckDiagnostics
                ? checker.Diagnostics.GetDiagnosticsForFile(file) ?? []
                : [];
            Node? typeOnly = symbol is null ? null : checker.GetTypeOnlyAliasDeclaration(symbol);
            var run = new ProbeRun(probe, fileKey, node, symbol, type, typeOnly, diagnostics);
            runs[probe.Id] = run;

            string prefix = probe.Id;
            lines.Add(prefix + ".result\t" + (probe.Mode == "type" ? "<type>" : DescribeSymbol(symbol, root)));
            lines.Add(prefix + ".typeOnly\t" + DescribeNode(typeOnly, root));
            lines.Add(prefix + ".diagnostics\t" + diagnostics.Length.ToString(CultureInfo.InvariantCulture));
            for (int index = 0; index < diagnostics.Length; index++)
            {
                Diagnostic diagnostic = diagnostics[index];
                lines.Add(
                    prefix + ".diag." + index.ToString(CultureInfo.InvariantCulture) + "\t" +
                    diagnostic.Code().ToString(CultureInfo.InvariantCulture) + "@" +
                    diagnostic.Pos().ToString(CultureInfo.InvariantCulture) + ":" +
                    diagnostic.End().ToString(CultureInfo.InvariantCulture) + "|" +
                    Normalize(diagnostic.ToString(), root));
            }

            if (probe.Mode == "type")
            {
                lines.Add(prefix + ".type.flags\t" + (type is null ? 0u : (uint)type.Flags()).ToString(CultureInfo.InvariantCulture));
                lines.Add(prefix + ".type.objectFlags\t" + (type is null ? 0u : (uint)type.ObjectFlags()).ToString(CultureInfo.InvariantCulture));
                lines.Add(prefix + ".type.symbol\t" + DescribeSymbol(type?.Symbol(), root));
                lines.Add(prefix + ".type.aliasSymbol\t" + DescribeSymbol(type?.Alias()?.SymbolValue, root));
            }
        }

        return lines;
    }

    private static Node? SelectProbeNode(Node root, EntityProbe probe)
    {
        Node? found = null;
        int seen = 0;
        bool Visit(Node node)
        {
            if ((int)node.Kind == probe.Kind)
            {
                string text;
                if (node.Kind == Kind.TypeReference)
                {
                    Node? name = ((TypeReferenceNode)node).TypeName;
                    text = name is null ? string.Empty : GetNodeText(name);
                }
                else if (node.Kind == Kind.Identifier)
                {
                    text = NodeAccessors.Text(node);
                }
                else
                {
                    text = GetNodeText(node);
                }

                if (text == probe.Text)
                {
                    if (seen == probe.Occurrence)
                    {
                        found = node;
                        return true;
                    }

                    seen++;
                }
            }

            return node.ForEachChild(Visit);
        }

        root.ForEachChild(Visit);
        return found;
    }

    private static string GetNodeText(Node node)
    {
        SourceFile? file = AstApi.GetSourceFileOfNode(node);
        return file is null
            ? NodeAccessors.Text(node)
            : TypeScriptCS.Binder.Binder.GetSourceTextOfNodeFromSourceFile(file, node, includeTrivia: false);
    }

    private static void VerifyIdentityAndDiagnostics(
        Dictionary<string, ProbeRun> runs,
        CheckerApi checker)
    {
        Symbol leaf = RequireSymbol(runs, "leaf.leaf-decl");
        AssertSame(runs, "main.imported-leaf", leaf);
        AssertSame(runs, "main.mid-leaf", leaf);
        AssertSame(runs, "main.star-leaf", leaf);
        AssertSame(runs, "main.api-leaf-q", leaf);
        AssertSame(runs, "main.api-leaf-tr", leaf);
        AssertSame(runs, "main.imported-leaf-tr", leaf);
        AssertSame(runs, "main.mid-leaf-tr", leaf);
        AssertSame(runs, "main.star-tr", leaf);
        AssertSame(runs, "errors.good-q", leaf);

        Symbol importedAlias = RequireSymbol(runs, "main.imported-leaf-dont");
        if ((importedAlias.Flags() & SymbolFlags.Alias) == 0 || ReferenceEquals(importedAlias, leaf))
        {
            throw new InvalidDataException("dontResolveAlias did not preserve the import alias symbol.");
        }

        Symbol typeOnlyAlias = RequireSymbol(runs, "main.type-only-dont");
        Node? typeOnly = runs["main.type-only-dont"].TypeOnly;
        if ((typeOnlyAlias.Flags() & SymbolFlags.Alias) == 0 ||
            typeOnly is null ||
            typeOnly.Kind != Kind.ImportSpecifier)
        {
            throw new InvalidDataException("Type-only import marker was not attached to the alias declaration.");
        }

        AssertSame(runs, "main.default-shape", RequireSymbol(runs, "default.default-decl"));
        AssertSame(runs, "main.default-shape-tr", RequireSymbol(runs, "default.default-decl"));
        AssertSame(runs, "main.mid-default-tr", RequireSymbol(runs, "default.default-decl"));
        AssertSame(runs, "main.mid-alias-tr", RequireSymbol(runs, "leaf.alias-decl"));
        AssertSame(runs, "main.api-deep-q", RequireSymbol(runs, "leaf.deep-decl"));
        AssertSame(runs, "main.mid-deep-q", RequireSymbol(runs, "leaf.deep-decl"));
        AssertSame(runs, "main.api-deep-tr", RequireSymbol(runs, "leaf.deep-decl"));
        AssertSame(runs, "main.mid-deep-tr", RequireSymbol(runs, "leaf.deep-decl"));
        AssertSame(runs, "main.imported-deep-tr", RequireSymbol(runs, "leaf.deep-decl"));
        AssertSame(runs, "main.api-value-pa", RequireSymbol(runs, "leaf.value-decl"));
        AssertSame(runs, "main.api-value-typeq", RequireSymbol(runs, "leaf.value-decl"));
        AssertSame(runs, "main.api-deep-pa", RequireSymbol(runs, "leaf.member-decl"));
        AssertSame(runs, "main.api-member-typeq", RequireSymbol(runs, "leaf.member-decl"));

        SourceFile leafFile = RequireFile(runs, checker, "leaf.ts");
        Symbol? moduleSymbol = checker.GetMergedSymbol(leafFile.Symbol);
        if (moduleSymbol is null || !ReferenceEquals(RequireSymbol(runs, "main.namespace-alias"), moduleSymbol))
        {
            throw new InvalidDataException("Namespace import did not resolve to the canonical module symbol.");
        }

        AssertAliasTypeIs(runs, checker, "alias.type.imported-value", checker.NumberType, "the number type");
        AssertAliasTypeIs(runs, checker, "alias.type.mid-value", checker.NumberType, "the number type");
        CheckerType apiType = RequireAliasType(runs, checker, "alias.type.namespace");
        if (ReferenceEquals(apiType, checker.ErrorType))
        {
            throw new InvalidDataException("Namespace alias unexpectedly returned the checker error type.");
        }

        if (apiType.Symbol() is null || !ReferenceEquals(apiType.Symbol(), moduleSymbol))
        {
            throw new InvalidDataException("Namespace alias type did not retain its module symbol.");
        }

        CheckerType importedNamespaceType = RequireAliasType(runs, checker, "alias.type.imported-ns");
        if (ReferenceEquals(importedNamespaceType, checker.ErrorType))
        {
            throw new InvalidDataException("Imported namespace alias unexpectedly returned the checker error type.");
        }

        if (importedNamespaceType.Symbol()?.Name() != "Inner")
        {
            throw new InvalidDataException("Imported namespace alias type did not retain the Inner symbol.");
        }

        CheckerType reexportNamespaceType = RequireAliasType(runs, checker, "alias.type.reexport-ns");
        if (ReferenceEquals(reexportNamespaceType, checker.ErrorType))
        {
            throw new InvalidDataException("Re-exported namespace alias unexpectedly returned the checker error type.");
        }

        if (reexportNamespaceType.Symbol()?.Name() != "Inner")
        {
            throw new InvalidDataException("Re-exported namespace alias type did not retain the Inner symbol.");
        }

        AssertAliasTypeIs(runs, checker, "alias.type.interface", checker.ErrorType, "the error type");
        AssertAliasTypeIs(runs, checker, "alias.type.type-only", checker.ErrorType, "the error type");
        AssertAliasTypeIs(runs, checker, "alias.type.type-alias-target", checker.ErrorType, "the error type");
        AssertAliasTypeIs(runs, checker, "alias.type.default-interface", checker.ErrorType, "the error type");
        AssertAliasTypeIs(runs, checker, "alias.type.default-shape", checker.ErrorType, "the error type");
        AssertAliasTypeIs(runs, checker, "alias.type.missing", checker.ErrorType, "the error type");
        AssertAliasTypeIs(runs, checker, "alias.type.cycle", checker.ErrorType, "the error type");

        Symbol? repeated = checker.ResolveEntityName(
            runs["main.imported-leaf"].Node,
            SymbolFlags.Type,
            ignoreErrors: false,
            dontResolveAlias: false,
            location: null);
        if (!ReferenceEquals(repeated, leaf))
        {
            throw new InvalidDataException("Resolved import alias was not stable by reference identity.");
        }

        AssertTypeSymbol(runs, "main.api-deep-type", "Deep");
        AssertTypeSymbol(runs, "main.imported-leaf-type", "Leaf");
        AssertTypeSymbol(runs, "main.mid-leaf-type", "Leaf");
        AssertTypeSymbol(runs, "main.default-shape-type", "default");
        AssertTypeSymbol(runs, "errors.good-type", "Leaf");
        AssertSame(runs, "global.item-tr", RequireSymbol(runs, "global.item-decl"));
        AssertSame(runs, "global.cross-tr", RequireSymbol(runs, "global.item-decl"));
        AssertSame(runs, "global.qualified", RequireSymbol(runs, "global.item-decl"));

        Symbol unresolved = RequireSymbol(runs, "unresolved.left-a-tr");
        Symbol unresolvedAgain = RequireSymbol(runs, "unresolved.left-b-tr");
        Symbol unresolvedRootAgain = RequireSymbol(runs, "unresolved.left-c-tr");
        Symbol unresolvedRight = RequireSymbol(runs, "unresolved.right-tr");
        Symbol unresolvedDeep = RequireSymbol(runs, "unresolved.deep-tr");
        if (!ReferenceEquals(unresolved, unresolvedAgain) ||
            !ReferenceEquals(unresolved, unresolvedRootAgain) ||
            ReferenceEquals(unresolved, unresolvedRight) ||
            ReferenceEquals(unresolved, unresolvedDeep) ||
            (unresolved.Flags() & SymbolFlags.TypeAlias) == 0 ||
            (unresolved.CheckFlags() & CheckFlags.Unresolved) == 0 ||
            unresolved.Name() != "Value" ||
            unresolved.Parent()?.Name() != "Left" ||
            unresolved.Parent()?.Parent()?.Name() != "Ghost")
        {
            throw new InvalidDataException("Unresolved qualified symbols were not interned by full parent path.");
        }

        Symbol unresolvedLeaf = RequireSymbol(runs, "unresolved.just-a-tr");
        Symbol? unresolvedLeafTypeAlias = runs["unresolved.just-a-type"].Type?.Alias()?.SymbolValue;
        if (!ReferenceEquals(unresolvedLeaf, RequireSymbol(runs, "unresolved.just-b-tr")) ||
            !ReferenceEquals(unresolvedLeaf, unresolvedLeafTypeAlias))
        {
            throw new InvalidDataException("Unresolved identifier identity was not shared across type references.");
        }

        AssertUnknown(runs, checker, "unresolved.missing-ignore-tr");
        AssertUnknown(runs, checker, "missing.missing-import-entity");
        AssertUnknown(runs, checker, "cycle.cycle-a-entity");
        AssertUnresolved(runs, "missing.missing-default-tr", "MissingDefault");
        AssertUnresolved(runs, "cycle.cycle-a-tr", "cycleA");

        if (runs["unresolved.missing-ignore-tr"].Diagnostics.Length != 0)
        {
            throw new InvalidDataException("ignoreErrors unresolved type reference emitted diagnostics.");
        }

        AssertDiagnostic(runs, "errors.typo-tr", 2724);
        AssertDiagnostic(runs, "errors.inner-typo-tr", 2724);
        AssertDiagnostic(runs, "errors.not-namespace-tr", 2713);
        AssertDiagnostic(runs, "errors.missing-member-tr", 2694);
        AssertDiagnostic(runs, "errors.missing-identifier-tr", 2304);
        AssertDiagnostic(runs, "errors.missing-namespace-tr", 2503);
        AssertDiagnostic(runs, "errors.value-member-tr", 2694);
        AssertDiagnostic(runs, "unresolved.left-a-tr", 2503);
        AssertDiagnostic(runs, "global.unknown-tr", 2503);
        AssertDiagnostic(runs, "global.missing-tr", 2694);
        AssertNoDiagnostics(runs, "errors.good-q");
        AssertNoDiagnostics(runs, "errors.good-type");

        if (!ReferenceEquals(
                RequireSymbol(runs, "main.typeonly-tr"),
                leaf) ||
            runs["missing.present-tr"].Symbol is null ||
            (runs["missing.missing-import-dont"].Symbol?.Flags() & SymbolFlags.Alias) == 0)
        {
            throw new InvalidDataException("Alias and missing-export identity checks failed.");
        }
    }

    private static SourceFile RequireFile(
        Dictionary<string, ProbeRun> runs,
        CheckerApi checker,
        string relativePath)
    {
        foreach (SourceFile file in checker.Files)
        {
            if (file.FileName.AsString().Replace('\\', '/').EndsWith("/" + relativePath, StringComparison.OrdinalIgnoreCase))
            {
                return file;
            }
        }

        throw new InvalidDataException("Checker source file was not found: " + relativePath);
    }

    private static Symbol RequireSymbol(Dictionary<string, ProbeRun> runs, string id)
    {
        return runs[id].Symbol ?? throw new InvalidDataException("Expected a resolved symbol for probe: " + id);
    }

    private static CheckerType RequireAliasType(
        Dictionary<string, ProbeRun> runs,
        CheckerApi checker,
        string id)
    {
        Symbol symbol = RequireSymbol(runs, id);
        if ((symbol.Flags() & SymbolFlags.Alias) == 0)
        {
            throw new InvalidDataException("Alias type probe did not resolve an alias symbol: " + id);
        }

        CheckerType type = runs[id].Type
            ?? throw new InvalidDataException("Expected a resolved type for alias probe: " + id);
        if (!ReferenceEquals(checker.GetTypeOfSymbol(symbol), type))
        {
            throw new InvalidDataException("Alias type was not stable by reference identity: " + id);
        }

        if (!ReferenceEquals(checker.ValueSymbolLinks.Get(symbol).ResolvedType, type))
        {
            throw new InvalidDataException("Alias value link did not cache the resolved type: " + id);
        }

        return type;
    }

    private static void AssertAliasTypeIs(
        Dictionary<string, ProbeRun> runs,
        CheckerApi checker,
        string id,
        CheckerType? expected,
        string description)
    {
        CheckerType actual = RequireAliasType(runs, checker, id);
        if (expected is null || !ReferenceEquals(actual, expected))
        {
            throw new InvalidDataException("Alias type probe did not return " + description + ": " + id);
        }
    }

    private static void AssertSame(
        Dictionary<string, ProbeRun> runs,
        string id,
        Symbol expected,
        bool expectEqual = true)
    {
        Symbol? actual = runs[id].Symbol;
        if (ReferenceEquals(actual, expected) != expectEqual)
        {
            throw new InvalidDataException("Symbol identity assertion failed for probe: " + id);
        }
    }

    private static void AssertTypeSymbol(
        Dictionary<string, ProbeRun> runs,
        string id,
        string expectedName)
    {
        Symbol? symbol = runs[id].Type?.Symbol();
        if (symbol is null || symbol.Name() != expectedName)
        {
            throw new InvalidDataException(
                "Type symbol assertion failed for probe: " + id +
                " (expected '" + expectedName + "', actual '" + (symbol?.Name() ?? "<nil>") + "').");
        }
    }

    private static void AssertUnknown(
        Dictionary<string, ProbeRun> runs,
        CheckerApi checker,
        string id)
    {
        if (!ReferenceEquals(runs[id].Symbol, checker.UnknownSymbol))
        {
            throw new InvalidDataException("Probe did not return the checker unknown symbol: " + id);
        }
    }

    private static void AssertUnresolved(
        Dictionary<string, ProbeRun> runs,
        string id,
        string expectedName)
    {
        Symbol symbol = RequireSymbol(runs, id);
        if ((symbol.Flags() & SymbolFlags.TypeAlias) == 0 ||
            (symbol.CheckFlags() & CheckFlags.Unresolved) == 0 ||
            symbol.Name() != expectedName)
        {
            throw new InvalidDataException("Probe did not return an unresolved fallback symbol: " + id);
        }
    }

    private static void AssertDiagnostic(Dictionary<string, ProbeRun> runs, string id, int code)
    {
        if (!runs[id].Diagnostics.Any(diagnostic => diagnostic.Code() == code))
        {
            throw new InvalidDataException(
                "Probe " + id + " did not report diagnostic TS" +
                code.ToString(CultureInfo.InvariantCulture) + ".");
        }
    }

    private static void AssertNoDiagnostics(Dictionary<string, ProbeRun> runs, string id)
    {
        if (runs[id].Diagnostics.Length != 0)
        {
            throw new InvalidDataException("Probe unexpectedly reported a diagnostic: " + id);
        }
    }

    private static string DescribeSymbol(Symbol? symbol, string root)
    {
        if (symbol is null)
        {
            return "<nil>";
        }

        string parent = "<nil>";
        if (symbol.Parent() is { } parentSymbol)
        {
            parent = Escape(Normalize(parentSymbol.Name(), root)) + ":" +
                ((uint)parentSymbol.Flags()).ToString(CultureInfo.InvariantCulture);
        }

        string declarations = symbol.Declarations() is { } declarationNodes
            ? string.Join("|", declarationNodes.Select(node => DescribeNode(node, root)))
            : string.Empty;
        return "name=" + Escape(Normalize(symbol.Name(), root)) +
            ";flags=" + ((uint)symbol.Flags()).ToString(CultureInfo.InvariantCulture) +
            ";checkFlags=" + ((uint)symbol.CheckFlags()).ToString(CultureInfo.InvariantCulture) +
            ";path=" + Escape(Normalize(GetSymbolPath(symbol), root)) +
            ";parent=" + parent +
            ";decls=[" + declarations + "]" +
            ";value=" + DescribeNode(symbol.ValueDeclaration(), root);
    }

    private static string GetSymbolPath(Symbol symbol)
    {
        Symbol? parent = symbol.Parent();
        return parent is null ? symbol.Name() : GetSymbolPath(parent) + "." + symbol.Name();
    }

    private static string DescribeNode(Node? node, string root)
    {
        if (node is null)
        {
            return "<nil>";
        }

        SourceFile? file = AstApi.GetSourceFileOfNode(node);
        string path = file is null ? "<none>" : Normalize(file.FileName.AsString(), root);
        return Escape(path) + "@" +
            node.Pos().ToString(CultureInfo.InvariantCulture) + ":" +
            node.End().ToString(CultureInfo.InvariantCulture) + ":" +
            ((int)node.Kind).ToString(CultureInfo.InvariantCulture);
    }

    private static string Escape(string value)
    {
        return value
            .Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("\t", "\\t", StringComparison.Ordinal)
            .Replace("\n", "\\n", StringComparison.Ordinal)
            .Replace("\r", "\\r", StringComparison.Ordinal);
    }

    private static string Normalize(string value, string root)
    {
        value = value.Replace('\\', '/');
        string normalizedRoot = root.Replace('\\', '/').TrimEnd('/');
        if (normalizedRoot.Length == 0)
        {
            return value;
        }

        while (true)
        {
            int index = value.IndexOf(normalizedRoot, StringComparison.OrdinalIgnoreCase);
            if (index < 0)
            {
                return value;
            }

            value = value[..index] + "<ROOT>" + value[(index + normalizedRoot.Length)..];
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
            :
            [
                Path.Combine(Environment.CurrentDirectory, "..", "upstream", "tsc", "internal"),
                Path.Combine(Environment.CurrentDirectory, ".reference", "TypeScript", "tsc", "internal"),
            ];
        foreach (string candidate in candidates)
        {
            string fullPath = Path.GetFullPath(candidate);
            if (File.Exists(Path.Combine(fullPath, "checker", "checker.go")) &&
                File.Exists(Path.Combine(fullPath, "compiler", "program.go")) &&
                File.Exists(Path.Combine(fullPath, "binder", "binder.go")))
            {
                return fullPath;
            }
        }

        throw new DirectoryNotFoundException(
            "Upstream internal directory not found. Pass --upstream <tsc/internal>.");
    }

    private static async Task<List<string>> RunGoOracleAsync(
        string upstreamInternal,
        string fixtureRoot)
    {
        string upstreamRoot = Directory.GetParent(upstreamInternal)?.FullName
            ?? throw new InvalidDataException("Upstream internal directory has no parent.");
        string goSumPath = Path.Combine(upstreamRoot, "go.sum");
        string hookPath = Path.Combine(AppContext.BaseDirectory, "oracle_hook.go");
        string mainPath = Path.Combine(AppContext.BaseDirectory, "oracle_main.go");
        if (!File.Exists(goSumPath) || !File.Exists(hookPath) || !File.Exists(mainPath))
        {
            throw new FileNotFoundException("Go oracle inputs were not found.");
        }

        string tempDirectory = Path.Combine(
            Path.GetTempPath(),
            "tscs-checkentityalias-go-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
        Directory.CreateDirectory(tempDirectory);
        try
        {
            string overlayDirectory = Path.Combine(tempDirectory, "overlay");
            Directory.CreateDirectory(overlayDirectory);
            string tempHookPath = Path.Combine(overlayDirectory, "oracle_hook.go");
            File.Copy(hookPath, tempHookPath);
            File.Copy(mainPath, Path.Combine(tempDirectory, "main.go"));
            File.Copy(goSumPath, Path.Combine(tempDirectory, "go.sum"));
            await File.WriteAllTextAsync(
                Path.Combine(tempDirectory, "go.mod"),
                BuildGoModule(upstreamRoot),
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            string virtualPath = Path.Combine(upstreamInternal, "checker", "zz_tscs_checkentityalias_oracle.go")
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
                ["run", "-mod=mod", "-overlay", "overlay.json", ".", "--fixture-root", fixtureRoot],
                tempDirectory,
                new Dictionary<string, string>
                {
                    ["GOTOOLCHAIN"] = Path.IsPathRooted(goCommand) ? "local" : "go1.27.4",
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
        "module github.com/microsoft/TypeScript/tsc/checkentityaliasoracle\n\n" +
        "go 1.27\n\n" +
        "require github.com/microsoft/TypeScript/tsc v0.0.0\n\n" +
        "replace github.com/microsoft/TypeScript/tsc => " + upstreamRoot.Replace('\\', '/') + "\n";

    private static async Task<string> RunProcessAsync(
        string fileName,
        IReadOnlyList<string> arguments,
        string workingDirectory,
        IReadOnlyDictionary<string, string> environment)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = fileName,
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            UseShellExecute = false,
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

        using var process = new Process { StartInfo = startInfo };
        if (!process.Start())
        {
            throw new InvalidOperationException("Unable to start the Go oracle process.");
        }

        Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync();
        Task<string> stderrTask = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(300));
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException("The Go entity-name oracle process exceeded 300 seconds.");
        }

        string stdout = await stdoutTask;
        string stderr = await stderrTask;
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException(
                "The Go entity-name oracle exited with code " +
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
                string expectedContext = index + 1 < expected.Count ? expected[index + 1] : "<end>";
                string actualContext = index + 1 < actual.Count ? actual[index + 1] : "<end>";
                throw new InvalidDataException(
                    "Go entity-name oracle mismatch at line " +
                    (index + 1).ToString(CultureInfo.InvariantCulture) + ".\nGo: " +
                    (expectedLine ?? "<missing>") + "\nC#: " + (actualLine ?? "<missing>") +
                    "\nGo next: " + expectedContext + "\nC# next: " + actualContext);
            }
        }
    }

    private static string EscapeJson(string value) =>
        value.Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("\"", "\\\"", StringComparison.Ordinal);
}
