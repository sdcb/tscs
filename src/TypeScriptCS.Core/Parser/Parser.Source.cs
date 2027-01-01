// Derived from microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/parser/parser.go, parser/references.go, parser/jsdoc.go,
// and ast/parseoptions.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated source-file parse entry points, completion, comment pragmas,
// external-module metadata, await-reparse diagnostic retention, and explicit dependency contracts
// to C# for TypeScriptCS.

using System.Text;
using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.TsPath;
using ScannerClass = TypeScriptCS.Scanner.Scanner;
using ScannerUTF8 = TypeScriptCS.Scanner.ScannerUTF8;
using StringUtilities = TypeScriptCS.StringUtil.StringUtil;
using TsPathHelpers = TypeScriptCS.TsPath.TsPath;
using AstHelpers = TypeScriptCS.Ast.Ast;

namespace TypeScriptCS.Parser;

internal partial class Parser
{
    private static readonly HashSet<string> UnprefixedNodeCoreModules = new(StringComparer.Ordinal)
    {
        "assert",
        "assert/strict",
        "async_hooks",
        "buffer",
        "child_process",
        "cluster",
        "console",
        "constants",
        "crypto",
        "dgram",
        "diagnostics_channel",
        "dns",
        "dns/promises",
        "domain",
        "events",
        "fs",
        "fs/promises",
        "http",
        "http2",
        "https",
        "inspector",
        "inspector/promises",
        "module",
        "net",
        "os",
        "path",
        "path/posix",
        "path/win32",
        "perf_hooks",
        "process",
        "punycode",
        "querystring",
        "readline",
        "readline/promises",
        "repl",
        "stream",
        "stream/consumers",
        "stream/promises",
        "stream/web",
        "string_decoder",
        "sys",
        "timers",
        "timers/promises",
        "tls",
        "trace_events",
        "tty",
        "url",
        "util",
        "util/types",
        "v8",
        "vm",
        "wasi",
        "worker_threads",
        "zlib",
    };

    private static readonly HashSet<string> ExclusivelyPrefixedNodeCoreModules = new(StringComparer.Ordinal)
    {
        "node:quic",
        "node:sea",
        "node:sqlite",
        "node:test",
        "node:test/reporters",
    };

    private SourceFileParseOptions _sourceFileParseOptions;
    private readonly List<int> _possibleAwaitSpans = [];
    private readonly List<(Node Parent, Node[] JsDocs)> _jsdocInfos = [];
    private readonly List<Node> _reparsedClones = [];
    private readonly List<Diagnostic> _parseDiagnostics = [];
    private readonly List<Diagnostic> _jsDiagnostics = [];
    private readonly List<Diagnostic> _jsdocDiagnostics = [];

    /// <summary>
    /// Parses a source file and returns the completed real <see cref="SourceFile"/> node.
    /// </summary>
    /// <param name="opts">The upstream source-file parse options.</param>
    /// <param name="sourceText">The source text whose offsets are measured in UTF-8 bytes.</param>
    /// <param name="scriptKind">The source script kind.</param>
    /// <returns>The completed source file.</returns>
    internal static SourceFile ParseSourceFile(
        SourceFileParseOptions opts,
        string sourceText,
        ScriptKind scriptKind)
    {
        if (scriptKind == ScriptKind.Unknown)
        {
            throw new InvalidOperationException(
                "ScriptKind must be specified when parsing source file: " + opts.FileName.AsString());
        }

        var parser = new Parser
        {
            _sourceFileParseOptions = opts,
        };
        parser.InitializeState(sourceText, scriptKind);
        parser.Scanner.SetOnError(parser.RecordScanError);
        parser.InitializeEntryParserHooks();
        parser.NextToken();
        if (scriptKind == ScriptKind.JSON)
        {
            return parser.ParseJsonText();
        }

        return parser.ParseSourceFileWorker();
    }

    /// <summary>
    /// Parses an isolated entity name and returns <see langword="null"/> unless the entire text was consumed.
    /// </summary>
    /// <param name="text">The entity-name text.</param>
    /// <returns>The entity name when the entity-name parser slice is integrated.</returns>
    internal static Node? ParseIsolatedEntityName(string text)
    {
        throw new NotSupportedException(
            "ParseEntityName is not integrated in Parser.Entry. " +
            "ParseIsolatedEntityName remains explicitly unsupported until that parser slice is available.");
    }

    /// <summary>Parses the supported JSON source-file entry path.</summary>
    /// <returns>The completed JSON source file.</returns>
    internal SourceFile ParseJsonText()
    {
        int pos = NodePos();
        NodeList statements;
        Node eof;
        if (Token == Kind.EndOfFile)
        {
            statements = NewNodeList(new TextRange(pos, NodePos()), nodes: null);
            eof = ParseTokenNode();
        }
        else
        {
            ParseNonEmptyJsonText(pos, out statements, out eof);
        }

        Node node = FinishNode(
            Factory.NewSourceFile(_sourceFileParseOptions, SourceText, statements, eof),
            pos);
        SourceFile result = node.AsSourceFile();
        if (statements.Nodes is { Length: > 0 } && statements.Nodes[0] is ExpressionStatement statement)
        {
            ValidateJsonValue(result, statement.Expression);
        }

        FinishSourceFile(result, isDeclarationFile: false);
        AttachJsonParseDiagnostics(result);
        return result;
    }

    /// <summary>
    /// Ports upstream <c>parseSourceFileWorker</c>: parses top-level statements, EOF, metadata,
    /// top-level await reparsing, and external-module references.
    /// </summary>
    /// <returns>The completed source file.</returns>
    internal SourceFile ParseSourceFileWorker()
    {
        bool isDeclarationFile = _sourceFileParseOptions.FileName.IsDeclarationFile();
        if (isDeclarationFile)
        {
            ContextFlags |= NodeFlags.Ambient;
        }

        int pos = NodePos();
        Node[]? statements = ParseListIndex(
            ParsingContext.SourceElements,
            static (parser, index) => parser.ParseToplevelStatement(index));
        int end = NodePos();
        JSDocScannerInfo endJSDoc = GetJSDocScannerInfo();
        Node eof = ParseTokenNode();
        WithJSDoc(eof, endJSDoc);
        if (eof.Kind != Kind.EndOfFile)
        {
            throw new InvalidOperationException("Expected end of file token from scanner.");
        }

        if (ReparseList is { Count: > 0 })
        {
            statements = AppendNodes(statements, ReparseList);
            ReparseList = null;
        }

        Node node = FinishNode(
            Factory.NewSourceFile(
                _sourceFileParseOptions,
                SourceText,
                NewNodeList(new TextRange(pos, end), statements),
                eof),
            pos);
        SourceFile result = node.AsSourceFile();
        FinishSourceFile(result, isDeclarationFile);
        if (!result.IsDeclarationFile &&
            result.ExternalModuleIndicator is not null &&
            _possibleAwaitSpans.Count > 0)
        {
            Node reparse = FinishNode(ReparseTopLevelAwait(result), pos);
            if (!ReferenceEquals(node, reparse))
            {
                if ((ContextFlags & NodeFlags.JavaScriptFile) != 0)
                {
                    CommonJSModuleIndicator = FindCommonJSModuleIndicator(reparse);
                }

                result = reparse.AsSourceFile();
                FinishSourceFile(result, isDeclarationFile);
            }
        }

        CollectExternalModuleReferences(result);
        if ((node.Flags & NodeFlags.JavaScriptFile) != 0)
        {
            result.SetJSDiagnostics(AttachFileToDiagnostics(_jsDiagnostics, result));
        }

        return result;
    }

    /// <summary>
    /// Ports upstream <c>finishSourceFile</c>, populating directives, pragmas, counts, script metadata,
    /// JSDoc cache state, and module indicators.
    /// </summary>
    /// <param name="result">The source file to complete.</param>
    /// <param name="isDeclarationFile">Whether the file uses a declaration-file extension.</param>
    internal void FinishSourceFile(SourceFile result, bool isDeclarationFile)
    {
        IReadOnlyList<CommentDirective> directives = Scanner.CommentDirectives();
        result.CommentDirectives = directives.Count == 0 ? null : directives.ToArray();
        result.Pragmas = GetCommentPragmas(Factory, SourceText);
        ProcessPragmasIntoFields(result);
        result.SetDiagnostics(AttachFileToDiagnostics(_parseDiagnostics, result));
        result.SetJSDocDiagnostics(AttachFileToDiagnostics(_jsdocDiagnostics, result));
        result.IsDeclarationFile = isDeclarationFile;
        result.LanguageVariant = LanguageVariant;
        result.ScriptKind = ScriptKind;
        result.Flags |= SourceFlags;
        result.NodeCount = Factory.NodeCount();
        result.TextCount = Factory.TextCount();
        result.IdentifierCount = IdentifierCount;
        result.SetJSDocCache(CreateJSDocCache());
        if (!IsJavaScript())
        {
            result.SetHasLazyJSDoc(lazy: true);
        }

        _reparsedClones.Sort(static (left, right) => TextRange.CompareTextRanges(left.Loc, right.Loc));
        result.ReparsedClones = _reparsedClones.Count == 0 ? null : _reparsedClones.ToArray();
        SetExternalModuleIndicator(result, _sourceFileParseOptions.ExternalModuleIndicatorOptions);

        if (result.ExternalModuleIndicator is null || ReferenceEquals(result.ExternalModuleIndicator, result))
        {
            if (CommonJSModuleIndicator is null && JSDocHasCommonJSConstruct)
            {
                CommonJSModuleIndicator = FindCommonJSModuleIndicator(result);
            }

            result.CommonJSModuleIndicator = CommonJSModuleIndicator;
        }
        else
        {
            result.CommonJSModuleIndicator = null;
        }
    }

    /// <summary>
    /// Ports top-level statement bookkeeping, including await-identifier span coalescing.
    /// </summary>
    /// <param name="index">The zero-based top-level list index.</param>
    /// <returns>The parsed statement.</returns>
    internal Node ParseToplevelStatement(int index)
    {
        StatementHasAwaitIdentifier = false;
        Node statement = ParseStatement();
        index += ReparseList?.Count ?? 0;
        if (StatementHasAwaitIdentifier && (statement.Flags & NodeFlags.AwaitContext) == 0)
        {
            if (_possibleAwaitSpans.Count == 0 || _possibleAwaitSpans[^1] != index)
            {
                _possibleAwaitSpans.Add(index);
                _possibleAwaitSpans.Add(index + 1);
            }
            else
            {
                _possibleAwaitSpans[^1] = index + 1;
            }
        }

        return statement;
    }

    /// <summary>
    /// Ports upstream <c>reparseTopLevelAwait</c> for statements containing await identifiers.
    /// </summary>
    /// <param name="sourceFile">The original source file.</param>
    /// <returns>A replacement source-file node.</returns>
    internal Node ReparseTopLevelAwait(SourceFile sourceFile)
    {
        if ((_possibleAwaitSpans.Count & 1) != 0)
        {
            throw new InvalidOperationException(
                "possibleAwaitSpans malformed: odd number of indices, not paired into spans.");
        }

        var statements = new List<Node>();
        Diagnostic[] savedParseDiagnostics = _parseDiagnostics.ToArray();
        _parseDiagnostics.Clear();
        int afterAwaitStatement = 0;
        for (int i = 0; i < _possibleAwaitSpans.Count; i += 2)
        {
            int nextAwaitStatement = _possibleAwaitSpans[i];
            Node[] sourceStatements = sourceFile.Statements?.Nodes
                ?? throw new InvalidOperationException("Source-file statements were not parsed.");
            Node prevStatement = sourceStatements[afterAwaitStatement];
            Node nextStatement = sourceStatements[nextAwaitStatement];
            for (int j = afterAwaitStatement; j < nextAwaitStatement; j++)
            {
                statements.Add(sourceStatements[j]);
            }

            AppendDiagnosticsForRange(savedParseDiagnostics, prevStatement.Pos(), nextStatement.Pos());
            ParserState state = Mark();
            ContextFlags |= NodeFlags.AwaitContext;
            Scanner.ResetPos(nextStatement.Pos());
            NextToken();

            afterAwaitStatement = _possibleAwaitSpans[i + 1];
            while (Token != Kind.EndOfFile)
            {
                int startPos = Scanner.TokenFullStart();
                Node statement = ParseStatement();
                statements.Add(statement);
                if (startPos == Scanner.TokenFullStart())
                {
                    NextToken();
                }

                if (afterAwaitStatement < sourceStatements.Length)
                {
                    Node lastAwaitStatement = sourceStatements[afterAwaitStatement - 1];
                    if (statement.End() == lastAwaitStatement.End())
                    {
                        break;
                    }

                    if (statement.End() > lastAwaitStatement.End())
                    {
                        i += 2;
                        afterAwaitStatement = i < _possibleAwaitSpans.Count
                            ? _possibleAwaitSpans[i + 1]
                            : sourceStatements.Length;
                    }
                }
            }

            // Keep diagnostics from the reparse.
            state.ParseDiagnosticsLength = _parseDiagnostics.Count;
            Rewind(state);
        }

        Node[]? originalStatements = sourceFile.Statements?.Nodes;
        if (originalStatements is not null && afterAwaitStatement < originalStatements.Length)
        {
            Node prevStatement = originalStatements[afterAwaitStatement];
            for (int j = afterAwaitStatement; j < originalStatements.Length; j++)
            {
                statements.Add(originalStatements[j]);
            }

            AppendDiagnosticsForRange(savedParseDiagnostics, prevStatement.Pos(), end: null);
        }

        Node result = Factory.NewSourceFile(
            sourceFile.ParseOptions,
            SourceText,
            NewNodeList(sourceFile.Statements!.Loc, statements.ToArray()),
            sourceFile.EndOfFileToken);
        foreach (Node statement in statements)
        {
            statement.Parent = result;
        }

        return result;
    }

    /// <summary>
    /// Ports upstream <c>withJSDoc</c>, attaching eagerly parsed JSDoc for JavaScript and for
    /// TypeScript comments containing @see or inline links.
    /// </summary>
    /// <param name="node">The node receiving JSDoc metadata.</param>
    /// <param name="info">The scanner JSDoc information captured for the node.</param>
    /// <returns>The parsed JSDoc nodes, or <see langword="null"/>.</returns>
    internal Node[]? WithJSDoc(Node node, JSDocScannerInfo info)
    {
        if ((info & JSDocScannerInfo.HasJSDoc) == 0)
        {
            return null;
        }

        if (!IsJavaScript())
        {
            node.Flags |= NodeFlags.HasJSDoc;
            if ((info & JSDocScannerInfo.HasDeprecated) != 0)
            {
                node.Flags |= NodeFlags.PossiblyContainsDeprecatedTag;
            }

            if ((info & JSDocScannerInfo.HasSeeOrLink) == 0)
            {
                return null;
            }
        }

        List<CommentRange> ranges = ParserUtilities.GetJSDocCommentRanges(
            Factory,
            commentRanges: null,
            node,
            SourceText);

        HasDeprecatedTag = false;
        var jsdoc = new List<Node>(ranges.Count);
        int pos = node.Pos();
        foreach (CommentRange comment in ranges)
        {
            Node? parsed = ParseJSDocComment(node, comment.Pos, comment.End, pos);
            if (parsed is not null)
            {
                parsed.Parent = node;
                jsdoc.Add(parsed);
                pos = parsed.End();
            }
        }

        if (jsdoc.Count != 0)
        {
            if ((node.Flags & NodeFlags.HasJSDoc) == 0)
            {
                node.Flags |= NodeFlags.HasJSDoc;
            }

            if (HasDeprecatedTag)
            {
                HasDeprecatedTag = false;
                node.Flags |= NodeFlags.PossiblyContainsDeprecatedTag;
            }

            // Upstream invokes reparseTags here for JavaScript; hosted/unhosted AST reparse
            // remains in the separate JavaScript reparser slice.
            Node[] jsDocs = jsdoc.ToArray();
            _jsdocInfos.Add((node, jsDocs));
            return jsDocs;
        }

        return null;
    }

    private Dictionary<Node, Node[]?>? CreateJSDocCache()
    {
        if (_jsdocInfos.Count == 0)
        {
            return null;
        }

        var result = new Dictionary<Node, Node[]?>(_jsdocInfos.Count);
        foreach ((Node parent, Node[] jsDocs) in _jsdocInfos)
        {
            result[parent] = jsDocs;
        }

        return result;
    }

    private void AppendDiagnosticsForRange(Diagnostic[] diagnostics, int start, int? end)
    {
        int diagnosticStart = -1;
        for (int i = 0; i < diagnostics.Length; i++)
        {
            if (diagnostics[i].Pos() >= start)
            {
                diagnosticStart = i;
                break;
            }
        }

        if (diagnosticStart < 0)
        {
            return;
        }

        int diagnosticEnd = -1;
        if (end is not null)
        {
            for (int i = diagnosticStart; i < diagnostics.Length; i++)
            {
                if (diagnostics[i].Pos() >= end.Value)
                {
                    diagnosticEnd = i - diagnosticStart;
                    break;
                }
            }
        }

        int count = diagnosticEnd >= 0 ? diagnosticEnd : diagnostics.Length - diagnosticStart;
        for (int i = 0; i < count; i++)
        {
            _parseDiagnostics.Add(diagnostics[diagnosticStart + i]);
        }
    }

    private static Diagnostic[]? AttachFileToDiagnostics(List<Diagnostic> diagnostics, SourceFile file)
    {
        if (diagnostics.Count == 0)
        {
            return null;
        }

        Diagnostic[] result = diagnostics.ToArray();
        foreach (Diagnostic diagnostic in result)
        {
            diagnostic.SetFile(file);
            if (diagnostic.RelatedInformation() is { } related)
            {
                foreach (Diagnostic relatedDiagnostic in related)
                {
                    relatedDiagnostic.SetFile(file);
                }
            }
        }

        return result;
    }

    private static Node[]? AppendNodes(Node[]? nodes, List<Node> additional)
    {
        if (additional.Count == 0)
        {
            return nodes;
        }

        Node[]? result = nodes;
        foreach (Node node in additional)
        {
            result = AppendNode(result, node);
        }

        return result;
    }

    private static Node[] AppendNode(Node[]? nodes, Node node)
    {
        if (nodes is null)
        {
            return [node];
        }

        var result = new Node[nodes.Length + 1];
        Array.Copy(nodes, result, nodes.Length);
        result[^1] = node;
        return result;
    }

    private static string[] AppendString(string[]? strings, string value)
    {
        if (strings is null)
        {
            return [value];
        }

        var result = new string[strings.Length + 1];
        Array.Copy(strings, result, strings.Length);
        result[^1] = value;
        return result;
    }

    private static void SetExternalModuleIndicator(
        SourceFile file,
        ExternalModuleIndicatorOptions options)
    {
        file.ExternalModuleIndicator = GetExternalModuleIndicator(file, options);
    }

    private static Node? GetExternalModuleIndicator(
        SourceFile file,
        ExternalModuleIndicatorOptions options)
    {
        if (file.ScriptKind == ScriptKind.JSON)
        {
            return null;
        }

        Node? indicator = IsFileProbablyExternalModule(file);
        if (indicator is not null)
        {
            return indicator;
        }

        if (file.IsDeclarationFile)
        {
            return null;
        }

        if (options.JSX)
        {
            indicator = WalkTreeForJSXTags(file);
            if (indicator is not null)
            {
                return indicator;
            }
        }

        return options.Force ? file.AsNode() : null;
    }

    private static Node? IsFileProbablyExternalModule(SourceFile sourceFile)
    {
        Node[]? statements = sourceFile.Statements?.Nodes;
        if (statements is not null)
        {
            foreach (Node statement in statements)
            {
                if (IsAnExternalModuleIndicatorNode(statement))
                {
                    return statement;
                }
            }
        }

        return GetImportMetaIfNecessary(sourceFile);
    }

    private static bool IsAnExternalModuleIndicatorNode(Node node)
    {
        if (HasExportModifier(node))
        {
            return true;
        }

        return node.Kind switch
        {
            Kind.ImportEqualsDeclaration =>
                node is ImportEqualsDeclaration { ModuleReference: { Kind: Kind.ExternalModuleReference } },
            Kind.ImportDeclaration or Kind.ExportAssignment or Kind.ExportDeclaration => true,
            _ => false,
        };
    }

    private static bool HasExportModifier(Node node)
    {
        if (node is not IModifiersBase { Modifiers.Nodes: { } modifiers })
        {
            return false;
        }

        foreach (Node? modifier in modifiers)
        {
            if (modifier?.Kind == Kind.ExportKeyword)
            {
                return true;
            }
        }

        return false;
    }

    private static bool HasAmbientModifier(Node node)
    {
        if (node is not IModifiersBase { Modifiers.Nodes: { } modifiers })
        {
            return false;
        }

        foreach (Node? modifier in modifiers)
        {
            if (modifier?.Kind == Kind.DeclareKeyword)
            {
                return true;
            }
        }

        return false;
    }

    private static Node? GetImportMetaIfNecessary(SourceFile sourceFile)
    {
        if ((sourceFile.Flags & NodeFlags.PossiblyContainsImportMeta) == 0)
        {
            return null;
        }

        return FindChildNode(sourceFile, static node => IsImportMeta(node));
    }

    private static bool IsImportMeta(Node node)
    {
        if (node is not MetaProperty metaProperty || metaProperty.KeywordToken != Kind.ImportKeyword)
        {
            return false;
        }

        return metaProperty.Name is Identifier identifier && identifier.Text == "meta";
    }

    private static Node? WalkTreeForJSXTags(Node root)
    {
        return FindChildNode(
            root,
            static node => node.Kind is Kind.JsxOpeningElement or Kind.JsxSelfClosingElement or Kind.JsxFragment);
    }

    private static Node? FindChildNode(Node root, Func<Node, bool> check)
    {
        Node? result = null;

        bool Visit(Node node)
        {
            if (check(node))
            {
                result = node;
                return true;
            }

            return node.ForEachChild(Visit);
        }

        Visit(root);
        return result;
    }

    private static void CollectExternalModuleReferences(SourceFile file)
    {
        Node[]? statements = file.Statements?.Nodes;
        if (statements is not null)
        {
            foreach (Node statement in statements)
            {
                CollectModuleReferences(file, statement, inAmbientModule: false);
            }
        }

        if ((file.Flags & NodeFlags.PossiblyContainsDynamicImport) != 0 || IsInJSFile(file))
        {
            CollectDynamicImportOrRequireCalls(file);
        }
    }

    private static void CollectModuleReferences(SourceFile file, Node node, bool inAmbientModule)
    {
        if (node.Kind == Kind.JSImportDeclaration)
        {
            throw new NotSupportedException(
                "Collecting external module references from a reparsed JSDoc JSImportDeclaration " +
                "is not integrated in Parser.Source.");
        }

        if (IsAnyImportOrReExport(node))
        {
            Node? moduleNameExpr = GetExternalModuleName(node);
            if (moduleNameExpr is StringLiteral stringLiteral && stringLiteral.Text.Length != 0)
            {
                string moduleName = stringLiteral.Text;
                file.Imports = AppendNode(file.Imports, moduleNameExpr);
                if (file.UsesUriStyleNodeCoreModules != Tristate.TSTrue && !file.IsDeclarationFile)
                {
                    if (moduleName.StartsWith("node:", StringComparison.Ordinal) &&
                        !ExclusivelyPrefixedNodeCoreModules.Contains(moduleName))
                    {
                        file.UsesUriStyleNodeCoreModules = Tristate.TSTrue;
                    }
                    else if (file.UsesUriStyleNodeCoreModules == Tristate.TSUnknown &&
                        UnprefixedNodeCoreModules.Contains(moduleName))
                    {
                        file.UsesUriStyleNodeCoreModules = Tristate.TSFalse;
                    }
                }
            }

            return;
        }

        if (node is not ModuleDeclaration moduleDeclaration || !IsAmbientModule(node))
        {
            return;
        }

        if (!inAmbientModule &&
            !HasAmbientModifier(node) &&
            !file.IsDeclarationFile)
        {
            return;
        }

        Node? ambientModuleName = moduleDeclaration.Name;
        if (ambientModuleName is null)
        {
            return;
        }

        string nameText = GetTextOfNode(ambientModuleName);
        if (file.ExternalModuleIndicator is not null ||
            (inAmbientModule && !TsPathHelpers.IsExternalModuleNameRelative(nameText)))
        {
            file.ModuleAugmentations = AppendNode(file.ModuleAugmentations, ambientModuleName);
        }
        else if (!inAmbientModule)
        {
            file.AmbientModuleNames = AppendString(file.AmbientModuleNames, nameText);
            if (moduleDeclaration.Body is ModuleBlock { Statements.Nodes: { } bodyStatements })
            {
                foreach (Node statement in bodyStatements)
                {
                    CollectModuleReferences(file, statement, inAmbientModule: true);
                }
            }
        }
    }

    private static bool IsAnyImportOrReExport(Node node)
    {
        return node.Kind is Kind.ImportDeclaration or Kind.ImportEqualsDeclaration or Kind.ExportDeclaration;
    }

    private static Node? GetExternalModuleName(Node node)
    {
        switch (node)
        {
            case ImportDeclaration importDeclaration:
                return importDeclaration.ModuleSpecifier;
            case ExportDeclaration exportDeclaration:
                return exportDeclaration.ModuleSpecifier;
            case ImportEqualsDeclaration importEqualsDeclaration:
                return importEqualsDeclaration.ModuleReference is ExternalModuleReference reference
                    ? reference.Expression
                    : null;
            default:
                throw new InvalidOperationException("Unhandled case in GetExternalModuleName.");
        }
    }

    private static bool IsAmbientModule(Node node)
    {
        if (node is not ModuleDeclaration moduleDeclaration)
        {
            return false;
        }

        return moduleDeclaration.Name?.Kind == Kind.StringLiteral || moduleDeclaration.Keyword == Kind.GlobalKeyword;
    }

    private static string GetTextOfNode(Node? node)
    {
        return node switch
        {
            Identifier identifier => identifier.Text,
            StringLiteral stringLiteral => stringLiteral.Text,
            _ => string.Empty,
        };
    }

    private static bool IsInJSFile(Node node)
    {
        return (node.Flags & NodeFlags.JavaScriptFile) != 0;
    }

    private static void CollectDynamicImportOrRequireCalls(SourceFile file)
    {
        _ = ForEachDynamicImportOrRequireCall(
            file,
            includeTypeSpaceImports: true,
            requireStringLiteralLikeArgument: true,
            (node, moduleSpecifier) =>
            {
                _ = node;
                file.Imports = AppendNode(file.Imports, moduleSpecifier);
                return false;
            });
    }

    /// <summary>
    /// Visits dynamic import and require calls in source-text order, matching upstream
    /// <c>ForEachDynamicImportOrRequireCall</c>, including literal import type nodes.
    /// </summary>
    private static bool ForEachDynamicImportOrRequireCall(
        SourceFile file,
        bool includeTypeSpaceImports,
        bool requireStringLiteralLikeArgument,
        Func<Node, Node, bool> callback)
    {
        bool isJavaScriptFile = IsInJSFile(file);
        byte[] text = ScannerUTF8.Encode(file.Text);
        (int lastIndex, int size) = FindImportOrRequire(text, 0);
        while (lastIndex >= 0)
        {
            Node node = GetNodeAtPosition(
                file,
                lastIndex,
                includeJSDoc: isJavaScriptFile && includeTypeSpaceImports);
            if (isJavaScriptFile && AstHelpers.IsRequireCall(node, requireStringLiteralLikeArgument))
            {
                Node[] arguments = ((CallExpression)node).Arguments!.Nodes!;
                if (callback(node, arguments[0]))
                {
                    return true;
                }
            }
            else if (IsImportCall(node) &&
                ((CallExpression)node).Arguments?.Nodes is { Length: > 0 } importArguments &&
                (!requireStringLiteralLikeArgument || AstHelpers.IsStringLiteralLike(importArguments[0])))
            {
                if (callback(node, importArguments[0]))
                {
                    return true;
                }
            }
            else if (includeTypeSpaceImports && IsLiteralImportTypeNode(node))
            {
                var importType = (ImportTypeNode)node;
                var argument = (LiteralTypeNode)importType.Argument!;
                if (callback(node, argument.Literal!))
                {
                    return true;
                }
            }

            // Skip past the import or require keyword before searching again.
            lastIndex += size;
            (lastIndex, size) = FindImportOrRequire(text, lastIndex);
        }

        return false;
    }

    private static (int Index, int Size) FindImportOrRequire(byte[] text, int start)
    {
        int index = Math.Max(start, 0);
        int length = text.Length;
        while (index < length)
        {
            int next = IndexOfImportOrRequireChar(text, index);
            if (next < 0)
            {
                break;
            }

            index += next;
            ReadOnlySpan<byte> expected = text[index] == (byte)'i' ? "import"u8 : "require"u8;
            int size = expected.Length;
            if (index + size <= length && text.AsSpan(index, size).SequenceEqual(expected))
            {
                return (index, size);
            }

            index++;
        }

        return (-1, 0);
    }

    private static int IndexOfImportOrRequireChar(byte[] text, int start)
    {
        for (int index = start; index < text.Length; index++)
        {
            if (text[index] == (byte)'i' || text[index] == (byte)'r')
            {
                return index - start;
            }
        }

        return -1;
    }

    private static Node GetNodeAtPosition(SourceFile file, int position, bool includeJSDoc)
    {
        Node current = file.AsNode();
        while (true)
        {
            Node? child = null;
            if (includeJSDoc)
            {
                foreach (Node jsdoc in GetJSDocNodes(current, file))
                {
                    if (NodeContainsPosition(jsdoc, position))
                    {
                        child = jsdoc;
                        break;
                    }
                }
            }

            if (child is null)
            {
                _ = current.ForEachChild(node =>
                {
                    if (NodeContainsPosition(node, position))
                    {
                        child = node;
                        return true;
                    }

                    return false;
                });
            }

            if (child is null || AstHelpers.IsMetaProperty(child))
            {
                return current;
            }

            current = child;
        }
    }

    private static Node[] GetJSDocNodes(Node node, SourceFile file)
    {
        if ((node.Flags & NodeFlags.HasJSDoc) == 0)
        {
            return [];
        }

        return file.ResolveJSDoc(node) ?? [];
    }

    private static bool NodeContainsPosition(Node node, int position)
    {
        return node.Kind >= Kind.FirstNode &&
            node.Pos() <= position &&
            (position < node.End() || (position == node.End() && node.Kind == Kind.EndOfFile));
    }

    private static bool IsImportCall(Node node)
    {
        if (node is not CallExpression call || call.Expression is null)
        {
            return false;
        }

        return call.Expression.Kind == Kind.ImportKeyword || IsImportPhaseMetaProperty(call.Expression);
    }

    private static bool IsLiteralImportTypeNode(Node node)
    {
        return AstHelpers.IsImportTypeNode(node) &&
            ((ImportTypeNode)node).Argument is LiteralTypeNode literalType &&
            literalType.Literal is not null &&
            AstHelpers.IsStringLiteral(literalType.Literal);
    }

    private static Pragma[]? GetCommentPragmas(NodeFactory factory, string sourceText)
    {
        byte[] sourceBytes = ScannerUTF8.Encode(sourceText);
        List<Pragma>? pragmas = null;
        foreach (CommentRange commentRange in ScannerClass.GetLeadingCommentRanges(factory, sourceText, 0))
        {
            byte[] comment = sourceBytes[commentRange.Pos..commentRange.End];
            foreach (Pragma pragma in ExtractPragmas(commentRange, comment))
            {
                pragmas ??= [];
                pragmas.Add(pragma);
            }
        }

        return pragmas?.ToArray();
    }

    private static List<Pragma> ExtractPragmas(CommentRange commentRange, byte[] text)
    {
        if (commentRange.Kind == Kind.SingleLineCommentTrivia)
        {
            int pos = 2;
            bool tripleSlash = Match(text, pos, "/"u8);
            if (tripleSlash)
            {
                pos++;
            }

            pos = SkipBlanks(text, pos);
            if (tripleSlash && Match(text, pos, "<"u8))
            {
                string tagName = ExtractName(text, pos + 1);
                if (tagName != "reference")
                {
                    return [];
                }

                pos += 10;
                var args = new Dictionary<string, PragmaArgument>(StringComparer.Ordinal);
                while (true)
                {
                    pos = SkipBlanks(text, pos);
                    if (Match(text, pos, "/>"u8))
                    {
                        break;
                    }

                    string argName = ExtractName(text, pos);
                    if (argName.Length == 0)
                    {
                        break;
                    }

                    pos = SkipBlanks(text, pos + argName.Length);
                    if (!Match(text, pos, "="u8))
                    {
                        break;
                    }

                    pos = SkipBlanks(text, pos + 1);
                    if (!ExtractQuotedString(text, pos, out string value, out int valueStart, out int valueEnd, out int closingQuotePos))
                    {
                        break;
                    }

                    args[argName] = new PragmaArgument
                    {
                        Name = argName,
                        Value = value,
                        TextRange = new TextRange(
                            commentRange.Pos + valueStart,
                            commentRange.Pos + valueEnd),
                    };
                    pos = closingQuotePos + 1;
                }

                return
                [
                    new Pragma
                    {
                        CommentRange = commentRange,
                        Name = "reference",
                        Args = args,
                    },
                ];
            }

            if (Match(text, pos, "@"u8))
            {
                pos++;
                string pragmaName = ExtractName(text, pos);
                if (pragmaName is not ("ts-check" or "ts-nocheck"))
                {
                    return [];
                }

                return
                [
                    new Pragma
                    {
                        CommentRange = commentRange,
                        Name = pragmaName,
                    },
                ];
            }

            return [];
        }

        if (commentRange.Kind == Kind.MultiLineCommentTrivia)
        {
            byte[] pragmaText = TrimSuffix(text, "*/"u8);
            int pos = 2;
            var pragmas = new List<Pragma>();
            while (true)
            {
                pos = SkipTo(pragmaText, pos, (byte)'@');
                if (pos < 0)
                {
                    break;
                }

                int namePos = pos + 1;
                int nameEnd = SkipNonBlanks(pragmaText, namePos);
                if (nameEnd == namePos)
                {
                    pos++;
                    continue;
                }

                int lineEnd = LineEndPos(pragmaText, pos);
                string pragmaName = DecodeAsciiLower(pragmaText, namePos, nameEnd);
                if (pragmaName is "jsx" or "jsxfrag" or "jsximportsource" or "jsxruntime")
                {
                    int start = SkipBlanks(pragmaText, nameEnd);
                    int argEnd = SkipNonBlanks(pragmaText, start);
                    if (argEnd != start)
                    {
                        var args = new Dictionary<string, PragmaArgument>(1, StringComparer.Ordinal)
                        {
                            ["factory"] = new PragmaArgument
                            {
                                Name = "factory",
                                Value = ScannerUTF8.Decode(pragmaText.AsSpan(start, argEnd - start)),
                                TextRange = new TextRange(
                                    commentRange.Pos + start,
                                    commentRange.Pos + argEnd),
                            },
                        };
                        pragmas.Add(new Pragma
                        {
                            CommentRange = commentRange,
                            Name = pragmaName,
                            Args = args,
                        });
                    }
                }

                pos = lineEnd;
            }

            return pragmas;
        }

        return [];
    }

    private void ProcessPragmasIntoFields(SourceFile context)
    {
        context.CheckJsDirective = null;
        context.ReferencedFiles = null;
        context.TypeReferenceDirectives = null;
        context.LibReferenceDirectives = null;
        if (context.Pragmas is null)
        {
            return;
        }

        foreach (Pragma pragma in context.Pragmas)
        {
            switch (pragma.Name)
            {
                case "reference":
                    Dictionary<string, PragmaArgument> args = pragma.Args
                        ?? new Dictionary<string, PragmaArgument>(StringComparer.Ordinal);
                    bool typesOk = args.TryGetValue("types", out PragmaArgument types);
                    bool libOk = args.TryGetValue("lib", out PragmaArgument lib);
                    bool pathOk = args.TryGetValue("path", out PragmaArgument path);
                    bool resolutionModeOk = args.TryGetValue("resolution-mode", out PragmaArgument resolutionMode);
                    bool preserveOk = args.TryGetValue("preserve", out PragmaArgument preserve);
                    bool noDefaultLibOk = args.TryGetValue("no-default-lib", out PragmaArgument noDefaultLib);
                    if (noDefaultLibOk && noDefaultLib.Value == "true")
                    {
                        // Ignored.
                    }
                    else if (typesOk)
                    {
                        ModuleKind parsed = ModuleKind.None;
                        if (resolutionModeOk)
                        {
                            parsed = ParseResolutionMode(
                                resolutionMode.Value,
                                resolutionMode.TextRange.Pos,
                                resolutionMode.TextRange.End);
                        }

                        context.TypeReferenceDirectives = AppendReference(
                            context.TypeReferenceDirectives,
                            new FileReference
                            {
                                TextRange = types.TextRange,
                                FileName = types.Value,
                                ResolutionMode = parsed,
                                Preserve = preserveOk && preserve.Value == "true",
                            });
                    }
                    else if (libOk)
                    {
                        context.LibReferenceDirectives = AppendReference(
                            context.LibReferenceDirectives,
                            new FileReference
                            {
                                TextRange = lib.TextRange,
                                FileName = lib.Value,
                                Preserve = preserveOk && preserve.Value == "true",
                            });
                    }
                    else if (pathOk)
                    {
                        context.ReferencedFiles = AppendReference(
                            context.ReferencedFiles,
                            new FileReference
                            {
                                TextRange = path.TextRange,
                                FileName = path.Value,
                                Preserve = preserveOk && preserve.Value == "true",
                            });
                    }
                    else
                    {
                        ReportParseErrorAtRange(pragma.TextRange, DiagnosticMessages.InvalidReferenceDirectiveSyntax);
                    }

                    break;
                case "ts-check":
                case "ts-nocheck":
                    if (context.CheckJsDirective is null ||
                        pragma.TextRange.Pos > context.CheckJsDirective.Range.Pos)
                    {
                        context.CheckJsDirective = new CheckJsDirective
                        {
                            Enabled = pragma.Name == "ts-check",
                            Range = pragma.CommentRange,
                        };
                    }

                    break;
                case "jsx":
                case "jsxfrag":
                case "jsximportsource":
                case "jsxruntime":
                    break;
                default:
                    throw new InvalidOperationException("Unhandled pragma kind: " + pragma.Name);
            }
        }
    }

    private ModuleKind ParseResolutionMode(string mode, int pos, int end)
    {
        if (mode == "import")
        {
            return ModuleKind.ESNext;
        }

        if (mode == "require")
        {
            return ModuleKind.CommonJS;
        }

        ReportParseErrorAtRange(
            new TextRange(pos, end),
            DiagnosticMessages.XResolutionModeShouldBeEitherRequireOrImport);
        return ModuleKind.None;
    }

    private static FileReference[] AppendReference(FileReference[]? references, FileReference reference)
    {
        if (references is null)
        {
            return [reference];
        }

        var result = new FileReference[references.Length + 1];
        Array.Copy(references, result, references.Length);
        result[^1] = reference;
        return result;
    }

    private static bool Match(byte[] text, int pos, ReadOnlySpan<byte> value)
    {
        return pos >= 0 && pos <= text.Length && text.AsSpan(pos).StartsWith(value);
    }

    private static int SkipBlanks(byte[] text, int pos)
    {
        while (pos < text.Length && text[pos] is (byte)' ' or (byte)'\t')
        {
            pos++;
        }

        return pos;
    }

    private static int SkipNonBlanks(byte[] text, int pos)
    {
        while (pos < text.Length && text[pos] is not ((byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n'))
        {
            pos++;
        }

        return pos;
    }

    private static int SkipTo(byte[] text, int pos, byte value)
    {
        if (pos >= text.Length)
        {
            return -1;
        }

        int index = text.AsSpan(pos).IndexOf(value);
        return index < 0 ? -1 : pos + index;
    }

    private static int LineEndPos(byte[] text, int pos)
    {
        while (pos < text.Length)
        {
            (int ch, int size) = ScannerUTF8.DecodeRune(text.AsSpan(pos));
            if (StringUtilities.IsLineBreak(ch) || size <= 0)
            {
                return pos;
            }

            pos += size;
        }

        return text.Length;
    }

    private static string ExtractName(byte[] text, int pos)
    {
        int start = pos;
        while (pos < text.Length && IsAsciiNameByte(text[pos]))
        {
            pos++;
        }

        return DecodeAsciiLower(text, start, pos);
    }

    private static bool IsAsciiNameByte(byte value)
    {
        return value is >= (byte)'A' and <= (byte)'Z' or >= (byte)'a' and <= (byte)'z' or (byte)'-';
    }

    private static string DecodeAsciiLower(byte[] text, int start, int end)
    {
        if (end == start)
        {
            return string.Empty;
        }

        var builder = new StringBuilder(end - start);
        for (int i = start; i < end; i++)
        {
            byte value = text[i];
            builder.Append((char)(value is >= (byte)'A' and <= (byte)'Z' ? value + ('a' - 'A') : value));
        }

        return builder.ToString();
    }

    private static bool ExtractQuotedString(
        byte[] text,
        int pos,
        out string value,
        out int valueStart,
        out int valueEnd,
        out int closingQuotePos)
    {
        value = string.Empty;
        valueStart = 0;
        valueEnd = 0;
        closingQuotePos = 0;
        if (pos == text.Length)
        {
            return false;
        }

        byte quote = text[pos];
        if (quote is not ((byte)'\'' or (byte)'"'))
        {
            return false;
        }

        pos++;
        valueStart = pos;
        while (pos < text.Length && text[pos] != quote)
        {
            pos++;
        }

        if (pos == text.Length)
        {
            return false;
        }

        valueEnd = pos;
        closingQuotePos = pos;
        value = ScannerUTF8.Decode(text.AsSpan(valueStart, valueEnd - valueStart));
        return true;
    }

    private static byte[] TrimSuffix(byte[] text, ReadOnlySpan<byte> suffix)
    {
        if (text.AsSpan().EndsWith(suffix))
        {
            return text[..^suffix.Length];
        }

        return text;
    }
}
