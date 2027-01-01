// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7), tsc/internal/ast/ast.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: standalone verifier for the migrated SourceFile slice.

using System.Text;
using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.TsPath;

namespace SourceFileVerify;

internal static class Program
{
    private static int Main()
    {
        try
        {
            var checks = new Checks();
            VerifyParseOptions(checks);
            VerifyExternalModuleOptions(checks);
            VerifyFactoryAndCast(checks);
            VerifyTraversal(checks);
            VerifyCopyUpdateAndClone(checks);
            VerifyLazyMaps(checks);
            VerifyBindOnce(checks);
            VerifyScriptKind(checks);
            VerifyDataCache(checks);
            VerifyTokenCache(checks);
            VerifyJSDocCache(checks);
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
