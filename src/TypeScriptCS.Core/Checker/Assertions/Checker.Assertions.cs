// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/checker.go
// (checkAssertion, checkAssertionDeferred, checkSatisfiesExpression,
// shouldCheckErasableSyntax, and the assertion branch of checkDeferredNode).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: ports assertion, satisfies, and deferred assertion checking
// to C# over the shared AST, checker links, type nodes, relations, and diagnostics.

using System;
using System.Collections.Generic;
using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.Diagnostics;
using AstTools = TypeScriptCS.Ast.Ast;
using ScannerApi = TypeScriptCS.Scanner.Scanner;
using TsPathApi = TypeScriptCS.TsPath.TsPath;

namespace TypeScriptCS.Checker;

internal partial class Checker
{
    /// <summary>Stores per-assertion expression links keyed by node identity like upstream.</summary>
    internal NodeLinkStore<AssertionLinks> AssertionLinks;
    private readonly HashSet<Node> _queuedAssertionDeferredNodes =
        new(ReferenceEqualityComparer.Instance);

    /// <summary>
    /// Ports upstream <c>checkAssertion</c>, preserving the syntax diagnostics,
    /// expression-before-type check order, const-assertion branch, node link, deferral,
    /// and target-type result.
    /// </summary>
    internal Type CheckAssertion(Node node, CheckMode checkMode)
    {
        ArgumentNullException.ThrowIfNull(node);

        if (node.Kind == Kind.TypeAssertionExpression)
        {
            SourceFile? file = AstTools.GetSourceFileOfNode(node);
            if (file is not null &&
                file.FileName.ExtensionIsOneOf(
                [
                    TsPathApi.ExtensionMts,
                    TsPathApi.ExtensionCts,
                ]))
            {
                _ = GrammarErrorOnNode(
                    node,
                    DiagnosticMessages.ThisSyntaxIsReservedInFilesWithTheMtsOrCtsExtensionUseAnAsExpressionInstead);
            }

            if (ShouldCheckErasableSyntax(node))
            {
                SourceFile sourceFile = AstTools.GetSourceFileOfNode(node)
                    ?? throw new InvalidOperationException("Assertion expression is not parented to a source file.");
                Node assertionExpression = NodeAccessors.Expression(node)
                    ?? throw new InvalidOperationException("Assertion expression has no inner expression.");
                _ = AddDiagnostic(AstTools.NewDiagnostic(
                    sourceFile,
                    new TextRange(
                        ScannerApi.SkipTrivia(sourceFile.Text, node.Pos()),
                        assertionExpression.Pos()),
                    DiagnosticMessages.ThisSyntaxIsNotAllowedWhenErasableSyntaxOnlyIsEnabled));
            }
        }

        Node typeNode = NodeAccessors.Type(node)
            ?? throw new InvalidOperationException("Assertion expression has no type node.");
        Node expression = NodeAccessors.Expression(node)
            ?? throw new InvalidOperationException("Assertion expression has no inner expression.");
        Type expressionType = CheckExpressionEx(expression, checkMode);

        // Upstream always checks the type node so its identifiers are resolved, while
        // resolveName leaves the `const` marker unresolved for const assertions.
        CheckAssertionTypeNode(node, typeNode);

        if (IsConstAssertion(node))
        {
            if (!IsValidConstAssertionArgument(expression))
            {
                _ = Error(
                    expression,
                    DiagnosticMessages.AConstAssertionCanOnlyBeAppliedToReferencesToEnumMembersOrStringNumberBooleanArrayOrObjectLiterals);
            }

            return GetRegularTypeOfLiteralType(expressionType)
                ?? throw new InvalidOperationException("Regular literal type resolution returned null.");
        }

        AssertionLinks links = AssertionLinks.Get(node);
        links.ExprType = expressionType;
        CheckAssertionNodeDeferred(node);
        return GetTypeFromTypeNode(typeNode);
    }

    /// <summary>
    /// Ports upstream <c>checkSatisfiesExpression</c>, checking the target type first,
    /// validating assignability with optional elaboration, and returning the operand type.
    /// </summary>
    internal Type CheckSatisfiesExpression(Node node)
    {
        ArgumentNullException.ThrowIfNull(node);
        Node typeNode = NodeAccessors.Type(node)
            ?? throw new InvalidOperationException("Satisfies expression has no type node.");
        CheckAssertionTypeNode(node, typeNode);

        Node expression = NodeAccessors.Expression(node)
            ?? throw new InvalidOperationException("Satisfies expression has no inner expression.");
        Type expressionType = CheckExpression(expression);
        Type targetType = GetTypeFromTypeNode(typeNode);
        if (IsErrorType(targetType))
        {
            return targetType;
        }

        _ = CheckTypeAssignableToAndOptionallyElaborate(
            expressionType,
            targetType,
            node,
            expression,
            DiagnosticMessages.Type0DoesNotSatisfyTheExpectedType1,
            diagnosticOutput: null);
        return expressionType;
    }

    /// <summary>
    /// Ports upstream <c>checkAssertionDeferred</c>, comparing the widened literal
    /// expression type against the assertion target and reporting the overlaps diagnostic.
    /// </summary>
    internal void CheckAssertionDeferred(Node node)
    {
        ArgumentNullException.ThrowIfNull(node);
        Node typeNode = NodeAccessors.Type(node)
            ?? throw new InvalidOperationException("Assertion expression has no type node.");
        Type recordedExpressionType = AssertionLinks.Get(node).ExprType
            ?? throw new InvalidOperationException("Assertion expression has no recorded expression type.");
        Type expressionType = GetRegularTypeOfObjectLiteral(
            GetAssertionBaseTypeOfLiteralType(recordedExpressionType));
        Type targetType = GetTypeFromTypeNode(typeNode);
        if (IsErrorType(targetType))
        {
            return;
        }

        Type widenedType = GetWidenedType(expressionType);
        if (!IsTypeComparableTo(targetType, widenedType))
        {
            Node errorNode = node;
            if ((typeNode.Flags & NodeFlags.Reparsed) != 0)
            {
                errorNode = typeNode;
            }

            _ = CheckTypeComparableTo(
                expressionType,
                targetType,
                errorNode,
                DiagnosticMessages.ConversionOfType0ToType1MayBeAMistakeBecauseNeitherTypeSufficientlyOverlapsWithTheOtherIfThisWasIntentionalConvertTheExpressionToUnknownFirst);
        }
    }

    /// <summary>Ports upstream <c>shouldCheckErasableSyntax</c> for assertion syntax.</summary>
    private bool ShouldCheckErasableSyntax(Node node) =>
        CompilerOptions?.ErasableSyntaxOnly.IsTrue() == true && !AstTools.IsInJSFile(node);

    /// <summary>
    /// Ports upstream <c>getBaseTypeOfLiteralType</c>, including enum-member base
    /// resolution and cached union mapping, for the deferred assertion comparison.
    /// </summary>
    private Type GetAssertionBaseTypeOfLiteralType(Type type)
    {
        TypeFlags flags = type.Flags();
        if ((flags & TypeFlags.EnumLike) != 0)
        {
            Symbol? symbol = type.Symbol();
            if (symbol is not null && (symbol.Flags() & SymbolFlags.EnumMember) != 0)
            {
                Symbol? parent = GetParentOfSymbol(symbol);
                return parent is not null ? GetDeclaredTypeOfSymbol(parent) : type;
            }

            return type;
        }

        if ((flags & (TypeFlags.StringLiteral | TypeFlags.TemplateLiteral | TypeFlags.StringMapping)) != 0)
        {
            return StringType!;
        }

        if ((flags & TypeFlags.NumberLiteral) != 0)
        {
            return NumberType!;
        }

        if ((flags & TypeFlags.BigIntLiteral) != 0)
        {
            return BigIntType!;
        }

        if ((flags & TypeFlags.BooleanLiteral) != 0)
        {
            return BooleanType!;
        }

        if ((flags & TypeFlags.Union) != 0)
        {
            var key = new CachedTypeKey(CachedTypeKind.LiteralUnionBaseType, type.Id());
            CachedTypes ??= new Dictionary<CachedTypeKey, Type>();
            if (CachedTypes.TryGetValue(key, out Type? cached))
            {
                return cached;
            }

            Type result = MapType(type, GetAssertionBaseTypeOfLiteralType)
                ?? throw new InvalidOperationException("Assertion literal base mapping returned null.");
            CachedTypes[key] = result;
            return result;
        }

        return type;
    }

    private void CheckAssertionTypeNode(Node assertionNode, Node typeNode)
    {
        if (IsConstAssertion(assertionNode))
        {
            return;
        }

        // The existing declaration type-node checker ports the common cases of
        // Checker/SourceChecking's checkSourceElement(typeNode) switch, including
        // type-reference grammar, constraints, deprecation, and nested types.
        if (typeNode.Kind is
            Kind.AnyKeyword or Kind.UnknownKeyword or Kind.StringKeyword or
            Kind.NumberKeyword or Kind.BigIntKeyword or Kind.BooleanKeyword or
            Kind.SymbolKeyword or Kind.VoidKeyword or Kind.UndefinedKeyword or
            Kind.NullKeyword or Kind.NeverKeyword or Kind.ObjectKeyword or
            Kind.IntrinsicKeyword or Kind.LiteralType or Kind.TypeReference or
            Kind.TypeQuery or Kind.FunctionType or Kind.ConstructorType or
            Kind.TypeLiteral or Kind.ArrayType or Kind.TupleType or
            Kind.UnionType or Kind.IntersectionType or Kind.ParenthesizedType or
            Kind.OptionalType or Kind.RestType or Kind.NamedTupleMember or
            Kind.TypeOperator)
        {
            CheckSourceElementForVariableTypeNode(typeNode);
            return;
        }

        // Remaining source-supported type-node families (mapped, conditional,
        // indexed-access, and infer nodes) still resolve through the shared type-node
        // entry because Checker/SourceChecking owns their remaining dispatch outside
        // this authorized slice.
        _ = GetTypeFromTypeNode(typeNode);
    }

    /// <summary>
    /// Queues a deferred assertion check once per node until the source file is checked.
    /// The shared diagnostic callback queue preserves upstream deferral timing within
    /// the authorized assertion slice.
    /// </summary>
    private void CheckAssertionNodeDeferred(Node node)
    {
        SourceFile? enclosingFile = AstTools.GetSourceFileOfNode(node);
        if (enclosingFile is null)
        {
            return;
        }

        SourceFileLinks links = GetSourceFileLinks(enclosingFile);
        if (!links.TypeChecked && _queuedAssertionDeferredNodes.Add(node))
        {
            AddDeferredDiagnostic(() => RunAssertionDeferredCheck(node));
        }
    }

    private void RunAssertionDeferredCheck(Node node)
    {
        Node? savedCurrentNode = CurrentNode;
        CurrentNode = node;
        InstantiationCount = 0;
        try
        {
            CheckAssertionDeferred(node);
        }
        finally
        {
            _queuedAssertionDeferredNodes.Remove(node);
            CurrentNode = savedCurrentNode;
        }
    }
}
