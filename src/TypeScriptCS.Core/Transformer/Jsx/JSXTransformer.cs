// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/{transformers/jsxtransforms/jsx.go,
// printer/factory.go,scanner/scanner.go,ast/utilities.go}.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated classic, automatic, and development JSX transforms,
// including attributes, spreads, fragments, whitespace, entities, nesting, runtime imports,
// source locations, and byte ranges, to C# using the Core AST and EmitContext.

using System.Globalization;
using TypeScriptCS.Ast;
using TypeScriptCS.Compiler.Graph;
using TypeScriptCS.Core;
using TypeScriptCS.Printer.Emit;
using TypeScriptCS.Transformer.Visitor;
using AstTools = TypeScriptCS.Ast.Ast;
using ScannerClass = TypeScriptCS.Scanner.Scanner;
using StringUtilities = TypeScriptCS.StringUtil.StringUtil;
using TransformerBase = TypeScriptCS.Transformer.Visitor.Transformer;

namespace TypeScriptCS.Transformer.Jsx;

/// <summary>Transforms classic, automatic, and development JSX syntax.</summary>
internal sealed class JSXTransformer : TransformerBase
{
    private readonly CompilerOptions _compilerOptions;
    private readonly IJsxEmitResolver _emitResolver;

    private string _importSpecifier = string.Empty;
    private Node? _filenameDeclaration;
    private readonly List<string> _utilizedImportSources = [];
    private readonly Dictionary<string, Dictionary<string, Node>> _utilizedImplicitRuntimeImports =
        new(StringComparer.Ordinal);
    private bool _inJsxChild;
    private SourceFile? _currentSourceFile;
    private readonly Dictionary<Node, bool> _subtreeContainsJsx = new(ReferenceEqualityComparer.Instance);

    private JSXTransformer(JsxTransformOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _compilerOptions = options.CompilerOptions;
        _emitResolver = options.EmitResolver;
        NewTransformer(Visit, options.Context);
    }

    /// <summary>Creates and initializes one JSX transformer using the upstream lifecycle.</summary>
    internal static JSXTransformer NewJSXTransformer(JsxTransformOptions options)
    {
        return new JSXTransformer(options);
    }

    private NodeFactory FactoryImpl => Factory!;

    private NodeVisitor VisitorImpl => Visitor!;

    private EmitContext ContextImpl => EmitContext!;

    private void SetInChild(bool value)
    {
        _inJsxChild = value;
    }

    private Node? Visit(Node? node)
    {
        if (node is null)
        {
            return null;
        }

        // Mirrors the upstream SubtreeFacts fast path. Nodes without JSX retain identity
        // without visiting children or disturbing the child-formatting state.
        if (!SubtreeContainsJsx(node))
        {
            return node;
        }

        switch (node.Kind)
        {
            case Kind.SourceFile:
                SetInChild(false);
                return VisitSourceFile((SourceFile)node);
            case Kind.JsxElement:
                return VisitJsxElement((JsxElement)node);
            case Kind.JsxSelfClosingElement:
                return VisitJsxSelfClosingElement((JsxSelfClosingElement)node);
            case Kind.JsxFragment:
                return VisitJsxFragment((JsxFragment)node);
            case Kind.JsxOpeningElement:
                throw new InvalidOperationException("JsxOpeningElement should not be visited, handled in VisitJsxElement");
            case Kind.JsxOpeningFragment:
                throw new InvalidOperationException("JsxOpeningFragment should not be visited, handled in VisitJsxFragment");
            case Kind.JsxText:
                SetInChild(false);
                return VisitJsxText((JsxText)node);
            case Kind.JsxExpression:
                SetInChild(false);
                return VisitJsxExpression((JsxExpression)node);
            default:
                SetInChild(false);
                return VisitorImpl.VisitEachChild(node);
        }
    }

    /// <summary>
    /// The automatic React runtime falls back to createElement when an explicit key argument
    /// follows a props spread.
    /// </summary>
    private static bool HasKeyAfterPropsSpread(Node node)
    {
        bool spread = false;
        Node opener = node;
        if (node.Kind == Kind.JsxElement)
        {
            opener = ((JsxElement)node).OpeningElement!;
        }

        foreach (Node element in GetAttributeProperties(opener))
        {
            if (AstTools.IsJsxSpreadAttribute(element))
            {
                Node? expression = ((JsxSpreadAttribute)element).Expression;
                if (expression is null ||
                    !AstTools.IsObjectLiteralExpression(expression) ||
                    ContainsSpreadAssignment((ObjectLiteralExpression)expression))
                {
                    spread = true;
                }
            }
            else if (spread && AstTools.IsJsxAttribute(element))
            {
                Node? name = ((JsxAttribute)element).Name;
                if (name is not null && AstTools.IsIdentifier(name) && NodeAccessors.Text(name) == "key")
                {
                    return true;
                }
            }
        }

        return false;
    }

    private bool ShouldUseCreateElement(Node node)
    {
        return _importSpecifier.Length == 0 || HasKeyAfterPropsSpread(node);
    }

    private Node GetCurrentFileNameExpression()
    {
        if (_filenameDeclaration is not null)
        {
            return ((VariableDeclaration)_filenameDeclaration).Name!;
        }

        Node declaration = FactoryImpl.NewVariableDeclaration(
            NewFileLevelOptimisticUniqueName("_jsxFileName"),
            null,
            null,
            FactoryImpl.NewStringLiteral(CurrentSourceFile.FileName.AsString(), TokenFlags.None));
        _filenameDeclaration = declaration;
        return ((VariableDeclaration)declaration).Name!;
    }

    private string GetJsxFactoryCalleePrimitive(bool isStaticChildren)
    {
        if (_compilerOptions.Jsx == JsxEmit.ReactJSXDev)
        {
            return "jsxDEV";
        }

        if (isStaticChildren)
        {
            return "jsxs";
        }

        return "jsx";
    }

    private Node GetJsxFactoryCallee(bool isStaticChildren)
    {
        return GetImplicitImportForName(GetJsxFactoryCalleePrimitive(isStaticChildren));
    }

    private Node GetImplicitJsxFragmentReference()
    {
        return GetImplicitImportForName("Fragment");
    }

    private Node GetImplicitImportForName(string name)
    {
        string importSource = _importSpecifier;
        if (name != "createElement")
        {
            importSource = ProgramGraphModes.GetJSXRuntimeImport(importSource, _compilerOptions);
        }

        if (_utilizedImplicitRuntimeImports.TryGetValue(importSource, out var existing))
        {
            if (existing.TryGetValue(name, out Node? existingSpecifier))
            {
                return ((ImportSpecifier)existingSpecifier).Name!;
            }
        }
        else
        {
            existing = new Dictionary<string, Node>(StringComparer.Ordinal);
            _utilizedImplicitRuntimeImports.Add(importSource, existing);
            _utilizedImportSources.Add(importSource);
        }

        Node generatedName = NewFileLevelOptimisticUniqueName("_" + name);
        Node specifier = FactoryImpl.NewImportSpecifier(
            false,
            FactoryImpl.NewIdentifier(name),
            generatedName);
        _emitResolver.SetReferencedImportDeclaration(generatedName, specifier);
        existing.Add(name, specifier);
        return ((ImportSpecifier)specifier).Name!;
    }

    /// <summary>
    /// Resolves the final text of an optimistic file-level unique name at transform time.
    /// Core does not yet expose the printer's lazy generated-identifier interface.
    /// </summary>
    private Node NewFileLevelOptimisticUniqueName(string text)
    {
        string baseName = text.Length > 0 && text[0] == '#' ? text[1..] : text;
        if (IsFileLevelNameAvailable(baseName))
        {
            return FactoryImpl.NewIdentifier(baseName);
        }

        if (baseName.Length > 0 && baseName[^1] != '_')
        {
            baseName += "_";
        }

        int suffix = 1;
        while (true)
        {
            string fullName = baseName + suffix.ToString(CultureInfo.InvariantCulture);
            if (IsFileLevelNameAvailable(fullName))
            {
                return FactoryImpl.NewIdentifier(fullName);
            }

            suffix++;
        }
    }

    private bool IsFileLevelNameAvailable(string name)
    {
        return ContextImpl.IsFileLevelUniqueName(CurrentSourceFile, name, null);
    }

    private void ClearUtilizedImplicitRuntimeImports()
    {
        _utilizedImportSources.Clear();
        _utilizedImplicitRuntimeImports.Clear();
    }

    private bool IsAnyPrologueDirective(Node node)
    {
        return AstTools.IsPrologueDirective(node) ||
            (ContextImpl.EmitFlags(node) & EmitFlags.CustomPrologue) != 0;
    }

    private void InsertStatementAfterCustomPrologue(List<Node> statements, Node statement)
    {
        int statementIndex = 0;
        while (statementIndex < statements.Count && IsAnyPrologueDirective(statements[statementIndex]))
        {
            statementIndex++;
        }

        statements.Insert(statementIndex, statement);
    }

    private static int SortImportSpecifiers(Node a, Node b)
    {
        var left = (ImportSpecifier)a;
        var right = (ImportSpecifier)b;
        int result = (int)StringUtilities.CompareStringsCaseSensitive(
            NodeAccessors.Text(left.PropertyName!),
            NodeAccessors.Text(right.PropertyName!));
        if (result != 0)
        {
            return result;
        }

        return (int)StringUtilities.CompareStringsCaseSensitive(
            NodeAccessors.Text(left.Name!),
            NodeAccessors.Text(right.Name!));
    }

    private static Node[] GetSortedSpecifiers(Dictionary<string, Node> specifiers)
    {
        var result = new List<Node>(specifiers.Values);
        result.Sort(SortImportSpecifiers);
        return result.ToArray();
    }

    private static void SetParentInChildren(Node node)
    {
        node.ForEachChild(child =>
        {
            child.Parent = node;
            SetParentInChildren(child);
            return false;
        });
    }

    private Node VisitSourceFile(SourceFile file)
    {
        if (file.IsDeclarationFile)
        {
            return file.AsNode();
        }

        _currentSourceFile = file;
        _importSpecifier = ProgramGraphModes.GetJSXImplicitImportBase(_compilerOptions, file);
        _filenameDeclaration = null;
        ClearUtilizedImplicitRuntimeImports();
        try
        {
            Node visited = VisitorImpl.VisitEachChild(file.AsNode())!;
            var statements = new List<Node>(visited.AsSourceFile().Statements?.Nodes ?? []);
            bool statementsUpdated = false;
            if (_filenameDeclaration is not null)
            {
                Node declarationList = FactoryImpl.NewVariableDeclarationList(
                    FactoryImpl.NewNodeList([_filenameDeclaration]),
                    NodeFlags.Const);
                InsertStatementAfterCustomPrologue(
                    statements,
                    FactoryImpl.NewVariableStatement(null, declarationList));
                statementsUpdated = true;
            }

            if (_utilizedImportSources.Count > 0)
            {
                if (AstTools.IsExternalModule(file))
                {
                    statementsUpdated = true;
                    var newStatements = new List<Node>(_utilizedImportSources.Count);
                    foreach (string importSource in _utilizedImportSources)
                    {
                        Node namedImports = FactoryImpl.NewNamedImports(FactoryImpl.NewNodeList(
                            GetSortedSpecifiers(_utilizedImplicitRuntimeImports[importSource])));
                        Node importClause = FactoryImpl.NewImportClause(Kind.Unknown, null, namedImports);
                        Node statement = FactoryImpl.NewImportDeclaration(
                            null,
                            importClause,
                            FactoryImpl.NewStringLiteral(importSource, TokenFlags.None),
                            null);
                        SetParentInChildren(statement);
                        newStatements.Add(statement);
                    }

                    foreach (Node statement in newStatements)
                    {
                        InsertStatementAfterCustomPrologue(statements, statement);
                    }
                }
                else if (AstTools.IsExternalOrCommonJSModule(file))
                {
                    statementsUpdated = true;
                    var newStatements = new List<Node>(_utilizedImportSources.Count);
                    foreach (string importSource in _utilizedImportSources)
                    {
                        Node[] sorted = GetSortedSpecifiers(_utilizedImplicitRuntimeImports[importSource]);
                        var bindingElements = new List<Node>(sorted.Length);
                        foreach (Node element in sorted)
                        {
                            var specifier = (ImportSpecifier)element;
                            bindingElements.Add(FactoryImpl.NewBindingElement(
                                null,
                                specifier.PropertyName,
                                specifier.Name,
                                null));
                        }

                        Node requireCall = FactoryImpl.NewCallExpression(
                            FactoryImpl.NewIdentifier("require"),
                            null,
                            null,
                            FactoryImpl.NewNodeList([
                                FactoryImpl.NewStringLiteral(importSource, TokenFlags.None),
                            ]),
                            NodeFlags.None);
                        Node declaration = FactoryImpl.NewVariableDeclaration(
                            FactoryImpl.NewBindingPattern(
                                Kind.ObjectBindingPattern,
                                FactoryImpl.NewNodeList(bindingElements.ToArray())),
                            null,
                            null,
                            requireCall);
                        Node declarationList = FactoryImpl.NewVariableDeclarationList(
                            FactoryImpl.NewNodeList([declaration]),
                            NodeFlags.Const);
                        Node statement = FactoryImpl.NewVariableStatement(null, declarationList);
                        SetParentInChildren(statement);
                        newStatements.Add(statement);
                    }

                    foreach (Node statement in newStatements)
                    {
                        InsertStatementAfterCustomPrologue(statements, statement);
                    }
                }
            }

            if (statementsUpdated)
            {
                visited = FactoryImpl.UpdateSourceFile(
                    file,
                    FactoryImpl.NewNodeList(statements.ToArray()),
                    file.EndOfFileToken);
            }

            return visited;
        }
        finally
        {
            _currentSourceFile = null;
            _importSpecifier = string.Empty;
            _filenameDeclaration = null;
            ClearUtilizedImplicitRuntimeImports();
        }
    }

    private Node VisitJsxElement(JsxElement element)
    {
        TextRange location = new(
            ScannerClass.SkipTrivia(CurrentSourceFile.Text, element.Pos()),
            element.End());
        if (!ShouldUseCreateElement(element.AsNode()))
        {
            return VisitJsxOpeningLikeElementJSX(element.OpeningElement!, element.Children, location);
        }

        return VisitJsxOpeningLikeElementCreateElement(element.OpeningElement!, element.Children, location);
    }

    private Node VisitJsxSelfClosingElement(JsxSelfClosingElement element)
    {
        TextRange location = new(
            ScannerClass.SkipTrivia(CurrentSourceFile.Text, element.Pos()),
            element.End());
        if (!ShouldUseCreateElement(element.AsNode()))
        {
            return VisitJsxOpeningLikeElementJSX(element, null, location);
        }

        return VisitJsxOpeningLikeElementCreateElement(element, null, location);
    }

    private Node VisitJsxFragment(JsxFragment fragment)
    {
        TextRange location = new(
            ScannerClass.SkipTrivia(CurrentSourceFile.Text, fragment.Pos()),
            fragment.End());
        if (_importSpecifier.Length != 0)
        {
            return VisitJsxOpeningFragmentJSX(
                (JsxOpeningFragment)fragment.OpeningFragment!,
                fragment.Children,
                location);
        }

        return VisitJsxOpeningFragmentCreateElement(
            (JsxOpeningFragment)fragment.OpeningFragment!,
            fragment.Children,
            location);
    }

    private Node? ConvertJsxChildrenToChildrenPropObject(NodeList children)
    {
        Node? prop = ConvertJsxChildrenToChildrenPropAssignment(children);
        if (prop is null)
        {
            return null;
        }

        return FactoryImpl.NewObjectLiteralExpression(
            FactoryImpl.NewNodeList([prop]),
            false);
    }

    private Node? TransformJsxChildToExpression(Node node)
    {
        bool previous = _inJsxChild;
        SetInChild(true);
        try
        {
            return VisitDirect(node);
        }
        finally
        {
            SetInChild(previous);
        }
    }

    private Node? ConvertJsxChildrenToChildrenPropAssignment(NodeList children)
    {
        Node[] nonWhitespaceChildren = GetSemanticJsxChildren(children.Nodes);
        if (nonWhitespaceChildren.Length == 1 &&
            (nonWhitespaceChildren[0].Kind != Kind.JsxExpression ||
             ((JsxExpression)nonWhitespaceChildren[0]).DotDotDotToken is null))
        {
            Node? result = TransformJsxChildToExpression(nonWhitespaceChildren[0]);
            if (result is null)
            {
                return null;
            }

            return FactoryImpl.NewPropertyAssignment(
                null,
                FactoryImpl.NewIdentifier("children"),
                null,
                null,
                result);
        }

        // The children array is single-line, so nested calls must not start on a new line.
        var results = new List<Node>(nonWhitespaceChildren.Length);
        foreach (Node child in nonWhitespaceChildren)
        {
            Node? result = TransformJsxChildToExpression(child);
            if (result is null)
            {
                continue;
            }

            ContextImpl.SetEmitFlags(
                result,
                ContextImpl.EmitFlags(result) & ~EmitFlags.StartOnNewLine);
            results.Add(result);
        }

        if (results.Count == 0)
        {
            return null;
        }

        return FactoryImpl.NewPropertyAssignment(
            null,
            FactoryImpl.NewIdentifier("children"),
            null,
            null,
            FactoryImpl.NewArrayLiteralExpression(
                FactoryImpl.NewNodeList(results.ToArray()),
                false));
    }

    private static Node[] GetSemanticJsxChildren(Node[]? children)
    {
        if (children is null)
        {
            return [];
        }

        var result = new List<Node>(children.Length);
        foreach (Node child in children)
        {
            switch (child.Kind)
            {
                case Kind.JsxExpression:
                    if (((JsxExpression)child).Expression is not null)
                    {
                        result.Add(child);
                    }

                    break;
                case Kind.JsxText:
                    if (!((JsxText)child).ContainsOnlyTriviaWhiteSpaces)
                    {
                        result.Add(child);
                    }

                    break;
                default:
                    result.Add(child);
                    break;
            }
        }

        return result.ToArray();
    }

    private Node GetTagName(Node node)
    {
        if (node.Kind == Kind.JsxElement)
        {
            return GetTagName(((JsxElement)node).OpeningElement!);
        }

        if (AstTools.IsJsxOpeningLikeElement(node))
        {
            Node tagName = node.Kind == Kind.JsxOpeningElement
                ? ((JsxOpeningElement)node).TagName!
                : ((JsxSelfClosingElement)node).TagName!;
            if (AstTools.IsIdentifier(tagName) && ScannerClass.IsIntrinsicJsxName(NodeAccessors.Text(tagName)))
            {
                return FactoryImpl.NewStringLiteral(NodeAccessors.Text(tagName), TokenFlags.None);
            }

            if (AstTools.IsJsxNamespacedName(tagName))
            {
                var namespacedName = (JsxNamespacedName)tagName;
                return FactoryImpl.NewStringLiteral(
                    NodeAccessors.Text(namespacedName.Namespace!) + ":" + NodeAccessors.Text(namespacedName.Name!),
                    TokenFlags.None);
            }

            return CreateExpressionFromEntityName(tagName);
        }

        throw new InvalidOperationException("unhandled node kind passed to GetTagName: " + node.KindString());
    }

    private Node VisitJsxOpeningLikeElementJSX(
        Node element,
        NodeList? children,
        TextRange location)
    {
        Node tagName = GetTagName(element);
        Node? childrenProp = null;
        if (children?.Nodes is { Length: > 0 })
        {
            childrenProp = ConvertJsxChildrenToChildrenPropAssignment(children);
        }

        Node? keyAttr = null;
        Node[] attrs = GetAttributeProperties(element);
        for (int index = 0; index < attrs.Length; index++)
        {
            Node prop = attrs[index];
            if (prop.Kind == Kind.JsxAttribute &&
                ((JsxAttribute)prop).Name is { } name &&
                AstTools.IsIdentifier(name) &&
                NodeAccessors.Text(name) == "key")
            {
                keyAttr = prop;
                var cloned = new Node[attrs.Length - 1];
                Array.Copy(attrs, 0, cloned, 0, index);
                Array.Copy(attrs, index + 1, cloned, index, attrs.Length - index - 1);
                attrs = cloned;
                break;
            }
        }

        Node objectProps;
        if (attrs.Length > 0)
        {
            objectProps = TransformJsxAttributesToObjectProps(attrs, childrenProp);
        }
        else
        {
            var objectChildren = new List<Node>(childrenProp is null ? 0 : 1);
            if (childrenProp is not null)
            {
                objectChildren.Add(childrenProp);
            }

            objectProps = FactoryImpl.NewObjectLiteralExpression(
                FactoryImpl.NewNodeList(objectChildren.ToArray()),
                false);
        }

        return VisitJsxOpeningLikeElementOrFragmentJSX(
            tagName,
            objectProps,
            keyAttr,
            children,
            location);
    }

    private Node CreateExpressionFromEntityName(Node node)
    {
        if (AstTools.IsQualifiedName(node))
        {
            var qualifiedName = (QualifiedName)node;
            Node left = CreateExpressionFromEntityName(qualifiedName.Left!);
            Node right = qualifiedName.Right!.Clone(FactoryImpl)!;
            right.Loc = qualifiedName.Right.Loc;
            right.Parent = qualifiedName.Right.Parent;
            Node propAccess = FactoryImpl.NewPropertyAccessExpression(left, null, right, NodeFlags.None);
            propAccess.Loc = node.Loc;
            return propAccess;
        }

        Node result = node.Clone(FactoryImpl)!;
        result.Loc = node.Loc;
        result.Parent = node.Parent;
        return result;
    }

    private Node TransformJsxAttributesToObjectProps(Node[] attrs, Node? childrenProp)
    {
        ScriptTarget target = _compilerOptions.GetEmitScriptTarget();
        if (target >= ScriptTarget.ES2018)
        {
            // The target supports object spread, so the props object can be emitted as-is.
            return FactoryImpl.NewObjectLiteralExpression(
                FactoryImpl.NewNodeList(TransformJsxAttributesToProps(attrs, childrenProp)),
                false);
        }

        return TransformJsxAttributesToExpression(attrs, childrenProp);
    }

    private Node TransformJsxAttributesToExpression(Node[] attrs, Node? childrenProp)
    {
        var expressions = new List<Node>(2);
        var properties = new List<Node>(attrs.Length);

        foreach (Node attr in attrs)
        {
            if (AstTools.IsJsxSpreadAttribute(attr))
            {
                Node? spreadExpression = ((JsxSpreadAttribute)attr).Expression;
                // Flatten the first level of an inline object spread as if its props were JSX attributes.
                if (spreadExpression is not null &&
                    AstTools.IsObjectLiteralExpression(spreadExpression) &&
                    !HasProto((ObjectLiteralExpression)spreadExpression))
                {
                    foreach (Node prop in ((ObjectLiteralExpression)spreadExpression).Properties?.Nodes ?? [])
                    {
                        if (AstTools.IsSpreadAssignment(prop))
                        {
                            CombinePropertiesIntoNewExpression(expressions, ref properties);
                            expressions.Add(VisitDirect(((SpreadAssignment)prop).Expression)!);
                            continue;
                        }

                        properties.Add(VisitDirect(prop)!);
                    }

                    continue;
                }

                CombinePropertiesIntoNewExpression(expressions, ref properties);
                expressions.Add(VisitDirect(spreadExpression)!);
                continue;
            }

            properties.Add(TransformJsxAttributeToObjectLiteralElement((JsxAttribute)attr));
        }

        if (childrenProp is not null)
        {
            properties.Add(childrenProp);
        }

        CombinePropertiesIntoNewExpression(expressions, ref properties);

        if (expressions.Count > 0 && !AstTools.IsObjectLiteralExpression(expressions[0]))
        {
            // The factory always expects a fresh object, so avoid mutating an external reference.
            expressions.Insert(0, FactoryImpl.NewObjectLiteralExpression(FactoryImpl.NewNodeList([]), false));
        }

        if (expressions.Count == 1)
        {
            return expressions[0];
        }

        return NewAssignHelper(expressions.ToArray());
    }

    private void CombinePropertiesIntoNewExpression(List<Node> expressions, ref List<Node> properties)
    {
        if (properties.Count == 0)
        {
            return;
        }

        Node newObject = FactoryImpl.NewObjectLiteralExpression(
            FactoryImpl.NewNodeList(properties.ToArray()),
            false);
        expressions.Add(newObject);
        properties = [];
    }

    private Node[] TransformJsxAttributesToProps(Node[] attrs, Node? childrenProp)
    {
        var props = new List<Node>(attrs.Length + (childrenProp is null ? 0 : 1));
        foreach (Node attr in attrs)
        {
            if (attr.Kind == Kind.JsxSpreadAttribute)
            {
                props.AddRange(TransformJsxSpreadAttributesToProps((JsxSpreadAttribute)attr));
            }
            else
            {
                props.Add(TransformJsxAttributeToObjectLiteralElement((JsxAttribute)attr));
            }
        }

        if (childrenProp is not null)
        {
            props.Add(childrenProp);
        }

        return props.ToArray();
    }

    private static bool HasProto(ObjectLiteralExpression obj)
    {
        foreach (Node prop in obj.Properties?.Nodes ?? [])
        {
            if (AstTools.IsPropertyAssignment(prop))
            {
                Node? name = ((PropertyAssignment)prop).Name;
                if (name is not null &&
                    (AstTools.IsStringLiteral(name) || AstTools.IsIdentifier(name)) &&
                    NodeAccessors.Text(name) == "__proto__")
                {
                    return true;
                }
            }
        }

        return false;
    }

    private Node[] TransformJsxSpreadAttributesToProps(JsxSpreadAttribute node)
    {
        if (node.Expression is not null &&
            AstTools.IsObjectLiteralExpression(node.Expression) &&
            !HasProto((ObjectLiteralExpression)node.Expression))
        {
            (Node[]? result, _) = VisitorImpl.VisitSlice(((ObjectLiteralExpression)node.Expression).Properties?.Nodes);
            return result ?? [];
        }

        return [FactoryImpl.NewSpreadAssignment(VisitDirect(node.Expression))];
    }

    private Node TransformJsxAttributeToObjectLiteralElement(JsxAttribute node)
    {
        Node name = GetAttributeName(node);
        Node expression = TransformJsxAttributeInitializer(node.Initializer)!;
        return FactoryImpl.NewPropertyAssignment(null, name, null, null, expression);
    }

    /// <summary>Returns an attribute property name, quoting it when it is not a valid identifier.</summary>
    private Node GetAttributeName(JsxAttribute node)
    {
        Node name = node.Name!;
        if (AstTools.IsIdentifier(name))
        {
            string text = NodeAccessors.Text(name);
            if (ScannerClass.IsIdentifierText(text, LanguageVariant.Standard))
            {
                return name;
            }

            return FactoryImpl.NewStringLiteral(text, TokenFlags.None);
        }

        var namespacedName = (JsxNamespacedName)name;
        return FactoryImpl.NewStringLiteral(
            NodeAccessors.Text(namespacedName.Namespace!) + ":" + NodeAccessors.Text(namespacedName.Name!),
            TokenFlags.None);
    }

    private Node? TransformJsxAttributeInitializer(Node? node)
    {
        if (node is null)
        {
            return FactoryImpl.NewKeywordExpression(Kind.TrueKeyword);
        }

        if (node.Kind == Kind.StringLiteral)
        {
            var literal = (StringLiteral)node;
            // Recreate the literal so escapes and newlines from JSX attribute syntax are normalized.
            Node result = FactoryImpl.NewStringLiteral(
                JsxTextUtilities.DecodeEntities(literal.Text),
                literal.TokenFlags);
            result.Loc = node.Loc;
            ((StringLiteral)result).TokenFlags = literal.TokenFlags;
            return result;
        }

        if (node.Kind == Kind.JsxExpression)
        {
            var expression = (JsxExpression)node;
            if (expression.Expression is null)
            {
                return FactoryImpl.NewKeywordExpression(Kind.TrueKeyword);
            }

            return VisitDirect(expression.Expression);
        }

        if (AstTools.IsJsxElement(node) ||
            AstTools.IsJsxSelfClosingElement(node) ||
            AstTools.IsJsxFragment(node))
        {
            SetInChild(false);
            return VisitDirect(node);
        }

        throw new InvalidOperationException("Unhandled node kind found in jsx initializer: " + node.KindString());
    }

    private Node CreateReactNamespace(string reactNamespace, Node parent)
    {
        if (reactNamespace.Length == 0)
        {
            reactNamespace = "React";
        }

        Node react = FactoryImpl.NewIdentifier(reactNamespace);
        react.Flags &= ~NodeFlags.Synthesized;
        react.Parent = ContextImpl.ParseNode(parent);

        Node? container = _emitResolver.GetReferencedExportContainer(react, false);
        if (container is not null && AstTools.IsModuleDeclaration(container))
        {
            throw new NotSupportedException(
                "JSX factory qualification through a module declaration requires NewGeneratedNameForNode, " +
                "which is not yet available in the Core NodeFactory.");
        }

        return react;
    }

    private Node CreateJsxFactoryExpressionFromEntityName(Node entity, Node parent)
    {
        if (AstTools.IsQualifiedName(entity))
        {
            var qualifiedName = (QualifiedName)entity;
            Node left = CreateJsxFactoryExpressionFromEntityName(qualifiedName.Left!, parent);
            Node right = FactoryImpl.NewIdentifier(NodeAccessors.Text(qualifiedName.Right!));
            return FactoryImpl.NewPropertyAccessExpression(left, null, right, NodeFlags.None);
        }

        return CreateReactNamespace(NodeAccessors.Text(entity), parent);
    }

    private Node CreateJsxPseudoFactoryExpression(Node parent, Node? entity, string target)
    {
        if (entity is not null)
        {
            return CreateJsxFactoryExpressionFromEntityName(entity, parent);
        }

        return FactoryImpl.NewPropertyAccessExpression(
            CreateReactNamespace(_compilerOptions.ReactNamespace, parent),
            null,
            FactoryImpl.NewIdentifier(target),
            NodeFlags.None);
    }

    private Node CreateJsxFactoryExpression(Node parent)
    {
        Node? entity = _emitResolver.GetJsxFactoryEntity(CurrentSourceFile.AsNode());
        return CreateJsxPseudoFactoryExpression(parent, entity, "createElement");
    }

    private Node CreateJsxFragmentFactoryExpression(Node parent)
    {
        Node? entity = _emitResolver.GetJsxFragmentFactoryEntity(CurrentSourceFile.AsNode());
        return CreateJsxPseudoFactoryExpression(parent, entity, "Fragment");
    }

    private Node VisitJsxOpeningLikeElementOrFragmentJSX(
        Node tagName,
        Node objectProps,
        Node? keyAttr,
        NodeList? children,
        TextRange location)
    {
        Node[] nonWhitespaceChildren = children is null
            ? []
            : GetSemanticJsxChildren(children.Nodes);
        bool isStaticChildren = nonWhitespaceChildren.Length > 1 ||
            (nonWhitespaceChildren.Length == 1 &&
             nonWhitespaceChildren[0].Kind == Kind.JsxExpression &&
             ((JsxExpression)nonWhitespaceChildren[0]).DotDotDotToken is not null);
        var args = new List<Node>(3)
        {
            tagName,
            objectProps,
        };

        // jsx(type, config, maybeKey); maybeKey is optional in non-development emit.
        if (keyAttr is not null)
        {
            args.Add(TransformJsxAttributeInitializer(((JsxAttribute)keyAttr).Initializer)!);
        }

        if (_compilerOptions.Jsx == JsxEmit.ReactJSXDev)
        {
            Node? originalFile = ContextImpl.MostOriginal(CurrentSourceFile.AsNode());
            if (originalFile is SourceFile sourceFile)
            {
                if (keyAttr is null)
                {
                    args.Add(NewVoidZeroExpression());
                }

                args.Add(isStaticChildren ? NewTrueExpression() : NewFalseExpression());
                (int line, int character) =
                    JsxTextUtilities.GetECMALineAndUTF16CharacterOfPosition(sourceFile, location.Pos);
                var sourceProperties = new List<Node>(3)
                {
                    FactoryImpl.NewPropertyAssignment(
                        null,
                        FactoryImpl.NewIdentifier("fileName"),
                        null,
                        null,
                        GetCurrentFileNameExpression()),
                    FactoryImpl.NewPropertyAssignment(
                        null,
                        FactoryImpl.NewIdentifier("lineNumber"),
                        null,
                        null,
                        FactoryImpl.NewNumericLiteral(
                            (line + 1).ToString(CultureInfo.InvariantCulture),
                            TokenFlags.None)),
                    FactoryImpl.NewPropertyAssignment(
                        null,
                        FactoryImpl.NewIdentifier("columnNumber"),
                        null,
                        null,
                        FactoryImpl.NewNumericLiteral(
                            (character + 1).ToString(CultureInfo.InvariantCulture),
                            TokenFlags.None)),
                };
                args.Add(FactoryImpl.NewObjectLiteralExpression(
                    FactoryImpl.NewNodeList(sourceProperties.ToArray()),
                    false));
                args.Add(NewThisExpression());
            }
        }

        Node element = FactoryImpl.NewCallExpression(
            GetJsxFactoryCallee(isStaticChildren),
            null,
            null,
            FactoryImpl.NewNodeList(args.ToArray()),
            NodeFlags.None);
        element.Loc = location;

        if (_inJsxChild)
        {
            ContextImpl.AddEmitFlags(element, EmitFlags.StartOnNewLine);
        }

        return element;
    }

    private Node VisitJsxOpeningFragmentJSX(
        JsxOpeningFragment fragment,
        NodeList? children,
        TextRange location)
    {
        Node? childrenProps = null;
        if (children?.Nodes is { Length: > 0 })
        {
            childrenProps = ConvertJsxChildrenToChildrenPropObject(children);
        }

        childrenProps ??= FactoryImpl.NewObjectLiteralExpression(
            FactoryImpl.NewNodeList([]),
            false);
        return VisitJsxOpeningLikeElementOrFragmentJSX(
            GetImplicitJsxFragmentReference(),
            childrenProps,
            null,
            children,
            location);
    }

    private Node VisitJsxOpeningLikeElementCreateElement(
        Node element,
        NodeList? children,
        TextRange location)
    {
        Node tagName = GetTagName(element);
        Node[] attrs = GetAttributeProperties(element);
        Node objectProperties;
        if (attrs.Length > 0)
        {
            objectProperties = TransformJsxAttributesToObjectProps(attrs, null);
        }
        else
        {
            // React expects null when no attributes are present.
            objectProperties = FactoryImpl.NewKeywordExpression(Kind.NullKeyword);
        }

        Node callee = _importSpecifier.Length == 0
            ? CreateJsxFactoryExpression(element)
            : GetImplicitImportForName("createElement");
        var newChildren = new List<Node>();
        if (children?.Nodes is { Length: > 0 } childNodes)
        {
            foreach (Node child in childNodes)
            {
                Node? result = TransformJsxChildToExpression(child);
                if (result is not null)
                {
                    newChildren.Add(result);
                }
            }
        }

        if (newChildren.Count > 1)
        {
            foreach (Node child in newChildren)
            {
                ContextImpl.AddEmitFlags(child, EmitFlags.StartOnNewLine);
            }
        }

        var args = new List<Node>(newChildren.Count + 2)
        {
            tagName,
            objectProperties,
        };
        args.AddRange(newChildren);

        Node resultCall = FactoryImpl.NewCallExpression(
            callee,
            null,
            null,
            FactoryImpl.NewNodeList(args.ToArray()),
            NodeFlags.None);
        resultCall.Loc = location;

        if (_inJsxChild)
        {
            ContextImpl.AddEmitFlags(resultCall, EmitFlags.StartOnNewLine);
        }

        return resultCall;
    }

    private Node VisitJsxOpeningFragmentCreateElement(
        JsxOpeningFragment fragment,
        NodeList? children,
        TextRange location)
    {
        Node tagName = CreateJsxFragmentFactoryExpression(fragment.AsNode());
        Node callee = CreateJsxFactoryExpression(fragment.AsNode());

        var newChildren = new List<Node>();
        if (children?.Nodes is { Length: > 0 } childNodes)
        {
            foreach (Node child in childNodes)
            {
                Node? result = TransformJsxChildToExpression(child);
                if (result is not null)
                {
                    newChildren.Add(result);
                }
            }
        }

        if (newChildren.Count > 1)
        {
            foreach (Node child in newChildren)
            {
                ContextImpl.AddEmitFlags(child, EmitFlags.StartOnNewLine);
            }
        }

        var args = new List<Node>(newChildren.Count + 2)
        {
            tagName,
            FactoryImpl.NewKeywordExpression(Kind.NullKeyword),
        };
        args.AddRange(newChildren);

        Node resultCall = FactoryImpl.NewCallExpression(
            callee,
            null,
            null,
            FactoryImpl.NewNodeList(args.ToArray()),
            NodeFlags.None);
        resultCall.Loc = location;

        if (_inJsxChild)
        {
            ContextImpl.AddEmitFlags(resultCall, EmitFlags.StartOnNewLine);
        }

        return resultCall;
    }

    private Node? VisitJsxText(JsxText text)
    {
        string fixedText = JsxTextUtilities.FixupWhitespaceAndDecodeEntities(text.Text);
        if (fixedText.Length == 0)
        {
            return null;
        }

        return FactoryImpl.NewStringLiteral(fixedText, TokenFlags.None);
    }

    private Node? VisitJsxExpression(JsxExpression expression)
    {
        Node? visited = VisitDirect(expression.Expression);
        if (expression.DotDotDotToken is not null)
        {
            return FactoryImpl.NewSpreadElement(visited);
        }

        return visited;
    }

    private Node? VisitDirect(Node? node)
    {
        return VisitorImpl.Visit!(node);
    }

    private Node NewAssignHelper(Node[] expressions)
    {
        return FactoryImpl.NewCallExpression(
            FactoryImpl.NewPropertyAccessExpression(
                FactoryImpl.NewIdentifier("Object"),
                null,
                FactoryImpl.NewIdentifier("assign"),
                NodeFlags.None),
            null,
            null,
            FactoryImpl.NewNodeList(expressions),
            NodeFlags.None);
    }

    private Node NewVoidZeroExpression()
    {
        return FactoryImpl.NewVoidExpression(
            FactoryImpl.NewNumericLiteral("0", TokenFlags.None));
    }

    private Node NewTrueExpression()
    {
        return FactoryImpl.NewKeywordExpression(Kind.TrueKeyword);
    }

    private Node NewFalseExpression()
    {
        return FactoryImpl.NewKeywordExpression(Kind.FalseKeyword);
    }

    private Node NewThisExpression()
    {
        return FactoryImpl.NewKeywordExpression(Kind.ThisKeyword);
    }

    private static bool ContainsSpreadAssignment(ObjectLiteralExpression obj)
    {
        foreach (Node prop in obj.Properties?.Nodes ?? [])
        {
            if (AstTools.IsSpreadAssignment(prop))
            {
                return true;
            }
        }

        return false;
    }

    private bool SubtreeContainsJsx(Node node)
    {
        if (_subtreeContainsJsx.TryGetValue(node, out bool cached))
        {
            return cached;
        }

        switch (node.Kind)
        {
            case Kind.JsxElement:
            case Kind.JsxAttributes:
            case Kind.JsxNamespacedName:
            case Kind.JsxOpeningElement:
            case Kind.JsxSelfClosingElement:
            case Kind.JsxFragment:
            case Kind.JsxOpeningFragment:
            case Kind.JsxClosingFragment:
            case Kind.JsxAttribute:
            case Kind.JsxSpreadAttribute:
            case Kind.JsxClosingElement:
            case Kind.JsxExpression:
            case Kind.JsxText:
            case Kind.JsxTextAllWhiteSpaces:
                _subtreeContainsJsx[node] = true;
                return true;
        }

        bool result = false;
        node.ForEachChild(child =>
        {
            if (!SubtreeContainsJsx(child))
            {
                return false;
            }

            result = true;
            return true;
        });
        _subtreeContainsJsx[node] = result;
        return result;
    }

    private static Node[] GetAttributeProperties(Node element)
    {
        Node? attributes = element.Kind switch
        {
            Kind.JsxOpeningElement => ((JsxOpeningElement)element).Attributes,
            Kind.JsxSelfClosingElement => ((JsxSelfClosingElement)element).Attributes,
            _ => throw new InvalidOperationException("Node does not have JSX attributes: " + element.KindString()),
        };

        return attributes is JsxAttributes jsxAttributes
            ? jsxAttributes.Properties?.Nodes ?? []
            : [];
    }

    private SourceFile CurrentSourceFile =>
        _currentSourceFile ?? throw new InvalidOperationException("JSX transformer has no active source file.");
}
