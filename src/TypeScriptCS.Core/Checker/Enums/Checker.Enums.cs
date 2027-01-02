// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/checker/checker.go (checkEnumDeclaration,
// checkEnumMember, getDeclaredTypeOfEnum, getEnumMemberValue,
// createComputedEnumType, getDeclaredTypeOfEnumMember, computeEnumMemberValues,
// computeEnumMemberValue, and computeConstantEnumMemberValue) and
// internal/checker/types.go (EnumMemberLinks).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated enum member evaluation and declared-type
// caching to C# over the shared NodeLinks/DeclaredTypeLinks stores and existing
// checker symbol, type, literal, union, and diagnostic implementations. Cache placement, allocation order, diagnostic
// order, JavaScript number semantics, and reference identity follow the Go source.

using System;
using System.Collections.Generic;
using TypeScriptCS.Ast;
using TypeScriptCS.Core;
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

    /// <summary>
    /// Ports upstream <c>checkEnumDeclaration</c>. SourceChecking can dispatch enum
    /// declarations here and enum members to <see cref="CheckEnumMember"/>.
    /// </summary>
    internal void CheckEnumDeclaration(Node node)
    {
        ArgumentNullException.ThrowIfNull(node);
        if (node.Kind != Kind.EnumDeclaration)
        {
            throw new ArgumentException("Expected an EnumDeclaration node.", nameof(node));
        }

        EnumDeclaration declaration = NodeCasts.AsEnumDeclaration(node);
        _ = CheckGrammarModifiers(node);
        Node name = declaration.Name
            ?? throw new InvalidOperationException("EnumDeclaration has no name.");

        // Reuse the shared collision helpers in their upstream order for the enum branch.
        CheckCollisionWithRequireExportsInGeneratedCode(node, name);
        CheckCollisionWithGlobalObjectInGeneratedCode(node, name);
        CheckCollisionWithGlobalPromiseInGeneratedCode(node, name);
        RecordPotentialCollisionWithWeakMapSetInGeneratedCode(node, name);
        RecordPotentialCollisionWithReflectInGeneratedCode(node, name);
        CheckTypeNameIsReserved(name, DiagnosticMessages.EnumNameCannotBe0);

        CheckExportsOnMergedDeclarations(node);

        // SourceChecking currently owns no EnumMember dispatch case in this worktree.
        // Calling the ported member checker directly preserves upstream member order
        // while exposing both methods as the integration entry points.
        Node[]? members = declaration.Members?.Nodes;
        if (members is not null)
        {
            for (int index = 0; index < members.Length; index++)
            {
                CheckEnumMember(members[index]);
            }
        }

        if (CompilerOptions is not null &&
            CompilerOptions.ErasableSyntaxOnly.IsTrue() &&
            !AstApi.IsInJSFile(node) &&
            (node.Flags & NodeFlags.Ambient) == 0)
        {
            _ = Error(node, DiagnosticMessages.ThisSyntaxIsNotAllowedWhenErasableSyntaxOnlyIsEnabled);
        }

        ComputeEnumMemberValues(node);

        // Only one declaration of a merged enum may omit its first member initializer,
        // and all merged declarations must agree on const-ness. Run once per symbol.
        Symbol enumSymbol = GetMergedSymbolOfDeclaration(node)
            ?? throw new InvalidOperationException("Bound enum declaration has no symbol.");
        DeclaredTypeLinks links = DeclaredTypeLinks.Get(enumSymbol);
        if (!links.EnumChecked)
        {
            links.EnumChecked = true;
            Node[]? declarations = enumSymbol.Declarations();
            if (declarations is not null && declarations.Length > 1)
            {
                Node firstEnumDeclaration = AstApi.GetDeclarationOfKind(
                        enumSymbol,
                        Kind.EnumDeclaration)
                    ?? throw new InvalidOperationException("Enum symbol has no enum declaration.");
                bool enumIsConst = AstApi.IsEnumConst(firstEnumDeclaration);
                for (int index = 0; index < declarations.Length; index++)
                {
                    Node current = declarations[index];
                    if (current.Kind == Kind.EnumDeclaration &&
                        AstApi.IsEnumConst(current) != enumIsConst)
                    {
                        _ = Error(
                            AstApi.GetNameOfDeclaration(current),
                            DiagnosticMessages.EnumDeclarationsMustAllBeConstOrNonConst);
                    }
                }
            }

            bool seenEnumMissingInitialInitializer = false;
            if (declarations is not null)
            {
                for (int index = 0; index < declarations.Length; index++)
                {
                    Node current = declarations[index];
                    if (current.Kind != Kind.EnumDeclaration)
                    {
                        continue;
                    }

                    Node[]? currentMembers = NodeCasts.AsEnumDeclaration(current).Members?.Nodes;
                    if (currentMembers is null || currentMembers.Length == 0)
                    {
                        continue;
                    }

                    Node firstEnumMember = currentMembers[0];
                    if (NodeAccessors.Initializer(firstEnumMember) is null)
                    {
                        if (seenEnumMissingInitialInitializer)
                        {
                            _ = Error(
                                AstApi.GetNameOfDeclaration(firstEnumMember),
                                DiagnosticMessages.InAnEnumWithMultipleDeclarationsOnlyOneDeclarationCanOmitAnInitializerForItsFirstEnumElement);
                        }
                        else
                        {
                            seenEnumMissingInitialInitializer = true;
                        }
                    }
                }
            }
        }
    }

    /// <summary>Ports upstream <c>checkEnumMember</c> and is the SourceChecking member entry.</summary>
    internal void CheckEnumMember(Node node)
    {
        ArgumentNullException.ThrowIfNull(node);
        if (node.Kind != Kind.EnumMember)
        {
            throw new ArgumentException("Expected an EnumMember node.", nameof(node));
        }

        EnumMember member = NodeCasts.AsEnumMember(node);
        Node? name = member.Name;
        if (name is not null && AstApi.IsPrivateIdentifier(name))
        {
            _ = Error(node, DiagnosticMessages.AnEnumMemberCannotBeNamedWithAPrivateIdentifier);
        }

        if (name is not null && AstApi.IsComputedPropertyName(name))
        {
            Node expression = NodeCasts.AsComputedPropertyName(name).Expression
                ?? throw new InvalidOperationException("Computed enum member name has no expression.");
            _ = CheckEnumMemberExpression(expression);
        }

        if (member.Initializer is not null)
        {
            _ = CheckEnumMemberExpression(member.Initializer);
        }
    }

    /// <summary>
    /// Uses the shared expression checker for enum member source semantics. The current
    /// mainline expression and symbol slices explicitly reject property-access expressions and
    /// enum-member symbol types, so those two known boundaries fall back to the enum evaluator,
    /// which still resolves the reference and reports enum-specific diagnostics below.
    /// </summary>
    private Type CheckEnumMemberExpression(Node expression)
    {
        try
        {
            return CheckExpression(expression);
        }
        catch (Exception exception) when (
            exception is NotSupportedException or InvalidOperationException &&
            IsUnsupportedEnumReferenceBoundary(exception, expression))
        {
            return RequireInitializedType(ErrorType, nameof(ErrorType));
        }
    }

    private bool IsUnsupportedEnumReferenceBoundary(
        Exception exception,
        Node expression)
    {
        string message = exception.Message;
        if (exception is InvalidOperationException &&
            (message == "Comparing nodes from different source files requires the checker file index map." ||
             exception.InnerException is InvalidOperationException
             {
                 Message: "Comparing nodes from different source files requires the checker file index map.",
             }))
        {
            return ContainsEnumMemberAccess(expression);
        }

        if (message.Contains("getTypeOfEnumMember is outside the Checker/Symbols slice.", StringComparison.Ordinal))
        {
            return true;
        }

        bool unsupportedPropertyAccess = message.Contains(
            "Expression kind 'PropertyAccessExpression' is not supported by the implemented checker slices.",
            StringComparison.Ordinal);
        bool unsupportedElementAccess = message.Contains(
            "Expression kind 'ElementAccessExpression' is not supported by the implemented checker slices.",
            StringComparison.Ordinal);
        return (unsupportedPropertyAccess || unsupportedElementAccess) &&
            ContainsEnumMemberAccess(expression);
    }

    private bool ContainsEnumMemberAccess(Node node)
    {
        if (node.Kind == Kind.PropertyAccessExpression &&
            ResolveEnumReference(node, SymbolFlags.Value, location: null) is { } propertySymbol &&
            (propertySymbol.Flags() & SymbolFlags.EnumMember) != 0)
        {
            return true;
        }

        if (node.Kind == Kind.ElementAccessExpression)
        {
            ElementAccessExpression access = NodeCasts.AsElementAccessExpression(node);
            Node? root = access.Expression;
            Node? argument = access.ArgumentExpression;
            if (root is not null &&
                argument is not null &&
                AstApi.IsEntityNameExpression(root) &&
                AstApi.IsStringLiteralLike(argument))
            {
                Symbol? rootSymbol = ResolveEnumReference(root, SymbolFlags.Value, location: null);
                if (rootSymbol is not null && (rootSymbol.Flags() & SymbolFlags.Enum) != 0)
                {
                    Symbol? member = rootSymbol.Exports()?.Get(NodeAccessors.Text(argument));
                    if (member is not null && (member.Flags() & SymbolFlags.EnumMember) != 0)
                    {
                        return true;
                    }
                }
            }
        }

        bool found = false;
        node.ForEachChild(child =>
        {
            if (!found && ContainsEnumMemberAccess(child))
            {
                found = true;
                return true;
            }

            return false;
        });
        return found;
    }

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
                CheckEnumMemberExpression(initializer),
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
