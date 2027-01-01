// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/binder/binder.go (strict-mode checks and binding context helpers),
// tsc/internal/ast/utilities.go, and tsc/internal/scanner/scanner.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated to C# for TypeScriptCS; diagnostic text,
// context traversal, and flow-slot assignments match the upstream binder.

using TypeScriptCS.Ast;
using TypeScriptCS.Diagnostics;
using AstTools = TypeScriptCS.Ast.Ast;
using ScannerClass = TypeScriptCS.Scanner.Scanner;

namespace TypeScriptCS.Binder;

internal sealed partial class Binder
{
    internal static bool IsClassLike(Node node)
    {
        return node.Kind is Kind.ClassDeclaration or Kind.ClassExpression;
    }

    internal static bool IsBindingPattern(Node? node)
    {
        return node is not null && node.Kind is Kind.ObjectBindingPattern or Kind.ArrayBindingPattern;
    }

    internal static bool IsAsyncFunction(Node node)
    {
        return HasSyntacticModifier(node, ModifierFlags.Async) &&
            NodeAccessors.BodyData(node) is { Body: not null, AsteriskToken: null };
    }

    internal static bool IsParameterPropertyDeclaration(Node node, Node parent)
    {
        return node.Kind == Kind.Parameter &&
            HasSyntacticModifier(node, ModifierFlags.ParameterPropertyModifier) &&
            parent.Kind == Kind.Constructor;
    }

    internal static bool IsAutoAccessorPropertyDeclaration(Node node)
    {
        return node.Kind == Kind.PropertyDeclaration &&
            HasSyntacticModifier(node, ModifierFlags.Accessor);
    }

    internal static bool IsIdentifierName(Node node)
    {
        var parent = node.Parent;
        if (parent is null)
        {
            return false;
        }

        switch (parent.Kind)
        {
            case Kind.PropertyDeclaration:
            case Kind.PropertySignature:
            case Kind.MethodDeclaration:
            case Kind.MethodSignature:
            case Kind.GetAccessor:
            case Kind.SetAccessor:
            case Kind.EnumMember:
            case Kind.PropertyAssignment:
            case Kind.PropertyAccessExpression:
                return ReferenceEquals(NodeAccessors.Name(parent), node);

            case Kind.QualifiedName:
                return ReferenceEquals(((QualifiedName)parent).Right, node);

            case Kind.BindingElement:
                return ReferenceEquals(NodeAccessors.PropertyName(parent), node);

            case Kind.ImportSpecifier:
                return ReferenceEquals(NodeAccessors.PropertyName(parent), node);

            case Kind.ExportSpecifier:
            case Kind.JsxAttribute:
            case Kind.JsxSelfClosingElement:
            case Kind.JsxOpeningElement:
            case Kind.JsxClosingElement:
                return true;
        }

        return false;
    }

    internal static bool IsPartOfTypeQuery(Node node)
    {
        while (node.Kind is Kind.QualifiedName or Kind.Identifier)
        {
            node = node.Parent!;
        }

        return node.Kind == Kind.TypeQuery;
    }

    internal static bool IsDestructuringAssignment(Node node)
    {
        if (AstTools.IsBinaryExpression(node))
        {
            var binary = (BinaryExpression)node;
            if (binary.OperatorToken?.Kind == Kind.EqualsToken && binary.Left is not null)
            {
                return binary.Left.Kind is Kind.ObjectLiteralExpression or Kind.ArrayLiteralExpression;
            }
        }

        return false;
    }

    internal static bool IsDottedName(Node? node)
    {
        if (node is null)
        {
            return false;
        }

        switch (node.Kind)
        {
            case Kind.Identifier:
            case Kind.ThisKeyword:
            case Kind.SuperKeyword:
            case Kind.MetaProperty:
                return true;

            case Kind.PropertyAccessExpression:
            case Kind.ParenthesizedExpression:
                return IsDottedName(AstTools.GetExpression(node));
        }

        return false;
    }

    internal static bool IsPushOrUnshiftIdentifier(Node node)
    {
        var text = NodeAccessors.Text(node);
        return text == "push" || text == "unshift";
    }

    internal static bool IsAssignmentTarget(Node node)
    {
        return GetAssignmentTarget(node) is not null;
    }

    internal static Node? GetAssignmentTarget(Node node)
    {
        while (true)
        {
            var parent = node.Parent;
            if (parent is null)
            {
                throw new InvalidOperationException("nil parent in getAssignmentTarget");
            }

            switch (parent.Kind)
            {
                case Kind.BinaryExpression:
                    var binary = (BinaryExpression)parent;
                    return binary.OperatorToken is not null &&
                        AstTools.IsAssignmentOperator(binary.OperatorToken.Kind) &&
                        ReferenceEquals(binary.Left, node)
                            ? parent
                            : null;

                case Kind.PrefixUnaryExpression:
                    var prefix = (PrefixUnaryExpression)parent;
                    return prefix.Operator is Kind.PlusPlusToken or Kind.MinusMinusToken ? parent : null;

                case Kind.PostfixUnaryExpression:
                    var postfix = (PostfixUnaryExpression)parent;
                    return postfix.Operator is Kind.PlusPlusToken or Kind.MinusMinusToken ? parent : null;

                case Kind.ForInStatement:
                case Kind.ForOfStatement:
                    return ReferenceEquals(((ForInOrOfStatement)parent).Initializer, node) ? parent : null;

                case Kind.ParenthesizedExpression:
                case Kind.ArrayLiteralExpression:
                case Kind.SpreadElement:
                case Kind.NonNullExpression:
                    node = parent;
                    break;

                case Kind.SpreadAssignment:
                    node = parent.Parent!;
                    break;

                case Kind.ShorthandPropertyAssignment:
                    if (!ReferenceEquals(((ShorthandPropertyAssignment)parent).Name, node))
                    {
                        return null;
                    }

                    node = parent.Parent!;
                    break;

                case Kind.PropertyAssignment:
                    if (ReferenceEquals(((PropertyAssignment)parent).Name, node))
                    {
                        return null;
                    }

                    node = parent.Parent!;
                    break;

                default:
                    return null;
            }
        }
    }

    internal static bool IsPotentiallyExecutableNode(Node node)
    {
        if ((short)Kind.FirstStatement <= (short)node.Kind && (short)node.Kind <= (short)Kind.LastStatement)
        {
            if (AstTools.IsVariableStatement(node))
            {
                var declarationList = ((VariableStatement)node).DeclarationList!;
                if ((GetCombinedNodeFlags(declarationList) & NodeFlags.BlockScoped) != 0)
                {
                    return true;
                }

                var declarations = ((VariableDeclarationList)declarationList).Declarations?.Nodes;
                if (declarations is not null)
                {
                    foreach (var declaration in declarations)
                    {
                        if (declaration is not null && NodeAccessors.Initializer(declaration) is not null)
                        {
                            return true;
                        }
                    }
                }

                return false;
            }

            return true;
        }

        return false;
    }

    internal static Node? GetImmediatelyInvokedFunctionExpression(Node fn)
    {
        if (fn.Kind is Kind.FunctionExpression or Kind.ArrowFunction)
        {
            var previous = fn;
            var parent = fn.Parent;
            while (parent?.Kind == Kind.ParenthesizedExpression)
            {
                previous = parent;
                parent = parent.Parent;
            }

            if (parent is not null &&
                parent.Kind == Kind.CallExpression &&
                ReferenceEquals(((CallExpression)parent).Expression, previous))
            {
                return parent;
            }
        }

        return null;
    }

    internal static Node GetThisContainer(
        Node node,
        bool includeArrowFunctions,
        bool includeClassComputedPropertyName)
    {
        while (true)
        {
            node = node.Parent ?? throw new InvalidOperationException("nil parent in getThisContainer");
            switch (node.Kind)
            {
                case Kind.ComputedPropertyName:
                    if (includeClassComputedPropertyName &&
                        node.Parent?.Parent is { } containingClass &&
                        IsClassLike(containingClass))
                    {
                        return node;
                    }

                    node = node.Parent!.Parent!;
                    break;

                case Kind.Decorator:
                    if (node.Parent?.Kind == Kind.Parameter && node.Parent.Parent is { } classElement && IsClassElement(classElement))
                    {
                        node = node.Parent.Parent;
                    }
                    else if (node.Parent is not null && IsClassElement(node.Parent))
                    {
                        node = node.Parent;
                    }

                    break;

                case Kind.ArrowFunction:
                    if (includeArrowFunctions)
                    {
                        return node;
                    }

                    break;

                case Kind.FunctionDeclaration:
                case Kind.FunctionExpression:
                case Kind.ModuleDeclaration:
                case Kind.ClassStaticBlockDeclaration:
                case Kind.PropertyDeclaration:
                case Kind.PropertySignature:
                case Kind.MethodDeclaration:
                case Kind.MethodSignature:
                case Kind.Constructor:
                case Kind.GetAccessor:
                case Kind.SetAccessor:
                case Kind.CallSignature:
                case Kind.ConstructSignature:
                case Kind.IndexSignature:
                case Kind.EnumDeclaration:
                case Kind.SourceFile:
                    return node;
            }
        }
    }

    internal static bool IsInTopLevelContext(Node node)
    {
        if (AstTools.IsIdentifier(node) && node.Parent is not null)
        {
            var parent = node.Parent;
            if ((AstTools.IsClassDeclaration(parent) || AstTools.IsFunctionDeclaration(parent)) &&
                ReferenceEquals(NodeAccessors.Name(parent), node))
            {
                node = parent;
            }
        }

        var container = GetThisContainer(node, true, false);
        return AstTools.IsSourceFile(container);
    }

    internal static void SetFlowNode(Node node, FlowNode? flowNode)
    {
        var data = NodeAccessors.FlowNodeData(node);
        if (data is not null)
        {
            data.FlowNode = flowNode;
        }
    }

    internal static void SetReturnFlowNode(Node node, FlowNode returnFlowNode)
    {
        switch (node.Kind)
        {
            case Kind.Constructor:
                ((ConstructorDeclaration)node).ReturnFlowNode = returnFlowNode;
                break;

            case Kind.FunctionDeclaration:
                ((FunctionDeclaration)node).ReturnFlowNode = returnFlowNode;
                break;

            case Kind.FunctionExpression:
                ((FunctionExpression)node).ReturnFlowNode = returnFlowNode;
                break;

            case Kind.ClassStaticBlockDeclaration:
                ((ClassStaticBlockDeclaration)node).ReturnFlowNode = returnFlowNode;
                break;
        }
    }

    internal void CheckStrictModeFunctionName(Node node)
    {
        if ((node.Flags & NodeFlags.Ambient) == 0)
        {
            CheckStrictModeEvalOrArguments(node, NodeAccessors.Name(node));
        }
    }

    internal void CheckStrictModeBinaryExpression(Node node)
    {
        var expression = (BinaryExpression)node;
        if (expression.Left is not null &&
            expression.OperatorToken is not null &&
            AstTools.IsLeftHandSideExpression(expression.Left) &&
            AstTools.IsAssignmentOperator(expression.OperatorToken.Kind))
        {
            CheckStrictModeEvalOrArguments(node, expression.Left);
        }
    }

    internal void CheckStrictModeCatchClause(Node node)
    {
        var clause = (CatchClause)node;
        if (clause.VariableDeclaration is not null)
        {
            CheckStrictModeEvalOrArguments(
                node,
                ((VariableDeclaration)clause.VariableDeclaration).Name);
        }
    }

    internal void CheckStrictModeDeleteExpression(Node node)
    {
        var expression = ((DeleteExpression)node).Expression;
        if (expression?.Kind == Kind.Identifier)
        {
            ErrorOnNode(expression, DiagnosticMessages.XDeleteCannotBeCalledOnAnIdentifierInStrictMode);
        }
    }

    internal void CheckStrictModePostfixUnaryExpression(Node node)
    {
        CheckStrictModeEvalOrArguments(node, ((PostfixUnaryExpression)node).Operand);
    }

    internal void CheckStrictModePrefixUnaryExpression(Node node)
    {
        var expression = (PrefixUnaryExpression)node;
        if (expression.Operator is Kind.PlusPlusToken or Kind.MinusMinusToken)
        {
            CheckStrictModeEvalOrArguments(node, expression.Operand);
        }
    }

    internal void CheckStrictModeWithStatement(Node node)
    {
        ErrorOnFirstToken(node, DiagnosticMessages.XWithStatementsAreNotAllowedInStrictMode);
    }

    internal void CheckStrictModeLabeledStatement(Node node)
    {
        var data = (LabeledStatement)node;
        if (data.Statement is not null &&
            (AstTools.IsDeclarationStatementKind(data.Statement.Kind) || AstTools.IsVariableStatement(data.Statement)))
        {
            ErrorOnFirstToken(data.Label!, DiagnosticMessages.ALabelIsNotAllowedHere);
        }
    }

    internal void CheckStrictModeEvalOrArguments(Node contextNode, Node? name)
    {
        if (name is not null && IsEvalOrArgumentsIdentifier(name))
        {
            ErrorOnNode(
                name,
                GetStrictModeEvalOrArgumentsMessage(contextNode),
                NodeAccessors.Text(name));
        }
    }

    private Message GetStrictModeEvalOrArgumentsMessage(Node node)
    {
        if (IsClassLike(node) || GetContainingClass(node) is not null)
        {
            return DiagnosticMessages.CodeContainedInAClassIsEvaluatedInJavaScriptSStrictModeWhichDoesNotAllowThisUseOf0ForMoreInformationSeeHttpsColonSlashSlashdeveloperMozillaOrgSlashenUSSlashdocsSlashWebSlashJavaScriptSlashReferenceSlashStrictMode;
        }

        if (File!.ExternalModuleIndicator is not null)
        {
            return DiagnosticMessages.InvalidUseOf0ModulesAreAutomaticallyInStrictMode;
        }

        return DiagnosticMessages.InvalidUseOf0InStrictMode;
    }

    private void CheckContextualIdentifier(Node node)
    {
        if ((File!.Diagnostics()?.Length ?? 0) == 0 &&
            (node.Flags & (NodeFlags.Ambient | NodeFlags.JSDoc)) == 0 &&
            !IsIdentifierName(node))
        {
            var originalKeywordKind = ScannerClass.GetIdentifierToken(NodeAccessors.Text(node));
            if (originalKeywordKind == Kind.Identifier)
            {
                return;
            }

            if ((short)originalKeywordKind >= (short)Kind.FirstFutureReservedWord &&
                (short)originalKeywordKind <= (short)Kind.LastFutureReservedWord)
            {
                ErrorOnNode(
                    node,
                    GetStrictModeIdentifierMessage(node),
                    DeclarationNameToString(node));
            }
            else if (originalKeywordKind == Kind.AwaitKeyword)
            {
                if (IsExternalModule(File) && IsInTopLevelContext(node))
                {
                    ErrorOnNode(
                        node,
                        DiagnosticMessages.IdentifierExpected0IsAReservedWordAtTheTopLevelOfAModule,
                        DeclarationNameToString(node));
                }
                else if ((node.Flags & NodeFlags.AwaitContext) != 0)
                {
                    ErrorOnNode(
                        node,
                        DiagnosticMessages.IdentifierExpected0IsAReservedWordThatCannotBeUsedHere,
                        DeclarationNameToString(node));
                }
            }
            else if (originalKeywordKind == Kind.YieldKeyword && (node.Flags & NodeFlags.YieldContext) != 0)
            {
                ErrorOnNode(
                    node,
                    DiagnosticMessages.IdentifierExpected0IsAReservedWordThatCannotBeUsedHere,
                    DeclarationNameToString(node));
            }
        }
    }

    private Message GetStrictModeIdentifierMessage(Node node)
    {
        if (GetContainingClass(node) is not null)
        {
            return DiagnosticMessages.IdentifierExpected0IsAReservedWordInStrictModeClassDefinitionsAreAutomaticallyInStrictMode;
        }

        if (File!.ExternalModuleIndicator is not null)
        {
            return DiagnosticMessages.IdentifierExpected0IsAReservedWordInStrictModeModulesAreAutomaticallyInStrictMode;
        }

        return DiagnosticMessages.IdentifierExpected0IsAReservedWordInStrictMode;
    }

    private void CheckPrivateIdentifier(Node node)
    {
        if (NodeAccessors.Text(node) == "#constructor" && (File!.Diagnostics()?.Length ?? 0) == 0)
        {
            ErrorOnNode(
                node,
                DiagnosticMessages.XConstructorIsAReservedWord,
                DeclarationNameToString(node));
        }
    }
}
