// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7,
// .reference/TypeScript/tsc/internal/transformers/declarations/transform.go
// (NewDeclarationTransformer, visit, visitSourceFile, transformSourceFile,
// transformAndReplaceLatePaintedStatements, visitDeclarationStatements,
// transformTopLevelDeclaration, transformVariableStatement, and top-level transforms).
// Apache-2.0 modifications: ports the initial single-file declaration-emit slice to C#,
// reusing the shared Transformer visitor, NodeFactory, EmitContext, and printer metadata;
// checker-backed type inference is rejected explicitly instead of fabricating types.

using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.Printer.Emit;
using TypeScriptCS.TsPath;
using BaseTransformer = TypeScriptCS.Transformer.Visitor.Transformer;
using TypeScriptCS.Transformer.Visitor;
using AstTools = TypeScriptCS.Ast.Ast;
using TsPathApi = TypeScriptCS.TsPath.TsPath;
using EmitUtilities = TypeScriptCS.Printer.Emit.EmitUtilities;

namespace TypeScriptCS.Transformer.Declarations;

/// <summary>
/// Transforms a parsed TypeScript source file into a declaration AST using explicit
/// annotations and portable modifier/visibility rules.
/// </summary>
/// <remarks>
/// The slice follows the upstream declaration visitor and printer contract for
/// variable statements, functions, interfaces, type aliases, and their type/member
/// subtrees. Constructs that require a checker node builder are rejected before any
/// fallback type is fabricated.
/// </remarks>
internal sealed partial class DeclarationTransformer : BaseTransformer
{
    private readonly IDeclarationEmitHost _host;
    private readonly CompilerOptions _compilerOptions;
    private readonly IDeclarationEmitResolver _resolver;
    private readonly SymbolTracker _tracker;
    private readonly SymbolTrackerSharedState _state;
    private readonly RootedFilePath _declarationFilePath;
    private readonly NodeVisitor _bindingNameVisitor;
    private readonly Dictionary<Node, Node?> _lateStatementReplacementMap =
        new(ReferenceEqualityComparer.Instance);
    private readonly List<ReferencedFilePair> _rawReferencedFiles = [];
    private readonly List<FileReference> _rawTypeReferenceDirectives = [];
    private readonly List<FileReference> _rawLibReferenceDirectives = [];

    private Node? _enclosingDeclaration;
    private bool _needsDeclare;
    private bool _needsScopeFixMarker;
    private bool _resultHasScopeMarker;
    private bool _resultHasExternalModuleIndicator;
    private bool _suppressNewDiagnosticContexts;

    /// <summary>Initializes a declaration transformer over a shared emit context and resolver.</summary>
    internal DeclarationTransformer(
        IDeclarationEmitHost host,
        IDeclarationEmitResolver resolver,
        CompilerOptions compilerOptions,
        RootedFilePath declarationFilePath)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(resolver);
        ArgumentNullException.ThrowIfNull(compilerOptions);
        if (resolver.EmitContext is null)
        {
            throw new ArgumentException("DeclarationTransformer requires an EmitResolver with an EmitContext.", nameof(resolver));
        }

        if (compilerOptions.IsolatedDeclarations.IsTrue())
        {
            throw new NotSupportedException(
                "isolatedDeclarations diagnostics are outside the initial declaration-emit slice.");
        }

        if (compilerOptions.StripInternal.IsTrue())
        {
            throw new NotSupportedException(
                "stripInternal comment filtering is outside the initial declaration-emit slice.");
        }

        if (compilerOptions.RewriteRelativeImportExtensions.IsTrue())
        {
            throw new NotSupportedException(
                "Declaration module-specifier extension rewriting is outside the initial declaration-emit slice.");
        }

        _host = host;
        _compilerOptions = compilerOptions;
        _resolver = resolver;
        _declarationFilePath = declarationFilePath;
        _state = new SymbolTrackerSharedState
        {
            IsolatedDeclarations = compilerOptions.IsolatedDeclarations.IsTrue(),
            StripInternal = compilerOptions.StripInternal.IsTrue(),
            Resolver = resolver,
        };
        _tracker = new SymbolTracker(host, resolver, _state);
        NewTransformer(Visit, resolver.EmitContext);
        _bindingNameVisitor = resolver.EmitContext.NewNodeVisitor(VisitBindingName);
    }

    private EmitContext Context => base.EmitContext!;

    private NodeFactory Nodes => base.Factory!;

    private NodeVisitor Vis => base.Visitor!;

    /// <summary>Gets diagnostics collected while transforming; the initial slice emits none.</summary>
    internal Diagnostic[] GetDiagnostics() => _state.Diagnostics.ToArray();

    /// <summary>Transforms one source file through the declaration visitor and returns its declaration AST.</summary>
    internal new SourceFile TransformSourceFile(SourceFile file)
    {
        ArgumentNullException.ThrowIfNull(file);
        return base.TransformSourceFile(file);
    }

    /// <summary>Dispatches one declaration-transform node, mirroring upstream <c>visit</c>.</summary>
    internal Node? Visit(Node? node)
    {
        if (node is null)
        {
            return null;
        }

        switch (node.Kind)
        {
            case Kind.SourceFile:
                return VisitSourceFile(node.AsSourceFile());

            case Kind.FunctionDeclaration:
            case Kind.InterfaceDeclaration:
            case Kind.TypeAliasDeclaration:
            case Kind.VariableStatement:
                return VisitDeclarationStatements(node);

            case Kind.ClassDeclaration:
            case Kind.ModuleDeclaration:
            case Kind.ImportEqualsDeclaration:
            case Kind.JSTypeAliasDeclaration:
            case Kind.EnumDeclaration:
            case Kind.ImportDeclaration:
            case Kind.JSImportDeclaration:
            case Kind.ExportDeclaration:
            case Kind.ExportAssignment:
            case Kind.NamespaceExportDeclaration:
                throw UnsupportedDeclaration(node);

            case Kind.BreakStatement:
            case Kind.ContinueStatement:
            case Kind.DebuggerStatement:
            case Kind.DoStatement:
            case Kind.EmptyStatement:
            case Kind.ForInStatement:
            case Kind.ForOfStatement:
            case Kind.ForStatement:
            case Kind.IfStatement:
            case Kind.LabeledStatement:
            case Kind.ReturnStatement:
            case Kind.SwitchStatement:
            case Kind.ThrowStatement:
            case Kind.TryStatement:
            case Kind.WhileStatement:
            case Kind.WithStatement:
            case Kind.NotEmittedStatement:
            case Kind.Block:
            case Kind.MissingDeclaration:
            case Kind.ExpressionStatement:
                return null;

            default:
                return VisitDeclarationSubtree(node);
        }
    }

    private Node VisitSourceFile(SourceFile node)
    {
        if (node.IsDeclarationFile)
        {
            return node.AsNode();
        }

        if (node.IsJS())
        {
            throw new NotSupportedException(
                "JavaScript declaration emit requires checker type inference, which is unavailable in this slice.");
        }

        if (node.CommonJSModuleIndicator is not null)
        {
            throw new NotSupportedException(
                "CommonJS module.exports declaration synthesis is outside the initial declaration-emit slice.");
        }

        _needsDeclare = true;
        _needsScopeFixMarker = false;
        _resultHasScopeMarker = false;
        _enclosingDeclaration = node.AsNode();
        _state.ErrorNameNode = null;
        _resultHasExternalModuleIndicator = false;
        _suppressNewDiagnosticContexts = false;
        _state.LateMarkedStatements.Clear();
        _lateStatementReplacementMap.Clear();
        _rawReferencedFiles.Clear();
        _rawTypeReferenceDirectives.Clear();
        _rawLibReferenceDirectives.Clear();
        _state.CurrentSourceFile = node;
        CollectFileReferences(node);
        _resolver.PrecalculateDeclarationEmitVisibility(Context.MostOriginal(node.AsNode())!.AsSourceFile());
        SourceFile updated = TransformSourceFileCore(node);
        _state.CurrentSourceFile = null;
        return updated.AsNode();
    }

    private void CollectFileReferences(SourceFile sourceFile)
    {
        if (sourceFile.ReferencedFiles is not null)
        {
            foreach (FileReference reference in sourceFile.ReferencedFiles)
            {
                _rawReferencedFiles.Add(new ReferencedFilePair(sourceFile, reference));
            }
        }

        if (sourceFile.TypeReferenceDirectives is not null)
        {
            _rawTypeReferenceDirectives.AddRange(sourceFile.TypeReferenceDirectives);
        }

        if (sourceFile.LibReferenceDirectives is not null)
        {
            _rawLibReferenceDirectives.AddRange(sourceFile.LibReferenceDirectives);
        }
    }

    private SourceFile TransformSourceFileCore(SourceFile node)
    {
        NodeList statements = Vis.VisitNodes(node.Statements) ?? Nodes.NewNodeList([]);
        NodeList combinedStatements = TransformAndReplaceLatePaintedStatements(statements);
        combinedStatements.Loc = statements.Loc;

        if (AstTools.IsExternalOrCommonJSModule(node))
        {
            if (node.IsJS())
            {
                throw new NotSupportedException(
                    "JavaScript CommonJS export serialization is outside the initial declaration-emit slice.");
            }

            if (!_resultHasExternalModuleIndicator || (_needsScopeFixMarker && !_resultHasScopeMarker))
            {
                Node marker = CreateEmptyExports(Nodes);
                Node[] combinedNodes = combinedStatements.Nodes ?? [];
                Node[] newList = new Node[combinedNodes.Length + 1];
                Array.Copy(combinedNodes, newList, combinedNodes.Length);
                newList[^1] = marker;
                NodeList withMarker = Nodes.NewNodeList(newList);
                withMarker.Loc = combinedStatements.Loc;
                combinedStatements = withMarker;
            }
        }

        Node updated = Nodes.UpdateSourceFile(node, combinedStatements, node.EndOfFileToken);
        SourceFile result = updated.AsSourceFile();
        result.LibReferenceDirectives = GetLibReferences();
        result.TypeReferenceDirectives = GetTypeReferences();
        result.IsDeclarationFile = true;
        result.ReferencedFiles = GetReferencedFiles(_declarationFilePath.Directory());
        return result;
    }

    private static Node CreateEmptyExports(NodeFactory factory)
    {
        return factory.NewExportDeclaration(
            null,
            false,
            factory.NewNamedExports(factory.NewNodeList([])),
            null,
            null);
    }

    private NodeList TransformAndReplaceLatePaintedStatements(NodeList statements)
    {
        while (_state.LateMarkedStatements.Count > 0)
        {
            Node next = _state.LateMarkedStatements[0];
            _state.LateMarkedStatements.RemoveAt(0);

            bool saveNeedsDeclare = _needsDeclare;
            _needsDeclare = next.Parent is not null && AstTools.IsSourceFile(next.Parent);
            Node? result = TransformTopLevelDeclaration(next);
            _needsDeclare = saveNeedsDeclare;
            Node original = Context.MostOriginal(next)!;
            _lateStatementReplacementMap[original] = result;
        }

        Node[] inputNodes = statements.Nodes ?? [];
        var results = new List<Node>(inputNodes.Length);
        foreach (Node statement in inputNodes)
        {
            if (!IsLateVisibilityPaintedStatement(statement))
            {
                results.Add(statement);
                continue;
            }

            Node original = Context.MostOriginal(statement)!;
            if (!_lateStatementReplacementMap.TryGetValue(original, out Node? replacement))
            {
                results.Add(statement);
                continue;
            }

            if (replacement is null)
            {
                continue;
            }

            if (replacement is SyntaxList syntaxList)
            {
                if (!_needsScopeFixMarker || !_resultHasExternalModuleIndicator)
                {
                    foreach (Node element in syntaxList.Children ?? [])
                    {
                        UpdateResultFlags(statement, element);
                    }
                }

                if (syntaxList.Children is not null)
                {
                    results.AddRange(syntaxList.Children);
                }
            }
            else
            {
                UpdateResultFlags(statement, replacement);
                results.Add(replacement);
            }
        }

        return Nodes.NewNodeList(results.ToArray());
    }

    private void UpdateResultFlags(Node statement, Node result)
    {
        if (NeedsScopeMarker(result))
        {
            _needsScopeFixMarker = true;
        }

        if (statement.Parent is not null &&
            AstTools.IsSourceFile(statement.Parent) &&
            AstTools.IsExternalModuleIndicator(result))
        {
            _resultHasExternalModuleIndicator = true;
        }
    }

    private FileReference[] GetReferencedFiles(RootedDirectoryPath outputFilePath)
    {
        var results = new List<FileReference>(_rawReferencedFiles.Count);
        foreach (ReferencedFilePair pair in _rawReferencedFiles)
        {
            FileReference reference = pair.Reference;
            if (!reference.Preserve)
            {
                continue;
            }

            SourceFile? file = _host.GetSourceFileFromReference(pair.File, reference);
            if (file is null)
            {
                continue;
            }

            RootedFilePath declarationFileName;
            if (file.IsDeclarationFile)
            {
                declarationFileName = file.FileName;
            }
            else
            {
                DeclarationOutputPaths paths = _host.GetOutputPathsFor(file, true);
                declarationFileName = paths.DeclarationFilePath;
                if (declarationFileName.AsString().Length == 0)
                {
                    declarationFileName = paths.JsFilePath;
                }

                if (declarationFileName.AsString().Length == 0)
                {
                    declarationFileName = file.FileName;
                }
            }

            if (declarationFileName.AsString().Length == 0)
            {
                continue;
            }

            string fileName = TsPathApi.GetRelativePathToDirectoryOrUrl(
                outputFilePath.AsString(),
                declarationFileName.AsString(),
                false,
                _host.CaseSensitivity);
            results.Add(new FileReference
            {
                TextRange = new TextRange(-1, -1),
                FileName = fileName,
                ResolutionMode = reference.ResolutionMode,
                Preserve = reference.Preserve,
            });
        }

        return results.ToArray();
    }

    private FileReference[] GetLibReferences()
    {
        var results = new List<FileReference>(_rawLibReferenceDirectives.Count);
        foreach (FileReference reference in _rawLibReferenceDirectives)
        {
            if (!reference.Preserve)
            {
                continue;
            }

            results.Add(new FileReference
            {
                TextRange = new TextRange(-1, -1),
                FileName = reference.FileName,
                ResolutionMode = reference.ResolutionMode,
                Preserve = reference.Preserve,
            });
        }

        return results.ToArray();
    }

    private FileReference[] GetTypeReferences()
    {
        var results = new List<FileReference>(_rawTypeReferenceDirectives.Count);
        foreach (FileReference reference in _rawTypeReferenceDirectives)
        {
            if (!reference.Preserve)
            {
                continue;
            }

            results.Add(new FileReference
            {
                TextRange = new TextRange(-1, -1),
                FileName = reference.FileName,
                ResolutionMode = reference.ResolutionMode,
                Preserve = reference.Preserve,
            });
        }

        return results.ToArray();
    }

    private Node? VisitDeclarationStatements(Node input)
    {
        if (ShouldStripInternal(input))
        {
            return null;
        }

        switch (input.Kind)
        {
            case Kind.ExportDeclaration:
            case Kind.ExportAssignment:
                throw UnsupportedDeclaration(input);
            default:
                Node original = Context.MostOriginal(input)!;
                if (!_lateStatementReplacementMap.TryGetValue(original, out Node? existing) || existing is null)
                {
                    _lateStatementReplacementMap[original] = TransformTopLevelDeclaration(input);
                }

                return input;
        }
    }

    private Node? TransformTopLevelDeclaration(Node input)
    {
        if (_state.LateMarkedStatements.Count > 0)
        {
            _state.LateMarkedStatements.RemoveAll(node => ReferenceEquals(node, input));
        }

        if (ShouldStripInternal(input))
        {
            return null;
        }

        if (input.Kind is Kind.ImportEqualsDeclaration or Kind.ImportDeclaration or Kind.JSImportDeclaration)
        {
            throw UnsupportedDeclaration(input);
        }

        if (AstTools.IsDeclaration(input) && IsDeclarationAndNotVisible(Context, _resolver, input))
        {
            return null;
        }

        if (IsFunctionLike(input) && _resolver.IsImplementationOfOverload(input))
        {
            return null;
        }

        Node? previousEnclosingDeclaration = _enclosingDeclaration;
        if (IsEnclosingDeclaration(input))
        {
            _enclosingDeclaration = input;
        }

        Node? oldName = _state.ErrorNameNode;
        bool saveNeedsDeclare = _needsDeclare;

        Node? result;
        switch (input.Kind)
        {
            case Kind.TypeAliasDeclaration:
            case Kind.JSTypeAliasDeclaration:
                result = TransformTypeAliasDeclaration(NodeCasts.AsTypeAliasDeclaration(input));
                break;
            case Kind.InterfaceDeclaration:
                result = TransformInterfaceDeclaration(NodeCasts.AsInterfaceDeclaration(input));
                break;
            case Kind.FunctionDeclaration:
                result = TransformFunctionDeclaration(NodeCasts.AsFunctionDeclaration(input));
                break;
            case Kind.VariableStatement:
                result = TransformVariableStatement(NodeCasts.AsVariableStatement(input));
                break;
            case Kind.ModuleDeclaration:
            case Kind.ClassDeclaration:
            case Kind.EnumDeclaration:
                throw UnsupportedDeclaration(input);
            default:
                throw new InvalidOperationException(
                    "Unhandled top-level node in declaration emit: " + input.KindString());
        }

        _enclosingDeclaration = previousEnclosingDeclaration;
        _state.ErrorNameNode = oldName;
        _needsDeclare = saveNeedsDeclare;
        return result;
    }

    private Node? TransformTypeAliasDeclaration(TypeAliasDeclaration input)
    {
        _needsDeclare = false;
        Node? typeNode = Vis.Visit!(input.Type);
        if (typeNode is null)
        {
            typeNode = Nodes.NewKeywordTypeNode(Kind.AnyKeyword);
        }

        return Nodes.UpdateTypeAliasDeclaration(
            input,
            EnsureModifiers(input.AsNode()),
            input.Name,
            Vis.VisitNodes(input.TypeParameters),
            typeNode);
    }

    private Node TransformInterfaceDeclaration(InterfaceDeclaration input)
    {
        return Nodes.UpdateInterfaceDeclaration(
            input,
            EnsureModifiers(input.AsNode()),
            input.Name,
            Vis.VisitNodes(input.TypeParameters),
            Vis.VisitNodes(input.HeritageClauses),
            Vis.VisitNodes(input.Members));
    }

    private Node TransformFunctionDeclaration(FunctionDeclaration input)
    {
        if (_resolver.IsExpandoFunctionDeclaration(input.AsNode()) && _state.IsolatedDeclarations)
        {
            throw new NotSupportedException(
                "Expando-function diagnostics require checker properties and isolated declarations.");
        }

        return Nodes.UpdateFunctionDeclaration(
            input,
            EnsureModifiers(input.AsNode()),
            null,
            input.Name,
            EnsureTypeParams(input.AsNode(), input.TypeParameters),
            UpdateParamList(input.AsNode(), input.Parameters!),
            EnsureType(input.AsNode(), false),
            null,
            null);
    }

    private Node? TransformVariableStatement(VariableStatement input)
    {
        if (input.DeclarationList is not VariableDeclarationList declarationList)
        {
            throw new InvalidOperationException("Variable statement has no declaration list.");
        }

        Node[] inputNodes = declarationList.Declarations?.Nodes ?? [];
        bool visible = false;
        foreach (Node declaration in inputNodes)
        {
            visible = GetBindingNameVisible(_resolver, declaration);
            if (visible)
                break;
        }

        if (!visible)
        {
            return null;
        }

        if (_state.CurrentSourceFile?.CommonJSModuleIndicator is not null)
        {
            throw new NotSupportedException(
                "CommonJS require declaration rewriting is outside the initial declaration-emit slice.");
        }

        (Node[]? visitedNodes, _) = Vis.VisitSlice(inputNodes);
        if (visitedNodes is null || visitedNodes.Length == 0)
        {
            return null;
        }

        NodeList nodeList = Nodes.NewNodeList(visitedNodes);
        ModifierList? modifiers = EnsureModifiers(input.AsNode());
        Node declarationListNode;
        if (EmitUtilities.IsVarUsing(input.DeclarationList) || EmitUtilities.IsVarAwaitUsing(input.DeclarationList))
        {
            declarationListNode = Nodes.NewVariableDeclarationList(nodeList, NodeFlags.Const);
            Context.SetOriginal(declarationListNode, input.DeclarationList);
            Context.SetCommentRange(declarationListNode, input.DeclarationList.Loc);
            declarationListNode.Loc = input.DeclarationList.Loc;
        }
        else
        {
            declarationListNode = Nodes.UpdateVariableDeclarationList(
                declarationList,
                nodeList,
                declarationList.Flags);
        }

        return Nodes.UpdateVariableStatement(input, modifiers, declarationListNode);
    }

    private readonly record struct ReferencedFilePair(SourceFile File, FileReference Reference);
}
