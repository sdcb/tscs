// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/checker/checker.go (getDeclaredTypeOfEnum,
// getEnumMemberValue, createComputedEnumType, getDeclaredTypeOfEnumMember,
// computeEnumMemberValues, computeEnumMemberValue, and
// computeConstantEnumMemberValue) and internal/checker/types.go (EnumMemberLinks).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated enum member evaluation and declared-type
// caching to C# over the shared NodeLinks/DeclaredTypeLinks stores and existing
// checker symbol, type, literal, union, and diagnostic implementations. Cache placement, allocation order, diagnostic
// order, JavaScript number semantics, and reference identity follow the Go source.

using System;
using System.Collections.Generic;
using TypeScriptCS.Ast;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.JsNum;
using AstApi = TypeScriptCS.Ast.Ast;

namespace TypeScriptCS.Checker;

/// <summary>Links the constant value computed for one enum member.</summary>
internal partial class EnumMemberLinks
{
    /// <summary>Stores the evaluated value and its provenance flags.</summary>
    internal EvaluatorResult Value;
}

internal partial class Checker
{
    /// <summary>Stores cached enum member evaluation results by member node.</summary>
    internal NodeLinkStore<EnumMemberLinks> EnumMemberLinks;

    /// <summary>Gets the checker-backed lift used by the runtime-syntax enum transform.</summary>
    internal CheckerEnumResolver EnumResolver => _enumResolver ??= new CheckerEnumResolver(this);

    private CheckerEnumResolver? _enumResolver;

    /// <summary>Ports upstream <c>getDeclaredTypeOfEnum</c>.</summary>
    internal Type GetDeclaredTypeOfEnum(Symbol symbol)
    {
        ArgumentNullException.ThrowIfNull(symbol);
        DeclaredTypeLinks links = DeclaredTypeLinks.Get(symbol);
        if (links.DeclaredType is null)
        {
            var memberTypes = new List<Type>();
            Node[]? declarations = symbol.Declarations();
            if (declarations is not null)
            {
                for (int declarationIndex = 0; declarationIndex < declarations.Length; declarationIndex++)
                {
                    Node declaration = declarations[declarationIndex];
                    if (declaration.Kind != Kind.EnumDeclaration)
                    {
                        continue;
                    }

                    Node[]? members = NodeCasts.AsEnumDeclaration(declaration).Members?.Nodes;
                    if (members is null)
                    {
                        continue;
                    }

                    for (int memberIndex = 0; memberIndex < members.Length; memberIndex++)
                    {
                        Node member = members[memberIndex];
                        if (AstApi.HasDynamicName(member))
                        {
                            continue;
                        }

                        Symbol memberSymbol = GetMergedSymbolOfDeclaration(member)
                            ?? throw new InvalidOperationException("Bound enum member has no symbol.");
                        object? value = GetEnumMemberValue(member).Value;
                        Type memberType = value is not null
                            ? GetEnumLiteralType(value, symbol, memberSymbol)
                            : CreateComputedEnumType(memberSymbol);
                        DeclaredTypeLinks.Get(memberSymbol).DeclaredType =
                            GetFreshTypeOfLiteralType(memberType);
                        memberTypes.Add(memberType);
                    }
                }
            }

            Type enumType = memberTypes.Count != 0
                ? GetUnionTypeEx(
                    memberTypes.ToArray(),
                    UnionReduction.Literal,
                    new TypeAlias(symbol),
                    origin: null)
                : CreateComputedEnumType(symbol);
            if ((enumType.Flags() & TypeFlags.Union) != 0)
            {
                enumType.FlagsValue |= TypeFlags.EnumLiteral;
                enumType.SymbolValue = symbol;
            }

            links.DeclaredType = enumType;
        }

        return links.DeclaredType;
    }

    /// <summary>Ports upstream <c>getEnumMemberValue</c> and returns the cached evaluator result.</summary>
    internal EvaluatorResult GetEnumMemberValue(Node node)
    {
        ArgumentNullException.ThrowIfNull(node);
        Node parent = node.Parent
            ?? throw new InvalidOperationException("Enum member has no parent declaration.");
        ComputeEnumMemberValues(parent);
        return EnumMemberLinks.Get(node).Value;
    }

    /// <summary>Ports upstream <c>createComputedEnumType</c>.</summary>
    private Type CreateComputedEnumType(Symbol symbol)
    {
        Type regularType = NewLiteralType(TypeFlags.Enum, null, null);
        regularType.SymbolValue = symbol;
        Type freshType = NewLiteralType(TypeFlags.Enum, null, regularType);
        freshType.SymbolValue = symbol;
        regularType.AsLiteralType().FreshTypeData = freshType;
        freshType.AsLiteralType().FreshTypeData = freshType;
        return regularType;
    }

    /// <summary>Ports upstream <c>getDeclaredTypeOfEnumMember</c>.</summary>
    internal Type GetDeclaredTypeOfEnumMember(Symbol symbol)
    {
        ArgumentNullException.ThrowIfNull(symbol);
        DeclaredTypeLinks links = DeclaredTypeLinks.Get(symbol);
        if (links.DeclaredType is null)
        {
            Symbol? parent = symbol.Parent();
            if (parent is not null)
            {
                parent = GetMergedSymbol(GetLateBoundSymbol(parent));
            }

            if (parent is null)
            {
                throw new InvalidOperationException("Enum member has no parent symbol.");
            }
            Type enumType = GetDeclaredTypeOfEnum(parent);
            if (links.DeclaredType is null)
            {
                links.DeclaredType = enumType;
            }
        }

        return links.DeclaredType;
    }

    /// <summary>Ports upstream <c>computeEnumMemberValues</c>, caching completion before recursion.</summary>
    private void ComputeEnumMemberValues(Node node)
    {
        NodeLinks nodeLinks = NodeLinks.Get(node);
        if ((nodeLinks.Flags & NodeCheckFlags.EnumValuesComputed) == 0)
        {
            nodeLinks.Flags |= NodeCheckFlags.EnumValuesComputed;
            Number? autoValue = new Number(0);
            Node? previous = null;
            Node[]? members = NodeCasts.AsEnumDeclaration(node).Members?.Nodes;
            if (members is not null)
            {
                for (int index = 0; index < members.Length; index++)
                {
                    Node member = members[index];
                    EvaluatorResult result = ComputeEnumMemberValue(member, autoValue, previous);
                    EnumMemberLinks.Get(member).Value = result;
                    if (result.Value is Number number)
                    {
                        autoValue = new Number(number.Value + 1);
                    }
                    else
                    {
                        autoValue = null;
                    }

                    previous = member;
                }
            }
        }
    }

    /// <summary>Ports upstream <c>computeEnumMemberValue</c>.</summary>
    private EvaluatorResult ComputeEnumMemberValue(
        Node member,
        Number? autoValue,
        Node? previous)
    {
        EnumMember enumMember = NodeCasts.AsEnumMember(member);
        Node name = enumMember.Name
            ?? throw new InvalidOperationException("Enum member has no name.");
        if (IsComputedNonLiteralName(name))
        {
            _ = Error(name, DiagnosticMessages.ComputedPropertyNamesAreNotAllowedInEnums);
        }
        else if (AstApi.IsBigIntLiteral(name))
        {
            _ = Error(name, DiagnosticMessages.AnEnumMemberCannotHaveANumericName);
        }
        else
        {
            string text = AstApi.GetTextOfPropertyName(name);
            if (Number.IsNumericLiteralName(text) && !IsInfinityOrNaNString(text))
            {
                _ = Error(name, DiagnosticMessages.AnEnumMemberCannotHaveANumericName);
            }
        }

        Node parent = member.Parent
            ?? throw new InvalidOperationException("Enum member has no parent declaration.");
        if (enumMember.Initializer is not null)
        {
            return ComputeConstantEnumMemberValue(member);
        }

        // In ambient non-const numeric enum declarations, enum members without initializers are
        // considered computed members rather than auto-incremented constants.
        if ((parent.Flags & NodeFlags.Ambient) != 0 && !AstApi.IsEnumConst(parent))
        {
            return EvaluatorResult.NewResult(null, false, false, false);
        }

        if (autoValue is null)
        {
            _ = Error(name, DiagnosticMessages.EnumMemberMustHaveInitializer);
            return EvaluatorResult.NewResult(null, false, false, false);
        }

        if (CompilerOptions is not null &&
            CompilerOptions.GetIsolatedModules() &&
            previous is not null &&
            NodeCasts.AsEnumMember(previous).Initializer is not null)
        {
            EvaluatorResult prevValue = GetEnumMemberValue(previous);
            if (prevValue.Value is not Number || prevValue.ResolvedOtherFiles)
            {
                _ = Error(
                    name,
                    DiagnosticMessages.EnumMemberFollowingANonLiteralNumericMemberMustHaveAnInitializerWhenIsolatedModulesIsEnabled);
            }
        }

        return EvaluatorResult.NewResult(autoValue.Value, false, false, false);
    }

    /// <summary>Ports upstream <c>computeConstantEnumMemberValue</c>.</summary>
    private EvaluatorResult ComputeConstantEnumMemberValue(Node member)
    {
        Node parent = member.Parent
            ?? throw new InvalidOperationException("Enum member has no parent declaration.");
        bool isConstEnum = AstApi.IsEnumConst(parent);
        Node initializer = NodeCasts.AsEnumMember(member).Initializer
            ?? throw new InvalidOperationException("Enum member has no initializer.");
        EvaluatorResult result = Evaluate(initializer, member);
        if (result.Value is not null)
        {
            if (isConstEnum && result.Value is Number numValue && (numValue.IsInf() || numValue.IsNaN()))
            {
                _ = Error(
                    initializer,
                    numValue.IsNaN()
                        ? DiagnosticMessages.XConstEnumMemberInitializerWasEvaluatedToDisallowedValueNaN
                        : DiagnosticMessages.XConstEnumMemberInitializerWasEvaluatedToANonFiniteValue);
            }

            if (CompilerOptions is not null &&
                CompilerOptions.GetIsolatedModules() &&
                result.Value is string &&
                !result.IsSyntacticallyString)
            {
                string memberName = NodeAccessors.Text(
                        NodeAccessors.Name(parent)
                        ?? throw new InvalidOperationException("Enum declaration has no name.")) +
                    "." + NodeAccessors.Text(NodeCasts.AsEnumMember(member).Name!);
                _ = Error(
                    initializer,
                    DiagnosticMessages.X0HasAStringTypeButMustHaveSyntacticallyRecognizableStringSyntaxWhenIsolatedModulesIsEnabled,
                    memberName);
            }
        }
        else if (isConstEnum)
        {
            _ = Error(initializer, DiagnosticMessages.XConstEnumMemberInitializersMustBeConstantExpressions);
        }
        else if ((parent.Flags & NodeFlags.Ambient) != 0)
        {
            _ = Error(
                initializer,
                DiagnosticMessages.InAmbientEnumDeclarationsMemberInitializerMustBeConstantExpression);
        }
        else
        {
            _ = CheckTypeAssignableTo(
                CheckExpression(initializer),
                RequireInitializedType(NumberType, nameof(NumberType)),
                initializer,
                DiagnosticMessages.Type0IsNotAssignableToType1AsRequiredForComputedEnumMemberValues);
        }

        return result;
    }

    private static bool IsComputedNonLiteralName(Node name)
    {
        if (name.Kind != Kind.ComputedPropertyName)
        {
            return false;
        }

        Node? expression = NodeCasts.AsComputedPropertyName(name).Expression;
        return expression is null || !AstApi.IsStringOrNumericLiteralLike(expression);
    }

    private static bool IsInfinityOrNaNString(string name) =>
        name is "Infinity" or "-Infinity" or "NaN";

}
