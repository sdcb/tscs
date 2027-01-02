// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/evaluator/evaluator.go,
// .reference/TypeScript/tsc/internal/checker/checker.go (evaluateEntity,
// evaluateEnumMember, qualified-name export lookup, isBlockScopedNameDeclaredBeforeUse),
// and internal/checker/utilities.go
// (isConstantVariable).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translates the evaluator and enum entity references
// used by enum constants to C# over the shared NameResolution, Symbols, diagnostics,
// alias resolution, and JavaScript number implementations. Identifier resolution
// delegates to the shared entity-name entry point; qualified names reuse its table
// and alias helpers. Evaluation order, value
// provenance flags, short-circuit behavior, and numeric bit operations are kept
// aligned with Go.

using System;
using System.Text;
using TypeScriptCS.Ast;
using TypeScriptCS.Binder;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.JsNum;
using AstApi = TypeScriptCS.Ast.Ast;

namespace TypeScriptCS.Checker;

/// <summary>The evaluator value and provenance flags returned for an expression.</summary>
internal readonly record struct EvaluatorResult(
    object? Value,
    bool IsSyntacticallyString,
    bool ResolvedOtherFiles,
    bool HasExternalReferences)
{
    /// <summary>Creates a result in the same field order as upstream <c>evaluator.NewResult</c>.</summary>
    internal static EvaluatorResult NewResult(
        object? value,
        bool isSyntacticallyString,
        bool resolvedOtherFiles,
        bool hasExternalReferences) =>
        new(value, isSyntacticallyString, resolvedOtherFiles, hasExternalReferences);
}

internal partial class Checker
{
    private delegate EvaluatorResult ExpressionEvaluator(Node expression, Node? location);

    /// <summary>Evaluates an expression using the upstream parenthesis-skipping evaluator.</summary>
    internal EvaluatorResult Evaluate(Node expression, Node? location)
    {
        ArgumentNullException.ThrowIfNull(expression);
        ExpressionEvaluator evaluate = EvaluateWorker;
        return evaluate(expression, location);
    }

    private EvaluatorResult EvaluateWorker(Node expression, Node? location)
    {
        bool isSyntacticallyString = false;
        bool resolvedOtherFiles = false;
        bool hasExternalReferences = false;
        expression = AstApi.SkipOuterExpressions(expression, OuterExpressionKinds.Parentheses);
        switch (expression.Kind)
        {
            case Kind.PrefixUnaryExpression:
            {
                PrefixUnaryExpression prefix = NodeCasts.AsPrefixUnaryExpression(expression);
                Node operand = prefix.Operand
                    ?? throw new InvalidOperationException("Prefix unary expression has no operand.");
                EvaluatorResult result = Evaluate(operand, location);
                resolvedOtherFiles = result.ResolvedOtherFiles;
                hasExternalReferences = result.HasExternalReferences;
                if (result.Value is Number value)
                {
                    switch (prefix.Operator)
                    {
                        case Kind.PlusToken:
                            return EvaluatorResult.NewResult(
                                value,
                                isSyntacticallyString,
                                resolvedOtherFiles,
                                hasExternalReferences);
                        case Kind.MinusToken:
                            return EvaluatorResult.NewResult(
                                new Number(-value.Value),
                                isSyntacticallyString,
                                resolvedOtherFiles,
                                hasExternalReferences);
                        case Kind.TildeToken:
                            return EvaluatorResult.NewResult(
                                value.BitwiseNOT(),
                                isSyntacticallyString,
                                resolvedOtherFiles,
                                hasExternalReferences);
                    }
                }

                break;
            }
            case Kind.BinaryExpression:
            {
                BinaryExpression binary = NodeCasts.AsBinaryExpression(expression);
                Node leftNode = binary.Left
                    ?? throw new InvalidOperationException("Binary expression has no left operand.");
                Node rightNode = binary.Right
                    ?? throw new InvalidOperationException("Binary expression has no right operand.");
                Node operatorToken = binary.OperatorToken
                    ?? throw new InvalidOperationException("Binary expression has no operator token.");
                EvaluatorResult left = Evaluate(leftNode, location);
                EvaluatorResult right = Evaluate(rightNode, location);
                Kind @operator = operatorToken.Kind;
                isSyntacticallyString =
                    (left.IsSyntacticallyString || right.IsSyntacticallyString) &&
                    @operator == Kind.PlusToken;
                resolvedOtherFiles = left.ResolvedOtherFiles || right.ResolvedOtherFiles;
                hasExternalReferences = left.HasExternalReferences || right.HasExternalReferences;
                if (left.Value is Number leftNumber && right.Value is Number rightNumber)
                {
                    Number? numericResult = @operator switch
                    {
                        Kind.BarToken => leftNumber.BitwiseOR(rightNumber),
                        Kind.AmpersandToken => leftNumber.BitwiseAND(rightNumber),
                        Kind.GreaterThanGreaterThanToken => leftNumber.SignedRightShift(rightNumber),
                        Kind.GreaterThanGreaterThanGreaterThanToken => leftNumber.UnsignedRightShift(rightNumber),
                        Kind.LessThanLessThanToken => leftNumber.LeftShift(rightNumber),
                        Kind.CaretToken => leftNumber.BitwiseXOR(rightNumber),
                        Kind.AsteriskToken => new Number(leftNumber.Value * rightNumber.Value),
                        Kind.SlashToken => new Number(leftNumber.Value / rightNumber.Value),
                        Kind.PlusToken => new Number(leftNumber.Value + rightNumber.Value),
                        Kind.MinusToken => new Number(leftNumber.Value - rightNumber.Value),
                        Kind.PercentToken => leftNumber.Remainder(rightNumber),
                        Kind.AsteriskAsteriskToken => leftNumber.Exponentiate(rightNumber),
                        _ => null,
                    };
                    if (numericResult is not null)
                    {
                        return EvaluatorResult.NewResult(
                            numericResult.Value,
                            isSyntacticallyString,
                            resolvedOtherFiles,
                            hasExternalReferences);
                    }
                }

                bool leftIsString = left.Value is string;
                bool leftIsNumber = left.Value is Number;
                bool rightIsString = right.Value is string;
                bool rightIsNumber = right.Value is Number;
                if ((leftIsString || leftIsNumber) &&
                    (rightIsString || rightIsNumber) &&
                    @operator == Kind.PlusToken)
                {
                    string leftString = leftIsString
                        ? (string)left.Value!
                        : ((Number)left.Value!).ToString();
                    string rightString = rightIsString
                        ? (string)right.Value!
                        : ((Number)right.Value!).ToString();
                    return EvaluatorResult.NewResult(
                        leftString + rightString,
                        isSyntacticallyString,
                        resolvedOtherFiles,
                        hasExternalReferences);
                }

                break;
            }
            case Kind.StringLiteral:
            case Kind.NoSubstitutionTemplateLiteral:
                return EvaluatorResult.NewResult(
                    NodeAccessors.Text(expression),
                    isSyntacticallyString: true,
                    resolvedOtherFiles: false,
                    hasExternalReferences: false);
            case Kind.TemplateExpression:
                return EvaluateTemplateExpression(expression, location);
            case Kind.NumericLiteral:
                return EvaluatorResult.NewResult(
                    Number.FromString(NodeAccessors.Text(expression)),
                    isSyntacticallyString: false,
                    resolvedOtherFiles: false,
                    hasExternalReferences: false);
            case Kind.Identifier:
                return EvaluateEntity(expression, location);
            case Kind.ElementAccessExpression:
            case Kind.PropertyAccessExpression:
            {
                Node? root = NodeAccessors.Expression(expression);
                if (root is not null && AstApi.IsEntityNameExpression(root))
                {
                    return EvaluateEntity(expression, location);
                }

                break;
            }
        }

        return EvaluatorResult.NewResult(
            null,
            isSyntacticallyString,
            resolvedOtherFiles,
            hasExternalReferences);
    }

    private EvaluatorResult EvaluateTemplateExpression(Node expression, Node? location)
    {
        TemplateExpression template = NodeCasts.AsTemplateExpression(expression);
        Node head = template.Head
            ?? throw new InvalidOperationException("Template expression has no head.");
        var builder = new StringBuilder(NodeAccessors.Text(head));
        bool resolvedOtherFiles = false;
        bool hasExternalReferences = false;
        Node[]? spans = template.TemplateSpans?.Nodes;
        if (spans is not null)
        {
            for (int index = 0; index < spans.Length; index++)
            {
                TemplateSpan span = NodeCasts.AsTemplateSpan(spans[index]);
                Node spanExpression = span.Expression
                    ?? throw new InvalidOperationException("Template span has no expression.");
                EvaluatorResult spanResult = Evaluate(spanExpression, location);
                if (spanResult.Value is null)
                {
                    return EvaluatorResult.NewResult(
                        null,
                        isSyntacticallyString: true,
                        resolvedOtherFiles: false,
                        hasExternalReferences: false);
                }

                builder.Append(AnyToString(spanResult.Value));
                builder.Append(NodeAccessors.Text(
                    span.Literal ?? throw new InvalidOperationException("Template span has no literal.")));
                resolvedOtherFiles = resolvedOtherFiles || spanResult.ResolvedOtherFiles;
                hasExternalReferences = hasExternalReferences || spanResult.HasExternalReferences;
            }
        }

        return EvaluatorResult.NewResult(
            builder.ToString(),
            isSyntacticallyString: true,
            resolvedOtherFiles,
            hasExternalReferences);
    }

    private EvaluatorResult EvaluateEntity(Node expression, Node? location)
    {
        switch (expression.Kind)
        {
            case Kind.Identifier:
            case Kind.PropertyAccessExpression:
            {
                Symbol? symbol = ResolveEnumReference(
                    expression,
                    SymbolFlags.Value,
                    location: null);
                if (symbol is null)
                {
                    return EvaluatorResult.NewResult(null, false, false, false);
                }

                if (expression.Kind == Kind.Identifier)
                {
                    string text = NodeAccessors.Text(expression);
                    if (IsInfinityOrNaNString(text) &&
                        ReferenceEquals(
                            symbol,
                            ResolveName(
                                location: null,
                                text,
                                SymbolFlags.Value,
                                nameNotFoundMessage: null,
                                isUse: false,
                                excludeGlobals: false)))
                    {
                        return EvaluatorResult.NewResult(
                            Number.FromString(text),
                            false,
                            false,
                            false);
                    }
                }

                if ((symbol.Flags() & SymbolFlags.EnumMember) != 0)
                {
                    if (location is not null)
                    {
                        return EvaluateEnumMember(expression, symbol, location);
                    }

                    Node declaration = symbol.ValueDeclaration()
                        ?? throw new InvalidOperationException("Enum member symbol has no value declaration.");
                    return GetEnumMemberValue(declaration);
                }

                if (IsConstantVariable(symbol))
                {
                    Node? declaration = symbol.ValueDeclaration();
                    if (declaration is not null &&
                        declaration.Kind == Kind.VariableDeclaration &&
                        NodeAccessors.Type(declaration) is null &&
                        NodeCasts.AsVariableDeclaration(declaration).Initializer is { } initializer &&
                        (location is null ||
                         (!ReferenceEquals(declaration, location) &&
                          IsBlockScopedNameDeclaredBeforeUse(declaration, location))))
                    {
                        EvaluatorResult result = Evaluate(initializer, declaration);
                        if (location is not null &&
                            !ReferenceEquals(
                                AstApi.GetSourceFileOfNode(location),
                                AstApi.GetSourceFileOfNode(declaration)))
                        {
                            return EvaluatorResult.NewResult(
                                result.Value,
                                isSyntacticallyString: false,
                                resolvedOtherFiles: true,
                                hasExternalReferences: true);
                        }

                        return EvaluatorResult.NewResult(
                            result.Value,
                            result.IsSyntacticallyString,
                            result.ResolvedOtherFiles,
                            hasExternalReferences: true);
                    }
                }

                return EvaluatorResult.NewResult(null, false, false, false);
            }
            case Kind.ElementAccessExpression:
            {
                ElementAccessExpression access = NodeCasts.AsElementAccessExpression(expression);
                Node? root = access.Expression;
                Node argument = access.ArgumentExpression
                    ?? throw new InvalidOperationException("Element access has no argument expression.");
                if (root is not null &&
                    AstApi.IsEntityNameExpression(root) &&
                    AstApi.IsStringLiteralLike(argument))
                {
                    Symbol? rootSymbol = ResolveEnumReference(
                        root,
                        SymbolFlags.Value,
                        location: null);
                    if (rootSymbol is not null && (rootSymbol.Flags() & SymbolFlags.Enum) != 0)
                    {
                        string name = NodeAccessors.Text(argument);
                        Symbol? member = rootSymbol.Exports()?.Get(name);
                        if (member is not null && (member.Flags() & SymbolFlags.EnumMember) != 0)
                        {
                            if (location is not null)
                            {
                                return EvaluateEnumMember(expression, member, location);
                            }

                            Node declaration = member.ValueDeclaration()
                                ?? throw new InvalidOperationException("Enum member symbol has no value declaration.");
                            return GetEnumMemberValue(declaration);
                        }
                    }
                }

                return EvaluatorResult.NewResult(null, false, false, false);
            }
            default:
                throw new InvalidOperationException("Unhandled case in evaluateEntity");
        }
    }

    private EvaluatorResult EvaluateEnumMember(Node expression, Symbol symbol, Node location)
    {
        Node? declaration = symbol.ValueDeclaration();
        if (declaration is null || ReferenceEquals(declaration, location))
        {
            _ = Error(
                expression,
                DiagnosticMessages.Property0IsUsedBeforeBeingAssigned,
                SymbolToString(symbol));
            return EvaluatorResult.NewResult(null, false, false, false);
        }

        if (!IsBlockScopedNameDeclaredBeforeUse(declaration, location))
        {
            _ = Error(
                expression,
                DiagnosticMessages.AMemberInitializerInAEnumDeclarationCannotReferenceMembersDeclaredAfterItIncludingMembersDefinedInOtherEnums);
            return EvaluatorResult.NewResult(new Number(0), false, false, false);
        }

        EvaluatorResult value = GetEnumMemberValue(declaration);
        if (!ReferenceEquals(location.Parent, declaration.Parent))
        {
            return EvaluatorResult.NewResult(
                value.Value,
                value.IsSyntacticallyString,
                value.ResolvedOtherFiles,
                hasExternalReferences: true);
        }

        return value;
    }

    /// <summary>
    /// Resolves an enum member initializer entity reference. Identifiers use the shared
    /// NameResolution/Symbols pipeline; qualified names add only the export-table traversal
    /// currently rejected by that shared entity-name entry point.
    /// </summary>
    private Symbol? ResolveEnumReference(Node name, SymbolFlags meaning, Node? location)
    {
        switch (name.Kind)
        {
            case Kind.Identifier:
                return ResolveEntityName(
                    name,
                    meaning,
                    ignoreErrors: true,
                    dontResolveAlias: false,
                    location);
            case Kind.QualifiedName:
            {
                QualifiedName qualified = NodeCasts.AsQualifiedName(name);
                return ResolveQualifiedEnumMemberName(
                    qualified.Left!,
                    qualified.Right!,
                    meaning,
                    location);
            }
            case Kind.PropertyAccessExpression:
            {
                PropertyAccessExpression access = NodeCasts.AsPropertyAccessExpression(name);
                return ResolveQualifiedEnumMemberName(
                    access.Expression!,
                    access.Name!,
                    meaning,
                    location);
            }
            default:
                throw new InvalidOperationException("Unknown entity name kind");
        }
    }

    /// <summary>Ports the export-table lookup portion of upstream <c>resolveQualifiedName</c>.</summary>
    private Symbol? ResolveQualifiedEnumMemberName(
        Node left,
        Node right,
        SymbolFlags meaning,
        Node? location)
    {
        Symbol? @namespace = ResolveEnumReference(left, SymbolFlags.Namespace, location);
        if (@namespace is null || right.Pos() == right.End())
        {
            return null;
        }

        Symbol unknown = GetUnknownSymbol();
        if (ReferenceEquals(@namespace, unknown))
        {
            return @namespace;
        }

        Node? namespaceDeclaration = @namespace.ValueDeclaration();
        if (namespaceDeclaration is not null &&
            AstApi.IsInJSFile(namespaceDeclaration) &&
            (CompilerOptions?.GetModuleResolutionKind() ?? TypeScriptCS.Core.ModuleResolutionKind.Node10) !=
                TypeScriptCS.Core.ModuleResolutionKind.Bundler &&
            namespaceDeclaration.Kind == Kind.VariableDeclaration &&
            NodeCasts.AsVariableDeclaration(namespaceDeclaration).Initializer is not null &&
            AstApi.IsRequireCall(
                NodeCasts.AsVariableDeclaration(namespaceDeclaration).Initializer!,
                requireStringLiteralLikeArgument: true))
        {
            throw new NotSupportedException(
                "CommonJS require qualified-name resolution is outside the Checker/Enums slice.");
        }

        string text = NodeAccessors.Text(right);
        Symbol? symbol = GetSymbol(GetExportsOfSymbolInternal(@namespace), text, meaning);
        if (symbol is null && (@namespace.Flags() & SymbolFlags.Alias) != 0)
        {
            symbol = GetSymbol(
                GetExportsOfSymbolInternal(ResolveAliasCore(@namespace)),
                text,
                meaning);
        }

        if (symbol is not null && !ReferenceEquals(symbol, unknown))
        {
            while ((symbol.Flags() & meaning) == 0 &&
                   (symbol.Flags() & SymbolFlags.Alias) != 0)
            {
                symbol = ResolveAliasCore(symbol);
            }
        }

        return symbol;
    }

    private bool IsConstantVariable(Symbol symbol) =>
        (symbol.Flags() & SymbolFlags.Variable) != 0 &&
        (GetDeclarationNodeFlagsForEnum(symbol) & NodeFlags.Constant) != 0;

    private NodeFlags GetDeclarationNodeFlagsForEnum(Symbol symbol)
    {
        Node? declaration = symbol.ValueDeclaration();
        return declaration is null ? NodeFlags.None : GetCombinedNodeFlagsCached(declaration);
    }

    private bool IsBlockScopedNameDeclaredBeforeUse(Node declaration, Node usage)
    {
        SourceFile? declarationFile = AstApi.GetSourceFileOfNode(declaration);
        SourceFile? useFile = AstApi.GetSourceFileOfNode(usage);
        Node? declContainer = GetEnclosingBlockScopeContainerForEnum(declaration);
        if (!ReferenceEquals(declarationFile, useFile))
        {
            return true;
        }

        if ((usage.Flags & NodeFlags.JSDoc) != 0 ||
            IsInTypeContextForEnum(usage) ||
            IsInAmbientContextForEnum(usage))
        {
            return true;
        }

        if (declaration.Pos() <= usage.Pos())
        {
            switch (declaration.Kind)
            {
                case Kind.VariableDeclaration:
                    return !IsImmediatelyUsedInInitializerOfBlockScopedVariableForEnum(
                        declaration,
                        usage,
                        declContainer);
                case Kind.PropertyDeclaration:
                case Kind.Parameter:
                    throw new NotSupportedException(
                        "Class-field and parameter-property use-before-declaration checks are outside the Checker/Enums slice.");
                case Kind.BindingElement:
                    throw new NotSupportedException(
                        "Binding-element use-before-declaration checks are outside the Checker/Enums slice.");
                default:
                    if (AstApi.IsClassLike(declaration))
                    {
                        throw new NotSupportedException(
                            "Class computed-name and decorator use-before-declaration checks are outside the Checker/Enums slice.");
                    }

                    return true;
            }
        }

        if (usage.Parent is not null &&
            (AstApi.IsExportSpecifier(usage.Parent) ||
             (AstApi.IsExportAssignment(usage.Parent) &&
              NodeCasts.AsExportAssignment(usage.Parent).IsExportEquals)))
        {
            return true;
        }

        if (AstApi.IsExportAssignment(usage) &&
            NodeCasts.AsExportAssignment(usage).IsExportEquals)
        {
            return true;
        }

        return IsUsedInFunctionOrInstancePropertyForEnum(usage, declaration, declContainer);
    }

    private static bool IsImmediatelyUsedInInitializerOfBlockScopedVariableForEnum(
        Node declaration,
        Node usage,
        Node? declContainer)
    {
        Node? declarationList = declaration.Parent;
        Node? grandParent = declarationList?.Parent;
        if (grandParent?.Kind is Kind.VariableStatement or Kind.ForStatement or Kind.ForOfStatement)
        {
            return IsSameScopeDescendentOfForEnum(usage, declaration, declContainer);
        }

        if (grandParent?.Kind is Kind.ForInStatement or Kind.ForOfStatement)
        {
            Node? expression = NodeAccessors.Expression(grandParent);
            return expression is not null &&
                IsSameScopeDescendentOfForEnum(usage, expression, declContainer);
        }

        return false;
    }

    private static bool IsSameScopeDescendentOfForEnum(Node initial, Node parent, Node? stopAt)
    {
        for (Node? current = initial; current is not null; current = current.Parent)
        {
            if (ReferenceEquals(current, parent))
            {
                return true;
            }

            if (ReferenceEquals(current, stopAt) ||
                (AstApi.IsFunctionLikeKind(current.Kind) &&
                 Binder.Binder.GetImmediatelyInvokedFunctionExpression(current) is null))
            {
                return false;
            }
        }

        return false;
    }

    private bool IsUsedInFunctionOrInstancePropertyForEnum(
        Node usage,
        Node declaration,
        Node? declContainer)
    {
        for (Node? current = usage; current is not null; current = current.Parent)
        {
            if (ReferenceEquals(current, declContainer))
            {
                return false;
            }

            if (AstApi.IsFunctionLikeKind(current.Kind))
            {
                return Binder.Binder.GetImmediatelyInvokedFunctionExpression(current) is null;
            }

            if (AstApi.IsClassStaticBlockDeclaration(current))
            {
                return declaration.Pos() < usage.Pos();
            }

            if (current.Parent is PropertyDeclaration propertyDeclaration &&
                ReferenceEquals(propertyDeclaration.Initializer, current))
            {
                if ((propertyDeclaration.ModifierFlags() & ModifierFlags.Static) != 0)
                {
                    if (declaration.Kind == Kind.MethodDeclaration)
                    {
                        return true;
                    }

                    if (declaration.Kind == Kind.PropertyDeclaration &&
                        ReferenceEquals(
                            AstApi.GetContainingClass(usage),
                            AstApi.GetContainingClass(declaration)))
                    {
                        Node? propertyName = NodeAccessors.Name(declaration);
                        if (propertyName is not null &&
                            propertyName.Kind is Kind.Identifier or Kind.PrivateIdentifier)
                        {
                            throw new NotSupportedException(
                                "Static-block property initialization analysis is outside the Checker/Enums slice.");
                        }
                    }

                    return false;
                }

                bool isDeclarationInstanceProperty =
                    declaration.Kind == Kind.PropertyDeclaration &&
                    (declaration.ModifierFlags() & ModifierFlags.Static) == 0;
                if (!isDeclarationInstanceProperty ||
                    !ReferenceEquals(
                        AstApi.GetContainingClass(usage),
                        AstApi.GetContainingClass(declaration)))
                {
                    return true;
                }

                return false;
            }

            if (current.Parent is Decorator decorator &&
                ReferenceEquals(decorator.Expression, current))
            {
                throw new NotSupportedException(
                    "Decorator deferral analysis is outside the Checker/Enums slice.");
            }
        }

        return false;
    }

    private static Node? GetEnclosingBlockScopeContainerForEnum(Node node)
    {
        for (Node? current = node.Parent; current is not null; current = current.Parent)
        {
            if (IsBlockScopeForEnum(current, current.Parent))
            {
                return current;
            }
        }

        return null;
    }

    private static bool IsBlockScopeForEnum(Node node, Node? parent)
    {
        switch (node.Kind)
        {
            case Kind.SourceFile:
            case Kind.CaseBlock:
            case Kind.CatchClause:
            case Kind.ModuleDeclaration:
            case Kind.ForStatement:
            case Kind.ForInStatement:
            case Kind.ForOfStatement:
            case Kind.Constructor:
            case Kind.MethodDeclaration:
            case Kind.GetAccessor:
            case Kind.SetAccessor:
            case Kind.FunctionDeclaration:
            case Kind.FunctionExpression:
            case Kind.ArrowFunction:
            case Kind.PropertyDeclaration:
            case Kind.ClassStaticBlockDeclaration:
                return true;
            case Kind.Block:
                return parent is null ||
                    (!AstApi.IsFunctionLikeKind(parent.Kind) &&
                     !AstApi.IsClassStaticBlockDeclaration(parent));
            default:
                return false;
        }
    }

    private static bool IsInTypeContextForEnum(Node node)
    {
        for (Node? current = node; current is not null; current = current.Parent)
        {
            if (current.Kind == Kind.TypeQuery)
            {
                return true;
            }

            if (AstApi.IsFunctionLikeKind(current.Kind) ||
                current.Kind == Kind.Block ||
                current.Kind == Kind.ModuleBlock)
            {
                return false;
            }
        }

        return false;
    }

    private static bool IsInAmbientContextForEnum(Node node)
    {
        for (Node? current = node; current is not null; current = current.Parent)
        {
            if ((current.Flags & NodeFlags.Ambient) != 0)
            {
                return true;
            }

            if (AstApi.IsFunctionLikeKind(current.Kind) ||
                current.Kind == Kind.Block ||
                current.Kind == Kind.ModuleBlock)
            {
                return false;
            }
        }

        return false;
    }

    /// <summary>Formats evaluator values using the upstream evaluator.AnyToString rules.</summary>
    internal static string AnyToString(object value)
    {
        return value switch
        {
            string text => text,
            Number number => number.ToString(),
            bool boolean => boolean ? "true" : "false",
            PseudoBigInt bigInt => bigInt.ToString(),
            _ => throw new InvalidOperationException("Unhandled case in AnyToString"),
        };
    }

    /// <summary>Ports upstream evaluator.IsTruthy.</summary>
    internal static bool IsTruthy(object value)
    {
        return value switch
        {
            string text => text.Length != 0,
            Number number => number.Value != 0 && !number.IsNaN(),
            bool boolean => boolean,
            PseudoBigInt bigInt => bigInt.Sign() != 0,
            _ => throw new InvalidOperationException("Unhandled case in IsTruthy"),
        };
    }
}
