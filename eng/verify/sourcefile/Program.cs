// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7), tsc/internal/ast/ast.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: standalone verifier for the migrated SourceFile slice.

using System.Diagnostics;
using System.Globalization;
using System.Text;
using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.Parser;
using TypeScriptCS.TsPath;
using MappingFeature = TypeScriptCS.SpanMap.Feature;
using MappingKind = TypeScriptCS.SpanMap.Kind;
using SpanMapType = TypeScriptCS.SpanMap.SpanMap;

namespace SourceFileVerify;

internal static class Program
{
    private static async Task<int> Main(string[] args)
    {
        try
        {
            var checks = new Checks();
            List<ExternalModuleFixture> externalModuleFixtures = BuildExternalModuleFixtures();
            VerifyParseOptions(checks);
            VerifyExternalModuleOptions(checks);
            VerifyBinderContract(checks);
            VerifyFactoryAndCast(checks);
            VerifyTraversal(checks);
            VerifyCopyUpdateAndClone(checks);
            VerifyLazyMaps(checks);
            VerifyBindOnce(checks);
            VerifyScriptKind(checks);
            VerifyDataCache(checks);
            VerifyTokenCache(checks);
            VerifyJSDocCache(checks);
            VerifyDiagnosticStorage(checks);
            VerifyContentMapper(checks);
            VerifyParserDiagnosticContract(checks);
            VerifyExternalModuleIndicators(checks, externalModuleFixtures);
            await VerifyExternalModuleGoOracleAsync(checks, args, externalModuleFixtures);
            VerifySupportingTypes(checks);
            Console.WriteLine($"PASS {checks.Count} SourceFile checks");
            return 0;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine(exception.Message);
            return 1;
        }
    }

    private static void VerifyParseOptions(Checks checks)
    {
        SourceFileParseOptions defaults = default;
        checks.Equal(string.Empty, defaults.FileName.AsString(), "default FileName");
        checks.Equal(string.Empty, defaults.PathKey.AsString(), "default PathKey");
        checks.True(!defaults.ExternalModuleIndicatorOptions.JSX, "default JSX option");
        checks.True(!defaults.ExternalModuleIndicatorOptions.Force, "default Force option");

        var fileName = new RootedFilePath("/project/source.ts");
        var pathKey = new PathKey("/project/source.ts");
        var options = new SourceFileParseOptions
        {
            FileName = fileName,
            PathKey = pathKey,
            ExternalModuleIndicatorOptions = new ExternalModuleIndicatorOptions
            {
                JSX = true,
                Force = true,
            },
        };
        checks.Equal("/project/source.ts", options.FileName.AsString(), "assigned FileName");
        checks.Equal("/project/source.ts", options.PathKey.AsString(), "assigned PathKey");
        checks.True(
            options.ExternalModuleIndicatorOptions.JSX && options.ExternalModuleIndicatorOptions.Force,
            "assigned module indicator options");

        SourceFileMetaData metadata = default;
        checks.Equal(string.Empty, metadata.PackageJsonType, "default package.json type");
        checks.Equal(string.Empty, metadata.PackageJsonDirectory.AsString(), "default package.json directory");
        checks.Equal(ModuleKind.None, metadata.ImpliedNodeFormat, "default implied node format");
        metadata.PackageJsonType = "module";
        metadata.PackageJsonDirectory = new RootedDirectoryPath("/project");
        metadata.ImpliedNodeFormat = ModuleKind.ESNext;
        checks.Equal("module", metadata.PackageJsonType, "assigned package.json type");
        checks.Equal("/project", metadata.PackageJsonDirectory.AsString(), "assigned package.json directory");
        checks.Equal(ModuleKind.ESNext, metadata.ImpliedNodeFormat, "assigned implied node format");
    }

    private static void VerifyExternalModuleOptions(Checks checks)
    {
        var declarationOptions = new CompilerOptions
        {
            ModuleDetection = ModuleDetectionKind.Force,
            Jsx = JsxEmit.ReactJSX,
        };
        ExternalModuleIndicatorOptions declaration = Ast.GetExternalModuleIndicatorOptions(
            new RootedFilePath("/project/file.d.ts"),
            declarationOptions,
            default);
        checks.True(!declaration.JSX && !declaration.Force, "declaration file is never forced");

        var forcedOptions = new CompilerOptions { ModuleDetection = ModuleDetectionKind.Force };
        ExternalModuleIndicatorOptions forced = Ast.GetExternalModuleIndicatorOptions(
            new RootedFilePath("/project/file.ts"),
            forcedOptions,
            default);
        checks.True(forced.Force && !forced.JSX, "force module detection");

        var legacyOptions = new CompilerOptions
        {
            ModuleDetection = ModuleDetectionKind.Legacy,
            Jsx = JsxEmit.ReactJSXDev,
        };
        ExternalModuleIndicatorOptions legacy = Ast.GetExternalModuleIndicatorOptions(
            new RootedFilePath("/project/file.ts"),
            legacyOptions,
            default);
        checks.True(!legacy.Force && !legacy.JSX, "legacy module detection");

        var autoOptions = new CompilerOptions
        {
            ModuleDetection = ModuleDetectionKind.Auto,
            Jsx = JsxEmit.ReactJSX,
        };
        ExternalModuleIndicatorOptions auto = Ast.GetExternalModuleIndicatorOptions(
            new RootedFilePath("/project/file.ts"),
            autoOptions,
            default);
        checks.True(auto.JSX && !auto.Force, "auto React JSX detection");

        autoOptions.Jsx = JsxEmit.ReactJSXDev;
        checks.True(
            Ast.GetExternalModuleIndicatorOptions(new RootedFilePath("/project/file.ts"), autoOptions, default).JSX,
            "auto React JSX dev detection");
        foreach (JsxEmit jsx in new[]
        {
            JsxEmit.None,
            JsxEmit.Preserve,
            JsxEmit.React,
            JsxEmit.ReactNative,
        })
        {
            autoOptions.Jsx = jsx;
            checks.True(
                !Ast.GetExternalModuleIndicatorOptions(new RootedFilePath("/project/file.ts"), autoOptions, default).JSX,
                $"auto non-React JSX mode {jsx}");
        }

        foreach ((string extension, bool expected) in new[]
        {
            (".cjs", true),
            (".cts", true),
            (".mjs", true),
            (".mts", true),
            (".ts", false),
            (".tsx", false),
            (".js", false),
            (".jsx", false),
            (".json", false),
        })
        {
            ExternalModuleIndicatorOptions byExtension = Ast.GetExternalModuleIndicatorOptions(
                new RootedFilePath("/project/file" + extension),
                autoOptions,
                default);
            checks.Equal(expected, byExtension.Force, $"auto module force for {extension}");
        }

        SourceFileMetaData moduleMetadata = new()
        {
            PackageJsonType = "module",
            ImpliedNodeFormat = ModuleKind.ESNext,
        };
        SourceFileMetaData commonJsMetadata = new()
        {
            PackageJsonType = "commonjs",
            ImpliedNodeFormat = ModuleKind.CommonJS,
        };
        checks.True(
            Ast.GetExternalModuleIndicatorOptions(
                new RootedFilePath("/project/file.ts"),
                autoOptions,
                moduleMetadata).Force,
            "module package format forces .ts");
        checks.True(
            !Ast.GetExternalModuleIndicatorOptions(
                new RootedFilePath("/project/file.ts"),
                autoOptions,
                commonJsMetadata).Force,
            "commonjs package format does not force .ts");
        checks.True(
            Ast.GetExternalModuleIndicatorOptions(
                new RootedFilePath("/project/file.ts"),
                new CompilerOptions
                {
                    Module = ModuleKind.Node16,
                    ModuleDetection = ModuleDetectionKind.Auto,
                },
                moduleMetadata).Force,
            "Node16 uses metadata implied format");
        foreach (ModuleKind nodeModule in new[]
        {
            ModuleKind.Node16,
            ModuleKind.Node18,
            ModuleKind.Node20,
            ModuleKind.NodeNext,
        })
        {
            checks.Equal(
                ModuleKind.ESNext,
                Ast.GetImpliedNodeFormatForEmitWorker(
                    new RootedFilePath("/project/file.ts"),
                    nodeModule,
                    moduleMetadata),
                $"Node module {nodeModule} returns metadata format");
        }

        var nonNodeMetadata = new SourceFileMetaData
        {
            ImpliedNodeFormat = ModuleKind.ESNext,
        };
        checks.Equal(
            ModuleKind.None,
            Ast.GetImpliedNodeFormatForEmitWorker(
                new RootedFilePath("/project/file.ts"),
                ModuleKind.ESNext,
                nonNodeMetadata),
            "non-Node ESNext metadata requires module package or ESM extension");
        checks.Equal(
            ModuleKind.ESNext,
            Ast.GetImpliedNodeFormatForEmitWorker(
                new RootedFilePath("/project/file.ts"),
                ModuleKind.ESNext,
                moduleMetadata),
            "non-Node ESNext metadata with package module");
        checks.Equal(
            ModuleKind.ESNext,
            Ast.GetImpliedNodeFormatForEmitWorker(
                new RootedFilePath("/project/file.mts"),
                ModuleKind.ESNext,
                nonNodeMetadata),
            "non-Node ESNext metadata with .mts");
        checks.Equal(
            ModuleKind.CommonJS,
            Ast.GetImpliedNodeFormatForEmitWorker(
                new RootedFilePath("/project/file.ts"),
                ModuleKind.CommonJS,
                commonJsMetadata),
            "non-Node CommonJS metadata with package commonjs");
        checks.Equal(
            ModuleKind.CommonJS,
            Ast.GetImpliedNodeFormatForEmitWorker(
                new RootedFilePath("/project/file.cts"),
                ModuleKind.CommonJS,
                new SourceFileMetaData { ImpliedNodeFormat = ModuleKind.CommonJS }),
            "non-Node CommonJS metadata with .cts");
        checks.Equal(
            ModuleKind.None,
            Ast.GetImpliedNodeFormatForEmitWorker(
                new RootedFilePath("/project/file.ts"),
                ModuleKind.CommonJS,
                new SourceFileMetaData { ImpliedNodeFormat = ModuleKind.CommonJS }),
            "non-Node CommonJS metadata requires package commonjs or CJS extension");
    }

    private static void VerifyFactoryAndCast(Checks checks)
    {
        NodeFactory? factory = null;
        int createCalls = 0;
        int countInCreateHook = -1;
        bool fieldsReadyInCreateHook = false;
        SourceFile? sourceInHook = null;
        NodeFactoryHooks hooks = new()
        {
            OnCreate = node =>
            {
                if (node.Kind != Kind.SourceFile)
                {
                    return;
                }

                createCalls++;
                var hookFile = node.AsSourceFile();
                sourceInHook = hookFile;
                countInCreateHook = factory!.NodeCount();
                fieldsReadyInCreateHook =
                    hookFile.Text == "const value = 1;" &&
                    hookFile.FileName.AsString() == "/project/file.ts" &&
                    hookFile.Statements is not null &&
                    hookFile.EndOfFileToken is not null;
            },
        };
        factory = new NodeFactory(hooks);

        var statements = factory.NewNodeList([factory.NewIdentifier("value")]);
        statements.Loc = new TextRange(0, 15);
        Node endOfFile = factory.NewToken(Kind.EndOfFile);
        int nodesBeforeSource = factory.NodeCount();
        int textCountBeforeSource = factory.TextCount();
        var options = new SourceFileParseOptions
        {
            FileName = new RootedFilePath("/project/file.ts"),
            PathKey = new PathKey("/project/file.ts"),
            ExternalModuleIndicatorOptions = new ExternalModuleIndicatorOptions { Force = true },
        };

        Node created = factory.NewSourceFile(options, "const value = 1;", statements, endOfFile);
        var source = created.AsSourceFile();
        checks.Equal(1, createCalls, "source OnCreate count");
        checks.Equal(nodesBeforeSource + 1, countInCreateHook, "NodeCount incremented before OnCreate");
        checks.True(fieldsReadyInCreateHook, "NewSourceFile fields assigned before OnCreate");
        checks.True(ReferenceEquals(source, sourceInHook), "OnCreate receives the created SourceFile");
        checks.True(ReferenceEquals(source, created), "NewSourceFile returns SourceFile identity");
        checks.True(ReferenceEquals(source, source.AsNode()), "AsNode preserves identity");
        checks.True(ReferenceEquals(source, source.AsSourceFile()), "AsSourceFile preserves identity");
        checks.Equal(Kind.SourceFile, source.Kind, "SourceFile kind");
        checks.Equal((short)Kind.SourceFile, source.KindValue(), "SourceFile short kind");
        checks.Equal(new TextRange(-1, -1), source.Loc, "initial SourceFile location");
        checks.Equal("/project/file.ts", source.FileName.AsString(), "SourceFile FileName");
        checks.Equal("/project/file.ts", source.PathKey.AsString(), "SourceFile PathKey");
        checks.Equal("const value = 1;", source.Text, "SourceFile Text");
        checks.True(ReferenceEquals(statements, source.Statements), "SourceFile Statements identity");
        checks.True(ReferenceEquals(endOfFile, source.EndOfFileToken), "SourceFile EndOfFileToken identity");
        checks.True(source.ParseOptions.ExternalModuleIndicatorOptions.Force, "SourceFile ParseOptions copy");
        checks.Equal(textCountBeforeSource, factory.TextCount(), "NewSourceFile does not increment TextCount");
        checks.True(Ast.IsSourceFile(source), "IsSourceFile true");
        checks.True(!Ast.IsSourceFile(endOfFile), "IsSourceFile false");

        Exception wrongCast = checks.Throws<InvalidOperationException>(
            () => endOfFile.AsSourceFile(),
            "AsSourceFile rejects other kinds");
        checks.Equal("Invalid node cast to SourceFile", wrongCast.Message, "wrong cast message");
    }

    private static void VerifyTraversal(Checks checks)
    {
        var factory = new NodeFactory();
        Node first = factory.NewIdentifier("first");
        Node second = factory.NewIdentifier("second");
        Node third = factory.NewIdentifier("third");
        Node eof = factory.NewToken(Kind.EndOfFile);
        NodeList statements = factory.NewNodeList([first, second, third]);
        var source = (SourceFile)factory.NewSourceFile(default, string.Empty, statements, eof);

        var visited = new List<Node>();
        bool stopped = source.ForEachChild(node =>
        {
            visited.Add(node);
            return false;
        });
        checks.True(!stopped, "full traversal return value");
        checks.Equal(4, visited.Count, "full traversal count");
        checks.True(ReferenceEquals(first, visited[0]), "traversal first child");
        checks.True(ReferenceEquals(second, visited[1]), "traversal second child");
        checks.True(ReferenceEquals(third, visited[2]), "traversal third child");
        checks.True(ReferenceEquals(eof, visited[3]), "traversal EOF last");

        visited.Clear();
        stopped = source.ForEachChild(node =>
        {
            visited.Add(node);
            return ReferenceEquals(node, second);
        });
        checks.True(stopped, "short-circuit return value");
        checks.Equal(2, visited.Count, "short-circuit visitor call count");
        checks.True(ReferenceEquals(second, visited[^1]), "short-circuit stops on visitor true");

        var emptyStatements = new NodeList { Nodes = null };
        var emptySource = (SourceFile)factory.NewSourceFile(default, string.Empty, emptyStatements, null);
        bool called = false;
        checks.True(
            !emptySource.ForEachChild(_ =>
            {
                called = true;
                return false;
            }),
            "null nodes and EOF return false");
        checks.True(!called, "null nodes and EOF invoke no visitor");

        var noStatementsSource = (SourceFile)factory.NewSourceFile(default, string.Empty, null, null);
        checks.True(!noStatementsSource.ForEachChild(_ => false), "null statement list traversal");
    }

    private static void VerifyCopyUpdateAndClone(Checks checks)
    {
        var hookLog = new List<string>();
        var factory = new NodeFactory(new NodeFactoryHooks
        {
            OnCreate = node =>
            {
                if (node.Kind == Kind.SourceFile)
                {
                    hookLog.Add("create");
                }
            },
            OnUpdate = (_, _) => hookLog.Add("update"),
            OnClone = (_, _) => hookLog.Add("clone"),
        });

        Node statement = factory.NewIdentifier("statement");
        Node eof = factory.NewToken(Kind.EndOfFile);
        NodeList statements = factory.NewNodeList([statement]);
        var options = new SourceFileParseOptions
        {
            FileName = new RootedFilePath("/project/original.ts"),
            PathKey = new PathKey("/project/original.ts"),
            ExternalModuleIndicatorOptions = new ExternalModuleIndicatorOptions { JSX = true },
        };
        var original = (SourceFile)factory.NewSourceFile(options, "statement", statements, eof);
        hookLog.Clear();

        var imports = new[] { factory.NewIdentifier("imported") };
        var augmentations = new[] { factory.NewIdentifier("augmented") };
        var ambientNames = new[] { "ambient" };
        var comments = new[] { new CommentDirective(new TextRange(0, 1), CommentDirectiveKind.Ignore) };
        var pragmas = new[]
        {
            new Pragma
            {
                CommentRange = new CommentRange(Kind.SingleLineCommentTrivia, 0, 5, false),
                Name = "reference",
                Args = new Dictionary<string, PragmaArgument>(),
            },
        };
        var references = new[] { new FileReference { TextRange = new TextRange(1, 2), FileName = "a.d.ts" } };
        var typeReferences = new[] { new FileReference { TextRange = new TextRange(2, 3), FileName = "types" } };
        var libReferences = new[] { new FileReference { TextRange = new TextRange(3, 4), FileName = "lib" } };
        var checkJs = new CheckJsDirective
        {
            Enabled = true,
            Range = new CommentRange(Kind.MultiLineCommentTrivia, 0, 9, false),
        };
        var clones = new[] { factory.NewIdentifier("clone") };
        original.LanguageVariant = LanguageVariant.JSX;
        original.ScriptKind = ScriptKind.TSX;
        original.IsDeclarationFile = true;
        original.UsesUriStyleNodeCoreModules = Tristate.TSTrue;
        original.IdentifierCount = 17;
        original.Imports = imports;
        original.ModuleAugmentations = augmentations;
        original.AmbientModuleNames = ambientNames;
        original.CommentDirectives = comments;
        original.Pragmas = pragmas;
        original.ReferencedFiles = references;
        original.TypeReferenceDirectives = typeReferences;
        original.LibReferenceDirectives = libReferences;
        original.CheckJsDirective = checkJs;
        original.NodeCount = 11;
        original.TextCount = 12;
        original.CommonJSModuleIndicator = statement;
        original.ExternalModuleIndicator = statement;
        original.ReparsedClones = clones;
        original.SymbolCount = 19;
        original.Flags = NodeFlags.Synthesized | NodeFlags.PossiblyContainsImportMeta;
        original.Loc = new TextRange(5, 14);

        int countBeforeSameUpdate = factory.NodeCount();
        Node unchanged = factory.UpdateSourceFile(original, statements, eof);
        checks.True(ReferenceEquals(original, unchanged), "UpdateSourceFile preserves identity");
        checks.Equal(countBeforeSameUpdate, factory.NodeCount(), "unchanged update allocates no node");
        checks.Equal(0, hookLog.Count, "unchanged update invokes no hooks");

        NodeList replacementStatements = factory.NewNodeList([statement]);
        hookLog.Clear();
        Node updatedNode = factory.UpdateSourceFile(original, replacementStatements, eof);
        var updated = updatedNode.AsSourceFile();
        checks.True(!ReferenceEquals(original, updated), "changed UpdateSourceFile allocates new node");
        checks.Equal("create,update", string.Join(',', hookLog), "update hook order");
        checks.True(ReferenceEquals(replacementStatements, updated.Statements), "updated Statements");
        checks.True(ReferenceEquals(eof, updated.EndOfFileToken), "updated EndOfFileToken");
        checks.Equal(original.Text, updated.Text, "updated Text");
        checks.Equal(original.FileName.AsString(), updated.FileName.AsString(), "updated FileName");
        checks.Equal(original.ParseOptions.PathKey.AsString(), updated.ParseOptions.PathKey.AsString(), "updated ParseOptions");
        checks.Equal(original.LanguageVariant, updated.LanguageVariant, "updated LanguageVariant");
        checks.Equal(original.ScriptKind, updated.ScriptKind, "updated ScriptKind");
        checks.Equal(original.IsDeclarationFile, updated.IsDeclarationFile, "updated IsDeclarationFile");
        checks.Equal(original.UsesUriStyleNodeCoreModules, updated.UsesUriStyleNodeCoreModules, "updated URI tristate");
        checks.True(ReferenceEquals(original.Imports, updated.Imports), "updated Imports reference");
        checks.True(ReferenceEquals(original.ModuleAugmentations, updated.ModuleAugmentations), "updated augmentations reference");
        checks.True(ReferenceEquals(original.AmbientModuleNames, updated.AmbientModuleNames), "updated ambient names reference");
        checks.True(ReferenceEquals(original.CommentDirectives, updated.CommentDirectives), "updated directives reference");
        checks.True(ReferenceEquals(original.Pragmas, updated.Pragmas), "updated pragmas reference");
        checks.True(ReferenceEquals(original.ReferencedFiles, updated.ReferencedFiles), "updated referenced files reference");
        checks.True(ReferenceEquals(original.TypeReferenceDirectives, updated.TypeReferenceDirectives), "updated type references reference");
        checks.True(ReferenceEquals(original.LibReferenceDirectives, updated.LibReferenceDirectives), "updated lib references reference");
        checks.True(ReferenceEquals(original.CommonJSModuleIndicator, updated.CommonJSModuleIndicator), "updated CommonJS indicator");
        checks.True(ReferenceEquals(original.ExternalModuleIndicator, updated.ExternalModuleIndicator), "updated external indicator");
        checks.Equal(original.Flags, updated.Flags, "updated flags");
        checks.Equal(original.Loc, updated.Loc, "updated location");
        checks.Equal(0, updated.IdentifierCount, "copyFrom does not copy IdentifierCount");
        checks.Equal(0, updated.NodeCount, "copyFrom does not copy NodeCount");
        checks.Equal(0, updated.SymbolCount, "copyFrom does not copy SymbolCount");
        checks.True(updated.CheckJsDirective is null, "copyFrom does not copy CheckJsDirective");
        checks.True(updated.ReparsedClones is null, "copyFrom does not copy ReparsedClones");

        hookLog.Clear();
        int countBeforeClone = factory.NodeCount();
        Node clonedNode = original.Clone(factory);
        var cloned = clonedNode.AsSourceFile();
        checks.True(!ReferenceEquals(original, cloned), "Clone allocates new SourceFile");
        checks.Equal(countBeforeClone + 1, factory.NodeCount(), "Clone increments factory count once");
        checks.Equal("create,update,clone", string.Join(',', hookLog), "clone hook order");
        checks.True(ReferenceEquals(original.Text, cloned.Text), "Clone preserves text");
        checks.True(ReferenceEquals(original.Statements, cloned.Statements), "Clone shares statements");
        checks.True(ReferenceEquals(original.EndOfFileToken, cloned.EndOfFileToken), "Clone shares EOF");
        checks.True(ReferenceEquals(original.Imports, cloned.Imports), "Clone shares imports");
        checks.True(ReferenceEquals(original.Pragmas, cloned.Pragmas), "Clone shares pragmas");
        checks.Equal(original.Flags, cloned.Flags, "Clone copies flags");
        checks.Equal(original.Loc, cloned.Loc, "Clone copies location");
        checks.Equal(0, cloned.IdentifierCount, "Clone does not copy IdentifierCount");
        checks.True(cloned.CheckJsDirective is null, "Clone does not copy CheckJsDirective");
    }

    private static void VerifyLazyMaps(Checks checks)
    {
        var factory = new NodeFactory();
        var source = (SourceFile)factory.NewSourceFile(
            default,
            "é\nb",
            factory.NewNodeList([]),
            factory.NewToken(Kind.EndOfFile));

        PositionMap firstPositionMap = source.GetPositionMap();
        PositionMap secondPositionMap = source.GetPositionMap();
        checks.True(ReferenceEquals(firstPositionMap, secondPositionMap), "position map is cached by reference");
        checks.True(!firstPositionMap.IsAsciiOnly(), "position map detects non-ASCII");
        checks.Equal(2, firstPositionMap.UTF8ToUTF16(3), "position map UTF-8 to UTF-16");
        checks.Equal(3, firstPositionMap.UTF16ToUTF8(2), "position map UTF-16 to UTF-8");

        ECMALineStarts firstLineMap = source.ECMALineMap();
        ECMALineStarts secondLineMap = source.ECMALineMap();
        checks.Equal(2, firstLineMap.Count, "line map count");
        checks.Equal(0, firstLineMap[0].Value, "line map first start");
        checks.Equal(3, firstLineMap[1].Value, "line map second start");
        TextPos[] firstBacking = firstLineMap;
        TextPos[] secondBacking = secondLineMap;
        checks.True(ReferenceEquals(firstBacking, secondBacking), "line map array is cached");

        firstBacking[1] = (TextPos)1;
        checks.Equal(1, source.ECMALineMap()[1].Value, "line map returns shared cached array");

        SourceFileLike like = source;
        HasFileName named = source;
        checks.Equal("é\nb", like.Text, "SourceFileLike Text");
        checks.Equal(source.FileName.AsString(), named.FileName.AsString(), "HasFileName FileName");
        checks.Equal(source.PathKey.AsString(), named.PathKey.AsString(), "HasFileName PathKey");
    }

    private static void VerifyBindOnce(Checks checks)
    {
        var factory = new NodeFactory();
        var source = factory.NewSourceFile(default, string.Empty, null, null).AsSourceFile();
        int calls = 0;
        bool boundInsideCallback = true;
        checks.True(!source.IsBound(), "new SourceFile is not bound");
        source.BindOnce(() =>
        {
            calls++;
            boundInsideCallback = source.IsBound();
        });
        checks.Equal(1, calls, "BindOnce invokes callback");
        checks.True(!boundInsideCallback, "IsBound stays false during callback");
        checks.True(source.IsBound(), "IsBound becomes true after callback");
        source.BindOnce(() => calls++);
        checks.Equal(1, calls, "BindOnce does not invoke callback twice");

        var throwingSource = factory.NewSourceFile(default, string.Empty, null, null).AsSourceFile();
        int throwingCalls = 0;
        checks.Throws<InvalidOperationException>(
            () => throwingSource.BindOnce(() =>
            {
                throwingCalls++;
                throw new InvalidOperationException("bind failed");
            }),
            "BindOnce propagates callback failure");
        throwingSource.BindOnce(() => throwingCalls++);
        checks.Equal(1, throwingCalls, "BindOnce remains once after failure");
        checks.True(!throwingSource.IsBound(), "failed BindOnce does not mark IsBound");
    }

    private static void VerifyScriptKind(Checks checks)
    {
        var factory = new NodeFactory();
        var source = factory.NewSourceFile(default, string.Empty, null, null).AsSourceFile();
        foreach ((ScriptKind kind, bool expected) in new[]
        {
            (ScriptKind.Unknown, false),
            (ScriptKind.JS, true),
            (ScriptKind.JSX, true),
            (ScriptKind.TS, false),
            (ScriptKind.TSX, false),
            (ScriptKind.JSON, false),
        })
        {
            source.ScriptKind = kind;
            checks.Equal(expected, source.IsJS(), $"IsJS for {kind}");
            checks.Equal(expected, Ast.IsSourceFileJS(source), $"IsSourceFileJS for {kind}");
        }
    }

    private static void VerifyDataCache(Checks checks)
    {
        var factory = new NodeFactory();
        SourceFile first = factory.NewSourceFile(default, string.Empty, null, null).AsSourceFile();
        SourceFile second = factory.NewSourceFile(default, string.Empty, null, null).AsSourceFile();
        SourceFileDataKey<int> numberKey = Ast.NewSourceFileDataKey<int>();
        SourceFileDataKey<string> stringKey = Ast.NewSourceFileDataKey<string>();
        checks.True(numberKey.Key != 0, "new data key is non-zero");
        checks.True(stringKey.Key != 0, "new generic data key is non-zero");
        checks.True(numberKey.Key != stringKey.Key, "data keys share a global counter");

        int calls = 0;
        int firstValue = first.GetOrComputeData(numberKey, file =>
        {
            calls++;
            checks.True(ReferenceEquals(first, file), "compute receives owning SourceFile");
            return 41;
        });
        checks.Equal(41, firstValue, "first computed data value");
        checks.Equal(41, first.GetOrComputeData(numberKey, _ => 99), "cached data value");
        checks.Equal(1, calls, "data compute called once per file");
        checks.Equal(73, second.GetOrComputeData(numberKey, _ => 73), "second file has separate cache");
        checks.Equal(1, calls, "second file cache independent");

        string marker = "value";
        checks.True(
            ReferenceEquals(marker, first.GetOrComputeData(stringKey, _ => marker)),
            "data cache preserves reference value identity");

        checks.Throws<InvalidOperationException>(
            () => first.GetOrComputeData(null, _ => 1),
            "null data key rejected");
        checks.Throws<InvalidOperationException>(
            () => first.GetOrComputeData(new SourceFileDataKey<int>(0), _ => 1),
            "zero data key rejected");

        SourceFileDataKey<int> panicKey = Ast.NewSourceFileDataKey<int>();
        int panicCalls = 0;
        checks.Throws<InvalidOperationException>(
            () => first.GetOrComputeData<int>(panicKey, _ =>
            {
                panicCalls++;
                throw new InvalidOperationException("compute failed");
            }),
            "data computation failure propagates");
        checks.Equal(
            0,
            first.GetOrComputeData(panicKey, _ =>
            {
                panicCalls++;
                return 55;
            }),
            "failed one-shot computation leaves default value");
        checks.Equal(1, panicCalls, "failed one-shot computation is not retried");
    }

    private static void VerifyTokenCache(Checks checks)
    {
        string text = "let café = 0x10 + \"é🎉\"; <a>  </a> (";
        var factory = new NodeFactory();
        var source = (SourceFile)factory.NewSourceFile(default, text, null, null);
        Node parent = factory.NewIdentifier("parent");

        int cafestart = ByteIndexOf(text, "café");
        int cafeEnd = cafestart + Encoding.UTF8.GetByteCount("café");
        int factoryCountBefore = factory.NodeCount();
        Node identifierNode = source.GetOrCreateToken(
            Kind.Identifier,
            cafestart,
            cafeEnd,
            parent,
            TokenFlags.UnicodeEscape);
        checks.Equal(factoryCountBefore, factory.NodeCount(), "token creation uses separate token factory");
        checks.Equal(Kind.Identifier, identifierNode.Kind, "identifier token kind");
        checks.True(identifierNode is Identifier, "identifier token concrete type");
        checks.Equal("café", ((Identifier)identifierNode).Text, "identifier token UTF-8 byte slice");
        checks.Equal(new TextRange(cafestart, cafeEnd), identifierNode.Loc, "identifier token location");
        checks.True(ReferenceEquals(parent, identifierNode.Parent), "identifier token parent");
        checks.True(
            ReferenceEquals(
                identifierNode,
                source.GetOrCreateToken(Kind.Identifier, cafestart, cafeEnd, parent, TokenFlags.None)),
            "token cache returns same node identity");

        Exception mismatch = checks.Throws<InvalidOperationException>(
            () => source.GetOrCreateToken(Kind.StringLiteral, cafestart, cafeEnd, parent, TokenFlags.None),
            "token cache rejects kind mismatch");
        checks.Equal(
            "Token cache mismatch: KindIdentifier != KindStringLiteral",
            mismatch.Message,
            "token cache mismatch message");
        checks.True(
            !ReferenceEquals(
                identifierNode,
                source.GetOrCreateToken(Kind.Identifier, cafestart, cafeEnd, factory.NewIdentifier("other"), TokenFlags.None)),
            "token cache includes parent identity");

        string quoted = "\"é🎉\"";
        int stringStart = ByteIndexOf(text, quoted);
        int stringEnd = stringStart + Encoding.UTF8.GetByteCount(quoted);
        Node stringNode = source.GetOrCreateToken(
            Kind.StringLiteral,
            stringStart,
            stringEnd,
            parent,
            TokenFlags.SingleQuote);
        checks.True(stringNode is StringLiteral, "string literal concrete type");
        checks.Equal(quoted, ((StringLiteral)stringNode).Text, "string literal non-ASCII text");
        checks.Equal(TokenFlags.SingleQuote, ((StringLiteral)stringNode).TokenFlags, "string literal flags");

        int numericStart = ByteIndexOf(text, "0x10");
        Node numericNode = source.GetOrCreateToken(
            Kind.NumericLiteral,
            numericStart,
            numericStart + 4,
            parent,
            TokenFlags.HexSpecifier);
        checks.True(numericNode is NumericLiteral, "numeric literal concrete type");
        checks.Equal("0x10", ((NumericLiteral)numericNode).Text, "numeric literal text");
        checks.Equal(TokenFlags.HexSpecifier, ((NumericLiteral)numericNode).TokenFlags, "numeric literal flags");

        int spacesStart = ByteIndexOf(text, "  </a>");
        Node jsxNode = source.GetOrCreateToken(
            Kind.JsxTextAllWhiteSpaces,
            spacesStart,
            spacesStart + 2,
            parent,
            TokenFlags.None);
        checks.True(jsxNode is JsxText, "JSX text concrete type");
        checks.True(((JsxText)jsxNode).ContainsOnlyTriviaWhiteSpaces, "JSX all-whitespace marker");

        Node templateNode = source.GetOrCreateToken(
            Kind.TemplateHead,
            0,
            3,
            parent,
            TokenFlags.Unterminated | TokenFlags.SingleQuote);
        checks.True(templateNode is TemplateHead, "template head concrete type");
        checks.Equal(string.Empty, ((TemplateHead)templateNode).RawText, "template head raw text");
        checks.Equal(
            TokenFlags.Unterminated,
            ((TemplateHead)templateNode).TemplateFlags,
            "template head flags are masked by TemplateLiteralLikeFlags");

        int parenStart = text.LastIndexOf('(');
        Node punctuation = source.GetOrCreateToken(
            Kind.OpenParenToken,
            Encoding.UTF8.GetByteCount(text[..parenStart]),
            Encoding.UTF8.GetByteCount(text[..(parenStart + 1)]),
            parent,
            TokenFlags.None);
        checks.True(punctuation.GetType() == typeof(Token), "punctuation token concrete type");
        checks.Equal(Kind.OpenParenToken, punctuation.Kind, "punctuation token kind");

        int eofStart = Encoding.UTF8.GetByteCount(text);
        Node eofToken = source.GetOrCreateToken(Kind.EndOfFile, eofStart, eofStart, parent, TokenFlags.None);
        checks.Equal(Kind.EndOfFile, eofToken.Kind, "empty token range accepted");
        checks.Equal(new TextRange(eofStart, eofStart), eofToken.Loc, "empty token range location");

        Node reparsedParent = factory.NewIdentifier("reparsed");
        int parenByte = ByteIndexOf(text, "(");
        Node cachedBeforeReparse = source.GetOrCreateToken(
            Kind.OpenParenToken,
            parenByte,
            parenByte + 1,
            reparsedParent,
            TokenFlags.None);
        reparsedParent.Flags |= NodeFlags.Reparsed;
        checks.True(
            ReferenceEquals(
                cachedBeforeReparse,
                source.GetOrCreateToken(Kind.OpenParenToken, parenByte, parenByte + 1, reparsedParent, TokenFlags.None)),
            "cached token returned before reparsed-parent check");
        Exception reparsed = checks.Throws<InvalidOperationException>(
            () => source.GetOrCreateToken(
                Kind.Identifier,
                cafestart,
                cafeEnd,
                reparsedParent,
                TokenFlags.None),
            "uncached token rejects reparsed parent");
        checks.Equal(
            "Cannot create token from reparsed node of kind KindIdentifier",
            reparsed.Message,
            "reparsed parent message");

        checks.Throws<ArgumentOutOfRangeException>(
            () => source.GetOrCreateToken(Kind.Identifier, -1, 1, parent, TokenFlags.None),
            "negative token range rejected");
        checks.Throws<ArgumentOutOfRangeException>(
            () => source.GetOrCreateToken(Kind.Identifier, 3, 2, parent, TokenFlags.None),
            "reversed token range rejected");
        checks.Throws<ArgumentOutOfRangeException>(
            () => source.GetOrCreateToken(Kind.Identifier, 0, eofStart + 1, parent, TokenFlags.None),
            "past-end token range rejected");
    }

    private static void VerifyBinderContract(Checks checks)
    {
        var factory = new NodeFactory();
        NodeList statements = factory.NewNodeList([]);
        Node endOfFile = factory.NewToken(Kind.EndOfFile);
        var source = (SourceFile)factory.NewSourceFile(default, "bind", statements, endOfFile);
        Symbol symbol = Symbol.NewSymbol();
        SymbolTable locals = SymbolTable.NewSymbolTable();
        SymbolTable globalExports = SymbolTable.NewSymbolTable();
        Node nextContainer = factory.NewIdentifier("next");
        var patternModule = new PatternAmbientModule
        {
            Pattern = new Pattern { Text = "pkg/*", StarIndex = 4 },
            Symbol = symbol,
        };
        Diagnostic bindDiagnostic = Ast.NewDiagnostic(
            source,
            new TextRange(1, 2),
            DiagnosticMessages.IdentifierExpected);
        source.Symbol = symbol;
        source.Locals = locals;
        source.NextContainer = nextContainer;
        source.PatternAmbientModules = [patternModule];
        source.GlobalExports = globalExports;
        source.SymbolCount = 5;
        source.SetBindDiagnostics([bindDiagnostic]);
        source.Flags = NodeFlags.Synthesized;
        source.Loc = new TextRange(1, 9);

        IDeclarationBase declarationBase = source;
        ILocalsContainerBase localsBase = source;
        checks.True(ReferenceEquals(symbol, declarationBase.Symbol), "SourceFile generated Symbol slot");
        checks.True(ReferenceEquals(locals, localsBase.Locals), "SourceFile generated Locals slot");
        checks.True(ReferenceEquals(nextContainer, localsBase.NextContainer), "SourceFile NextContainer slot");
        checks.True(ReferenceEquals(symbol, source.PatternAmbientModules![0].Symbol), "pattern ambient module symbol");
        checks.Equal("pkg/*", source.PatternAmbientModules[0].Pattern.Text, "pattern ambient module pattern");
        checks.Equal(4, source.PatternAmbientModules[0].Pattern.StarIndex, "pattern ambient module UTF-8 star index");
        checks.True(source.PatternAmbientModules[0].Pattern.Matches("pkg/file.ts"), "pattern ambient module matches");
        checks.True(ReferenceEquals(globalExports, source.GlobalExports), "SourceFile GlobalExports slot");
        checks.Equal(5, source.SymbolCount, "SourceFile SymbolCount");
        checks.True(ReferenceEquals(bindDiagnostic, source.BindDiagnostics()![0]), "SourceFile BindDiagnostics storage");

        int sourceBindCalls = 0;
        int cloneBindCalls = 0;
        source.BindOnce(() => sourceBindCalls++);
        checks.Equal(1, sourceBindCalls, "source binds once");
        checks.True(source.IsBound(), "source marked bound");

        var cloned = source.Clone(factory).AsSourceFile();
        checks.True(!ReferenceEquals(source, cloned), "binder clone allocates new SourceFile");
        checks.True(cloned.Symbol is null && cloned.Locals is null, "SourceFile Clone excludes generated binder slots");
        checks.True(cloned.NextContainer is null, "SourceFile Clone excludes NextContainer");
        checks.True(cloned.PatternAmbientModules is null, "SourceFile Clone excludes PatternAmbientModules");
        checks.True(cloned.GlobalExports is null, "SourceFile Clone excludes GlobalExports");
        checks.Equal(0, cloned.SymbolCount, "SourceFile Clone excludes SymbolCount");
        checks.True(cloned.BindDiagnostics() is null, "SourceFile Clone excludes BindDiagnostics");
        checks.True(!cloned.IsBound(), "SourceFile Clone starts unbound");
        checks.Equal(NodeFlags.Synthesized, cloned.Flags, "SourceFile Clone preserves Flags");
        checks.Equal(new TextRange(1, 9), cloned.Loc, "SourceFile Clone preserves Loc");
        cloned.BindOnce(() => cloneBindCalls++);
        checks.Equal(1, cloneBindCalls, "clone has its own bind-once state");
        checks.True(cloned.IsBound(), "clone becomes bound independently");

        Node updatedNode = factory.UpdateSourceFile(source, factory.NewNodeList([]), endOfFile);
        var updated = updatedNode.AsSourceFile();
        checks.True(!ReferenceEquals(source, updated), "binder update allocates new SourceFile");
        checks.True(updated.Symbol is null && updated.Locals is null, "SourceFile update excludes generated binder slots");
        checks.True(updated.PatternAmbientModules is null && updated.GlobalExports is null, "SourceFile update excludes binder tables");
        checks.Equal(0, updated.SymbolCount, "SourceFile update excludes SymbolCount");
        checks.True(updated.BindDiagnostics() is null && !updated.IsBound(), "SourceFile update excludes bind state");
        checks.True(source.IsBound() && ReferenceEquals(globalExports, source.GlobalExports), "source binder state remains intact");
    }

    private static List<ExternalModuleFixture> BuildExternalModuleFixtures()
    {
        var factory = new NodeFactory();
        var fixtures = new List<ExternalModuleFixture>();

        ExternalModuleFixture Add(
            string name,
            Node[] statements,
            ScriptKind scriptKind = ScriptKind.TS,
            bool isDeclaration = false,
            NodeFlags flags = NodeFlags.None,
            params (Node Node, string Label)[] labels)
        {
            NodeList list = factory.NewNodeList(statements);
            Node endOfFile = factory.NewToken(Kind.EndOfFile);
            string path = "/project/" + name + ".ts";
            var options = new SourceFileParseOptions
            {
                FileName = new RootedFilePath(path),
                PathKey = new PathKey(path),
            };
            var file = (SourceFile)factory.NewSourceFile(options, string.Empty, list, endOfFile);
            file.ScriptKind = scriptKind;
            file.IsDeclarationFile = isDeclaration;
            file.Flags = flags;
            var labelMap = new Dictionary<Node, string>();
            foreach ((Node node, string label) in labels)
            {
                labelMap.Add(node, label);
            }
            var fixture = new ExternalModuleFixture(name, file, labelMap);
            fixtures.Add(fixture);
            return fixture;
        }

        Node Expr(Node expression) => factory.NewExpressionStatement(expression);
        Node ImportDeclaration() => factory.NewImportDeclaration(null, null, null, null);
        Node ExportDeclaration() => factory.NewExportDeclaration(null, false, null, null, null);
        Node ExportAssignment() => factory.NewExportAssignment(null, false, null, factory.NewIdentifier("value"));
        Node ImportEquals(bool external)
        {
            Node reference = external
                ? factory.NewExternalModuleReference(factory.NewStringLiteral("pkg", TokenFlags.None))
                : factory.NewIdentifier("pkg");
            return factory.NewImportEqualsDeclaration(null, false, factory.NewIdentifier("alias"), reference);
        }
        Node Meta(Kind keyword, string name)
        {
            return factory.NewMetaProperty(keyword, factory.NewIdentifier(name));
        }
        Node JsxOpening() => factory.NewJsxOpeningElement(factory.NewIdentifier("div"), null, null);
        Node JsxSelfClosing() => factory.NewJsxSelfClosingElement(factory.NewIdentifier("div"), null, null);

        Node importDecl = ImportDeclaration();
        Add("empty", []);
        Add("json-import", [importDecl], ScriptKind.JSON, false, NodeFlags.None, (importDecl, "import-decl"));
        Add("json-force", [], ScriptKind.JSON);

        Node declImport = ImportDeclaration();
        Add("decl-import", [declImport], ScriptKind.TS, true, NodeFlags.None, (declImport, "import-decl"));
        Node declOpening = JsxOpening();
        Add("decl-jsx", [Expr(declOpening)], ScriptKind.TS, true, NodeFlags.None, (declOpening, "jsx-opening"));
        Add("declaration-force", [], ScriptKind.TS, true);

        Node importDeclaration = ImportDeclaration();
        Add("import-decl", [importDeclaration], ScriptKind.TS, false, NodeFlags.None, (importDeclaration, "import-decl"));
        Node exportDeclaration = ExportDeclaration();
        Add("export-decl", [exportDeclaration], ScriptKind.TS, false, NodeFlags.None, (exportDeclaration, "export-decl"));
        Node exportAssignment = ExportAssignment();
        Add("export-assignment", [exportAssignment], ScriptKind.TS, false, NodeFlags.None, (exportAssignment, "export-assignment"));
        Node externalImportEquals = ImportEquals(external: true);
        Add("import-equals-external", [externalImportEquals], ScriptKind.TS, false, NodeFlags.None, (externalImportEquals, "import-equals"));
        Node internalImportEquals = ImportEquals(external: false);
        Add("import-equals-internal", [internalImportEquals]);

        var exportModifiers = new ModifierList
        {
            Nodes = [factory.NewToken(Kind.ExportKeyword)],
            ModifierFlags = ModifierFlags.Export,
        };
        Node exportedStatement = factory.NewVariableStatement(exportModifiers, null);
        Add("export-modifier", [exportedStatement], ScriptKind.TS, false, NodeFlags.None, (exportedStatement, "export-modifier"));
        Add("non-export-stmt", [factory.NewVariableStatement(null, null)]);

        Node meta = Meta(Kind.ImportKeyword, "meta");
        Add("import-meta-flag", [Expr(meta)], ScriptKind.TS, false, NodeFlags.PossiblyContainsImportMeta, (meta, "meta"));
        Node metaNoFlag = Meta(Kind.ImportKeyword, "meta");
        Add("import-meta-no-flag", [Expr(metaNoFlag)], ScriptKind.TS, false, NodeFlags.None, (metaNoFlag, "meta"));
        Node nestedMeta = Meta(Kind.ImportKeyword, "meta");
        Node binary = factory.NewBinaryExpression(
            null,
            factory.NewIdentifier("left"),
            null,
            factory.NewToken(Kind.PlusToken),
            nestedMeta);
        Add("import-meta-nested", [Expr(binary)], ScriptKind.TS, false, NodeFlags.PossiblyContainsImportMeta, (nestedMeta, "meta"));
        Add(
            "import-meta-other",
            [Expr(Meta(Kind.ImportKeyword, "other")), Expr(Meta(Kind.NewKeyword, "meta"))],
            ScriptKind.TS,
            false,
            NodeFlags.PossiblyContainsImportMeta);

        Node jsxOpening = JsxOpening();
        Add("jsx-opening", [Expr(jsxOpening)], ScriptKind.TS, false, NodeFlags.None, (jsxOpening, "jsx-opening"));
        Node jsxSelfClosing = JsxSelfClosing();
        Add("jsx-self-closing", [Expr(jsxSelfClosing)], ScriptKind.TS, false, NodeFlags.None, (jsxSelfClosing, "jsx-self-closing"));
        Node jsxFragment = factory.NewJsxFragment(null, null, null);
        Add("jsx-fragment", [Expr(jsxFragment)], ScriptKind.TS, false, NodeFlags.None, (jsxFragment, "jsx-fragment"));

        Node nestedOpening = JsxOpening();
        Node nestedSelfClosing = JsxSelfClosing();
        Node jsxElement = factory.NewJsxElement(nestedOpening, factory.NewNodeList([nestedSelfClosing]), null);
        Add(
            "jsx-nested",
            [Expr(jsxElement)],
            ScriptKind.TS,
            false,
            NodeFlags.None,
            (nestedOpening, "jsx-opening"),
            (nestedSelfClosing, "jsx-self-closing"));

        Node childOnlySelfClosing = JsxSelfClosing();
        Node jsxElementWithoutOpening = factory.NewJsxElement(null, factory.NewNodeList([childOnlySelfClosing]), null);
        Add(
            "jsx-nested-self",
            [Expr(jsxElementWithoutOpening)],
            ScriptKind.TS,
            false,
            NodeFlags.None,
            (childOnlySelfClosing, "jsx-self-closing"));
        Add("jsx-text-only", [Expr(factory.NewJsxText("text", false))]);

        Node priorityMeta = Meta(Kind.ImportKeyword, "meta");
        Node priorityExport = ExportDeclaration();
        Add(
            "priority-meta-export",
            [Expr(priorityMeta), priorityExport],
            ScriptKind.TS,
            false,
            NodeFlags.PossiblyContainsImportMeta,
            (priorityMeta, "meta"),
            (priorityExport, "export-decl"));

        return fixtures;
    }

    private static void VerifyExternalModuleIndicators(
        Checks checks,
        List<ExternalModuleFixture> fixtures)
    {
        var factory = new NodeFactory();
        Node exportStatement = FindExternalModuleFixture(fixtures, "export-modifier").File.Statements!.Nodes![0];
        checks.True(Ast.HasSyntacticModifier(exportStatement, ModifierFlags.Export), "HasSyntacticModifier Export");
        checks.True(!Ast.HasSyntacticModifier(exportStatement, ModifierFlags.Default), "HasSyntacticModifier nonmatching flag");
        Node plainStatement = FindExternalModuleFixture(fixtures, "non-export-stmt").File.Statements!.Nodes![0];
        checks.True(!Ast.HasSyntacticModifier(plainStatement, ModifierFlags.Export), "HasSyntacticModifier no modifiers");

        Node meta = factory.NewMetaProperty(Kind.ImportKeyword, factory.NewIdentifier("meta"));
        checks.True(Ast.IsImportMeta(meta), "IsImportMeta true");
        checks.True(!Ast.IsImportMeta(factory.NewMetaProperty(Kind.ImportKeyword, factory.NewIdentifier("other"))), "IsImportMeta wrong name");
        checks.True(!Ast.IsImportMeta(factory.NewMetaProperty(Kind.NewKeyword, factory.NewIdentifier("meta"))), "IsImportMeta wrong keyword");
        checks.True(!Ast.IsImportMeta(factory.NewIdentifier("meta")), "IsImportMeta wrong kind");

        Node opening = factory.NewJsxOpeningElement(factory.NewIdentifier("div"), null, null);
        Node selfClosing = factory.NewJsxSelfClosingElement(factory.NewIdentifier("div"), null, null);
        Node fragment = factory.NewJsxFragment(null, null, null);
        checks.True(Ast.IsJsxOpeningLikeElement(opening), "IsJsxOpeningLikeElement opening");
        checks.True(Ast.IsJsxOpeningLikeElement(selfClosing), "IsJsxOpeningLikeElement self-closing");
        checks.True(!Ast.IsJsxOpeningLikeElement(fragment), "IsJsxOpeningLikeElement excludes fragment");
        checks.True(!Ast.IsJsxOpeningLikeElement(meta), "IsJsxOpeningLikeElement excludes non-JSX");

        void Expect(string name, bool jsx, bool force, string expected)
        {
            ExternalModuleFixture fixture = FindExternalModuleFixture(fixtures, name);
            Ast.SetExternalModuleIndicator(
                fixture.File,
                new ExternalModuleIndicatorOptions { JSX = jsx, Force = force });
            checks.Equal(
                expected,
                fixture.IndicatorLabel(fixture.File.ExternalModuleIndicator),
                $"{name} JSX={jsx} Force={force}");
        }

        Expect("empty", false, false, "nil");
        Expect("empty", false, true, "self");
        Expect("json-import", true, true, "nil");
        Expect("json-force", false, true, "nil");
        Expect("decl-import", false, false, "import-decl");
        Expect("decl-import", true, true, "import-decl");
        Expect("decl-jsx", true, true, "nil");
        Expect("declaration-force", false, true, "nil");
        Expect("import-decl", true, true, "import-decl");
        Expect("export-decl", false, false, "export-decl");
        Expect("export-assignment", false, false, "export-assignment");
        Expect("import-equals-external", false, false, "import-equals");
        Expect("import-equals-internal", false, true, "self");
        Expect("export-modifier", false, false, "export-modifier");
        Expect("non-export-stmt", false, false, "nil");
        Expect("import-meta-flag", false, false, "meta");
        Expect("import-meta-no-flag", false, false, "nil");
        Expect("import-meta-no-flag", false, true, "self");
        Expect("import-meta-nested", false, false, "meta");
        Expect("import-meta-other", false, true, "self");
        Expect("jsx-opening", true, false, "jsx-opening");
        Expect("jsx-opening", false, true, "self");
        Expect("jsx-self-closing", true, false, "jsx-self-closing");
        Expect("jsx-fragment", true, false, "jsx-fragment");
        Expect("jsx-nested", true, false, "jsx-opening");
        Expect("jsx-nested-self", true, false, "jsx-self-closing");
        Expect("jsx-text-only", true, true, "self");
        Expect("priority-meta-export", false, false, "export-decl");
    }

    private static async Task VerifyExternalModuleGoOracleAsync(
        Checks checks,
        string[] args,
        List<ExternalModuleFixture> fixtures)
    {
        string upstreamInternal = ResolveUpstreamInternal(args);
        string parseOptionsPath = Path.Combine(upstreamInternal, "ast", "parseoptions.go");
        string parseOptionsSource = await File.ReadAllTextAsync(parseOptionsPath);
        string[] functionNames =
        [
            "SetExternalModuleIndicator",
            "getExternalModuleIndicator",
            "isFileProbablyExternalModule",
            "isAnExternalModuleIndicatorNode",
            "getImportMetaIfNecessary",
            "findChildNode",
            "isFileModuleFromUsingJSXTag",
            "walkTreeForJSXTags",
        ];
        var functions = new StringBuilder();
        foreach (string functionName in functionNames)
        {
            functions.AppendLine(ExtractGoFunction(parseOptionsSource, functionName));
            functions.AppendLine();
        }

        string templatePath = Path.Combine(AppContext.BaseDirectory, "oracle.go");
        string template = await File.ReadAllTextAsync(templatePath);
        const string marker = "// __UPSTREAM_FUNCTIONS__";
        if (!template.Contains(marker, StringComparison.Ordinal))
        {
            throw new InvalidDataException("The Go oracle template is missing its upstream-function marker.");
        }
        string oracleSource = template.Replace(marker, functions.ToString(), StringComparison.Ordinal);

        string temporaryDirectory = Path.Combine(
            Path.GetTempPath(),
            "tscs-sourcefile-go-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
        string coreDirectory = Path.Combine(temporaryDirectory, "core");
        string goTempDirectory = Path.Combine(temporaryDirectory, "gotmp");
        Directory.CreateDirectory(coreDirectory);
        Directory.CreateDirectory(goTempDirectory);
        try
        {
            await File.WriteAllTextAsync(
                Path.Combine(temporaryDirectory, "go.mod"),
                "module oracle\n\ngo 1.20\n",
                new UTF8Encoding(false));
            await File.WriteAllTextAsync(
                Path.Combine(coreDirectory, "core.go"),
                "package core\n\ntype ScriptKind int\n\nconst (\n\tScriptKindTS ScriptKind = 3\n\tScriptKindJSON ScriptKind = 6\n)\n",
                new UTF8Encoding(false));
            await File.WriteAllTextAsync(
                Path.Combine(temporaryDirectory, "main.go"),
                oracleSource,
                new UTF8Encoding(false));

            (int exitCode, string standardOutput, string standardError) = await RunGoAsync(
                temporaryDirectory,
                goTempDirectory);
            if (exitCode != 0)
            {
                throw new InvalidOperationException(
                    $"Go external-module oracle failed with exit code {exitCode}:{Environment.NewLine}{standardError}");
            }

            string[] lines = standardOutput.Split(
                '\n',
                StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            int expectedLines = fixtures.Count * 4;
            if (lines.Length != expectedLines)
            {
                throw new InvalidDataException(
                    $"Go oracle returned {lines.Length} lines; expected {expectedLines}.");
            }

            int compared = 0;
            foreach (string line in lines)
            {
                string[] parts = line.Split('|');
                if (parts.Length != 4)
                {
                    throw new InvalidDataException($"Malformed Go oracle line: {line}");
                }

                ExternalModuleFixture fixture = FindExternalModuleFixture(fixtures, parts[0]);
                bool jsx = bool.Parse(parts[1]);
                bool force = bool.Parse(parts[2]);
                Ast.SetExternalModuleIndicator(
                    fixture.File,
                    new ExternalModuleIndicatorOptions { JSX = jsx, Force = force });
                checks.Equal(
                    parts[3],
                    fixture.IndicatorLabel(fixture.File.ExternalModuleIndicator),
                    $"Go oracle {fixture.Name} JSX={jsx} Force={force}");
                compared++;
            }

            if (compared != expectedLines)
            {
                throw new InvalidDataException("Go oracle comparison count mismatch.");
            }
        }
        finally
        {
            Directory.Delete(temporaryDirectory, recursive: true);
        }
    }

    private static ExternalModuleFixture FindExternalModuleFixture(
        List<ExternalModuleFixture> fixtures,
        string name)
    {
        foreach (ExternalModuleFixture fixture in fixtures)
        {
            if (fixture.Name == name)
            {
                return fixture;
            }
        }

        throw new KeyNotFoundException($"External-module fixture '{name}' was not found.");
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
                throw new ArgumentException(
                    $"Unknown argument '{args[index]}'. Usage: --upstream <tsc/internal>");
            }
        }

        IEnumerable<string> candidates = explicitPath is not null
            ? [explicitPath]
            : [
                Path.Combine(Directory.GetCurrentDirectory(), "..", "upstream", "tsc", "internal"),
                Path.Combine(Directory.GetCurrentDirectory(), ".reference", "TypeScript", "tsc", "internal"),
            ];
        foreach (string candidate in candidates)
        {
            string fullPath = Path.GetFullPath(candidate);
            if (File.Exists(Path.Combine(fullPath, "ast", "parseoptions.go")))
            {
                return fullPath;
            }
        }

        throw new DirectoryNotFoundException(
            "Upstream internal directory was not found. Pass --upstream <tsc/internal>; " +
            "for example --upstream ../upstream/tsc/internal or --upstream .reference/TypeScript/tsc/internal.");
    }

    private static string ExtractGoFunction(string source, string functionName)
    {
        string marker = "func " + functionName + "(";
        int searchIndex = 0;
        while (true)
        {
            int start = source.IndexOf(marker, searchIndex, StringComparison.Ordinal);
            if (start < 0)
            {
                throw new InvalidDataException($"Upstream function '{functionName}' was not found.");
            }

            if (start == 0 || source[start - 1] == '\n')
            {
                int openBrace = source.IndexOf('{', start + marker.Length);
                if (openBrace < 0)
                {
                    throw new InvalidDataException($"Upstream function '{functionName}' has no body.");
                }

                int end = FindClosingBrace(source, openBrace);
                return source[start..(end + 1)];
            }

            searchIndex = start + marker.Length;
        }
    }

    private static int FindClosingBrace(string source, int openBrace)
    {
        int depth = 0;
        for (int index = openBrace; index < source.Length; index++)
        {
            char current = source[index];
            if (current == '/' && index + 1 < source.Length)
            {
                if (source[index + 1] == '/')
                {
                    index += 2;
                    while (index < source.Length && source[index] != '\n')
                    {
                        index++;
                    }

                    continue;
                }

                if (source[index + 1] == '*')
                {
                    int commentEnd = source.IndexOf("*/", index + 2, StringComparison.Ordinal);
                    if (commentEnd < 0)
                    {
                        throw new InvalidDataException("Unterminated Go block comment.");
                    }

                    index = commentEnd + 1;
                    continue;
                }
            }

            if (current is '\'' or '"' or '\u0060')
            {
                char quote = current;
                index++;
                while (index < source.Length)
                {
                    if (quote != '\u0060' && source[index] == '\\')
                    {
                        index += 2;
                        continue;
                    }

                    if (source[index] == quote)
                    {
                        break;
                    }

                    index++;
                }

                if (index >= source.Length)
                {
                    throw new InvalidDataException("Unterminated Go literal while extracting a function.");
                }

                continue;
            }

            if (current == '{')
            {
                depth++;
            }
            else if (current == '}')
            {
                depth--;
                if (depth == 0)
                {
                    return index;
                }
            }
        }

        throw new InvalidDataException("Unterminated Go function body.");
    }

    private static async Task<(int ExitCode, string StandardOutput, string StandardError)> RunGoAsync(
        string workingDirectory,
        string goTempDirectory)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = "go",
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        startInfo.ArgumentList.Add("run");
        startInfo.ArgumentList.Add(".");
        startInfo.Environment["GO111MODULE"] = "on";
        startInfo.Environment["GOCACHE"] = Path.Combine(workingDirectory, "gocache");
        startInfo.Environment["GOFLAGS"] = string.Empty;
        startInfo.Environment["GOMODCACHE"] = Path.Combine(workingDirectory, "gomodcache");
        startInfo.Environment["GOPROXY"] = "off";
        startInfo.Environment["GOSUMDB"] = "off";
        startInfo.Environment["GOTMPDIR"] = goTempDirectory;
        startInfo.Environment["GOTOOLCHAIN"] = "local";
        startInfo.Environment["GOWORK"] = "off";

        using var process = new Process { StartInfo = startInfo };
        if (!process.Start())
        {
            throw new InvalidOperationException("Failed to start the Go oracle process.");
        }

        Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync();
        Task<string> stderrTask = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException("The Go external-module oracle did not finish within 60 seconds.");
        }

        return (process.ExitCode, await stdoutTask, await stderrTask);
    }

    private static void VerifySupportingTypes(Checks checks)
    {
        var factory = new NodeFactory();
        CommentRange range = factory.NewCommentRange(Kind.MultiLineCommentTrivia, 2, 7, true);
        checks.Equal(new TextRange(2, 7), range.TextRange, "NewCommentRange range");
        checks.Equal(Kind.MultiLineCommentTrivia, range.Kind, "NewCommentRange kind");
        checks.True(range.HasTrailingNewLine, "NewCommentRange trailing newline");

        var reference = new FileReference
        {
            TextRange = new TextRange(4, 9),
            FileName = "./referenced.d.ts",
            ResolutionMode = ModuleKind.ESNext,
            Preserve = true,
        };
        checks.Equal(4, reference.Pos, "FileReference Pos");
        checks.Equal(9, reference.End, "FileReference End");
        checks.Equal("./referenced.d.ts", reference.FileName, "FileReference FileName");
        checks.Equal(ModuleKind.ESNext, reference.ResolutionMode, "FileReference resolution mode");
        checks.True(reference.Preserve, "FileReference Preserve");

        var checkJs = new CheckJsDirective { Enabled = true, Range = range };
        checks.True(checkJs.Enabled, "CheckJsDirective Enabled");
        checks.Equal(range, checkJs.Range, "CheckJsDirective Range");

        var pragma = new Pragma
        {
            CommentRange = new CommentRange(Kind.SingleLineCommentTrivia, 1, 8, false),
            Name = "reference",
            Args = new Dictionary<string, PragmaArgument>
            {
                ["path"] = new PragmaArgument
                {
                    TextRange = new TextRange(9, 14),
                    Name = "path",
                    Value = "file",
                },
            },
        };
        checks.Equal(new TextRange(1, 8), pragma.TextRange, "Pragma promoted TextRange");
        checks.Equal(Kind.SingleLineCommentTrivia, pragma.Kind, "Pragma promoted Kind");
        checks.True(!pragma.HasTrailingNewLine, "Pragma promoted trailing newline");
        checks.Equal(1, pragma.Pos, "Pragma promoted Pos");
        checks.Equal(8, pragma.End, "Pragma promoted End");
        checks.Equal("file", pragma.Args!["path"].Value, "Pragma argument value");
    }

    private static void VerifyJSDocCache(Checks checks)
    {
        var factory = new NodeFactory();
        var source = factory.NewSourceFile(default, string.Empty, null, null).AsSourceFile();
        Node firstNode = factory.NewIdentifier("first");
        Node secondNode = factory.NewIdentifier("second");
        Node preCached = factory.NewIdentifier("pre-cached");
        Node cachedResult = factory.NewIdentifier("cached-result");
        var initialCache = new Dictionary<Node, Node[]?>
        {
            [preCached] = [cachedResult],
        };
        source.SetJSDocCache(initialCache);

        int calls = 0;
        bool sawLazyFlag = false;
        Ast.SetParseJSDocForNode((file, node) =>
        {
            calls++;
            checks.True(ReferenceEquals(source, file), "JSDoc callback receives source file");
            sawLazyFlag = file.HasLazyJSDoc();
            return [firstNode];
        });
        try
        {
            checks.True(!source.HasLazyJSDoc(), "lazy JSDoc flag defaults to false");
            Node[]? cached = source.ResolveJSDoc(preCached);
            checks.True(cached is not null && cached.Length == 1 && ReferenceEquals(cachedResult, cached[0]), "prepopulated JSDoc cache");
            checks.Equal(0, calls, "prepopulated JSDoc cache skips callback");

            source.SetHasLazyJSDoc(true);
            Node[]? first = source.ResolveJSDoc(firstNode);
            checks.True(first is not null && first.Length == 1 && ReferenceEquals(firstNode, first[0]), "computed JSDoc cache value");
            checks.Equal(1, calls, "missing cached JSDoc invokes callback once");
            checks.True(sawLazyFlag, "JSDoc callback observes lazy flag");
            Node[]? second = source.ResolveJSDoc(firstNode);
            checks.True(ReferenceEquals(first, second), "computed JSDoc result is cached by reference");
            checks.Equal(1, calls, "cached JSDoc skips callback");

            Ast.SetParseJSDocForNode((_, _) => [secondNode]);
            Node[]? replacement = source.ResolveJSDoc(secondNode);
            checks.True(replacement is not null && replacement.Length == 1 && ReferenceEquals(secondNode, replacement[0]), "second JSDoc node uses replacement callback");
            checks.Equal(1, calls, "replacement callback leaves prior counter unchanged");
        }
        finally
        {
            Ast.SetParseJSDocForNode((_, _) => null);
        }

        Ast.SetParseJSDocForNode(null!);
        Exception missing = checks.Throws<InvalidOperationException>(
            () => source.ResolveJSDoc(factory.NewIdentifier("unregistered")),
            "missing JSDoc callback rejected");
        checks.Equal(
            "resolveJSDoc called but parseJSDocForNode is not registered; ensure the parser package is imported",
            missing.Message,
            "missing JSDoc callback message");
    }

    private static void VerifyDiagnosticStorage(Checks checks)
    {
        var factory = new NodeFactory();
        var source = factory.NewSourceFile(default, string.Empty, null, null).AsSourceFile();
        SourceFile other = factory.NewSourceFile(default, string.Empty, null, null).AsSourceFile();

        checks.True(source.Diagnostics() is null, "parse diagnostics default null");
        checks.True(source.JSDiagnostics() is null, "JS diagnostics default null");
        checks.True(source.JSDocDiagnostics() is null, "JSDoc diagnostics default null");
        checks.True(source.BindDiagnostics() is null, "bind diagnostics default null");

        Diagnostic parseDiagnostic = Ast.NewDiagnostic(
            source,
            new TextRange(1, 4),
            DiagnosticMessages.IdentifierExpected);
        Diagnostic[] parseDiagnostics = [parseDiagnostic];
        source.SetDiagnostics(parseDiagnostics);
        checks.True(ReferenceEquals(parseDiagnostics, source.Diagnostics()), "SetDiagnostics preserves array identity");
        checks.True(source.JSDiagnostics() is null, "parse diagnostics do not affect JS diagnostics");

        Diagnostic[] emptyDiagnostics = [];
        source.SetDiagnostics(emptyDiagnostics);
        checks.True(ReferenceEquals(emptyDiagnostics, source.Diagnostics()), "empty parse diagnostics preserve identity");
        source.SetDiagnostics(null);
        checks.True(source.Diagnostics() is null, "SetDiagnostics accepts null");

        Diagnostic jsDiagnostic = Ast.NewDiagnostic(
            new TextRange(2, 3),
            DiagnosticMessages.IdentifierExpected);
        Diagnostic[] jsDiagnostics = [jsDiagnostic];
        source.SetJSDiagnostics(jsDiagnostics);
        checks.True(ReferenceEquals(jsDiagnostics, source.JSDiagnostics()), "SetJSDiagnostics preserves array identity");
        checks.True(source.Diagnostics() is null, "JS diagnostics remain independent");

        Diagnostic jsdocDiagnostic = Ast.NewDiagnosticFromText(
            source,
            new TextRange(3, 5),
            9001,
            Category.Warning,
            "jsdoc",
            null,
            null,
            reportsUnnecessary: true,
            reportsDeprecated: false);
        Diagnostic[] jsdocDiagnostics = [jsdocDiagnostic];
        source.SetJSDocDiagnostics(jsdocDiagnostics);
        checks.True(ReferenceEquals(jsdocDiagnostics, source.JSDocDiagnostics()), "SetJSDocDiagnostics preserves array identity");
        source.SetJSDocDiagnostics(null);
        checks.True(source.JSDocDiagnostics() is null, "SetJSDocDiagnostics accepts null");

        Diagnostic bindDiagnostic = Ast.NewDiagnosticFromSerialized(
            source,
            new TextRange(5, 8),
            9002,
            Category.Suggestion,
            new Key("bind_key"),
            ["bound"],
            null,
            null,
            reportsUnnecessary: false,
            reportsDeprecated: true,
            skippedOnNoEmit: true);
        Diagnostic[] bindDiagnostics = [bindDiagnostic];
        source.SetBindDiagnostics(bindDiagnostics);
        checks.True(ReferenceEquals(bindDiagnostics, source.BindDiagnostics()), "SetBindDiagnostics preserves array identity");
        checks.True(source.Diagnostics() is null, "bind diagnostics remain independent");
        source.SetBindDiagnostics(null);
        checks.True(source.BindDiagnostics() is null, "SetBindDiagnostics accepts null");

        checks.True(ReferenceEquals(source, parseDiagnostic.File()), "file-bound diagnostic File identity");
        checks.Equal(new TextRange(1, 4), parseDiagnostic.Loc(), "file-bound diagnostic location");
        checks.Equal(DiagnosticMessages.IdentifierExpected.Code, parseDiagnostic.Code(), "file-bound diagnostic code");
        checks.Equal(Category.Error, parseDiagnostic.Category(), "file-bound diagnostic category");
        checks.Equal("Identifier expected.", parseDiagnostic.Localize(null), "file-bound diagnostic localization");
        parseDiagnostic.SetFile(other);
        checks.True(ReferenceEquals(other, parseDiagnostic.File()), "SetFile replaces diagnostic file");
        parseDiagnostic.SetFile(null);
        checks.True(parseDiagnostic.File() is null, "SetFile accepts null");

        Diagnostic fileless = Ast.NewDiagnostic(
            new TextRange(6, 7),
            DiagnosticMessages.IdentifierExpected);
        checks.True(fileless.File() is null, "fileless diagnostic overload remains distinct");

        Diagnostic formatted = Ast.NewDiagnostic(
            source,
            new TextRange(0, 1),
            DiagnosticMessages.X0Expected,
            "token");
        checks.True(ReferenceEquals(source, formatted.File()), "formatted diagnostic binds source file");
        checks.True(formatted.MessageArgs() is { Length: 1 } && formatted.MessageArgs()![0] == "token", "formatted diagnostic args");
        checks.Equal("'token' expected.", formatted.Localize(null), "formatted diagnostic localization");

        var chain = new[] { fileless };
        var related = new[] { formatted };
        var serializedArgs = new[] { "serialized" };
        Diagnostic serialized = Ast.NewDiagnosticFromSerialized(
            source,
            new TextRange(7, 9),
            9003,
            Category.Message,
            new Key("serialized_key"),
            serializedArgs,
            chain,
            related,
            reportsUnnecessary: true,
            reportsDeprecated: true,
            skippedOnNoEmit: true);
        checks.True(ReferenceEquals(source, serialized.File()), "serialized diagnostic file");
        checks.Equal(9003, serialized.Code(), "serialized diagnostic code");
        checks.Equal(Category.Message, serialized.Category(), "serialized diagnostic category");
        checks.Equal("serialized_key", serialized.MessageKey().Value, "serialized diagnostic key");
        checks.True(ReferenceEquals(serializedArgs, serialized.MessageArgs()), "serialized diagnostic args identity");
        checks.True(ReferenceEquals(chain, serialized.MessageChain()), "serialized diagnostic chain identity");
        checks.True(ReferenceEquals(related, serialized.RelatedInformation()), "serialized diagnostic related identity");
        checks.True(serialized.ReportsUnnecessary(), "serialized ReportsUnnecessary");
        checks.True(serialized.ReportsDeprecated(), "serialized ReportsDeprecated");
        checks.True(serialized.SkippedOnNoEmit(), "serialized SkippedOnNoEmit");

        Diagnostic adHoc = Ast.NewDiagnosticFromText(
            source,
            new TextRange(9, 11),
            9004,
            Category.Suggestion,
            "ad hoc message",
            chain,
            related,
            reportsUnnecessary: true,
            reportsDeprecated: false);
        checks.True(ReferenceEquals(source, adHoc.File()), "ad hoc diagnostic file");
        checks.Equal("ad hoc message", adHoc.ToString(), "ad hoc diagnostic text");
        checks.Equal("ad hoc message", adHoc.Localize("fr"), "ad hoc diagnostic already-localized text");
        checks.True(ReferenceEquals(chain, adHoc.MessageChain()), "ad hoc diagnostic chain identity");
        checks.True(ReferenceEquals(related, adHoc.RelatedInformation()), "ad hoc diagnostic related identity");
        checks.True(adHoc.ReportsUnnecessary() && !adHoc.ReportsDeprecated(), "ad hoc diagnostic flags");

        Diagnostic external = Ast.NewExternalDiagnostic(
            source,
            new TextRange(11, 13),
            "vue",
            Category.Warning,
            42,
            "external message");
        checks.True(ReferenceEquals(source, external.File()), "external diagnostic file");
        checks.Equal("vue", external.Source(), "external diagnostic source");
        checks.Equal("external message", external.MessageText(), "external diagnostic message text");
        checks.Equal("external message", external.Localize("fr"), "external diagnostic localization");
        checks.Equal(42, external.Code(), "external diagnostic code");
        checks.Equal(Category.Warning, external.Category(), "external diagnostic category");
        checks.True(external.MessageArgs() is null && external.MessageChain() is null, "external diagnostic empty payload");
    }

    private static void VerifyContentMapper(Checks checks)
    {
        var factory = new NodeFactory();
        var options = new SourceFileParseOptions
        {
            FileName = new RootedFilePath("/project/file.vue.ts"),
            PathKey = new PathKey("/project/file.vue.ts"),
            ExternalModuleIndicatorOptions = new ExternalModuleIndicatorOptions { JSX = true },
        };
        var source = (SourceFile)factory.NewSourceFile(options, "virtualName", null, null);
        checks.True(!source.IsContentMapped(), "new source file is not content mapped");
        checks.Equal(string.Empty, source.ContentMapper(), "unmapped ContentMapper");
        checks.Equal(string.Empty, source.ContentMapperTransformIdentity(), "unmapped transform identity");
        checks.Equal("virtualName", source.OriginalText(), "unmapped OriginalText");
        checks.Equal(source.FileName.AsString(), source.OriginalFileName().AsString(), "unmapped OriginalFileName");
        checks.True(source.SpanMap() is null, "unmapped SpanMap");
        checks.True(!source.IsContentMapperFailureStub(), "unmapped failure stub false");
        checks.Equal(string.Empty, source.VirtualFileName().AsString(), "unmapped VirtualFileName");
        checks.Equal(string.Empty, source.ContentMapperParseOptions().FileName.AsString(), "unmapped mapped parse options");
        checks.True(source.DiagnosticDirectives() is null, "unmapped directives");
        checks.True(source.SupplementalSourceFiles() is null, "unmapped supplemental files");
        checks.True(source.CanonicalSourceFile() is null, "unmapped canonical source file");
        checks.True(!source.IsContentMapperSupplemental(), "unmapped supplemental false");

        var canonical = (SourceFile)factory.NewSourceFile(
            new SourceFileParseOptions
            {
                FileName = new RootedFilePath("/project/canonical.vue.ts"),
                PathKey = new PathKey("/project/canonical.vue.ts"),
            },
            "canonical",
            null,
            null);
        var supplemental = (SourceFile)factory.NewSourceFile(
            default,
            "supplemental",
            null,
            null);
        SpanMapType spanMap = SpanMapType.New(
        [
            new TypeScriptCS.SpanMap.Segment
            {
                VirtualStart = (TextPos)0,
                VirtualEnd = (TextPos)11,
                OriginalStart = (TextPos)0,
                OriginalEnd = (TextPos)12,
                Kind = MappingKind.Alias,
                Features = MappingFeature.All,
            },
        ]);
        var directives = new[]
        {
            new MappedDiagnosticDirective
            {
                OriginalRange = new TextRange(0, 12),
                VirtualRange = new TextRange(0, 11),
                Policy = MappedDiagnosticDirectivePolicy.Expect,
                UnusedCode = 9100,
                UnusedMessageText = "unused",
                Source = "vue",
            },
        };
        var supplementalFiles = new[] { supplemental };
        var info = new ContentMapperSourceFileInfo
        {
            ContentMapper = "vue",
            TransformIdentity = "transform-1",
            ParseOptions = options,
            VirtualFileName = new RootedFilePath("/project/virtual.ts"),
            OriginalText = "originalName",
            SpanMap = spanMap,
            DiagnosticDirectives = directives,
            SupplementalSourceFiles = supplementalFiles,
            CanonicalSourceFile = canonical,
        };
        source.SetContentMapperInfo(info);

        checks.True(source.IsContentMapped(), "mapped IsContentMapped");
        checks.Equal("vue", source.ContentMapper(), "mapped ContentMapper");
        checks.Equal("transform-1", source.ContentMapperTransformIdentity(), "mapped transform identity");
        checks.Equal("originalName", source.OriginalText(), "mapped OriginalText");
        checks.Equal("/project/canonical.vue.ts", source.OriginalFileName().AsString(), "mapped OriginalFileName uses canonical");
        checks.True(ReferenceEquals(spanMap, source.SpanMap()), "mapped SpanMap identity");
        checks.True(!source.IsContentMapperFailureStub(), "mapped nonfailure stub");
        checks.Equal("/project/virtual.ts", source.VirtualFileName().AsString(), "mapped VirtualFileName");
        checks.Equal("/project/file.vue.ts", source.ContentMapperParseOptions().FileName.AsString(), "mapped parse options FileName");
        checks.Equal("/project/file.vue.ts", source.ContentMapperParseOptions().PathKey.AsString(), "mapped parse options PathKey");
        checks.True(source.ContentMapperParseOptions().ExternalModuleIndicatorOptions.JSX, "mapped parse options value copy");
        checks.True(ReferenceEquals(directives, source.DiagnosticDirectives()), "mapped directives identity");
        checks.True(ReferenceEquals(supplementalFiles, source.SupplementalSourceFiles()), "mapped supplemental array identity");
        checks.True(ReferenceEquals(canonical, source.CanonicalSourceFile()), "mapped canonical identity");
        checks.True(source.IsContentMapperSupplemental(), "mapped supplemental true");

        info.ContentMapper = "caller-changed";
        info.TransformIdentity = "caller-transform";
        info.ParseOptions = default;
        info.VirtualFileName = new RootedFilePath("/project/caller.ts");
        info.OriginalText = "caller-original";
        info.SpanMap = null;
        info.DiagnosticDirectives = null;
        info.SupplementalSourceFiles = null;
        info.CanonicalSourceFile = null;
        checks.Equal("vue", source.ContentMapper(), "setter copies content mapper identity from caller");
        checks.Equal("transform-1", source.ContentMapperTransformIdentity(), "setter copies transform identity from caller");
        checks.Equal("originalName", source.OriginalText(), "setter copies original text from caller");
        checks.Equal("/project/virtual.ts", source.VirtualFileName().AsString(), "setter copies virtual file name from caller");
        checks.Equal("/project/file.vue.ts", source.ContentMapperParseOptions().FileName.AsString(), "setter copies parse options from caller");
        checks.True(ReferenceEquals(spanMap, source.SpanMap()), "setter copies span map reference from caller");
        checks.True(ReferenceEquals(directives, source.DiagnosticDirectives()), "setter copies directives reference from caller");
        checks.True(ReferenceEquals(supplementalFiles, source.SupplementalSourceFiles()), "setter copies supplementals reference from caller");
        checks.True(ReferenceEquals(canonical, source.CanonicalSourceFile()), "setter copies canonical reference from caller");

        Exception duplicateInfo = checks.Throws<InvalidOperationException>(
            () => source.SetContentMapperInfo(info),
            "SetContentMapperInfo rejects duplicate setup");
        checks.Equal("content mapper source file info already set", duplicateInfo.Message, "duplicate content mapper info message");

        var failureStub = (SourceFile)factory.NewSourceFile(default, "stub", null, null);
        failureStub.SetContentMapperInfo(new ContentMapperSourceFileInfo
        {
            ContentMapper = "vue",
            SpanMap = null,
        });
        checks.True(failureStub.IsContentMapped(), "failure stub is content mapped");
        checks.True(failureStub.IsContentMapperFailureStub(), "content mapper failure stub detected");

        var unnamedMapper = (SourceFile)factory.NewSourceFile(default, "transformed", null, null);
        unnamedMapper.SetContentMapperInfo(new ContentMapperSourceFileInfo
        {
            ContentMapper = string.Empty,
            OriginalText = "ignored",
            SpanMap = null,
        });
        checks.True(unnamedMapper.IsContentMapped(), "unnamed mapper info is present");
        checks.Equal("transformed", unnamedMapper.OriginalText(), "empty mapper identity uses Text for OriginalText");
        checks.True(!unnamedMapper.IsContentMapperFailureStub(), "empty mapper identity is not a failure stub");
        MappedDiagnosticDirective defaultDirective = default;
        checks.Equal(default(TextRange), defaultDirective.OriginalRange, "default mapped directive original range");
        checks.Equal(default(TextRange), defaultDirective.VirtualRange, "default mapped directive virtual range");
        checks.Equal(MappedDiagnosticDirectivePolicy.Ignore, defaultDirective.Policy, "default mapped directive policy");
        checks.Equal(0, defaultDirective.UnusedCode, "default mapped directive unused code");
        checks.Equal(string.Empty, defaultDirective.UnusedMessageText, "default mapped directive message");
        checks.Equal(string.Empty, defaultDirective.Source, "default mapped directive source");

        Node clonedNode = source.Clone(factory);
        var cloned = clonedNode.AsSourceFile();
        checks.True(cloned.IsContentMapped(), "cloned source keeps content mapper info");
        checks.Equal("vue", cloned.ContentMapper(), "cloned content mapper identity");
        checks.Equal("transform-1", cloned.ContentMapperTransformIdentity(), "cloned transform identity");
        checks.Equal("originalName", cloned.OriginalText(), "cloned original text");
        checks.True(ReferenceEquals(spanMap, cloned.SpanMap()), "cloned span map shares reference");
        checks.True(ReferenceEquals(directives, cloned.DiagnosticDirectives()), "cloned directives share reference");
        checks.True(ReferenceEquals(supplementalFiles, cloned.SupplementalSourceFiles()), "cloned supplementals share reference");
        checks.True(ReferenceEquals(canonical, cloned.CanonicalSourceFile()), "cloned canonical shares reference");

        directives[0].Policy = MappedDiagnosticDirectivePolicy.Ignore;
        checks.Equal(
            MappedDiagnosticDirectivePolicy.Ignore,
            source.DiagnosticDirectives()![0].Policy,
            "copied directive slice shares backing array");
        checks.Equal(
            MappedDiagnosticDirectivePolicy.Ignore,
            cloned.DiagnosticDirectives()![0].Policy,
            "cloned directive slice shares backing array");
        SourceFile replacementSupplemental = (SourceFile)factory.NewSourceFile(
            default,
            "replacement",
            null,
            null);
        supplementalFiles[0] = replacementSupplemental;
        checks.True(
            ReferenceEquals(replacementSupplemental, source.SupplementalSourceFiles()![0]),
            "copied supplemental slice shares backing array");
    }

    private static void VerifyParserDiagnosticContract(Checks checks)
    {
        var parser = new Parser();
        parser.InitializeState("alpha", ScriptKind.TS);
        checks.Equal(ScriptKind.TS, parser.ScriptKind, "real parser script kind");
        checks.Equal(LanguageVariant.Standard, parser.LanguageVariant, "real parser language variant");
        checks.Equal(Kind.Identifier, parser.NextToken(), "real parser first token");
        Node identifier = parser.ParseIdentifier();
        checks.True(identifier is Identifier, "real parser creates identifier node");
        checks.Equal("alpha", ((Identifier)identifier).Text, "real parser identifier text");
        checks.Equal(1, parser.IdentifierCount, "real parser identifier count");
        checks.Equal(Kind.EndOfFile, parser.Token, "real parser reaches EOF after identifier");
        Node endOfFile = parser.ParseTokenNode();
        checks.Equal(Kind.EndOfFile, endOfFile.Kind, "real parser creates EOF token");

        NodeList statements = parser.NewNodeList(new TextRange(0, 5), [identifier]);
        var options = new SourceFileParseOptions
        {
            FileName = new RootedFilePath("/project/parser.ts"),
            PathKey = new PathKey("/project/parser.ts"),
        };
        Node sourceNode = parser.Factory.NewSourceFile(options, parser.SourceText, statements, endOfFile);
        Node finished = parser.FinishNode(sourceNode, 0);
        var file = finished.AsSourceFile();
        checks.True(ReferenceEquals(sourceNode, finished), "parser FinishNode preserves SourceFile identity");
        checks.Equal(new TextRange(0, 5), file.Loc, "parser finishes SourceFile UTF-8 range");
        checks.True(ReferenceEquals(file, identifier.Parent), "parser assigns SourceFile parent to statement");
        checks.True(ReferenceEquals(file, endOfFile.Parent), "parser assigns SourceFile parent to EOF token");
        checks.Equal(ScriptKind.TS, parser.ScriptKind, "parser script kind available to SourceFile");
        checks.Equal(LanguageVariant.Standard, parser.LanguageVariant, "parser language variant available to SourceFile");
        checks.True(ReferenceEquals(statements, file.Statements), "parser statements list installed");
        file.ScriptKind = parser.ScriptKind;
        file.LanguageVariant = parser.LanguageVariant;
        file.IdentifierCount = parser.IdentifierCount;
        file.NodeCount = parser.Factory.NodeCount();
        file.TextCount = parser.Factory.TextCount();
        checks.Equal(1, file.IdentifierCount, "parser identifier count reaches SourceFile");
        checks.Equal(parser.Factory.NodeCount(), file.NodeCount, "parser node count snapshot");
        checks.Equal(parser.Factory.TextCount(), file.TextCount, "parser text count snapshot");
        checks.Equal(ScriptKind.TS, file.ScriptKind, "parser script kind reaches SourceFile");
        checks.Equal(LanguageVariant.Standard, file.LanguageVariant, "parser language variant reaches SourceFile");
        checks.True(file.IsJS() == false, "TS parser file is not JavaScript");
        checks.Equal("/project/parser.ts", file.PathKey.AsString(), "parser parse options reach SourceFile");

        Diagnostic diagnostic = Ast.NewDiagnostic(
            file,
            identifier.Loc,
            DiagnosticMessages.IdentifierExpected);
        file.SetDiagnostics([diagnostic]);
        checks.True(ReferenceEquals(diagnostic, file.Diagnostics()![0]), "parser file stores bound diagnostic identity");
        checks.True(ReferenceEquals(file, diagnostic.File()), "parser diagnostic points back to SourceFile");
        checks.Equal(identifier.Loc, diagnostic.Loc(), "parser diagnostic uses identifier UTF-8 range");
        checks.Equal(1003, diagnostic.Code(), "parser diagnostic code");
        checks.Equal(Category.Error, diagnostic.Category(), "parser diagnostic category");
        checks.Equal("Identifier expected.", diagnostic.Localize(null), "parser diagnostic localization");
        checks.True(Ast.EqualDiagnostics(diagnostic, diagnostic), "bound diagnostic equality identity");
        checks.Equal(0, Ast.CompareDiagnostics(diagnostic, diagnostic), "bound diagnostic comparison identity");

        var collection = new DiagnosticsCollection();
        Diagnostic added = collection.Add(diagnostic);
        checks.True(ReferenceEquals(diagnostic, added), "real DiagnosticsCollection accepts bound diagnostic");
        checks.Equal(1, collection.GetDiagnostics().Length, "real DiagnosticsCollection stores bound diagnostic");
        checks.True(ReferenceEquals(diagnostic, collection.GetDiagnostics()[0]), "real DiagnosticsCollection preserves identity");
    }

    private static int ByteIndexOf(string text, string value)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(text);
        byte[] needle = Encoding.UTF8.GetBytes(value);
        for (int index = 0; index <= bytes.Length - needle.Length; index++)
        {
            if (bytes.AsSpan(index, needle.Length).SequenceEqual(needle))
            {
                return index;
            }
        }

        throw new InvalidOperationException($"Value '{value}' was not found.");
    }

    private sealed class ExternalModuleFixture
    {
        internal ExternalModuleFixture(
            string name,
            SourceFile file,
            Dictionary<Node, string> labels)
        {
            Name = name;
            File = file;
            Labels = labels;
        }

        internal string Name { get; }

        internal SourceFile File { get; }

        private Dictionary<Node, string> Labels { get; }

        internal string IndicatorLabel(Node? indicator)
        {
            if (indicator is null)
            {
                return "nil";
            }

            if (ReferenceEquals(indicator, File))
            {
                return "self";
            }

            return Labels.TryGetValue(indicator, out string? label) ? label : "unknown";
        }
    }

    private sealed class Checks
    {
        internal int Count { get; private set; }

        internal void Equal<T>(T expected, T actual, string name)
        {
            Count++;
            if (!EqualityComparer<T>.Default.Equals(expected, actual))
            {
                throw new InvalidOperationException($"{name}: expected {expected}, got {actual}");
            }
        }

        internal void True(bool condition, string name)
        {
            Count++;
            if (!condition)
            {
                throw new InvalidOperationException($"{name}: condition was false");
            }
        }

        internal TException Throws<TException>(Action action, string name)
            where TException : Exception
        {
            Count++;
            try
            {
                action();
            }
            catch (TException exception)
            {
                return exception;
            }

            throw new InvalidOperationException($"{name}: expected {typeof(TException).Name}");
        }
    }
}
