// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream file: .reference/TypeScript/tsc/internal/parser/reparser.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: ports hosted JSDoc tag reparsing, host discovery, casts, modifiers,
// heritage clauses, and JSDoc namespace wrapping to C# parser partials.

using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using AstHelpers = TypeScriptCS.Ast.Ast;

namespace TypeScriptCS.Parser;

internal partial class Parser
{
    /// <summary>Applies a JSDoc tag to its hosting JavaScript AST node, preserving upstream mutation order.</summary>
    private void ReparseHosted(Node tag, Node parent, Node jsDoc)
    {
        switch (tag.Kind)
        {
            case Kind.JSDocTypeTag:
            {
                var typeTag = (JSDocTypeTag)tag;
                Node? tagTypeExpression = typeTag.TypeExpression;
                switch (parent)
                {
                    case VariableStatement variableStatement:
                        if (tagTypeExpression is not null
                            && variableStatement.DeclarationList is VariableDeclarationList declarationList
                            && declarationList.Declarations?.Nodes is { } declarations)
                        {
                            foreach (Node declarationNode in declarations)
                            {
                                if (declarationNode is VariableDeclaration declaration
                                    && declaration.Type is null)
                                {
                                    declaration.Type = AddDeepCloneReparse(
                                        GetJSDocTypeExpressionInner(tagTypeExpression));
                                    FinishMutatedNode(declaration);
                                    return;
                                }
                            }
                        }

                        break;
                    case VariableDeclaration variableDeclaration:
                        if (variableDeclaration.Type is null && tagTypeExpression is not null)
                        {
                            variableDeclaration.Type = AddDeepCloneReparse(
                                GetJSDocTypeExpressionInner(tagTypeExpression));
                            FinishMutatedNode(variableDeclaration);
                            return;
                        }

                        break;
                    case ExportAssignment exportAssignment:
                        if (exportAssignment.Type is null && tagTypeExpression is not null)
                        {
                            exportAssignment.Type = AddDeepCloneReparse(
                                GetJSDocTypeExpressionInner(tagTypeExpression));
                            FinishMutatedNode(exportAssignment);
                            return;
                        }

                        break;
                    case PropertyDeclaration propertyDeclaration:
                        if (propertyDeclaration.Type is null && tagTypeExpression is not null)
                        {
                            propertyDeclaration.Type = AddDeepCloneReparse(
                                GetJSDocTypeExpressionInner(tagTypeExpression));
                            FinishMutatedNode(propertyDeclaration);
                            return;
                        }

                        break;
                    case PropertyAssignment propertyAssignment:
                        if (propertyAssignment.Type is null && tagTypeExpression is not null)
                        {
                            propertyAssignment.Type = AddDeepCloneReparse(
                                GetJSDocTypeExpressionInner(tagTypeExpression));
                            FinishMutatedNode(propertyAssignment);
                            return;
                        }

                        break;
                    case ShorthandPropertyAssignment shorthandProperty:
                        if (shorthandProperty.Type is null && tagTypeExpression is not null)
                        {
                            shorthandProperty.Type = AddDeepCloneReparse(
                                GetJSDocTypeExpressionInner(tagTypeExpression));
                            FinishMutatedNode(shorthandProperty);
                            return;
                        }

                        break;
                    case GetAccessorDeclaration getAccessor:
                        IFunctionLikeBase getAccessorData = NodeAccessors.FunctionLikeData(getAccessor)!;
                        if (getAccessorData.Type is null && tagTypeExpression is not null)
                        {
                            getAccessorData.Type = AddDeepCloneReparse(
                                GetJSDocTypeExpressionInner(tagTypeExpression));
                            FinishMutatedNode(getAccessor);
                            return;
                        }

                        break;
                    case ParameterDeclaration parameter:
                        if (parameter.Type is null && tagTypeExpression is not null)
                        {
                            parameter.Type = ReparseJSDocTypeLiteral(
                                GetJSDocTypeExpressionInner(tagTypeExpression));
                            FinishMutatedNode(parameter);
                            return;
                        }

                        break;
                    case ExpressionStatement { Expression: BinaryExpression binaryExpression }:
                        if (AstHelpers.GetAssignmentDeclarationKind(binaryExpression) != JSDeclarationKind.None
                            && tagTypeExpression is not null)
                        {
                            binaryExpression.Type = AddDeepCloneReparse(
                                GetJSDocTypeExpressionInner(tagTypeExpression));
                            FinishMutatedNode(binaryExpression);
                            return;
                        }

                        break;
                    case ReturnStatement returnStatement:
                        if (returnStatement.Expression is not null && tagTypeExpression is not null)
                        {
                            returnStatement.Expression = MakeNewCast(
                                AddDeepCloneReparse(GetJSDocTypeExpressionInner(tagTypeExpression)),
                                returnStatement.Expression,
                                isAssertion: true);
                            FinishMutatedNode(returnStatement);
                            return;
                        }

                        break;
                    case ParenthesizedExpression parenthesizedExpression:
                        if (parenthesizedExpression.Expression is not null && tagTypeExpression is not null)
                        {
                            parenthesizedExpression.Expression = MakeNewCast(
                                AddDeepCloneReparse(GetJSDocTypeExpressionInner(tagTypeExpression)),
                                parenthesizedExpression.Expression,
                                isAssertion: true);
                            FinishMutatedNode(parenthesizedExpression);
                            return;
                        }

                        break;
                }

                Node? functionLikeHost = GetFunctionLikeHost(parent);
                if (functionLikeHost is not null)
                {
                    IFunctionLikeBase functionData = NodeAccessors.FunctionLikeData(functionLikeHost)!;
                    Node[]? parameters = functionData.Parameters?.Nodes;
                    bool noTypedParams = parameters is null
                        || parameters.All(parameter => NodeAccessors.Type(parameter) is null);
                    if (functionData.TypeParameters is null
                        && functionData.Type is null
                        && noTypedParams
                        && tagTypeExpression is not null)
                    {
                        functionData.FullSignature = AddDeepCloneReparse(
                            GetJSDocTypeExpressionInner(tagTypeExpression));
                        FinishMutatedNode(functionLikeHost);
                    }
                }

                break;
            }
            case Kind.JSDocSatisfiesTag:
            {
                var satisfiesTag = (JSDocSatisfiesTag)tag;
                Node? tagTypeExpression = satisfiesTag.TypeExpression;
                Node? innerType = GetJSDocTypeExpressionInner(tagTypeExpression);
                switch (parent)
                {
                    case VariableStatement variableStatement:
                        if (tagTypeExpression is not null
                            && variableStatement.DeclarationList is VariableDeclarationList declarationList
                            && declarationList.Declarations?.Nodes is { } declarations)
                        {
                            foreach (Node declarationNode in declarations)
                            {
                                if (declarationNode is VariableDeclaration { Initializer: not null } declaration)
                                {
                                    declaration.Initializer = MakeNewCast(
                                        AddDeepCloneReparse(innerType),
                                        declaration.Initializer,
                                        isAssertion: false);
                                    FinishMutatedNode(declaration);
                                    break;
                                }
                            }
                        }

                        break;
                    case VariableDeclaration variableDeclaration:
                        if (variableDeclaration.Initializer is not null && tagTypeExpression is not null)
                        {
                            variableDeclaration.Initializer = MakeNewCast(
                                AddDeepCloneReparse(innerType),
                                variableDeclaration.Initializer,
                                isAssertion: false);
                            FinishMutatedNode(variableDeclaration);
                        }

                        break;
                    case PropertyDeclaration propertyDeclaration:
                        if (propertyDeclaration.Initializer is not null && tagTypeExpression is not null)
                        {
                            propertyDeclaration.Initializer = MakeNewCast(
                                AddDeepCloneReparse(innerType),
                                propertyDeclaration.Initializer,
                                isAssertion: false);
                            FinishMutatedNode(propertyDeclaration);
                        }

                        break;
                    case PropertyAssignment propertyAssignment:
                        if (propertyAssignment.Initializer is not null && tagTypeExpression is not null)
                        {
                            propertyAssignment.Initializer = MakeNewCast(
                                AddDeepCloneReparse(innerType),
                                propertyAssignment.Initializer,
                                isAssertion: false);
                            FinishMutatedNode(propertyAssignment);
                        }

                        break;
                    case ShorthandPropertyAssignment shorthandProperty:
                        if (shorthandProperty.ObjectAssignmentInitializer is not null
                            && tagTypeExpression is not null)
                        {
                            shorthandProperty.ObjectAssignmentInitializer = MakeNewCast(
                                AddDeepCloneReparse(innerType),
                                shorthandProperty.ObjectAssignmentInitializer,
                                isAssertion: false);
                            FinishMutatedNode(shorthandProperty);
                        }

                        break;
                    case ReturnStatement returnStatement:
                        if (returnStatement.Expression is not null && tagTypeExpression is not null)
                        {
                            returnStatement.Expression = MakeNewCast(
                                AddDeepCloneReparse(innerType),
                                returnStatement.Expression,
                                isAssertion: false);
                            FinishMutatedNode(returnStatement);
                        }

                        break;
                    case ParenthesizedExpression parenthesizedExpression:
                        if (parenthesizedExpression.Expression is not null && tagTypeExpression is not null)
                        {
                            parenthesizedExpression.Expression = MakeNewCast(
                                AddDeepCloneReparse(innerType),
                                parenthesizedExpression.Expression,
                                isAssertion: false);
                            FinishMutatedNode(parenthesizedExpression);
                        }

                        break;
                    case ExportAssignment exportAssignment:
                        if (exportAssignment.Expression is not null && tagTypeExpression is not null)
                        {
                            exportAssignment.Expression = MakeNewCast(
                                AddDeepCloneReparse(innerType),
                                exportAssignment.Expression,
                                isAssertion: false);
                            FinishMutatedNode(exportAssignment);
                        }

                        break;
                    case ExpressionStatement { Expression: BinaryExpression binaryExpression }:
                        if (AstHelpers.GetAssignmentDeclarationKind(binaryExpression) != JSDeclarationKind.None
                            && tagTypeExpression is not null)
                        {
                            binaryExpression.Right = MakeNewCast(
                                AddDeepCloneReparse(innerType),
                                binaryExpression.Right,
                                isAssertion: false);
                            FinishMutatedNode(binaryExpression);
                        }

                        break;
                }

                break;
            }
            case Kind.JSDocTemplateTag:
            {
                Node? functionLikeHost = GetFunctionLikeHost(parent);
                if (functionLikeHost is not null)
                {
                    IFunctionLikeBase functionData = NodeAccessors.FunctionLikeData(functionLikeHost)!;
                    if (functionData.TypeParameters is null && functionData.FullSignature is null)
                    {
                        functionData.TypeParameters = GatherTypeParameters(jsDoc, typedefOrCallback: false);
                        FinishMutatedNode(functionLikeHost);
                    }
                }
                else if (parent is ClassDeclaration classDeclaration)
                {
                    if (classDeclaration.TypeParameters is null)
                    {
                        classDeclaration.TypeParameters = GatherTypeParameters(jsDoc, typedefOrCallback: false);
                        FinishMutatedNode(classDeclaration);
                    }
                }
                else if (parent is ClassExpression classExpression)
                {
                    if (classExpression.TypeParameters is null)
                    {
                        classExpression.TypeParameters = GatherTypeParameters(jsDoc, typedefOrCallback: false);
                        FinishMutatedNode(classExpression);
                    }
                }

                break;
            }
            case Kind.JSDocParameterTag:
            {
                Node? functionLikeHost = GetFunctionLikeHost(parent);
                if (functionLikeHost is not null
                    && NodeAccessors.FunctionLikeData(functionLikeHost)!.FullSignature is null)
                {
                    var parameterTag = (JSDocParameterOrPropertyTag)tag;
                    ParameterDeclaration? parameter = FindMatchingParameter(functionLikeHost, parameterTag, jsDoc);
                    if (parameter is not null)
                    {
                        if (parameter.Type is null && parameterTag.TypeExpression is not null)
                        {
                            parameter.Type = ReparseJSDocTypeLiteral(
                                GetJSDocTypeExpressionInner(parameterTag.TypeExpression));
                        }

                        if (parameter.QuestionToken is null)
                        {
                            Node? question = MakeQuestionIfOptional(parameterTag);
                            if (question is not null)
                            {
                                parameter.QuestionToken = question;
                            }
                        }

                        FinishMutatedNode(parameter);
                    }
                }

                break;
            }
            case Kind.JSDocThisTag:
            {
                Node? functionLikeHost = GetFunctionLikeHost(parent);
                if (functionLikeHost is not null)
                {
                    IFunctionLikeBase functionData = NodeAccessors.FunctionLikeData(functionLikeHost)!;
                    Node[] parameters = functionData.Parameters?.Nodes ?? [];
                    Node? firstName = parameters.Length == 0 ? null : NodeAccessors.Name(parameters[0]);
                    bool hasThisParameter = parameters.Length != 0
                        && (firstName?.Kind == Kind.ThisKeyword
                            || firstName is not null && AstHelpers.IsThisIdentifier(firstName));
                    if (!hasThisParameter)
                    {
                        var thisTag = (JSDocThisTag)tag;
                        Node thisParameter = Factory.NewParameterDeclaration(
                            modifiers: null,
                            dotDotDotToken: null,
                            Factory.NewIdentifier("this"),
                            questionToken: null,
                            typeNode: null,
                            initializer: null);
                        if (thisTag.TypeExpression is not null)
                        {
                            ((ParameterDeclaration)thisParameter).Type = AddDeepCloneReparse(
                                GetJSDocTypeExpressionInner(thisTag.TypeExpression));
                        }

                        FinishReparsedNode(thisParameter, NodeAccessors.TagName(tag)!);
                        Node[] newParameters = new Node[parameters.Length + 1];
                        newParameters[0] = thisParameter;
                        Array.Copy(parameters, 0, newParameters, 1, parameters.Length);
                        NodeList parameterList = functionData.Parameters
                            ?? throw new InvalidOperationException("Function-like host has no parameter list");
                        functionData.Parameters = NewNodeList(parameterList.Loc, newParameters);
                        FinishMutatedNode(functionLikeHost);
                    }
                }

                break;
            }
            case Kind.JSDocReturnTag:
            {
                Node? functionLikeHost = GetFunctionLikeHost(parent);
                if (functionLikeHost is not null
                    && NodeAccessors.FunctionLikeData(functionLikeHost)!.FullSignature is null)
                {
                    IFunctionLikeBase functionData = NodeAccessors.FunctionLikeData(functionLikeHost)!;
                    Node? tagTypeExpression = ((JSDocReturnTag)tag).TypeExpression;
                    if (functionData.Type is null && tagTypeExpression is not null)
                    {
                        functionData.Type = AddDeepCloneReparse(
                            GetJSDocTypeExpressionInner(tagTypeExpression));
                        FinishMutatedNode(functionLikeHost);
                    }
                }

                break;
            }
            case Kind.JSDocReadonlyTag:
            case Kind.JSDocPrivateTag:
            case Kind.JSDocPublicTag:
            case Kind.JSDocProtectedTag:
            case Kind.JSDocOverrideTag:
            {
                if (parent is ExpressionStatement expressionStatement && expressionStatement.Expression is not null)
                {
                    parent = expressionStatement.Expression;
                }

                bool isMethodOrAccessor = parent.Kind is Kind.MethodDeclaration or Kind.GetAccessor or Kind.SetAccessor;
                if (isMethodOrAccessor
                    && (ParsingContexts & TypeScriptCS.Parser.ParsingContexts.ObjectLiteralMembers) != 0)
                {
                    return;
                }

                if (isMethodOrAccessor
                    || parent.Kind is Kind.PropertyDeclaration or Kind.Constructor or Kind.BinaryExpression)
                {
                    Kind keyword = tag.Kind switch
                    {
                        Kind.JSDocReadonlyTag => Kind.ReadonlyKeyword,
                        Kind.JSDocPrivateTag => Kind.PrivateKeyword,
                        Kind.JSDocPublicTag => Kind.PublicKeyword,
                        Kind.JSDocProtectedTag => Kind.ProtectedKeyword,
                        _ => Kind.OverrideKeyword,
                    };
                    Node modifier = Factory.NewToken(keyword);
                    modifier.Loc = tag.Loc;
                    modifier.Flags = ContextFlags | NodeFlags.Reparsed;
                    ModifierList? parentModifiers = NodeAccessors.Modifiers(parent);
                    Node[] nodes;
                    TextRange loc;
                    if (parentModifiers is null)
                    {
                        nodes = [modifier];
                        loc = tag.Loc;
                    }
                    else
                    {
                        nodes = AppendNode(parentModifiers.Nodes, modifier);
                        loc = parentModifiers.Loc;
                    }

                    ModifierList modifiers = NewModifierList(loc, nodes);
                    switch (parent)
                    {
                        case MethodDeclaration methodDeclaration:
                            methodDeclaration.Modifiers = modifiers;
                            break;
                        case GetAccessorDeclaration getAccessor:
                            getAccessor.Modifiers = modifiers;
                            break;
                        case SetAccessorDeclaration setAccessor:
                            setAccessor.Modifiers = modifiers;
                            break;
                        case PropertyDeclaration propertyDeclaration:
                            propertyDeclaration.Modifiers = modifiers;
                            break;
                        case ConstructorDeclaration constructorDeclaration:
                            constructorDeclaration.Modifiers = modifiers;
                            break;
                        case BinaryExpression binaryExpression:
                            binaryExpression.Modifiers = modifiers;
                            break;
                    }

                    FinishMutatedNode(parent);
                }

                break;
            }
            case Kind.JSDocImplementsTag:
            {
                IClassLikeBase? classData = NodeAccessors.ClassLikeData(parent);
                if (classData is not null)
                {
                    var implementsTag = (JSDocImplementsTag)tag;
                    Node className = implementsTag.ClassName!;
                    Node[]? heritageClauses = classData.HeritageClauses?.Nodes;
                    if (heritageClauses is not null)
                    {
                        foreach (Node clauseNode in heritageClauses)
                        {
                            if (clauseNode is HeritageClause { Token: Kind.ImplementsKeyword } implementsClause)
                            {
                                NodeList types = implementsClause.Types
                                    ?? throw new InvalidOperationException("Implements clause has no type list");
                                types.Nodes = AppendNode(types.Nodes, AddDeepCloneReparse(className)!);
                                FinishMutatedNode(implementsClause);
                                return;
                            }
                        }
                    }

                    NodeList typesList = NewNodeList(
                        className.Loc,
                        [AddDeepCloneReparse(className)!]);
                    Node heritageClause = Factory.NewHeritageClause(Kind.ImplementsKeyword, typesList);
                    FinishReparsedNode(heritageClause, className);
                    if (classData.HeritageClauses is null)
                    {
                        classData.HeritageClauses = NewNodeList(className.Loc, [heritageClause]);
                    }
                    else
                    {
                        classData.HeritageClauses.Nodes = AppendNode(
                            classData.HeritageClauses.Nodes,
                            heritageClause);
                    }

                    FinishMutatedNode(parent);
                }

                break;
            }
            case Kind.JSDocAugmentsTag:
            {
                IClassLikeBase? classData = NodeAccessors.ClassLikeData(parent);
                Node[]? heritageClauses = classData?.HeritageClauses?.Nodes;
                if (heritageClauses is not null)
                {
                    foreach (Node clauseNode in heritageClauses)
                    {
                        if (clauseNode is not HeritageClause { Token: Kind.ExtendsKeyword } extendsClause)
                        {
                            continue;
                        }

                        if (extendsClause.Types?.Nodes is { Length: 1 } extendsTypes)
                        {
                            var target = (ExpressionWithTypeArguments)extendsTypes[0];
                            var source = (TypeReferenceNode)((JSDocAugmentsTag)tag).ClassName!;
                            if (target.TypeArguments is null
                                && source.TypeArguments is not null
                                && target.Expression is not null
                                && target.Expression.Kind != Kind.NullKeyword
                                && (!AstHelpers.IsEntityNameExpression(target.Expression)
                                    || IsSameEntityName(target.Expression, source.TypeName!)))
                            {
                                SetReparsedTypeArguments(target, source.TypeArguments);
                            }
                        }

                        break;
                    }
                }

                break;
            }
        }
    }

    private static bool IsSameEntityName(Node expression, Node name)
    {
        if (expression.Kind == Kind.Identifier && name.Kind == Kind.Identifier)
        {
            return NodeAccessors.Text(expression) == NodeAccessors.Text(name);
        }

        if (expression is PropertyAccessExpression propertyAccess
            && name is QualifiedName qualifiedName)
        {
            return propertyAccess.Name is not null
                && qualifiedName.Right is not null
                && NodeAccessors.Text(propertyAccess.Name) == NodeAccessors.Text(qualifiedName.Right)
                && propertyAccess.Expression is not null
                && qualifiedName.Left is not null
                && IsSameEntityName(propertyAccess.Expression, qualifiedName.Left);
        }

        return false;
    }

    /// <summary>Clones type arguments onto an extends heritage type reference and finishes the mutation.</summary>
    private void SetReparsedTypeArguments(ExpressionWithTypeArguments target, NodeList source)
    {
        Node[]? sourceNodes = source.Nodes;
        var typeArguments = new Node[sourceNodes?.Length ?? 0];
        for (int index = 0; index < typeArguments.Length; index++)
        {
            typeArguments[index] = AddDeepCloneReparse(sourceNodes![index])!;
        }

        target.TypeArguments = NewNodeList(source.Loc, typeArguments);
        FinishMutatedNode(target);
    }

    /// <summary>Creates a reparsed question token for bracketed or explicitly optional JSDoc parameters.</summary>
    private Node? MakeQuestionIfOptional(JSDocParameterOrPropertyTag parameter)
    {
        Node? innerType = GetJSDocTypeExpressionInner(parameter.TypeExpression);
        if (parameter.IsBracketed || innerType?.Kind == Kind.JSDocOptionalType)
        {
            Node questionToken = Factory.NewToken(Kind.QuestionToken);
            questionToken.Loc = parameter.Loc;
            questionToken.Flags = ContextFlags | NodeFlags.Reparsed;
            return questionToken;
        }

        return null;
    }

    /// <summary>Finds the real function parameter corresponding to a JSDoc parameter tag.</summary>
    private static ParameterDeclaration? FindMatchingParameter(
        Node fun,
        JSDocParameterOrPropertyTag parameterTag,
        Node jsDocNode)
    {
        int tagIndex = -1;
        int paramCount = -1;
        Node[]? jsDocTags = ((JSDoc)jsDocNode).Tags?.Nodes;
        if (jsDocTags is not null)
        {
            foreach (Node candidate in jsDocTags)
            {
                if (candidate.Kind == Kind.JSDocParameterTag)
                {
                    paramCount++;
                    if (ReferenceEquals(candidate, parameterTag))
                    {
                        tagIndex = paramCount;
                        break;
                    }
                }
            }
        }

        Node[]? parameters = NodeAccessors.FunctionLikeData(fun)?.Parameters?.Nodes;
        if (parameters is null)
        {
            return null;
        }

        for (int parameterIndex = 0; parameterIndex < parameters.Length; parameterIndex++)
        {
            if (parameters[parameterIndex] is not ParameterDeclaration parameter)
            {
                continue;
            }

            Node? parameterName = parameter.Name;
            if (parameterName is not null && parameterName.Kind == Kind.Identifier)
            {
                if (parameterTag.Name is not null
                    && parameterTag.Name.Kind == Kind.Identifier
                    && (NodeAccessors.Text(parameterName) == NodeAccessors.Text(parameterTag.Name)
                        || parameterIndex == tagIndex && NodeAccessors.Text(parameterTag.Name).Length == 0))
                {
                    return parameter;
                }
            }
            else if (parameterIndex == tagIndex)
            {
                return parameter;
            }
        }

        return null;
    }

    private static Node? SkipSatisfiesExpressions(Node? node)
    {
        while (node is not null && node.Kind == Kind.SatisfiesExpression)
        {
            node = ((SatisfiesExpression)node).Expression;
        }

        return node;
    }

    /// <summary>Resolves a JSDoc host to the function-like declaration or initializer it annotates.</summary>
    private static Node? GetFunctionLikeHost(Node host)
    {
        Node? fun = host;
        switch (host)
        {
            case VariableStatement variableStatement:
                if (variableStatement.DeclarationList is VariableDeclarationList declarationList
                    && declarationList.Declarations?.Nodes is { Length: > 0 } declarations)
                {
                    fun = declarations[0] is VariableDeclaration declaration
                        ? declaration.Initializer
                        : null;
                }

                break;
            case PropertyAssignment propertyAssignment:
                fun = propertyAssignment.Initializer;
                break;
            case PropertyDeclaration propertyDeclaration:
                fun = propertyDeclaration.Initializer;
                break;
            case ExportAssignment exportAssignment:
                fun = exportAssignment.Expression;
                break;
            case ReturnStatement returnStatement:
                fun = returnStatement.Expression;
                break;
            case ExpressionStatement expressionStatement:
                fun = GetRightMostAssignedExpression(expressionStatement.Expression);
                break;
        }

        fun = SkipSatisfiesExpressions(fun);
        return fun is not null && AstHelpers.IsFunctionLikeKind(fun.Kind) ? fun : null;
    }

    private static Node? GetRightMostAssignedExpression(Node? node)
    {
        while (node is not null && AstHelpers.IsAssignmentExpression(node, excludeCompoundAssignment: false))
        {
            node = ((BinaryExpression)node).Right;
        }

        return node;
    }

    /// <summary>Wraps an expression in reparsed as- or satisfies- expression syntax.</summary>
    private Node MakeNewCast(Node? typeNode, Node? expression, bool isAssertion)
    {
        Node assert = isAssertion
            ? Factory.NewAsExpression(expression, typeNode)
            : Factory.NewSatisfiesExpression(expression, typeNode);
        FinishNodeWithEnd(assert, expression!.Pos(), expression.End());
        return assert;
    }

    /// <summary>Creates a reparsed export modifier list at the supplied source node's location.</summary>
    private ModifierList CreateExportModifier(Node locationNode)
    {
        Node exportModifier = Factory.NewToken(Kind.ExportKeyword);
        exportModifier.Loc = locationNode.Loc;
        exportModifier.Flags = ContextFlags | NodeFlags.Reparsed;
        return NewModifierList(locationNode.Loc, [exportModifier]);
    }

    /// <summary>Returns the innermost identifier of a dotted JSDoc namespace chain or the simple name itself.</summary>
    private static Node? GetInnermostNameOfJSDocNamespace(Node? fullName)
    {
        if (fullName is null)
        {
            return null;
        }

        while (fullName is ModuleDeclaration moduleDeclaration)
        {
            if (moduleDeclaration.Body is null)
            {
                return moduleDeclaration.Name;
            }

            fullName = moduleDeclaration.Body;
        }

        return fullName;
    }

    /// <summary>Wraps a reparsed declaration in nested namespace blocks for a dotted JSDoc name.</summary>
    private Node WrapInJSDocNamespace(Node? fullName, Node statement, bool nested)
    {
        if (fullName is not ModuleDeclaration moduleDeclaration)
        {
            return statement;
        }

        Node wrapped = WrapInJSDocNamespace(moduleDeclaration.Body, statement, nested: true);
        Node block = Factory.NewModuleBlock(NewNodeList(fullName.Loc, [wrapped]));
        FinishReparsedNode(block, fullName);
        ModifierList? modifiers = nested ? CreateExportModifier(fullName) : null;
        Node result = Factory.NewModuleDeclaration(
            modifiers,
            Kind.NamespaceKeyword,
            AddDeepCloneReparse(moduleDeclaration.Name),
            attributes: null,
            block);
        FinishReparsedNode(result, fullName);
        _reparsedClones.Add(result);
        return result;
    }

}
