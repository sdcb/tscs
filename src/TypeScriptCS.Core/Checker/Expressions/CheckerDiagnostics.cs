// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream file: internal/checker/checker.go (diagnostics storage, addDiagnostic,
// addSuggestionDiagnostic, error, and addErrorOrSuggestion).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: provides expression-slice diagnostic storage and node-based
// diagnostic construction over the existing AST diagnostic collection and UTF-8 error ranges.

using System;
using System.Text;
using TypeScriptCS.Ast;
using TypeScriptCS.Diagnostics;
using AstHelpers = TypeScriptCS.Ast.Ast;

namespace TypeScriptCS.Checker;

internal partial class Checker
{
    [Flags]
    private enum PredicateSemantics : uint
    {
        None = 0,
        Always = 1u << 0,
        Never = 1u << 1,
        Sometimes = Always | Never,
    }

    /// <summary>Stores checker diagnostics reported by the expression slice.</summary>
    internal DiagnosticsCollection Diagnostics = new();

    /// <summary>Stores checker suggestion diagnostics reported by the expression slice.</summary>
    internal DiagnosticsCollection SuggestionDiagnostics = new();

    /// <summary>Node currently being checked, matching upstream checker state.</summary>
    internal Node? CurrentNode;

    /// <summary>Adds an error diagnostic and returns its canonical collection instance.</summary>
    internal Diagnostic Error(Node location, Message message, params object?[] args)
    {
        return AddDiagnostic(NewDiagnosticForNode(location, message, args));
    }

    /// <summary>Adds a checker diagnostic and returns its canonical instance.</summary>
    internal Diagnostic AddDiagnostic(Diagnostic diagnostic) => Diagnostics.Add(diagnostic);

    /// <summary>Adds a suggestion diagnostic and returns its canonical instance.</summary>
    internal Diagnostic AddSuggestionDiagnostic(Diagnostic diagnostic) =>
        SuggestionDiagnostics.Add(diagnostic);

    /// <summary>Creates a node diagnostic using the upstream trimmed UTF-8 error range.</summary>
    internal static Diagnostic NewDiagnosticForNode(
        Node location,
        Message message,
        params object?[]? args)
    {
        ArgumentNullException.ThrowIfNull(location);
        SourceFile? file = AstHelpers.GetSourceFileOfNode(location);
        if (file is not null)
        {
            return AstHelpers.NewDiagnostic(
                file,
                TypeScriptCS.Binder.Binder.GetErrorRangeForNode(file, location),
                message,
                args);
        }

        return AstHelpers.NewDiagnostic(null, location.Loc, message, args);
    }

    /// <summary>Adds an error or suggestion diagnostic without altering the upstream category rules.</summary>
    internal void AddErrorOrSuggestion(bool isError, Diagnostic diagnostic)
    {
        if (isError)
        {
            _ = AddDiagnostic(diagnostic);
            return;
        }

        Diagnostic suggestion = diagnostic.Clone();
        suggestion.SetCategory(Category.Suggestion);
        _ = AddSuggestionDiagnostic(suggestion);
    }

    /// <summary>Reports the upstream syntax-based truthiness errors and returns the operand type.</summary>
    internal Type CheckTruthinessOfType(Type type, Node node)
    {
        if ((type.Flags() & TypeFlags.Void) != 0)
        {
            _ = Error(node, DiagnosticMessages.AnExpressionOfTypeVoidCannotBeTestedForTruthiness);
            return type;
        }

        PredicateSemantics semantics = GetSyntacticTruthySemantics(node);
        if (semantics != PredicateSemantics.Sometimes)
        {
            _ = Error(
                node,
                semantics == PredicateSemantics.Always
                    ? DiagnosticMessages.ThisKindOfExpressionIsAlwaysTruthy
                    : DiagnosticMessages.ThisKindOfExpressionIsAlwaysFalsy);
        }

        return type;
    }

    private static PredicateSemantics GetSyntacticTruthySemantics(Node node)
    {
        node = AstHelpers.SkipOuterExpressions(node, OuterExpressionKinds.All);
        switch (node.Kind)
        {
            case Kind.NumericLiteral:
            {
                string text = NodeCasts.AsNumericLiteral(node).Text;
                return text is "0" or "1" ? PredicateSemantics.Sometimes : PredicateSemantics.Always;
            }
            case Kind.BigIntLiteral:
            case Kind.ArrayLiteralExpression:
            case Kind.ArrowFunction:
            case Kind.ClassExpression:
            case Kind.FunctionExpression:
            case Kind.JsxElement:
            case Kind.JsxSelfClosingElement:
            case Kind.ObjectLiteralExpression:
            case Kind.RegularExpressionLiteral:
                return PredicateSemantics.Always;
            case Kind.VoidExpression:
            case Kind.NullKeyword:
                return PredicateSemantics.Never;
            case Kind.NoSubstitutionTemplateLiteral:
            case Kind.StringLiteral:
                return LiteralText(node).Length != 0
                    ? PredicateSemantics.Always
                    : PredicateSemantics.Never;
            case Kind.ConditionalExpression:
            {
                ConditionalExpression conditional = NodeCasts.AsConditionalExpression(node);
                Node whenTrue = conditional.WhenTrue
                    ?? throw new InvalidOperationException("Conditional expression has no true branch.");
                Node whenFalse = conditional.WhenFalse
                    ?? throw new InvalidOperationException("Conditional expression has no false branch.");
                return GetSyntacticTruthySemantics(whenTrue) | GetSyntacticTruthySemantics(whenFalse);
            }
            default:
                // Identifier resolution for the upstream 'undefined' special case requires symbols.
                return PredicateSemantics.Sometimes;
        }
    }

    private static string LiteralText(Node node) => node switch
    {
        StringLiteral literal => literal.Text,
        NoSubstitutionTemplateLiteral literal => literal.Text,
        _ => throw new InvalidOperationException($"Node kind '{node.Kind}' has no literal text."),
    };

    /// <summary>Reports the arithmetic operand diagnostic when the operand cannot be number or bigint.</summary>
    internal bool CheckArithmeticOperandType(Node operand, Type type, Message diagnostic)
    {
        if (!IsTypeAssignableTo(type, NumberOrBigIntType!))
        {
            _ = Error(operand, diagnostic);
            return false;
        }

        return true;
    }

    /// <summary>Ports upstream <c>checkReferenceExpression</c> for supported expression nodes.</summary>
    internal bool CheckReferenceExpression(
        Node expression,
        Message invalidReferenceMessage,
        Message invalidOptionalChainMessage)
    {
        Node node = AstHelpers.SkipOuterExpressions(
            expression,
            OuterExpressionKinds.Assertions | OuterExpressionKinds.Parentheses);
        if (node.Kind != Kind.Identifier &&
            node.Kind is not (Kind.PropertyAccessExpression or Kind.ElementAccessExpression))
        {
            _ = Error(expression, invalidReferenceMessage);
            return false;
        }

        if ((node.Flags & NodeFlags.OptionalChain) != 0)
        {
            _ = Error(expression, invalidOptionalChainMessage);
            return false;
        }

        return true;
    }

    /// <summary>Ports the reference validation portion of <c>checkAssignmentOperator</c>.</summary>
    internal void CheckAssignmentOperator(
        Node left,
        Kind @operator,
        Node right,
        Type leftType,
        Type rightType)
    {
        _ = right;
        _ = rightType;
        if (!AstHelpers.IsAssignmentOperator(@operator))
        {
            return;
        }

        if (CheckReferenceExpression(
            left,
            DiagnosticMessages.TheLeftHandSideOfAnAssignmentExpressionMustBeAVariableOrAPropertyAccess,
            DiagnosticMessages.TheLeftHandSideOfAnAssignmentExpressionMayNotBeAnOptionalPropertyAccess))
        {
            // Assignability elaboration needs resolved symbols and TypeToString.
            _ = leftType;
            throw new NotSupportedException(
                "Assignment assignability checking for resolved references requires the symbol/relation diagnostics slice.");
        }
    }

    /// <summary>Formats supported primitive types for diagnostic arguments without a full NodeBuilder.</summary>
    internal string DescribeTypeForDiagnostic(Type type)
    {
        if ((type.Flags() & TypeFlags.Union) != 0)
        {
            Type[] types = type.Types() ?? [];
            var builder = new StringBuilder();
            for (int index = 0; index < types.Length; index++)
            {
                if (index != 0)
                {
                    builder.Append(" | ");
                }

                builder.Append(DescribeTypeForDiagnostic(types[index]));
            }

            return builder.ToString();
        }

        if ((type.Flags() & TypeFlags.Intrinsic) != 0)
        {
            return type.AsIntrinsicType().IntrinsicName();
        }

        if ((type.Flags() & TypeFlags.Literal) != 0)
        {
            return ValueToString(type.AsLiteralType().ValueData);
        }

        throw new NotSupportedException(
            $"Diagnostic type formatting for kind '{type.Kind()}' requires the full checker printer.");
    }
}
