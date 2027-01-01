// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream file: .reference/TypeScript/tsc/internal/parser/reparser.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: ports JSDoc tag reparsing, deep-clone visitors, unhosted declarations,
// signatures, type literals, comments, and template type parameters to C# parser partials.

using System.Globalization;
using System.Text;
using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.Diagnostics;
using AstHelpers = TypeScriptCS.Ast.Ast;
using ScannerClass = TypeScriptCS.Scanner.Scanner;

namespace TypeScriptCS.Parser;

internal partial class Parser
{
    /// <summary>Finalizes a synthesized reparsed node with upstream flags, location, and immediate child parents.</summary>
    private void FinishReparsedNode(Node node, Node locationNode)
    {
        node.Flags = ContextFlags | NodeFlags.Reparsed;
        node.Loc = locationNode.Loc;
        OverrideParentInImmediateChildren(node);
    }

    /// <summary>Restores immediate child parents and updates the CommonJS module indicator after mutating a node.</summary>
    private void FinishMutatedNode(Node node)
    {
        OverrideParentInImmediateChildren(node);
        CheckReparsedCommonJSModuleIndicator(node);
    }

    /// <summary>Records the first JavaScript CommonJS indicator produced by a JSDoc mutation.</summary>
    private void CheckReparsedCommonJSModuleIndicator(Node node)
    {
        if (CommonJSModuleIndicator is not null || (node.Flags & NodeFlags.JavaScriptFile) == 0)
        {
            return;
        }

        bool isIndicator = AstHelpers.GetAssignmentDeclarationKind(node)
                is JSDeclarationKind.ModuleExports
                    or JSDeclarationKind.ExportsProperty
                    or JSDeclarationKind.ObjectDefinePropertyExports
            || AstHelpers.IsRequireCall(node, requireStringLiteralLikeArgument: false);
        if (!isIndicator)
        {
            return;
        }

        if ((node.Flags & NodeFlags.JSDoc) == 0)
        {
            CommonJSModuleIndicator = node;
        }
        else
        {
            JSDocHasCommonJSConstruct = true;
        }
    }

    /// <summary>Deep-clones a JSDoc node for reparsing and records the top-level clone.</summary>
    private Node? AddDeepCloneReparse(Node? node)
    {
        Node? clone = DeepCloneReparse(node);
        if (clone is not null)
        {
            _reparsedClones.Add(clone);
        }

        return clone;
    }

    /// <summary>Finishes a transformed literal identifier and records it as a reparsed clone.</summary>
    private Node AddTransformedReparse(Node newNode, Node oldNode)
    {
        FinishReparsedNode(newNode, oldNode);
        newNode.Flags |= NodeFlags.ReparserTransformedLiteral;
        _reparsedClones.Add(newNode);
        return newNode;
    }

    /// <summary>Reports an invalid identifier name at its source range, matching upstream missing-name positioning.</summary>
    private Node? CheckNonIdentifierName(Node? name)
    {
        if (name is null)
        {
            return null;
        }

        if (name.Kind == Kind.Identifier && !ScannerClass.IsValidIdentifier(((Identifier)name).Text))
        {
            TextRange errLoc = name.Loc;
            if (errLoc.Len() == 0)
            {
                errLoc = new TextRange(name.Loc.Pos - 1, name.Loc.Pos);
            }

            ParseErrorAtRange(errLoc, DiagnosticMessages.IdentifierExpected);
        }

        return name;
    }

    /// <summary>Applies hosted and unhosted JavaScript JSDoc reparsing in upstream tag order.</summary>
    private void ReparseTags(Node parent, Node[] jsDoc)
    {
        for (int index = 0; index < jsDoc.Length; index++)
        {
            Node current = jsDoc[index];
            bool isLast = ReferenceEquals(current, jsDoc[^1]);
            NodeList? tags = ((JSDoc)current).Tags;
            if (tags is null)
            {
                continue;
            }

            Node[]? tagNodes = tags.Nodes;
            if (tagNodes is null)
            {
                continue;
            }

            foreach (Node tag in tagNodes)
            {
                ReparseUnhosted(tag, parent, current);
                if (isLast)
                {
                    ReparseHosted(tag, parent, current);
                }
            }
        }
    }

    /// <summary>Creates synthetic declarations or signatures for unhosted JSDoc tags.</summary>
    private void ReparseUnhosted(Node tag, Node parent, Node jsDoc)
    {
        switch (tag.Kind)
        {
            case Kind.JSDocTypedefTag:
            {
                var typedefTag = (JSDocTypedefTag)tag;
                Node? typeExpression = typedefTag.TypeExpression;
                if (typeExpression is null)
                {
                    break;
                }

                Node? fullName = typedefTag.Name;
                bool isNamespace = fullName is not null && fullName.Kind == Kind.ModuleDeclaration;
                ModifierList? modifiers = isNamespace ? CreateExportModifier(tag) : null;
                Node typeAlias = Factory.NewJSTypeAliasDeclaration(
                    modifiers,
                    AddDeepCloneReparse(CheckNonIdentifierName(GetInnermostNameOfJSDocNamespace(fullName))),
                    typeParameters: null,
                    typeNode: null);
                ((TypeAliasDeclaration)typeAlias).TypeParameters = GatherTypeParameters(jsDoc, typedefOrCallback: true);
                Node? typeNode;
                switch (typeExpression.Kind)
                {
                    case Kind.JSDocTypeExpression:
                        typeNode = AddDeepCloneReparse(((JSDocTypeExpression)typeExpression).Type);
                        break;
                    case Kind.JSDocTypeLiteral:
                        typeNode = ReparseJSDocTypeLiteral(typeExpression);
                        break;
                    default:
                        throw new InvalidOperationException(
                            "Typedef tag type expression should be a name reference or a type expression"
                            + typeExpression.KindString());
                }

                ((TypeAliasDeclaration)typeAlias).Type = typeNode;
                FinishReparsedNode(typeAlias, tag);
                _jsdocInfos.Add((typeAlias, [jsDoc]));
                typeAlias.Flags |= NodeFlags.HasJSDoc;
                Node result = WrapInJSDocNamespace(fullName, typeAlias, nested: false);
                (ReparseList ??= []).Add(result);
                break;
            }
            case Kind.JSDocCallbackTag:
            {
                var callbackTag = (JSDocCallbackTag)tag;
                Node? typeExpression = callbackTag.TypeExpression;
                if (typeExpression is null)
                {
                    break;
                }

                Node? fullName = callbackTag.Name;
                bool isNamespace = fullName is not null && fullName.Kind == Kind.ModuleDeclaration;
                ModifierList? modifiers = isNamespace ? CreateExportModifier(tag) : null;
                Node functionType = ReparseJSDocSignature(typeExpression, tag, jsDoc, tag, modifiers: null);
                Node typeAlias = Factory.NewJSTypeAliasDeclaration(
                    modifiers,
                    AddDeepCloneReparse(GetInnermostNameOfJSDocNamespace(fullName)),
                    typeParameters: null,
                    typeNode: functionType);
                ((TypeAliasDeclaration)typeAlias).TypeParameters = GatherTypeParameters(jsDoc, typedefOrCallback: true);
                FinishReparsedNode(typeAlias, tag);
                _jsdocInfos.Add((typeAlias, [jsDoc]));
                typeAlias.Flags |= NodeFlags.HasJSDoc;
                Node result = WrapInJSDocNamespace(fullName, typeAlias, nested: false);
                (ReparseList ??= []).Add(result);
                break;
            }
            case Kind.JSDocImportTag:
            {
                var importTag = (JSDocImportTag)tag;
                if (importTag.ImportClause is null)
                {
                    break;
                }

                Node importClause = AddDeepCloneReparse(importTag.ImportClause)!;
                ((ImportClause)importClause).PhaseModifier = Kind.TypeKeyword;
                Node importDeclaration = Factory.NewJSImportDeclaration(
                    DeepCloneReparseModifiers(NodeAccessors.Modifiers(importTag)),
                    importClause,
                    AddDeepCloneReparse(importTag.ModuleSpecifier),
                    AddDeepCloneReparse(importTag.Attributes));
                FinishReparsedNode(importDeclaration, tag);
                (ReparseList ??= []).Add(importDeclaration);
                break;
            }
            case Kind.JSDocOverloadTag:
                if (parent.Kind is Kind.FunctionDeclaration or Kind.MethodDeclaration or Kind.Constructor
                    && (ParsingContexts & TypeScriptCS.Parser.ParsingContexts.ObjectLiteralMembers) == 0)
                {
                    var overloadTag = (JSDocOverloadTag)tag;
                    (ReparseList ??= []).Add(ReparseJSDocSignature(
                        overloadTag.TypeExpression!,
                        parent,
                        jsDoc,
                        tag,
                        NodeAccessors.Modifiers(parent)));
                }

                break;
        }
    }

    /// <summary>Reparses a JSDoc callback, overload, or function signature into a real function-like node.</summary>
    private Node ReparseJSDocSignature(
        Node jsSignatureNode,
        Node fun,
        Node jsDoc,
        Node tag,
        ModifierList? modifiers)
    {
        var jsSignature = (JSDocSignature)jsSignatureNode;
        ModifierList? clonedModifiers = DeepCloneReparseModifiers(modifiers);
        Node signature;
        switch (fun.Kind)
        {
            case Kind.FunctionDeclaration:
            {
                var functionDeclaration = (FunctionDeclaration)fun;
                signature = Factory.NewFunctionDeclaration(
                    clonedModifiers,
                    asteriskToken: null,
                    DeepCloneReparse(CheckNonIdentifierName(functionDeclaration.Name)),
                    typeParameters: null,
                    parameters: null,
                    typeNode: null,
                    fullSignature: null,
                    body: null);
                break;
            }
            case Kind.MethodDeclaration:
            {
                var methodDeclaration = (MethodDeclaration)fun;
                signature = Factory.NewMethodDeclaration(
                    clonedModifiers,
                    asteriskToken: null,
                    DeepCloneReparse(CheckNonIdentifierName(methodDeclaration.Name)),
                    postfixToken: null,
                    typeParameters: null,
                    parameters: null,
                    typeNode: null,
                    fullSignature: null,
                    body: null);
                break;
            }
            case Kind.Constructor:
                signature = Factory.NewConstructorDeclaration(
                    clonedModifiers,
                    typeParameters: null,
                    parameters: null,
                    typeNode: null,
                    fullSignature: null,
                    body: null);
                break;
            case Kind.JSDocCallbackTag:
                signature = Factory.NewFunctionTypeNode(
                    typeParameters: null,
                    parameters: null,
                    Factory.NewKeywordTypeNode(Kind.AnyKeyword));
                break;
            default:
                throw new InvalidOperationException("Unexpected kind " + fun.KindString());
        }

        IFunctionLikeBase signatureData = NodeAccessors.FunctionLikeData(signature)!;
        if (tag.Kind != Kind.JSDocCallbackTag)
        {
            signatureData.TypeParameters = GatherTypeParameters(jsDoc, typedefOrCallback: false);
        }

        var parameters = new List<Node>();
        NodeList jsParameters = jsSignature.Parameters
            ?? throw new InvalidOperationException("JSDoc signature parameters were not parsed");
        Node[]? jsParameterNodes = jsParameters.Nodes;
        if (jsParameterNodes is not null)
        {
            for (int parameterIndex = 0; parameterIndex < jsParameterNodes.Length; parameterIndex++)
            {
                Node param = jsParameterNodes[parameterIndex];
                Node? parameter = null;
                if (param.Kind == Kind.JSDocThisTag)
                {
                    var thisTag = (JSDocThisTag)param;
                    Node thisIdent = Factory.NewIdentifier("this");
                    thisIdent.Loc = thisTag.Loc;
                    thisIdent.Flags = ContextFlags | NodeFlags.Reparsed;
                    parameter = Factory.NewParameterDeclaration(
                        modifiers: null,
                        dotDotDotToken: null,
                        thisIdent,
                        questionToken: null,
                        typeNode: null,
                        initializer: null);
                    if (thisTag.TypeExpression is not null)
                    {
                        ((ParameterDeclaration)parameter).Type = AddDeepCloneReparse(
                            GetJSDocTypeExpressionInner(thisTag.TypeExpression));
                    }
                }
                else if (param.Kind is Kind.JSDocParameterTag or Kind.JSDocPropertyTag)
                {
                    var jsParam = (JSDocParameterOrPropertyTag)param;
                    if (jsParam.Name is not null && jsParam.Name.Kind == Kind.QualifiedName)
                    {
                        continue;
                    }

                    Node? dotDotDotToken = null;
                    Node? paramType = null;
                    if (jsParam.TypeExpression is not null)
                    {
                        Node? innerType = GetJSDocTypeExpressionInner(jsParam.TypeExpression);
                        if (innerType is not null && innerType.Kind == Kind.JSDocVariadicType)
                        {
                            dotDotDotToken = Factory.NewToken(Kind.DotDotDotToken);
                            dotDotDotToken.Loc = jsParam.Loc;
                            dotDotDotToken.Flags = ContextFlags | NodeFlags.Reparsed;
                            paramType = ReparseJSDocTypeLiteral(((JSDocVariadicType)innerType).Type);
                        }
                        else
                        {
                            paramType = ReparseJSDocTypeLiteral(innerType);
                        }
                    }

                    Node? name = jsParam.Name;
                    if (name is Identifier identifier && !ScannerClass.IsValidIdentifier(identifier.Text))
                    {
                        var result = new StringBuilder();
                        bool first = true;
                        foreach (Rune rune in identifier.Text.EnumerateRunes())
                        {
                            if (first)
                            {
                                result.Append(ScannerClass.IsIdentifierStart(rune.Value) ? rune.ToString() : "_");
                                first = false;
                            }
                            else
                            {
                                result.Append(ScannerClass.IsIdentifierPart(rune.Value) ? rune.ToString() : "_");
                            }
                        }

                        if (result.Length == 0)
                        {
                            result.Append('_');
                            result.Append(parameterIndex.ToString(CultureInfo.InvariantCulture));
                        }

                        name = AddTransformedReparse(Factory.NewIdentifier(result.ToString()), name);
                    }
                    else
                    {
                        name = AddDeepCloneReparse(name);
                    }

                    parameter = Factory.NewParameterDeclaration(
                        modifiers: null,
                        dotDotDotToken,
                        name,
                        MakeQuestionIfOptional(jsParam),
                        paramType,
                        initializer: null);
                }

                if (parameter is null)
                {
                    throw new InvalidOperationException("Unexpected JSDoc signature parameter kind " + param.KindString());
                }

                FinishReparsedNode(parameter, param);
                parameters.Add(parameter);
                ReparseJSDocComment(parameter, param);
            }
        }

        signatureData.Parameters = NewNodeList(jsParameters.Loc, parameters.ToArray());
        if (jsSignature.Type is JSDocReturnTag { TypeExpression: not null } returnTag)
        {
            signatureData.Type = AddDeepCloneReparse(GetJSDocTypeExpressionInner(returnTag.TypeExpression));
        }

        Node location = tag.Kind == Kind.JSDocOverloadTag
            ? NodeAccessors.TagName(tag)!
            : jsSignatureNode;
        FinishReparsedNode(signature, location);
        return signature;
    }

    /// <summary>Reparses a JSDoc type literal into a real type literal or recursively clones another type.</summary>
    private Node? ReparseJSDocTypeLiteral(Node? typeNode)
    {
        if (typeNode is null)
        {
            return null;
        }

        if (typeNode.Kind == Kind.JSDocTypeLiteral)
        {
            var jsTypeLiteral = (JSDocTypeLiteral)typeNode;
            bool isArrayType = jsTypeLiteral.IsArrayType;
            var properties = new List<Node>();
            Node[]? propertyTags = jsTypeLiteral.JSDocPropertyTags;
            if (propertyTags is not null)
            {
                foreach (Node prop in propertyTags)
                {
                    if (prop.Kind is not (Kind.JSDocPropertyTag or Kind.JSDocParameterTag))
                    {
                        continue;
                    }

                    var jsProp = (JSDocParameterOrPropertyTag)prop;
                    Node? name = jsProp.Name;
                    if (name is not null && name.Kind == Kind.QualifiedName)
                    {
                        name = ((QualifiedName)name).Right;
                    }

                    if (name is Identifier identifierName && !ScannerClass.IsValidIdentifier(identifierName.Text))
                    {
                        name = AddTransformedReparse(
                            Factory.NewStringLiteral(identifierName.Text, TokenFlags.None),
                            name);
                    }
                    else
                    {
                        name = AddDeepCloneReparse(name);
                    }

                    Node property = Factory.NewPropertySignatureDeclaration(
                        modifiers: null,
                        name,
                        MakeQuestionIfOptional(jsProp),
                        typeNode: null,
                        initializer: null);
                    if (jsProp.TypeExpression is not null)
                    {
                        ((PropertySignatureDeclaration)property).Type = ReparseJSDocTypeLiteral(
                            GetJSDocTypeExpressionInner(jsProp.TypeExpression));
                    }

                    FinishReparsedNode(property, prop);
                    properties.Add(property);
                    ReparseJSDocComment(property, prop);
                }
            }

            Node result = Factory.NewTypeLiteralNode(NewNodeList(jsTypeLiteral.Loc, properties.ToArray()));
            if (isArrayType)
            {
                FinishReparsedNode(result, jsTypeLiteral);
                result = Factory.NewArrayTypeNode(result);
            }

            FinishReparsedNode(result, jsTypeLiteral);
            return result;
        }

        return AddDeepCloneReparse(typeNode);
    }

    /// <summary>Clones a JSDoc tag comment onto a reparsed host node and records it in the JSDoc cache.</summary>
    private void ReparseJSDocComment(Node node, Node tag)
    {
        NodeList? comment = NodeAccessors.CommentList(tag);
        if (comment is null)
        {
            return;
        }

        NodeList newComment = Factory.NewNodeList(
            comment.Nodes is null
                ? null
                : comment.Nodes.Select(node => DeepCloneReparse(node)!).ToArray());
        newComment.Loc = comment.Loc;
        Node propJSDoc = Factory.NewJSDoc(newComment, tags: null);
        FinishReparsedNode(propJSDoc, tag);
        propJSDoc.Parent = node;
        _jsdocInfos.Add((node, [propJSDoc]));
        node.Flags |= NodeFlags.HasJSDoc;
    }

    /// <summary>Collects JSDoc template tags into reparsed type parameter declarations.</summary>
    private NodeList? GatherTypeParameters(Node jsDocNode, bool typedefOrCallback)
    {
        var jsDoc = (JSDoc)jsDocNode;
        Node[]? tags = jsDoc.Tags?.Nodes;
        if (tags is null)
        {
            return null;
        }

        List<Node>? typeParameters = null;
        int pos = -1;
        int endPos = -1;
        bool firstTemplate = true;
        foreach (Node tag in tags)
        {
            if (!typedefOrCallback && tag.Kind is Kind.JSDocTypedefTag or Kind.JSDocCallbackTag)
            {
                return null;
            }

            if (tag.Kind != Kind.JSDocTemplateTag)
            {
                continue;
            }

            if (firstTemplate)
            {
                pos = tag.Pos();
                firstTemplate = false;
            }

            endPos = tag.End();
            var templateTag = (JSDocTemplateTag)tag;
            Node? constraint = templateTag.Constraint;
            bool firstTypeParameter = true;
            Node[]? tagTypeParameters = templateTag.TypeParameters?.Nodes;
            if (tagTypeParameters is not null)
            {
                foreach (Node tp in tagTypeParameters)
                {
                    Node reparse;
                    if (constraint is not null && firstTypeParameter)
                    {
                        var declaration = (TypeParameterDeclaration)tp;
                        reparse = Factory.NewTypeParameterDeclaration(
                            DeepCloneReparseModifiers(declaration.Modifiers),
                            AddDeepCloneReparse(CheckNonIdentifierName(declaration.Name)),
                            AddDeepCloneReparse(GetJSDocTypeExpressionInner(constraint)),
                            expression: null,
                            AddDeepCloneReparse(declaration.DefaultType));
                        FinishReparsedNode(reparse, tp);
                    }
                    else
                    {
                        reparse = AddDeepCloneReparse(tp)!;
                    }

                    (typeParameters ??= []).Add(reparse);
                    firstTypeParameter = false;
                }
            }
        }

        return typeParameters is null or { Count: 0 }
            ? null
            : NewNodeList(new TextRange(pos, endPos), typeParameters.ToArray());
    }

    /// <summary>Gets the inner type of a parsed JSDoc type expression node.</summary>
    private static Node? GetJSDocTypeExpressionInner(Node? typeExpression)
    {
        return typeExpression is JSDocTypeExpression expression ? expression.Type : null;
    }

    /// <summary>Creates the upstream incremental non-synthetic deep-clone visitor.</summary>
    private NodeVisitor CreateDeepCloneReparseVisitor()
    {
        NodeVisitor? visitor = null;
        visitor = new NodeVisitor(
            node =>
            {
                if (node is null)
                {
                    return null;
                }

                Node? visited = visitor!.VisitEachChild(node);
                return !ReferenceEquals(visited, node) ? visited : node.Clone(Factory);
            },
            Factory,
            new NodeVisitorHooks
            {
                VisitNodes = (nodes, currentVisitor) =>
                {
                    if (nodes is null)
                    {
                        return null;
                    }

                    NodeList? visited = currentVisitor.VisitNodes(nodes);
                    return ReferenceEquals(visited, nodes) ? nodes.Clone(currentVisitor.Factory) : visited;
                },
                VisitModifiers = (nodes, currentVisitor) =>
                {
                    if (nodes is null)
                    {
                        return null;
                    }

                    ModifierList? visited = currentVisitor.VisitModifiers(nodes);
                    return ReferenceEquals(visited, nodes) ? nodes.Clone(currentVisitor.Factory) : visited;
                },
            });
        return visitor;
    }

    /// <summary>Deep-clones a node for reparsing, marks it reparsed, and establishes descendant parents.</summary>
    private Node? DeepCloneReparse(Node? node)
    {
        if (node is null)
        {
            return null;
        }

        Node? clone = CreateDeepCloneReparseVisitor().VisitNode(node);
        if (clone is not null)
        {
            SetParentInChildren(clone);
            clone.Flags |= NodeFlags.Reparsed;
        }

        return clone;
    }

    /// <summary>Deep-clones a modifier list for reparsing without adding individual modifiers to the clone log.</summary>
    private ModifierList? DeepCloneReparseModifiers(ModifierList? modifiers)
    {
        return CreateDeepCloneReparseVisitor().VisitModifiers(modifiers);
    }

    /// <summary>Recursively assigns each descendant's parent, leaving the root's parent unchanged.</summary>
    private static void SetParentInChildren(Node node)
    {
        static void Visit(Node current, Node? parent)
        {
            if (parent is not null)
            {
                current.Parent = parent;
            }

            current.ForEachChild(child =>
            {
                Visit(child, current);
                return false;
            });
        }

        Visit(node, parent: null);
    }
}
