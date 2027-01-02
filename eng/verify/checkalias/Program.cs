// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/checker.go and
// .reference/TypeScript/tsc/internal/compiler/program.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: real multi-file Go differential verifier for the
// Checker/AliasResolution slice, using ProgramGraph, Binder exports, and identity checks.

using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using TypeScriptCS.Ast;
using TypeScriptCS.Checker;
using TypeScriptCS.Compiler.Graph;
using TypeScriptCS.Core;
using TypeScriptCS.Vfs.OsVfs;
using AstApi = TypeScriptCS.Ast.Ast;
using CheckerProgram = TypeScriptCS.Checker.Program;
using TsPathHelpers = TypeScriptCS.TsPath.TsPath;

namespace CheckAliasVerifier;

internal sealed record AliasProbe(string Id, string File, int Kind, string Name);

internal static class Program
{
    private static readonly (string Path, string Source)[] FixtureFiles =
    [
        ("a.ts", """
            /* 注释😀 */
            export const alpha = 1;
            export interface Beta { value: string; }
            export function gamma() {}
            export default class RootDefault {}
            """),
        ("default-expression.ts", """
            const actualDefault = 1;
            export default actualDefault;
            """),
        ("missing-default.ts", """
            export default missingDefaultValue;
            """),
        ("missing-equals.ts", """
            export = missingEqualsValue;
            """),
        ("contained-export-assignment.ts", """
            namespace Contained {
              const local = 1;
              export = local;
            }
            """),
        ("bridge-b.ts", """
            export { alpha as middle, default as defaultAlias } from "./a";
            export { default as expressionMiddle } from "./default-expression";
            """),
        ("bridge-c.ts", """
            export {
              middle as finalName,
              defaultAlias as finalDefault,
              expressionMiddle as finalExpression,
            } from "./bridge-b";
            export { default as finalRootDefault } from "./a";
            """),
        ("local.ts", """
            const hidden = 1;
            export { hidden as exposed };
            const localHiddenDefault = 2;
            export { localHiddenDefault as default };
            """),
        ("star-base.ts", """
            export const starValue = 1;
            export interface StarShape { x: number; }
            export default 1;
            """),
        ("star-middle.ts", """
            export * from "./star-base";
            """),
        ("type-leaf.ts", """
            export interface Shape { width: number; }
            """),
        ("type-bridge.ts", """
            export type { Shape as MiddleShape } from "./type-leaf";
            """),
        ("type-export-star.ts", """
            export type * from "./type-leaf";
            """),
        ("local-import-reexport.ts", """
            import { alpha as localAlpha } from "./a";
            export { localAlpha as reexportedAlpha };
            """),
        ("default-reexport.ts", """
            export { default } from "./a";
            """),
        ("namespace-export.ts", """
            export * as ns from "./a";
            """),
        ("star-cycle-a.ts", """
            export * from "./star-cycle-b";
            export const starA = 1;
            """),
        ("star-cycle-b.ts", """
            export * from "./star-cycle-a";
            export const starB = 2;
            """),
        ("collision-left.ts", """
            export const clash = 1;
            """),
        ("collision-right.ts", """
            export const clash = 2;
            """),
        ("collision-bridge.ts", """
            export * from "./collision-left";
            export * from "./collision-right";
            """),
        ("cycle-a.ts", """
            export { cycleB as cycleA } from "./cycle-b";
            """),
        ("cycle-b.ts", """
            export { cycleA as cycleB } from "./cycle-a";
            """),
        ("no-default.ts", """
            export const onlyNamed = 1;
            """),
        ("ambient-base.d.ts", """
            declare module "augmented-pkg" {
                export interface BaseShape { base: string; }
            }
            declare module "ambient-default" {
                export default class AmbientDefault {}
            }
            declare module "node:events" {
                class AmbientEmitter {}
                namespace AmbientEmitter {
                    export { AmbientEmitter };
                    export interface AmbientEmitterOptions { capture?: boolean; }
                    export type AmbientEventTarget<T> = T;
                }
                export = AmbientEmitter;
                export interface SupplementalShape { value: string; }
            }
            declare module "node:stream" {
                class AmbientStream {}
                namespace AmbientStream {
                    export { AmbientStream };
                    export class AmbientReadable extends AmbientStream {}
                    export class AmbientWritable extends AmbientStream {}
                }
                export = AmbientStream;
            }
            declare module "events" {
                import events = require("node:events");
                export = events;
            }
            declare module "ambient-callable" {
                function CallableTarget(value: number): string;
                export = CallableTarget;
            }
            declare module "ambient-callable-var" {
                const CallableVariable: (value: number) => string;
                export = CallableVariable;
            }
            declare module "ambient-object-var" {
                const ObjectDefault: { default: string; value: number };
                export = ObjectDefault;
            }
            """),
        ("ambient-augment.ts", """
            export {};
            declare module "augmented-pkg" {
                export const addedByAugmentation: boolean;
            }
            """),
        ("pattern-base.d.ts", """
            declare module "wild/*" {
                export const wildValue: number;
            }
            """),
        ("pattern-deep.d.ts", """
            declare module "wild/deep/*" {
                export const deepValue: string;
                export const wildValue: boolean;
            }
            """),
        ("pattern-augment.ts", """
            export {};
            declare module "wild/special" {
                export const addedToPattern: string;
            }
            """),
        ("augmented-real.ts", """
            export const baseRealValue = 1;
            """),
        ("augmented-real-extra.ts", """
            export {};
            declare module "./augmented-real" {
                export const extraRealValue: string;
            }
            """),
        ("main.ts", """
            /* 偏移😀 */
            import DefClass from "./a";
            import DefExpression from "./default-expression";
            import * as ns from "./a";
            import {
              alpha as renamedAlpha,
              Beta as RenamedBeta,
              gamma as renamedGamma,
              default as renamedDefaultDirect,
            } from "./a";
            import {
              finalName as renamedFinal,
              finalDefault as renamedDefaultChain,
              finalExpression as renamedExpressionChain,
              finalRootDefault as renamedRootDefault,
            } from "./bridge-c";
            import { exposed as renamedExposed } from "./local";
            import LocalDefault from "./local";
            import { starValue as renamedStar, StarShape as RenamedStarShape } from "./star-middle";
            import type { MiddleShape as ImportedTypeShape } from "./type-bridge";
            import type { Shape as StarTypeShape } from "./type-export-star";
            import { reexportedAlpha as renamedImportedLocal } from "./local-import-reexport";
            import ReexportedDefault from "./default-reexport";
            import { ns as exportedNamespace } from "./namespace-export";
            import { starB as cycleStarB } from "./star-cycle-a";
            import { clash as collisionClash } from "./collision-bridge";
            import StarDefault from "./star-middle";
            import { cycleA } from "./cycle-a";
            import { missingExport as missingBinding } from "./a";
            import MissingDefault from "./no-default";
            import { absent as absentBinding } from "./missing-module";
            import AmbientDefault from "ambient-default";
            import {
              AmbientEmitter,
              AmbientEmitterOptions,
              AmbientEventTarget,
              SupplementalShape,
            } from "node:events";
            import { AmbientReadable } from "node:stream";
            import EventsDefault from "events";
            import * as NodeEventsNamespace from "node:events";
            import * as LegacyEventsNamespace from "events";
            import { BaseShape, addedByAugmentation } from "augmented-pkg";
            import { wildValue as patternWildValue } from "wild/example";
            import { deepValue as patternDeepValue, wildValue as patternDeepWildValue } from "wild/deep/item";
            import { addedToPattern } from "wild/special";
            import { baseRealValue, extraRealValue } from "./augmented-real";
            import { nonexistent as missingNodeCore } from "node:sqlite";
            import * as CallableNamespace from "ambient-callable";
            import * as CallableVariableNamespace from "ambient-callable-var";
            import * as ObjectDefaultNamespace from "ambient-object-var";
            """),
    ];

    private static async Task<int> Main(string[] args)
    {
        try
        {
            string upstreamInternal = ResolveUpstreamInternal(args);
            string fixtureRoot = Path.Combine(
                Path.GetTempPath(),
                "tscs-checkalias-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
            Directory.CreateDirectory(fixtureRoot);
            try
            {
                List<AliasProbe> probes = WriteFixture(fixtureRoot);
                string[] actual = RunCSharpProbes(fixtureRoot, probes, out Dictionary<string, ProbeRun> runs);
                List<string> oracle = await RunGoOracleAsync(upstreamInternal, fixtureRoot);
                Compare(oracle, actual);
                VerifyIdentityAndCache(runs);
                Console.WriteLine(
                    "ALL PASSED: Checker/AliasResolution " +
                    actual.Length.ToString(CultureInfo.InvariantCulture) + " probes matched Go");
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

    private sealed record ProbeRun(
        AliasProbe Probe,
        Checker Checker,
        Node Node,
        Symbol Symbol,
        Symbol? Immediate,
        Symbol? Target,
        bool ResolvedOk,
        Node? TypeOnly);

    private static List<AliasProbe> WriteFixture(string root)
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

        var probes = new List<AliasProbe>
        {
            new("main.renamed-alpha", "main.ts", (int)Kind.ImportSpecifier, "renamedAlpha"),
            new("main.renamed-beta", "main.ts", (int)Kind.ImportSpecifier, "RenamedBeta"),
            new("main.renamed-gamma", "main.ts", (int)Kind.ImportSpecifier, "renamedGamma"),
            new("main.renamed-default-direct", "main.ts", (int)Kind.ImportSpecifier, "renamedDefaultDirect"),
            new("main.default-class", "main.ts", (int)Kind.ImportClause, "DefClass"),
            new("main.default-expression", "main.ts", (int)Kind.ImportClause, "DefExpression"),
            new("main.namespace", "main.ts", (int)Kind.NamespaceImport, "ns"),
            new("main.renamed-final", "main.ts", (int)Kind.ImportSpecifier, "renamedFinal"),
            new("main.renamed-default-chain", "main.ts", (int)Kind.ImportSpecifier, "renamedDefaultChain"),
            new("main.renamed-expression-chain", "main.ts", (int)Kind.ImportSpecifier, "renamedExpressionChain"),
            new("main.renamed-root-default", "main.ts", (int)Kind.ImportSpecifier, "renamedRootDefault"),
            new("main.renamed-exposed", "main.ts", (int)Kind.ImportSpecifier, "renamedExposed"),
            new("main.local-default", "main.ts", (int)Kind.ImportClause, "LocalDefault"),
            new("main.renamed-star", "main.ts", (int)Kind.ImportSpecifier, "renamedStar"),
            new("main.renamed-star-shape", "main.ts", (int)Kind.ImportSpecifier, "RenamedStarShape"),
            new("main.imported-type-shape", "main.ts", (int)Kind.ImportSpecifier, "ImportedTypeShape"),
            new("main.star-type-shape", "main.ts", (int)Kind.ImportSpecifier, "StarTypeShape"),
            new("main.renamed-imported-local", "main.ts", (int)Kind.ImportSpecifier, "renamedImportedLocal"),
            new("main.reexported-default", "main.ts", (int)Kind.ImportClause, "ReexportedDefault"),
            new("main.exported-namespace", "main.ts", (int)Kind.ImportSpecifier, "exportedNamespace"),
            new("main.cycle-star", "main.ts", (int)Kind.ImportSpecifier, "cycleStarB"),
            new("main.collision-star", "main.ts", (int)Kind.ImportSpecifier, "collisionClash"),
            new("main.star-default-missing", "main.ts", (int)Kind.ImportClause, "StarDefault"),
            new("main.cycle", "main.ts", (int)Kind.ImportSpecifier, "cycleA"),
            new("main.missing-export", "main.ts", (int)Kind.ImportSpecifier, "missingBinding"),
            new("main.missing-default", "main.ts", (int)Kind.ImportClause, "MissingDefault"),
            new("main.missing-module", "main.ts", (int)Kind.ImportSpecifier, "absentBinding"),
            new("main.ambient-default", "main.ts", (int)Kind.ImportClause, "AmbientDefault"),
            new("main.ambient-emitter", "main.ts", (int)Kind.ImportSpecifier, "AmbientEmitter"),
            new("main.ambient-options", "main.ts", (int)Kind.ImportSpecifier, "AmbientEmitterOptions"),
            new("main.ambient-event-target", "main.ts", (int)Kind.ImportSpecifier, "AmbientEventTarget"),
            new("main.ambient-supplemental", "main.ts", (int)Kind.ImportSpecifier, "SupplementalShape"),
            new("main.ambient-readable", "main.ts", (int)Kind.ImportSpecifier, "AmbientReadable"),
            new("main.events-default", "main.ts", (int)Kind.ImportClause, "EventsDefault"),
            new("main.node-events-namespace", "main.ts", (int)Kind.NamespaceImport, "NodeEventsNamespace"),
            new("main.legacy-events-namespace", "main.ts", (int)Kind.NamespaceImport, "LegacyEventsNamespace"),
            new("main.ambient-base-shape", "main.ts", (int)Kind.ImportSpecifier, "BaseShape"),
            new("main.ambient-augmented", "main.ts", (int)Kind.ImportSpecifier, "addedByAugmentation"),
            new("main.pattern-wild", "main.ts", (int)Kind.ImportSpecifier, "patternWildValue"),
            new("main.pattern-deep", "main.ts", (int)Kind.ImportSpecifier, "patternDeepValue"),
            new("main.pattern-deep-wild", "main.ts", (int)Kind.ImportSpecifier, "patternDeepWildValue"),
            new("main.pattern-augmented", "main.ts", (int)Kind.ImportSpecifier, "addedToPattern"),
            new("main.real-base", "main.ts", (int)Kind.ImportSpecifier, "baseRealValue"),
            new("main.real-extra", "main.ts", (int)Kind.ImportSpecifier, "extraRealValue"),
            new("main.missing-node-core", "main.ts", (int)Kind.ImportSpecifier, "missingNodeCore"),
            new("main.callable-namespace", "main.ts", (int)Kind.NamespaceImport, "CallableNamespace"),
            new("main.callable-variable-namespace", "main.ts", (int)Kind.NamespaceImport, "CallableVariableNamespace"),
            new("main.object-default-namespace", "main.ts", (int)Kind.NamespaceImport, "ObjectDefaultNamespace"),
            new("bridge-b.middle", "bridge-b.ts", (int)Kind.ExportSpecifier, "middle"),
            new("bridge-c.finalName", "bridge-c.ts", (int)Kind.ExportSpecifier, "finalName"),
            new("bridge-c.finalDefault", "bridge-c.ts", (int)Kind.ExportSpecifier, "finalDefault"),
            new("type-bridge.MiddleShape", "type-bridge.ts", (int)Kind.ExportSpecifier, "MiddleShape"),
            new("namespace-export.ns", "namespace-export.ts", (int)Kind.NamespaceExport, "ns"),
            new("a.alpha", "a.ts", (int)Kind.VariableDeclaration, "alpha"),
            new("a.root-default-class", "a.ts", (int)Kind.ClassDeclaration, "RootDefault"),
            new("default-expression.actual", "default-expression.ts", (int)Kind.VariableDeclaration, "actualDefault"),
            new("missing-default.export-assignment", "missing-default.ts", (int)Kind.ExportAssignment, ""),
            new("missing-equals.export-assignment", "missing-equals.ts", (int)Kind.ExportAssignment, ""),
            new("contained-export-assignment.export-assignment", "contained-export-assignment.ts", (int)Kind.ExportAssignment, ""),
            new("local.hidden", "local.ts", (int)Kind.VariableDeclaration, "hidden"),
            new("local.default-binding", "local.ts", (int)Kind.VariableDeclaration, "localHiddenDefault"),
            new("star-base.starValue", "star-base.ts", (int)Kind.VariableDeclaration, "starValue"),
            new("star-base.StarShape", "star-base.ts", (int)Kind.InterfaceDeclaration, "StarShape"),
            new("star-cycle-b.starB", "star-cycle-b.ts", (int)Kind.VariableDeclaration, "starB"),
            new("collision-left.clash", "collision-left.ts", (int)Kind.VariableDeclaration, "clash"),
            new("type-leaf.Shape", "type-leaf.ts", (int)Kind.InterfaceDeclaration, "Shape"),
            new("ambient-base.AmbientDefault", "ambient-base.d.ts", (int)Kind.ClassDeclaration, "AmbientDefault"),
            new("ambient-base.AmbientEmitter", "ambient-base.d.ts", (int)Kind.ClassDeclaration, "AmbientEmitter"),
            new("ambient-base.AmbientEmitterOptions", "ambient-base.d.ts", (int)Kind.InterfaceDeclaration, "AmbientEmitterOptions"),
            new("ambient-base.AmbientEventTarget", "ambient-base.d.ts", (int)Kind.TypeAliasDeclaration, "AmbientEventTarget"),
            new("ambient-base.SupplementalShape", "ambient-base.d.ts", (int)Kind.InterfaceDeclaration, "SupplementalShape"),
            new("ambient-base.AmbientReadable", "ambient-base.d.ts", (int)Kind.ClassDeclaration, "AmbientReadable"),
            new("ambient-base.BaseShape", "ambient-base.d.ts", (int)Kind.InterfaceDeclaration, "BaseShape"),
            new("ambient-base.events-export-equals", "ambient-base.d.ts", (int)Kind.ExportAssignment, ""),
            new("ambient-base.CallableTarget", "ambient-base.d.ts", (int)Kind.FunctionDeclaration, "CallableTarget"),
            new("ambient-base.CallableVariable", "ambient-base.d.ts", (int)Kind.VariableDeclaration, "CallableVariable"),
            new("ambient-base.ObjectDefault", "ambient-base.d.ts", (int)Kind.VariableDeclaration, "ObjectDefault"),
            new("pattern-base.wildValue", "pattern-base.d.ts", (int)Kind.VariableDeclaration, "wildValue"),
            new("pattern-deep.wildValue", "pattern-deep.d.ts", (int)Kind.VariableDeclaration, "wildValue"),
            new("pattern-deep.deepValue", "pattern-deep.d.ts", (int)Kind.VariableDeclaration, "deepValue"),
            new("augmented-real.baseRealValue", "augmented-real.ts", (int)Kind.VariableDeclaration, "baseRealValue"),
        };

        File.WriteAllText(
            Path.Combine(root, "probes.json"),
            JsonSerializer.Serialize(probes, new JsonSerializerOptions { WriteIndented = true }),
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        return probes;
    }

    private static string[] RunCSharpProbes(
        string root,
        List<AliasProbe> probes,
        out Dictionary<string, ProbeRun> runs)
    {
        var rootDirectory = TsPathHelpers.RootedDirectoryPathFromAbsolute(root);
        ProgramGraph graph = ProgramGraphLoader.LoadFromConfigFile(
            rootDirectory.ResolveFile("tsconfig.json"),
            OsVfs.FS());
        var program = new CheckerProgram(graph);
        Checker checker = program.GetTypeChecker();
        var failures = new List<AliasResolutionFailure>();
        checker.AliasResolutionFailureSink = failures.Add;

        var files = new Dictionary<string, SourceFile>(StringComparer.OrdinalIgnoreCase);
        foreach (ProgramGraphNode node in graph.Files)
        {
            files[Normalize(node.SourceFile.FileName.AsString(), root)] = node.SourceFile;
        }

        runs = new Dictionary<string, ProbeRun>(StringComparer.Ordinal);
        var lines = new List<string>(probes.Count);
        foreach (AliasProbe probe in probes)
        {
            string fileKey = Normalize(
                rootDirectory.ResolveFile(probe.File).AsString(),
                root);
            if (!files.TryGetValue(fileKey, out SourceFile? file))
            {
                throw new InvalidDataException("Source file not found: " + probe.File);
            }

            Node node = SelectNode(file.AsNode(), probe.Kind, probe.Name)
                ?? throw new InvalidDataException(
                    "Probe node not found: " + probe.Id + " (" + probe.Kind + " " + probe.Name + ")");
            Symbol symbol = NodeAccessors.DeclarationData(node)?.Symbol
                ?? throw new InvalidDataException("Probe node has no symbol: " + probe.Id);

            string immediate = "<not-alias>";
            string resolved = "n/a";
            string typeOnly = "<nil>";
            Symbol target = symbol;
            Symbol? immediateTarget = null;
            Node? typeOnlyNode = null;
            bool resolvedOk = true;
            if ((symbol.Flags() & SymbolFlags.Alias) != 0)
            {
                immediateTarget = checker.GetImmediateAliasedSymbol(symbol);
                immediate = DescribeSymbol(immediateTarget, root);
                (Symbol? resolvedTarget, bool ok) = checker.ResolveAlias(symbol);
                target = resolvedTarget!;
                resolvedOk = ok;
                typeOnlyNode = checker.GetTypeOnlyAliasDeclaration(symbol);
                resolved = resolvedOk ? "true" : "false";
                typeOnly = DescribeNode(typeOnlyNode, root);
            }

            SymbolFlags combinedFlags = checker.GetSymbolFlagsForAliasResolution(symbol);
            var run = new ProbeRun(
                probe,
                checker,
                node,
                symbol,
                immediateTarget,
                target,
                resolvedOk,
                typeOnlyNode);
            runs[probe.Id] = run;
            lines.Add(string.Join(
                '\t',
                probe.Id,
                "immediate=" + immediate,
                "resolved=" + resolved,
                "target=" + DescribeSymbol(target, root),
                "typeOnly=" + typeOnly,
                "flags=" + ((uint)combinedFlags).ToString(CultureInfo.InvariantCulture)));
        }

        if (!failures.Any(failure => failure.Kind == AliasResolutionFailureKind.CircularAlias))
        {
            throw new InvalidDataException("Expected a circular alias failure.");
        }

        if (!failures.Any(failure => failure.Kind == AliasResolutionFailureKind.CannotResolveModule))
        {
            throw new InvalidDataException("Expected a missing-module failure.");
        }

        if (!failures.Any(failure =>
                failure.Kind == AliasResolutionFailureKind.CannotResolveModule &&
                failure.Name == "node:sqlite"))
        {
            throw new InvalidDataException("Expected a real unresolved node core module failure.");
        }

        if (failures.Count(failure => failure.Kind == AliasResolutionFailureKind.MissingExport) < 2)
        {
            throw new InvalidDataException("Expected missing named and default export failures.");
        }

        if (!failures.Any(failure => failure.Kind == AliasResolutionFailureKind.AmbiguousExportStar))
        {
            throw new InvalidDataException("Expected an ambiguous export-star failure.");
        }

        lines.Sort((left, right) => StringComparer.Ordinal.Compare(
            left.Split('\t', 2)[0],
            right.Split('\t', 2)[0]));
        return lines.ToArray();
    }

    private static void VerifyIdentityAndCache(Dictionary<string, ProbeRun> runs)
    {
        Checker checker = runs["main.renamed-alpha"].Checker;
        AssertIdentity(runs, "main.renamed-alpha", "immediate", "a.alpha");
        AssertIdentity(runs, "main.renamed-alpha", "target", "a.alpha");
        AssertIdentity(runs, "main.renamed-beta", "target", "a.alpha", expectEqual: false);
        AssertIdentity(runs, "main.renamed-default-direct", "target", "a.root-default-class");
        AssertIdentity(runs, "main.default-class", "target", "a.root-default-class");
        AssertIdentity(runs, "main.default-expression", "target", "default-expression.actual");
        AssertIdentity(runs, "main.local-default", "target", "local.default-binding");
        AssertIdentity(runs, "main.renamed-exposed", "target", "local.hidden");
        AssertIdentity(runs, "main.renamed-star", "target", "star-base.starValue");
        AssertIdentity(runs, "main.renamed-star-shape", "target", "star-base.StarShape");
        AssertIdentity(runs, "main.renamed-final", "immediate", "bridge-c.finalName");
        AssertIdentity(runs, "main.renamed-final", "target", "a.alpha");
        AssertIdentity(runs, "bridge-c.finalName", "immediate", "bridge-b.middle");
        AssertIdentity(runs, "bridge-c.finalName", "target", "a.alpha");
        AssertIdentity(runs, "main.renamed-default-chain", "immediate", "bridge-c.finalDefault");
        AssertIdentity(runs, "main.renamed-default-chain", "target", "a.root-default-class");
        AssertIdentity(runs, "main.renamed-root-default", "target", "a.root-default-class");
        AssertIdentity(runs, "main.renamed-expression-chain", "target", "default-expression.actual");
        AssertIdentity(runs, "main.imported-type-shape", "target", "type-leaf.Shape");
        AssertIdentity(runs, "main.star-type-shape", "target", "type-leaf.Shape");
        AssertIdentity(runs, "main.renamed-imported-local", "target", "a.alpha");
        AssertIdentity(runs, "main.ambient-default", "target", "ambient-base.AmbientDefault");
        AssertIdentity(runs, "main.ambient-emitter", "target", "ambient-base.AmbientEmitter");
        AssertIdentity(runs, "main.ambient-supplemental", "target", "ambient-base.SupplementalShape");
        AssertIdentity(runs, "main.ambient-readable", "target", "ambient-base.AmbientReadable");
        AssertIdentity(runs, "main.events-default", "target", "ambient-base.events-export-equals");
        AssertIdentity(runs, "main.ambient-base-shape", "target", "ambient-base.BaseShape");
        AssertIdentity(runs, "main.pattern-wild", "target", "pattern-base.wildValue");
        AssertIdentity(runs, "main.pattern-deep", "target", "pattern-deep.deepValue");
        AssertIdentity(runs, "main.pattern-deep-wild", "target", "pattern-deep.wildValue");
        AssertIdentity(runs, "main.pattern-deep-wild", "target", "pattern-base.wildValue", expectEqual: false);
        AssertIdentity(runs, "main.reexported-default", "target", "a.root-default-class");
        AssertIdentity(runs, "main.cycle-star", "target", "star-cycle-b.starB");
        AssertIdentity(runs, "main.collision-star", "target", "collision-left.clash");
        AssertTargetIdentity(runs, "main.exported-namespace", "namespace-export.ns");

        Symbol? namespaceTarget = runs["main.namespace"].Target;
        if (namespaceTarget is null ||
            (namespaceTarget.Flags() & SymbolFlags.ValueModule) == 0)
        {
            throw new InvalidDataException("Namespace import did not resolve to the real module symbol.");
        }

        if (runs["main.cycle"].ResolvedOk || runs["main.missing-export"].ResolvedOk ||
            runs["main.missing-default"].ResolvedOk || runs["main.missing-module"].ResolvedOk ||
            runs["main.star-default-missing"].ResolvedOk || runs["main.missing-node-core"].ResolvedOk ||
            runs["main.ambient-options"].ResolvedOk || runs["main.ambient-event-target"].ResolvedOk)
        {
            throw new InvalidDataException("Failed alias resolution unexpectedly reported success.");
        }

        if (runs["main.missing-export"].Immediate is not null ||
            runs["main.missing-default"].Immediate is not null ||
            runs["main.missing-module"].Immediate is not null ||
            runs["main.missing-node-core"].Immediate is not null)
        {
            throw new InvalidDataException("Missing targets must produce a null immediate target.");
        }

        ProbeRun missingDefaultAssignment = runs["missing-default.export-assignment"];
        ProbeRun missingEqualsAssignment = runs["missing-equals.export-assignment"];
        ProbeRun containedAssignment = runs["contained-export-assignment.export-assignment"];
        if (missingDefaultAssignment.Immediate is null ||
            missingDefaultAssignment.Target is null ||
            !ReferenceEquals(missingDefaultAssignment.Immediate, missingDefaultAssignment.Target) ||
            missingDefaultAssignment.ResolvedOk ||
            missingEqualsAssignment.Immediate is null ||
            missingEqualsAssignment.Target is null ||
            !ReferenceEquals(missingEqualsAssignment.Immediate, missingEqualsAssignment.Target) ||
            missingEqualsAssignment.ResolvedOk ||
            !ReferenceEquals(missingDefaultAssignment.Target, missingEqualsAssignment.Target) ||
            missingDefaultAssignment.Target.Name() != "unknown" ||
            (missingDefaultAssignment.Target.Flags() & SymbolFlags.Property) == 0)
        {
            throw new InvalidDataException(
                "Missing export assignment aliases did not resolve through expression checking to the shared unknown symbol.");
        }

        if (containedAssignment.Immediate is not null ||
            containedAssignment.Target is null ||
            containedAssignment.ResolvedOk ||
            !ReferenceEquals(containedAssignment.Target, missingDefaultAssignment.Target))
        {
            throw new InvalidDataException(
                "Namespace-contained export assignment alias did not preserve Go's null immediate target.");
        }

        if (runs["main.imported-type-shape"].TypeOnly is null ||
            !ReferenceEquals(runs["main.imported-type-shape"].TypeOnly, runs["main.imported-type-shape"].Node) ||
            runs["main.star-type-shape"].TypeOnly is null ||
            runs["main.renamed-alpha"].TypeOnly is not null)
        {
            throw new InvalidDataException("Type-only alias markers did not propagate as expected.");
        }

        Symbol? nodeNamespaceTarget = runs["main.node-events-namespace"].Target;
        Symbol? legacyNamespaceTarget = runs["main.legacy-events-namespace"].Target;
        if (nodeNamespaceTarget is null || legacyNamespaceTarget is null ||
            (nodeNamespaceTarget.Flags() & (SymbolFlags.Alias | SymbolFlags.NamespaceModule | SymbolFlags.Transient)) !=
                (SymbolFlags.Alias | SymbolFlags.NamespaceModule | SymbolFlags.Transient) ||
            (legacyNamespaceTarget.Flags() & (SymbolFlags.Alias | SymbolFlags.NamespaceModule | SymbolFlags.Transient)) !=
                (SymbolFlags.Alias | SymbolFlags.NamespaceModule | SymbolFlags.Transient) ||
            nodeNamespaceTarget.Name() != AstApi.InternalSymbolNameExportEquals ||
            legacyNamespaceTarget.Name() != AstApi.InternalSymbolNameExportEquals ||
            ReferenceEquals(nodeNamespaceTarget, legacyNamespaceTarget) ||
            ReferenceEquals(nodeNamespaceTarget, runs["ambient-base.events-export-equals"].Symbol))
        {
            throw new InvalidDataException(
                "Ambient export= namespace imports did not produce the expected transient export= wrappers.");
        }

        AssertTransientNamespaceClone(
            runs,
            "main.callable-namespace",
            "ambient-base.CallableTarget",
            SymbolFlags.Function);
        AssertTransientNamespaceClone(
            runs,
            "main.callable-variable-namespace",
            "ambient-base.CallableVariable",
            SymbolFlags.BlockScopedVariable);
        AssertTransientNamespaceClone(
            runs,
            "main.object-default-namespace",
            "ambient-base.ObjectDefault",
            SymbolFlags.BlockScopedVariable);

        foreach (ProbeRun run in runs.Values.Where(run => (run.Symbol.Flags() & SymbolFlags.Alias) != 0))
        {
            Symbol? firstImmediate = checker.GetImmediateAliasedSymbol(run.Symbol);
            Symbol? secondImmediate = checker.GetImmediateAliasedSymbol(run.Symbol);
            if (!ReferenceEquals(firstImmediate, secondImmediate) ||
                (firstImmediate is null) != (run.Immediate is null))
            {
                throw new InvalidDataException("Immediate alias target was not cached by identity: " + run.Probe.Id);
            }

            (Symbol? firstTarget, bool firstOk) = checker.ResolveAlias(run.Symbol);
            (Symbol? secondTarget, bool secondOk) = checker.ResolveAlias(run.Symbol);
            if (!ReferenceEquals(firstTarget, secondTarget) || firstOk != secondOk ||
                !ReferenceEquals(firstTarget, run.Target) ||
                !ReferenceEquals(checker.AliasSymbolLinks.Get(run.Symbol).AliasTarget, run.Target))
            {
                throw new InvalidDataException("Resolved alias target was not cached by identity: " + run.Probe.Id);
            }
        }
    }

    private static void AssertIdentity(
        Dictionary<string, ProbeRun> runs,
        string sourceId,
        string side,
        string expectedId,
        bool expectEqual = true)
    {
        Symbol? symbol = side == "immediate" ? runs[sourceId].Immediate : runs[sourceId].Target;
        Symbol expected = runs[expectedId].Symbol;
        bool equal = ReferenceEquals(symbol, expected);
        if (equal != expectEqual)
        {
            throw new InvalidDataException(
                "Alias identity assertion failed: " + sourceId + "." + side + " vs " + expectedId);
        }
    }

    private static void AssertTargetIdentity(
        Dictionary<string, ProbeRun> runs,
        string sourceId,
        string expectedId)
    {
        if (!ReferenceEquals(runs[sourceId].Target, runs[expectedId].Target))
        {
            throw new InvalidDataException(
                "Alias target identity assertion failed: " + sourceId + " vs " + expectedId);
        }
    }

    private static void AssertTransientNamespaceClone(
        Dictionary<string, ProbeRun> runs,
        string namespaceId,
        string sourceId,
        SymbolFlags expectedFlags)
    {
        Symbol? target = runs[namespaceId].Target;
        Symbol source = runs[sourceId].Symbol;
        if (target is null ||
            target.Name() != source.Name() ||
            (target.Flags() & (expectedFlags | SymbolFlags.Transient)) !=
                (expectedFlags | SymbolFlags.Transient) ||
            ReferenceEquals(target, source))
        {
            throw new InvalidDataException(
                "Namespace clone assertion failed: " + namespaceId + " from " + sourceId +
                " target=" + target?.Name() + ":" + ((uint)(target?.Flags() ?? 0)).ToString(CultureInfo.InvariantCulture) +
                " source=" + source.Name() + ":" + ((uint)source.Flags()).ToString(CultureInfo.InvariantCulture));
        }
    }

    private static Node? SelectNode(Node root, int kind, string nameText)
    {
        Node? found = null;
        bool Visit(Node node)
        {
            if ((int)node.Kind == kind)
            {
                if (nameText.Length == 0)
                {
                    found = node;
                    return true;
                }

                Node? name = NodeAccessors.Name(node);
                if (name is not null && NodeAccessors.Text(name) == nameText)
                {
                    found = node;
                    return true;
                }
            }

            return node.ForEachChild(Visit);
        }

        root.ForEachChild(Visit);
        return found;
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
            ";parent=" + parent +
            ";decls=[" + declarations + "]" +
            ";value=" + DescribeNode(symbol.ValueDeclaration(), root);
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
            "tscs-checkalias-go-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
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
            string virtualPath = Path.Combine(upstreamInternal, "checker", "zz_tscs_checkalias_oracle.go")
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
        "module github.com/microsoft/TypeScript/tsc/checkaliasoracle\n\n" +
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
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(120));
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException("The Go alias oracle process exceeded 120 seconds.");
        }

        string stdout = await stdoutTask;
        string stderr = await stderrTask;
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException(
                "The Go alias oracle exited with code " +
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
                    "Go alias oracle mismatch at line " +
                    (index + 1).ToString(CultureInfo.InvariantCulture) + ".\nGo: " +
                    (expectedLine ?? "<missing>") + "\nC#: " + (actualLine ?? "<missing>"));
            }
        }
    }

    private static string EscapeJson(string value) =>
        value.Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("\"", "\\\"", StringComparison.Ordinal);
}
