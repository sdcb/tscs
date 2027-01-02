// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/ls/symbols.go (ProvideDocumentSymbols, getDocumentSymbolsForChildren,
// isPrototypeExpando, and mergeExpandos).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated hierarchical document-symbol traversal,
// naming, range selection, JavaScript assignment-expando declarations,
// namespace/expando merging, and flat fallback to C#.

using System.Text;
using TypeScriptCS.Ast;
using TypeScriptCS.Binder;
using TypeScriptCS.Core;
using TypeScriptCS.Lsp.Documents;
using TypeScriptCS.Lsp.Protocol;
using TypeScriptCS.Lsp.Syntax;
using TypeScriptCS.Printer.Writer;
using TypeScriptCS.TsPath;
using AstTools = TypeScriptCS.Ast.Ast;
using BinderTools = TypeScriptCS.Binder.Binder;
using Range = TypeScriptCS.Lsp.Protocol.Range;
using ScannerClass = TypeScriptCS.Scanner.Scanner;
using SpanFeature = TypeScriptCS.SpanMap.Feature;
using SpanFidelity = TypeScriptCS.SpanMap.Fidelity;
using StringUtilities = TypeScriptCS.StringUtil.StringUtil;

namespace TypeScriptCS.Lsp.Navigation;

/// <summary>Builds real hierarchical and flat navigation symbols from versioned document snapshots.</summary>
internal sealed class DocumentSymbolService
{
    private const int MaxLength = 150;
    private readonly DocumentSnapshotStore _documents;
    private readonly SyntacticDiagnosticService _syntax;

    /// <summary>Initializes a navigation service over the supplied document store.</summary>
    internal DocumentSymbolService(DocumentSnapshotStore documents)
    {
        _documents = documents;
        _syntax = new SyntacticDiagnosticService(documents);
    }

    /// <summary>Provides symbols for a URI from the current snapshot.</summary>
    internal DocumentSymbolResponse ProvideDocumentSymbols(
        DocumentUri uri,
        bool hierarchicalDocumentSymbolSupport = true,
        CancellationToken cancellationToken = default)
    {
        return ProvideDocumentSymbols(_documents.Current, uri, hierarchicalDocumentSymbolSupport, cancellationToken);
    }

    /// <summary>
    /// Provides symbols for a URI from an explicit immutable snapshot. Cancellation stops traversal
    /// at the next child visit, matching the Go context checks in symbols.go.
    /// </summary>
    internal DocumentSymbolResponse ProvideDocumentSymbols(
        DocumentSnapshot snapshot,
        DocumentUri uri,
        bool hierarchicalDocumentSymbolSupport = true,
        CancellationToken cancellationToken = default)
    {
        // Reuse the syntax slice's content-keyed parser cache rather than maintaining a second parser/cache.
        _syntax.GetSyntacticDiagnostics(snapshot, uri, out SourceFile file);
        SourceFile[] supplemental = file.SupplementalSourceFiles() ?? [];
        var projections = new SourceFile[1 + supplemental.Length];
        projections[0] = file;
        supplemental.CopyTo(projections, 1);

        var symbols = new List<DocumentSymbol>();
        var seen = new HashSet<DocumentSymbolKey>();
        foreach (SourceFile projection in projections)
        {
            LSPLineMap projectionLineMap =
                snapshot.LSPLineMap(projection.FileName)
                ?? LSPLineMap.ComputeLSPLineStarts(projection.Text);
            Converters converters = Converters.NewConverters(
                snapshot.PositionEncoding,
                requestedFileName => requestedFileName == projection.FileName
                    ? projectionLineMap
                    : snapshot.LSPLineMap(requestedFileName) ?? projectionLineMap);
            foreach (DocumentSymbol symbol in GetDocumentSymbolsForChildren(projection, projection, converters, cancellationToken))
            {
                if (seen.Add(new DocumentSymbolKey(symbol.Name, symbol.Kind, symbol.Range)))
                {
                    symbols.Add(symbol);
                }
            }
        }

        if (hierarchicalDocumentSymbolSupport)
        {
            return new DocumentSymbolResponse
            {
                DocumentSymbols = symbols.Count == 0 ? null : symbols.ToArray(),
            };
        }

        var flattened = new List<SymbolInformation>();
        FlattenDocumentSymbols(symbols, containerName: null, uri, flattened);
        return new DocumentSymbolResponse { SymbolInformations = flattened.ToArray() };
    }

    /// <summary>Returns hierarchical symbols for the children of a node.</summary>
    internal static DocumentSymbol[] GetDocumentSymbolsForChildren(
        Node node,
        SourceFile file,
        Converters converters,
        CancellationToken cancellationToken = default)
    {
        var builder = new DocumentSymbolBuilder(file, converters, cancellationToken);
        node.ForEachChild(builder.Visit);
        return MergeExpandos(builder.Symbols);
    }

    /// <summary>Flattens hierarchical document symbols into SymbolInformation entries in traversal order.</summary>
    internal static SymbolInformation[] FlattenDocumentSymbols(
        IReadOnlyList<DocumentSymbol> symbols,
        DocumentUri documentUri)
    {
        var result = new List<SymbolInformation>();
        FlattenDocumentSymbols(symbols, containerName: null, documentUri, result);
        return result.ToArray();
    }

    /// <summary>Merges same-name namespaces and property expandos while preserving order.</summary>
    internal static DocumentSymbol[] MergeExpandos(List<DocumentSymbol>? symbols)
    {
        if (symbols is null || symbols.Count == 0)
        {
            return [];
        }

        var expandoTargets = new Dictionary<string, List<int>>(StringComparer.Ordinal);
        var namespaceTargets = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int i = 0; i < symbols.Count; i++)
        {
            DocumentSymbol symbol = symbols[i];
            if (IsAnonymousName(symbol.Name))
            {
                continue;
            }

            if (symbol.Kind is SymbolKind.Class or SymbolKind.Function or SymbolKind.Variable)
            {
                if (!expandoTargets.TryGetValue(symbol.Name, out List<int>? indices))
                {
                    indices = [];
                    expandoTargets.Add(symbol.Name, indices);
                }

                indices.Add(i);
            }

            if (symbol.Kind == SymbolKind.Namespace && !namespaceTargets.ContainsKey(symbol.Name))
            {
                namespaceTargets.Add(symbol.Name, i);
            }
        }

        for (int i = 0; i < symbols.Count; i++)
        {
            DocumentSymbol symbol = symbols[i];
            if (symbol.Children is not null)
            {
                symbol.Children = MergeExpandos([.. symbol.Children]);
            }

            if (IsAnonymousName(symbol.Name))
            {
                continue;
            }

            if (symbol.Kind == SymbolKind.Property
                && expandoTargets.TryGetValue(symbol.Name, out List<int>? targetIndices))
            {
                for (int targetIndex = targetIndices.Count - 1; targetIndex >= 0; targetIndex--)
                {
                    MergeChildren(symbols[targetIndices[targetIndex]], symbol);
                    symbols[i] = null!;
                }
            }

            if (symbol.Kind == SymbolKind.Namespace
                && namespaceTargets.TryGetValue(symbol.Name, out int namespaceTarget)
                && namespaceTarget != i)
            {
                MergeChildren(symbols[namespaceTarget], symbol);
                symbols[i] = null!;
            }
        }

        var result = new List<DocumentSymbol>(symbols.Count);
        foreach (DocumentSymbol? symbol in symbols)
        {
            if (symbol is not null)
            {
                result.Add(symbol);
            }
        }

        return result.ToArray();
    }

    /// <summary>Returns the LSP symbol kind corresponding to an AST node.</summary>
    internal static SymbolKind GetSymbolKindFromNode(Node node)
    {
        return node.Kind switch
        {
            Kind.SourceFile => AstTools.IsExternalModule(node.AsSourceFile()) ? SymbolKind.Module : SymbolKind.File,
            Kind.ModuleDeclaration => SymbolKind.Namespace,
            Kind.ClassDeclaration or Kind.ClassExpression => SymbolKind.Class,
            Kind.InterfaceDeclaration => SymbolKind.Interface,
            Kind.TypeAliasDeclaration or Kind.JSDocTypedefTag or Kind.JSDocCallbackTag => SymbolKind.Class,
            Kind.EnumDeclaration => SymbolKind.Enum,
            Kind.VariableDeclaration => SymbolKind.Variable,
            Kind.ArrowFunction or Kind.FunctionDeclaration or Kind.FunctionExpression => SymbolKind.Function,
            Kind.GetAccessor or Kind.SetAccessor => SymbolKind.Property,
            Kind.MethodDeclaration or Kind.MethodSignature => SymbolKind.Method,
            Kind.PropertyDeclaration or Kind.PropertySignature or Kind.PropertyAssignment
                or Kind.ShorthandPropertyAssignment or Kind.SpreadAssignment or Kind.IndexSignature => SymbolKind.Property,
            Kind.BinaryExpression or Kind.CallExpression => AstTools.GetAssignmentDeclarationKind(node) is
                JSDeclarationKind.ThisProperty or JSDeclarationKind.Property or JSDeclarationKind.ObjectDefinePropertyValue
                    ? SymbolKind.Property
                    : SymbolKind.Variable,
            Kind.CallSignature => SymbolKind.Method,
            Kind.ConstructSignature => SymbolKind.Constructor,
            Kind.Constructor or Kind.ClassStaticBlockDeclaration => SymbolKind.Constructor,
            Kind.TypeParameter => SymbolKind.TypeParameter,
            Kind.EnumMember => SymbolKind.EnumMember,
            Kind.Parameter => AstTools.HasSyntacticModifier(node, ModifierFlags.ParameterPropertyModifier)
                ? SymbolKind.Property
                : SymbolKind.Variable,
            Kind.StringLiteral or Kind.NoSubstitutionTemplateLiteral or Kind.NumericLiteral => SymbolKind.Property,
            _ => SymbolKind.Variable,
        };
    }

    private static void FlattenDocumentSymbols(
        IReadOnlyList<DocumentSymbol> symbols,
        string? containerName,
        DocumentUri documentUri,
        List<SymbolInformation> result)
    {
        foreach (DocumentSymbol symbol in symbols)
        {
            result.Add(new SymbolInformation
            {
                Name = symbol.Name,
                Kind = symbol.Kind,
                Location = new Location { Uri = documentUri, Range = symbol.Range },
                ContainerName = containerName,
                Tags = symbol.Tags,
                Deprecated = symbol.Deprecated,
            });
            if (symbol.Children is { Length: > 0 } children)
            {
                FlattenDocumentSymbols(children, symbol.Name, documentUri, result);
            }
        }
    }

    private static void MergeChildren(DocumentSymbol target, DocumentSymbol source)
    {
        if (source.Children is null)
        {
            return;
        }

        if (target.Children is null)
        {
            target.Children = source.Children;
            return;
        }

        var merged = new List<DocumentSymbol>(target.Children.Length + source.Children.Length);
        merged.AddRange(target.Children);
        merged.AddRange(source.Children);
        DocumentSymbol[] result = MergeExpandos(merged);
        Array.Sort(result, static (left, right) => ProtocolUtil.CompareRanges(left.Range, right.Range));
        target.Children = result;
    }

    internal static bool IsAnonymousName(string name)
    {
        return name is "<function>" or "<class>" or "export=" or "default" or "constructor" or "()" or "new()" or "[]"
            || name.EndsWith(") callback", StringComparison.Ordinal);
    }

    internal static string GetTextOfName(Node node)
    {
        switch (node.Kind)
        {
            case Kind.Identifier:
            case Kind.PrivateIdentifier:
            case Kind.NumericLiteral:
                return NodeAccessors.Text(node);
            case Kind.StringLiteral:
                return "\"" + EscapeUtilities.EscapeString(NodeAccessors.Text(node), QuoteChar.DoubleQuote) + "\"";
            case Kind.NoSubstitutionTemplateLiteral:
                return "`" + EscapeUtilities.EscapeString(NodeAccessors.Text(node), QuoteChar.Backtick) + "`";
            case Kind.ComputedPropertyName:
                Node? expression = NodeAccessors.Expression(node);
                if (expression is not null && AstTools.IsStringOrNumericLiteralLike(expression))
                {
                    return GetTextOfName(expression);
                }

                break;
        }

        return GetTextOfNode(node);
    }

    internal static string GetUnnamedNodeLabel(Node node)
    {
        Node? parent = node.Parent;
        while (parent is not null && parent.Kind == Kind.ParenthesizedExpression)
        {
            parent = parent.Parent;
        }

        if (parent is not null && AstTools.IsExportAssignment(parent))
        {
            return ((ExportAssignment)parent).IsExportEquals ? "export=" : "default";
        }

        switch (node.Kind)
        {
            case Kind.FunctionDeclaration:
            case Kind.FunctionExpression:
            case Kind.ArrowFunction:
                if ((node.ModifierFlags() & ModifierFlags.Default) != 0)
                {
                    return "default";
                }

                if (node.Parent is not null && AstTools.IsCallExpression(node.Parent))
                {
                    Node? callExpression = node.Parent;
                    string name = GetCallExpressionName(NodeAccessors.Expression(callExpression));
                    if (name.Length != 0)
                    {
                        name = CleanCallbackText(name);
                        if (Encoding.UTF8.GetByteCount(name) > MaxLength)
                        {
                            return name + " callback";
                        }

                        string args = CleanCallbackText(GetCallExpressionLiteralArgs(callExpression));
                        return name + "(" + args + ") callback";
                    }
                }

                return "<function>";
            case Kind.ClassDeclaration:
            case Kind.ClassExpression:
                return (node.ModifierFlags() & ModifierFlags.Default) != 0 ? "default" : "<class>";
            case Kind.Constructor:
                return "constructor";
            case Kind.CallSignature:
                return "()";
            case Kind.ConstructSignature:
                return "new()";
            case Kind.IndexSignature:
                return "[]";
            default:
                return string.Empty;
        }
    }

    private static string GetCallExpressionName(Node? node)
    {
        if (node is null)
        {
            return string.Empty;
        }

        switch (node.Kind)
        {
            case Kind.Identifier:
            case Kind.PrivateIdentifier:
                return NodeAccessors.Text(node);
            case Kind.PropertyAccessExpression:
                var access = (PropertyAccessExpression)node;
                string left = GetCallExpressionName(access.Expression);
                string right = GetCallExpressionName(access.Name);
                return left.Length != 0 ? left + "." + right : right;
            default:
                return string.Empty;
        }
    }

    private static string GetCallExpressionLiteralArgs(Node callExpression)
    {
        Node[]? arguments = NodeAccessors.Arguments(callExpression);
        if (arguments is null)
        {
            return string.Empty;
        }

        var parts = new List<string>();
        foreach (Node argument in arguments)
        {
            if (AstTools.IsStringLiteralLike(argument) || argument.Kind == Kind.TemplateExpression)
            {
                parts.Add(GetTextOfNode(argument));
            }
        }

        return string.Join(", ", parts);
    }

    private static string CleanCallbackText(string text)
    {
        string truncated = StringUtilities.TruncateByRunes(text, MaxLength);
        if (Encoding.UTF8.GetByteCount(truncated) < Encoding.UTF8.GetByteCount(text))
        {
            truncated += "...";
        }

        var builder = new StringBuilder(truncated.Length);
        foreach (char ch in truncated)
        {
            if (!StringUtilities.IsLineBreak(ch))
            {
                builder.Append(ch);
            }
        }

        return builder.ToString();
    }

    private static Node GetInteriorModule(Node node)
    {
        while (NodeAccessors.Body(node) is Node body && AstTools.IsModuleDeclaration(body))
        {
            node = body;
        }

        return node;
    }

    private static string GetModuleName(Node node)
    {
        string result = NodeAccessors.Text(NodeAccessors.Name(node)!);
        while (NodeAccessors.Body(node) is Node body && AstTools.IsModuleDeclaration(body))
        {
            node = body;
            result += "." + NodeAccessors.Text(NodeAccessors.Name(node)!);
        }

        return result;
    }

    internal static string GetTextOfNode(Node node)
    {
        SourceFile file = AstTools.GetSourceFileOfNode(node)
            ?? throw new InvalidOperationException("Navigation node has no source file.");
        return BinderTools.GetSourceTextOfNodeFromSourceFile(file, node, includeTrivia: false);
    }

    private readonly record struct DocumentSymbolKey(string Name, SymbolKind Kind, Range Range);

    private sealed class DocumentSymbolBuilder
    {
        private readonly SourceFile _file;
        private readonly Converters _converters;
        private readonly CancellationToken _cancellationToken;
        private HashSet<string> _expandoTargets = new(StringComparer.Ordinal);
        private List<DocumentSymbol> _symbols = [];

        internal DocumentSymbolBuilder(SourceFile file, Converters converters, CancellationToken cancellationToken)
        {
            _file = file;
            _converters = converters;
            _cancellationToken = cancellationToken;
        }

        internal List<DocumentSymbol> Symbols => _symbols;

        internal bool Visit(Node node)
        {
            if (_cancellationToken.IsCancellationRequested)
            {
                return true;
            }

            // Explicitly unsupported: JSDoc @typedef/@callback symbols.
            if (node.Parent is { Kind: Kind.SourceFile }
                && node.Kind is Kind.ImportDeclaration or Kind.ImportEqualsDeclaration)
            {
                return false;
            }

            switch (node.Kind)
            {
                case Kind.ClassDeclaration:
                case Kind.ClassExpression:
                case Kind.InterfaceDeclaration:
                case Kind.EnumDeclaration:
                    if (AstTools.IsClassLike(node) && AstTools.GetDeclarationName(node).Length != 0)
                    {
                        _expandoTargets.Add(AstTools.GetDeclarationName(node));
                    }

                    AddSymbolForNode(node, name: null, GetSymbolsForChildren(node));
                    break;
                case Kind.ModuleDeclaration:
                    AddSymbolForNode(node, name: null, GetSymbolsForChildren(GetInteriorModule(node)));
                    break;
                case Kind.Constructor:
                    AddSymbolForNode(node, name: null, GetSymbolsForChildren(NodeAccessors.Body(node)));
                    if (NodeAccessors.Parameters(node) is { } parameters)
                    {
                        foreach (Node parameter in parameters)
                        {
                            if (BinderTools.IsParameterPropertyDeclaration(parameter, node))
                            {
                                AddSymbolForNode(parameter, name: null, children: null);
                            }
                        }
                    }

                    break;
                case Kind.FunctionDeclaration:
                case Kind.FunctionExpression:
                case Kind.ArrowFunction:
                case Kind.MethodDeclaration:
                case Kind.GetAccessor:
                case Kind.SetAccessor:
                    string declarationName = AstTools.GetDeclarationName(node);
                    if (declarationName.Length != 0)
                    {
                        _expandoTargets.Add(declarationName);
                    }

                    AddSymbolForNode(node, name: null, GetSymbolsForChildren(NodeAccessors.Body(node)));
                    break;
                case Kind.VariableDeclaration:
                case Kind.BindingElement:
                case Kind.PropertyAssignment:
                case Kind.PropertyDeclaration:
                    Node? nodeName = NodeAccessors.Name(node);
                    if (nodeName is not null)
                    {
                        if (BinderTools.IsBindingPattern(nodeName))
                        {
                            Visit(nodeName);
                        }
                        else
                        {
                            AddSymbolForNode(node, name: null, GetSymbolsForChildren(NodeAccessors.Initializer(node)));
                        }
                    }

                    break;
                case Kind.SpreadAssignment:
                    AddSymbolForNode(node, NodeAccessors.Expression(node), children: null);
                    break;
                case Kind.MethodSignature:
                case Kind.PropertySignature:
                case Kind.CallSignature:
                case Kind.ConstructSignature:
                case Kind.IndexSignature:
                case Kind.EnumMember:
                case Kind.ShorthandPropertyAssignment:
                case Kind.TypeAliasDeclaration:
                case Kind.ImportEqualsDeclaration:
                case Kind.ExportSpecifier:
                    AddSymbolForNode(node, name: null, children: null);
                    break;
                case Kind.ImportClause:
                    var importClause = (ImportClause)node;
                    if (importClause.Name is not null)
                    {
                        AddSymbolForNode(importClause.Name, importClause.Name, children: null);
                    }

                    if (importClause.NamedBindings is { } namedBindings)
                    {
                        if (namedBindings.Kind == Kind.NamespaceImport)
                        {
                            AddSymbolForNode(namedBindings, name: null, children: null);
                        }
                        else if (namedBindings.Kind == Kind.NamedImports)
                        {
                            Node[]? elements = ((NamedImports)namedBindings).Elements?.Nodes;
                            if (elements is not null)
                            {
                                foreach (Node element in elements)
                                {
                                    AddSymbolForNode(element, name: null, children: null);
                                }
                            }
                        }
                    }

                    break;
                case Kind.BinaryExpression:
                case Kind.CallExpression:
                    HandleAssignmentExpression(node);
                    break;
                case Kind.ExportAssignment:
                    var exportAssignment = (ExportAssignment)node;
                    if (exportAssignment.IsExportEquals)
                    {
                        AddSymbolForNode(node, name: null, GetSymbolsForNode(exportAssignment.Expression));
                    }
                    else
                    {
                        node.ForEachChild(Visit);
                    }

                    break;
                default:
                    node.ForEachChild(Visit);
                    break;
            }

            return false;
        }

        private void HandleAssignmentExpression(Node node)
        {
            JSDeclarationKind assignmentKind = AstTools.GetAssignmentDeclarationKind(node);
            switch (assignmentKind)
            {
                case JSDeclarationKind.None:
                case JSDeclarationKind.ThisProperty:
                case JSDeclarationKind.ModuleExports:
                case JSDeclarationKind.ExportsProperty:
                case JSDeclarationKind.ObjectDefinePropertyExports:
                    node.ForEachChild(Visit);
                    return;
                case JSDeclarationKind.Property:
                case JSDeclarationKind.ObjectDefinePropertyValue:
                    break;
                default:
                    node.ForEachChild(Visit);
                    return;
            }

            Node? target;
            Node? targetFunction;
            Node? definition;
            Node? propertyName;
            if (node.Kind == Kind.BinaryExpression)
            {
                var binary = (BinaryExpression)node;
                target = binary.Left;
                targetFunction = target is null ? null : NodeAccessors.Expression(target);
                definition = binary.Right;
                if (target is not null && AstTools.IsPropertyAccessExpression(target))
                {
                    propertyName = ((PropertyAccessExpression)target).Name;
                }
                else
                {
                    propertyName = target is null ? null : ((ElementAccessExpression)target).ArgumentExpression;
                }
            }
            else
            {
                Node[]? arguments = NodeAccessors.Arguments(node);
                targetFunction = arguments?[0];
                target = arguments?[1];
                propertyName = target;
                definition = arguments?[2];
            }

            if (IsPrototypeExpando(targetFunction))
            {
                targetFunction = NodeAccessors.Expression(targetFunction!);
                if (targetFunction is not null && AstTools.IsIdentifier(targetFunction))
                {
                    _expandoTargets.Add(NodeAccessors.Text(targetFunction));
                }
            }

            if (targetFunction is not null
                && AstTools.IsIdentifier(targetFunction)
                && _expandoTargets.Contains(NodeAccessors.Text(targetFunction)))
            {
                Action endNode = StartNode(node, targetFunction);
                AddSymbolForNode(target!, propertyName, GetSymbolsForNode(definition));
                endNode();
            }
            else
            {
                node.ForEachChild(Visit);
            }
        }

        private static bool IsPrototypeExpando(Node? target)
        {
            if (target is not null && AstTools.IsAccessExpression(target))
            {
                Node? accessName = AstTools.GetElementOrPropertyAccessName(target);
                return accessName is not null && NodeAccessors.Text(accessName) == "prototype";
            }

            return false;
        }

        private Action StartNode(Node? node, Node? name)
        {
            if (node is null)
            {
                return static () => { };
            }

            HashSet<string> savedExpandoTargets = _expandoTargets;
            _expandoTargets = new HashSet<string>(StringComparer.Ordinal);
            List<DocumentSymbol> savedSymbols = _symbols;
            _symbols = [];
            return () =>
            {
                List<DocumentSymbol> result = _symbols;
                _symbols = savedSymbols;
                _expandoTargets = savedExpandoTargets;
                AddSymbolForNode(node, name, result);
            };
        }

        private List<DocumentSymbol> GetSymbolsForChildren(Node? node)
        {
            if (node is null)
            {
                return [];
            }

            HashSet<string> savedExpandoTargets = _expandoTargets;
            _expandoTargets = new HashSet<string>(StringComparer.Ordinal);
            List<DocumentSymbol> savedSymbols = _symbols;
            _symbols = [];
            node.ForEachChild(Visit);
            List<DocumentSymbol> result = _symbols;
            _symbols = savedSymbols;
            _expandoTargets = savedExpandoTargets;
            return result;
        }

        private List<DocumentSymbol> GetSymbolsForNode(Node? node)
        {
            if (node is null)
            {
                return [];
            }

            List<DocumentSymbol> savedSymbols = _symbols;
            _symbols = [];
            Visit(node);
            List<DocumentSymbol> result = _symbols;
            _symbols = savedSymbols;
            return result;
        }

        private void AddSymbolForNode(Node node, Node? name, List<DocumentSymbol>? children)
        {
            if ((node.Flags & NodeFlags.Reparsed) == 0)
            {
                DocumentSymbol? symbol = NewDocumentSymbol(node, name, children);
                if (symbol is not null)
                {
                    _symbols.Add(symbol);
                }
            }
        }

        private DocumentSymbol? NewDocumentSymbol(Node node, Node? name, List<DocumentSymbol>? children)
        {
            SourceFile file = AstTools.GetSourceFileOfNode(node)
                ?? throw new InvalidOperationException("Navigation node has no source file.");
            int nodeStart = ScannerClass.SkipTrivia(file.Text, node.Pos());
            name ??= AstTools.GetNameOfDeclaration(node);

            string text;
            int nameStart;
            int nameEnd;
            if (node.Kind == Kind.ModuleDeclaration && !AstTools.IsAmbientModule(node))
            {
                text = GetModuleName(node);
                nameStart = ScannerClass.SkipTrivia(file.Text, NodeAccessors.Name(node)!.Pos());
                nameEnd = NodeAccessors.Name(GetInteriorModule(node))!.End();
            }
            else if (AstTools.IsAnyExportAssignment(node) && ((ExportAssignment)node).IsExportEquals)
            {
                text = "export=";
                if (!BinderTools.NodeIsMissing(name))
                {
                    nameStart = ScannerClass.SkipTrivia(file.Text, name!.Pos());
                    nameEnd = name.End();
                }
                else
                {
                    nameStart = nodeStart;
                    nameEnd = node.End();
                }
            }
            else if (name is not null)
            {
                text = GetTextOfName(name);
                nameStart = Math.Max(ScannerClass.SkipTrivia(file.Text, name.Pos()), nodeStart);
                nameEnd = Math.Max(name.End(), nodeStart);
            }
            else
            {
                text = GetUnnamedNodeLabel(node);
                nameStart = nodeStart;
                nameEnd = nodeStart;
            }

            if (text.Length == 0)
            {
                return null;
            }

            string truncated = StringUtilities.TruncateByRunes(text, MaxLength);
            if (Encoding.UTF8.GetByteCount(truncated) < Encoding.UTF8.GetByteCount(text))
            {
                text = truncated + "...";
            }

            (Range selectionRange, SpanFidelity selectionFidelity) = _converters.ToLSPRangeForFeature(
                file,
                new TextRange(nameStart, nameEnd),
                SpanFeature.DocumentSymbols);
            if (selectionFidelity is not (SpanFidelity.Exact or SpanFidelity.Atom))
            {
                return null;
            }

            (Range symbolRange, SpanFidelity rangeFidelity) = _converters.ToLSPRangeForFeature(
                file,
                new TextRange(nodeStart, node.End()),
                SpanFeature.DocumentSymbols);
            if (rangeFidelity == SpanFidelity.None)
            {
                symbolRange = selectionRange;
            }

            return new DocumentSymbol
            {
                Name = text,
                Kind = GetSymbolKindFromNode(node),
                Range = symbolRange,
                SelectionRange = selectionRange,
                Children = children?.ToArray() ?? [],
            };
        }
    }
}
