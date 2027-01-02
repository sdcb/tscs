// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/checker.go
// (checkPropertyAccessExpression, checkPropertyAccessChain,
// checkPropertyAccessExpressionOrQualifiedName, getFlowTypeOfAccessExpression,
// getFlowTypeOfProperty, reportNonexistentProperty, getSuggestedSymbolForNonexistentProperty,
// checkPropertyAccessibility, isAssignmentToReadonlyEntity, markLinkedReferences,
// markPropertyAsReferenced, getOptionalExpressionType, add/removeOptionalTypeMarker,
// propagateOptionalTypeMarker), utilities.go (property/index helpers), and
// core/core.go (GetSpellingSuggestion and levenshteinWithMax).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: ports the checked property-access slice to TypeScriptCS,
// preserving Go operation order, optionality markers, deferred TS2339 reporting,
// member/index lookup, readonly checks, flow narrowing, and UTF-8 diagnostic ranges.
// Private class-member reference marking and private accessibility follow Go; alias-tracking,
// deprecation, Promise, and DOM analysis remain explicit boundaries.

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Text;
using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.Diagnostics;
using AstTools = TypeScriptCS.Ast.Ast;
using BinderTools = TypeScriptCS.Binder.Binder;

namespace TypeScriptCS.Checker;

internal partial class Checker
{
    private readonly struct NonExistentPropertyKey : IEquatable<NonExistentPropertyKey>
    {
        internal NonExistentPropertyKey(Node node, Type type, bool isUncheckedJs)
        {
            Node = node;
            Type = type;
            IsUncheckedJs = isUncheckedJs;
        }

        internal Node Node { get; }

        internal Type Type { get; }

        internal bool IsUncheckedJs { get; }

        public bool Equals(NonExistentPropertyKey other) =>
            ReferenceEquals(Node, other.Node) &&
            ReferenceEquals(Type, other.Type) &&
            IsUncheckedJs == other.IsUncheckedJs;

        public override bool Equals(object? obj) =>
            obj is NonExistentPropertyKey other && Equals(other);

        public override int GetHashCode() =>
            HashCode.Combine(RuntimeHelpers.GetHashCode(Node), RuntimeHelpers.GetHashCode(Type), IsUncheckedJs);
    }

    private HashSet<NonExistentPropertyKey>? _nonExistentProperties;

    private static readonly HashSet<string> SuggestedLibContainerNames = new(StringComparer.Ordinal)
    {
        "Array", "Iterator", "IteratorConstructor", "RawJSON", "JSON", "AsyncIterator",
        "ArrayBuffer", "Atomics", "SharedArrayBuffer", "AsyncIterable", "AsyncIterableIterator",
        "AsyncGenerator", "AsyncGeneratorFunction", "RegExp", "RegExpConstructor", "Reflect",
        "ArrayConstructor", "ObjectConstructor", "NumberConstructor", "Math", "Map",
        "MapConstructor", "Set", "PromiseConstructor", "Symbol", "WeakMap", "WeakSet",
        "String", "StringConstructor", "DateTimeFormat", "Promise", "RegExpMatchArray",
        "RegExpExecArray", "Intl", "NumberFormat", "SymbolConstructor", "DataView", "BigInt",
    };

    /// <summary>Ports <c>checkPropertyAccessExpression</c> for a non-private access.</summary>
    internal Type CheckPropertyAccessExpression(Node node, CheckMode checkMode, bool writeOnly)
    {
        ArgumentNullException.ThrowIfNull(node);
        if ((node.Flags & NodeFlags.OptionalChain) != 0)
        {
            return CheckPropertyAccessChain(node, checkMode);
        }

        PropertyAccessExpression access = NodeCasts.AsPropertyAccessExpression(node);
        Node expression = access.Expression
            ?? throw new InvalidOperationException("Property access expression has no expression.");
        Node name = access.Name
            ?? throw new InvalidOperationException("Property access expression has no name.");
        return CheckPropertyAccessExpressionOrQualifiedName(
            node,
            expression,
            CheckNonNullExpression(expression),
            name,
            checkMode,
            writeOnly);
    }

    /// <summary>Ports <c>checkPropertyAccessChain</c>.</summary>
    internal Type CheckPropertyAccessChain(Node node, CheckMode checkMode)
    {
        PropertyAccessExpression access = NodeCasts.AsPropertyAccessExpression(node);
        Node expression = access.Expression
            ?? throw new InvalidOperationException("Optional property access expression has no expression.");
        Node name = access.Name
            ?? throw new InvalidOperationException("Optional property access expression has no name.");

        Type leftType = CheckExpression(expression);
        Type nonOptionalType = GetOptionalExpressionType(leftType, expression);
        Type result = CheckPropertyAccessExpressionOrQualifiedName(
            node,
            expression,
            CheckNonNullAccessType(nonOptionalType, expression),
            name,
            checkMode,
            writeOnly: false);
        return PropagateOptionalTypeMarker(result, node, !ReferenceEquals(nonOptionalType, leftType));
    }

    /// <summary>
    /// Ports <c>checkPropertyAccessExpressionOrQualifiedName</c> for public,
    /// non-private properties and supported index-signature fallbacks.
    /// </summary>
    internal Type CheckPropertyAccessExpressionOrQualifiedName(
        Node node,
        Node left,
        Type leftType,
        Node right,
        CheckMode checkMode,
        bool writeOnly)
    {
        Symbol? parentSymbol = GetResolvedSymbolOrNil(left);
        AssignmentKind assignmentKind = GetAssignmentTargetKind(node);
        Type widenedType = leftType;
        if (assignmentKind != AssignmentKind.None || IsMethodAccessForCall(node))
        {
            widenedType = GetWidenedType(leftType);
        }

        Type apparentType = GetApparentType(widenedType);
        bool isAnyLike = IsTypeAny(apparentType) || ReferenceEquals(apparentType, SilentNeverType);
        Symbol? prop;
        if (AstTools.IsPrivateIdentifier(right))
        {
            throw UnsupportedPropertyAccessFeature("private identifier property access");
        }

        if (isAnyLike)
        {
            if (left.Kind == Kind.Identifier && parentSymbol is not null)
            {
                MarkLinkedReferences(node, ReferenceHint.Property, propSymbol: null, leftType);
            }

            if (ReferenceEquals(apparentType, ErrorType))
            {
                return ErrorType!;
            }

            return apparentType;
        }

        prop = GetPropertyOfTypeEx(
            apparentType,
            NodeAccessors.Text(right),
            IsConstEnumObjectType(apparentType),
            node.Kind == Kind.QualifiedName);
        MarkLinkedReferences(node, ReferenceHint.Property, prop, leftType);

        Type propType;
        if (prop is null)
        {
            IndexInfo? indexInfo = null;
            if (!AstTools.IsPrivateIdentifier(right) &&
                (assignmentKind == AssignmentKind.None ||
                 !IsGenericObjectType(leftType) ||
                 IsThisTypeParameter(leftType)))
            {
                indexInfo = GetApplicableIndexInfoForName(apparentType, NodeAccessors.Text(right));
            }

            if (indexInfo is null)
            {
                if (AstTools.IsInJSFile(node) || IsJSLiteralType(leftType))
                {
                    throw UnsupportedPropertyAccessFeature("JavaScript property suggestion handling");
                }

                if (GlobalThisSymbol is { } globalThis &&
                    ReferenceEquals(leftType.SymbolValue, globalThis))
                {
                    string rightText = NodeAccessors.Text(right);
                    Symbol? globalSymbol = globalThis.Exports()?.Get(rightText);
                    if (globalSymbol is not null && (globalSymbol.Flags() & SymbolFlags.BlockScoped) != 0)
                    {
                        _ = Error(right, DiagnosticMessages.Property0DoesNotExistOnType1, rightText, TypeToStringForAccess(leftType));
                    }
                    else if (NoImplicitAny)
                    {
                        _ = Error(
                            right,
                            DiagnosticMessages.ElementImplicitlyHasAnAnyTypeBecauseType0HasNoIndexSignature,
                            TypeToStringForAccess(leftType));
                    }

                    return AnyType!;
                }

                if (NodeAccessors.Text(right).Length != 0 && !CheckAndReportErrorForExtendingInterface(node))
                {
                    Type containingType = IsThisTypeParameter(leftType) ? apparentType : leftType;
                    AddDeferredDiagnostic(() => ReportNonexistentProperty(right, containingType, isUncheckedJS: false));
                }

                return ErrorType!;
            }

            if (indexInfo.IsReadonlyData && (AstTools.IsAssignmentTarget(node) || IsDeleteTarget(node)))
            {
                _ = Error(node, DiagnosticMessages.IndexSignatureInType0OnlyPermitsReading, TypeToStringForAccess(apparentType));
            }

            propType = indexInfo.ValueTypeData
                ?? throw new InvalidOperationException("Index signature has no value type.");
            if (CompilerOptions?.NoUncheckedIndexedAccess == Tristate.TSTrue &&
                GetAssignmentTargetKind(node) != AssignmentKind.Definite)
            {
                propType = GetUnionType([propType, RequireInitializedType(MissingType, nameof(MissingType))]);
            }

            if (CompilerOptions?.NoPropertyAccessFromIndexSignature == Tristate.TSTrue &&
                node.Kind == Kind.PropertyAccessExpression)
            {
                _ = Error(
                    right,
                    DiagnosticMessages.Property0ComesFromAnIndexSignatureSoItMustBeAccessedWith0,
                    NodeAccessors.Text(right));
            }

            if (indexInfo.DeclarationData is not null && IsPossiblyDeprecated(indexInfo.DeclarationData))
            {
                throw UnsupportedPropertyAccessFeature("deprecated index-signature suggestions");
            }
        }
        else
        {
            Symbol targetPropSymbol = ResolveAliasWithDeprecationCheck(prop, right);
            if (IsPossiblyDeprecated(targetPropSymbol) && IsUncalledFunctionReference(node, targetPropSymbol))
            {
                throw UnsupportedPropertyAccessFeature("deprecated property suggestions");
            }

            CheckPropertyNotUsedBeforeDeclaration(prop, node, right);
            MarkPropertyAsReferenced(prop, node, IsSelfTypeAccess(left, parentSymbol));
            SymbolNodeLinks.Get(node).ResolvedSymbol = prop;
            _ = CheckPropertyAccessibility(
                node,
                left.Kind == Kind.SuperKeyword,
                IsWriteAccess(node),
                apparentType,
                prop);
            if (IsAssignmentToReadonlyEntity(node, prop, assignmentKind))
            {
                _ = Error(
                    right,
                    DiagnosticMessages.CannotAssignTo0BecauseItIsAReadOnlyProperty,
                    NodeAccessors.Text(right));
                return ErrorType!;
            }

            if (IsThisPropertyAccessInConstructor(node, prop))
            {
                propType = AutoType!;
            }
            else if (writeOnly || IsWriteOnlyAccess(node))
            {
                propType = GetWriteTypeOfSymbol(prop);
            }
            else
            {
                propType = GetTypeOfSymbol(prop);
            }
        }

        return GetFlowTypeOfAccessExpression(node, prop, propType, right, checkMode);
    }

    /// <summary>Returns the checked expression type after the strict-null operand check.</summary>
    internal Type CheckNonNullExpression(Node node) => CheckNonNullAccessType(CheckExpression(node), node);

    /// <summary>Ports <c>getOptionalExpressionType</c>.</summary>
    internal Type GetOptionalExpressionType(Type exprType, Node expression)
    {
        if (AstTools.IsExpressionOfOptionalChainRoot(expression))
        {
            return GetNonNullableAccessType(exprType);
        }

        if (AstTools.IsOptionalChain(expression))
        {
            return RemoveOptionalTypeMarker(exprType);
        }

        return exprType;
    }

    /// <summary>Removes the optional-chain undefined marker in strict-null mode.</summary>
    private Type RemoveOptionalTypeMarker(Type type)
    {
        if (StrictNullChecks)
        {
            return RemoveType(type, RequireInitializedType(OptionalType, nameof(OptionalType)));
        }

        return type;
    }

    /// <summary>Adds the optional-chain undefined marker in strict-null mode.</summary>
    private Type AddOptionalTypeMarker(Type type)
    {
        if (StrictNullChecks)
        {
            return GetUnionType([type, RequireInitializedType(OptionalType, nameof(OptionalType))]);
        }

        return type;
    }

    /// <summary>Ports <c>propagateOptionalTypeMarker</c>.</summary>
    internal Type PropagateOptionalTypeMarker(Type type, Node node, bool wasOptional)
    {
        if (!wasOptional)
        {
            return type;
        }

        if (AstTools.IsOutermostOptionalChain(node))
        {
            return GetOptionalType(type, isProperty: false);
        }

        return AddOptionalTypeMarker(type);
    }

    /// <summary>Ports <c>getFlowTypeOfAccessExpression</c> for supported non-generic types.</summary>
    private Type GetFlowTypeOfAccessExpression(
        Node node,
        Symbol? prop,
        Type propType,
        Node errorNode,
        CheckMode checkMode)
    {
        AssignmentKind assignmentKind = GetAssignmentTargetKind(node);
        if (assignmentKind == AssignmentKind.Definite)
        {
            return RemoveMissingType(propType, prop is not null && (prop.Flags() & SymbolFlags.Optional) != 0);
        }

        if (prop is not null &&
            (prop.Flags() & (SymbolFlags.Variable | SymbolFlags.Property | SymbolFlags.Accessor)) == 0 &&
            !((prop.Flags() & SymbolFlags.Method) != 0 && (propType.Flags() & TypeFlags.Union) != 0))
        {
            return propType;
        }

        if (ReferenceEquals(propType, AutoType))
        {
            return GetFlowTypeOfProperty(node, prop);
        }

        propType = GetNarrowableTypeForReference(propType, node, checkMode);
        bool assumeUninitialized = false;
        if (StrictNullChecks && prop is not null)
        {
            Node? declaration = prop.ValueDeclaration();
            if (declaration is not null)
            {
                if (StrictPropertyInitialization &&
                    AstTools.IsAccessExpression(node) &&
                    NodeAccessors.Expression(node)?.Kind == Kind.ThisKeyword)
                {
                    if (IsPropertyWithoutInitializer(declaration) && !IsStaticDeclaration(declaration))
                    {
                        throw UnsupportedPropertyAccessFeature("strict property initialization flow analysis");
                    }
                }
                else if (declaration.Kind == Kind.BinaryExpression &&
                         NodeCasts.AsBinaryExpression(declaration).Left is { } left &&
                         left.Kind == Kind.PropertyAccessExpression &&
                         ReferenceEquals(GetControlFlowContainer(node), GetControlFlowContainer(declaration)))
                {
                    assumeUninitialized = true;
                }
            }
        }

        Type flowType = GetFlowTypeOfReferenceEx(
            node,
            propType,
            AddOptionalityEx(propType, isProperty: false, isOptional: assumeUninitialized),
            flowContainer: null,
            flowNode: null);
        if (assumeUninitialized)
        {
            throw UnsupportedPropertyAccessFeature("uninitialized property flow diagnostic");
        }

        if (assignmentKind != AssignmentKind.None)
        {
            return GetBaseTypeOfLiteralTypeExpression(flowType);
        }

        return flowType;
    }

    private static bool IsStaticDeclaration(Node declaration) =>
        AstTools.HasSyntacticModifier(declaration, ModifierFlags.Static);

    private Type GetNarrowableTypeForReference(Type type, Node reference, CheckMode checkMode)
    {
        _ = reference;
        _ = checkMode;
        if (IsNoInferType(type) || MaybeTypeOfKind(type, TypeFlags.Instantiable))
        {
            throw UnsupportedPropertyAccessFeature("generic reference constraint substitution");
        }

        return type;
    }

    private Type GetFlowTypeOfProperty(Node reference, Symbol? prop)
    {
        Type initialType = RequireInitializedType(UndefinedType, nameof(UndefinedType));
        if (prop?.ValueDeclaration() is { } declaration &&
            (!IsAutoTypedProperty(prop) || (declaration.ModifierFlags() & ModifierFlags.Ambient) != 0))
        {
            Type? baseType = GetTypeOfPropertyInBaseClass(prop);
            if (baseType is not null)
            {
                initialType = baseType;
            }
        }

        return GetFlowTypeOfReferenceEx(
            reference,
            RequireInitializedType(AutoType, nameof(AutoType)),
            initialType,
            flowContainer: null,
            flowNode: null);
    }

    private Type? GetTypeOfPropertyInBaseClass(Symbol property)
    {
        if (property.Parent() is { } parent && (parent.Flags() & SymbolFlags.Class) != 0)
        {
            throw UnsupportedPropertyAccessFeature("type of property in base class flow analysis");
        }

        return null;
    }

    private bool IsAutoTypedProperty(Symbol symbol)
    {
        Node? declaration = symbol.ValueDeclaration();
        return declaration is not null &&
               declaration.Kind == Kind.PropertyDeclaration &&
               NodeAccessors.Type(declaration) is null &&
               NodeAccessors.Initializer(declaration) is null &&
               NoImplicitAny;
    }

    private bool IsMethodAccessForCall(Node node)
    {
        while (node.Parent is { Kind: Kind.ParenthesizedExpression } parent)
        {
            node = parent;
        }

        Node? parentNode = node.Parent;
        return parentNode is not null &&
               parentNode.Kind is Kind.CallExpression or Kind.NewExpression &&
               ReferenceEquals(NodeAccessors.Expression(parentNode), node);
    }

    private bool ReportNonexistentProperty(Node propNode, Type containingType, bool isUncheckedJS)
    {
        var key = new NonExistentPropertyKey(propNode, containingType, isUncheckedJS);
        _nonExistentProperties ??= new HashSet<NonExistentPropertyKey>();
        if (!_nonExistentProperties.Add(key))
        {
            return false;
        }

        NodeLinks links = NodeLinks.Get(propNode);
        if ((links.Flags & NodeCheckFlags.TypeChecked) != 0)
        {
            return false;
        }

        links.Flags |= NodeCheckFlags.TypeChecked;
        if (IsJSDocNameReferenceContext(propNode))
        {
            return false;
        }

        string propName = NodeAccessors.Text(propNode);
        Diagnostic? diagnostic = null;
        if (!AstTools.IsPrivateIdentifier(propNode) &&
            (containingType.Flags() & TypeFlags.Union) != 0 &&
            (containingType.Flags() & TypeFlags.Primitive) == 0)
        {
            Type[] subtypes = containingType.Types() ?? [];
            for (int index = 0; index < subtypes.Length; index++)
            {
                Type subtype = subtypes[index];
                if (GetPropertyOfType(subtype, propName) is null &&
                    GetApplicableIndexInfoForName(subtype, propName) is null)
                {
                    diagnostic = NewDiagnosticChainForNode(
                        diagnostic,
                        propNode,
                        DiagnosticMessages.Property0DoesNotExistOnType1,
                        BinderTools.DeclarationNameToString(propNode),
                        TypeToStringForAccess(subtype));
                    break;
                }
            }
        }

        if (TypeHasStaticProperty(propName, containingType))
        {
            string propNameText = BinderTools.DeclarationNameToString(propNode);
            string typeName = TypeToStringForAccess(containingType);
            diagnostic = NewDiagnosticChainForNode(
                diagnostic,
                propNode,
                DiagnosticMessages.Property0DoesNotExistOnType1DidYouMeanToAccessTheStaticMember2Instead,
                propNameText,
                typeName,
                typeName + "." + propNameText);
        }
        else
        {
            Type? promisedType = GetPromisedTypeOfPromiseForPropertyDiagnostics(containingType);
            if (promisedType is not null && GetPropertyOfType(promisedType, propName) is not null)
            {
                diagnostic = NewDiagnosticChainForNode(
                    diagnostic,
                    propNode,
                    DiagnosticMessages.Property0DoesNotExistOnType1,
                    BinderTools.DeclarationNameToString(propNode),
                    TypeToStringForAccess(containingType));
                diagnostic.AddRelatedInfo(NewDiagnosticForNode(propNode, DiagnosticMessages.DidYouForgetToUseAwait));
            }
            else
            {
                string missingProperty = BinderTools.DeclarationNameToString(propNode);
                string container = TypeToStringForAccess(containingType);
                string libSuggestion = GetSuggestedLibForNonExistentProperty(missingProperty, containingType);
                if (libSuggestion.Length != 0)
                {
                    diagnostic = NewDiagnosticChainForNode(
                        diagnostic,
                        propNode,
                        DiagnosticMessages.Property0DoesNotExistOnType1DoYouNeedToChangeYourTargetLibraryTryChangingTheLibCompilerOptionTo2OrLater,
                        missingProperty,
                        container,
                        libSuggestion);
                }
                else
                {
                    Symbol? suggestion = GetSuggestedSymbolForNonexistentProperty(propNode, containingType);
                    if (suggestion is not null)
                    {
                        string suggestedName = AstTools.SymbolName(suggestion);
                        Message message = isUncheckedJS
                            ? DiagnosticMessages.Property0MayNotExistOnType1DidYouMean2
                            : DiagnosticMessages.Property0DoesNotExistOnType1DidYouMean2;
                        diagnostic = NewDiagnosticChainForNode(
                            diagnostic,
                            propNode,
                            message,
                            missingProperty,
                            container,
                            suggestedName);
                        if (suggestion.ValueDeclaration() is { } declaration)
                        {
                            diagnostic.AddRelatedInfo(NewDiagnosticForNode(
                                declaration,
                                DiagnosticMessages.X0IsDeclaredHere,
                                suggestedName));
                        }
                    }
                    else
                    {
                        diagnostic = ElaborateNeverIntersection(diagnostic, propNode, containingType);
                        Message message = ContainerSeemsToBeEmptyDomElement(containingType)
                            ? DiagnosticMessages.Property0DoesNotExistOnType1TryChangingTheLibCompilerOptionToIncludeDom
                            : DiagnosticMessages.Property0DoesNotExistOnType1;
                        diagnostic = NewDiagnosticChainForNode(
                            diagnostic,
                            propNode,
                            message,
                            missingProperty,
                            container);
                    }
                }
            }
        }

        AddErrorOrSuggestion(
            !isUncheckedJS || diagnostic.Code() != DiagnosticMessages.Property0MayNotExistOnType1DidYouMean2.Code,
            diagnostic);
        return true;
    }

    private Symbol? GetSuggestedSymbolForNonexistentProperty(Node name, Type containingType)
    {
        Symbol[] props = GetPropertiesOfType(containingType) ?? [];
        Node? parent = name.Parent;
        if (parent is not null && parent.Kind == Kind.PropertyAccessExpression)
        {
            var filtered = new List<Symbol>(props.Length);
            for (int index = 0; index < props.Length; index++)
            {
                if (IsValidPropertyAccessForCompletions(parent, containingType, props[index]))
                {
                    filtered.Add(props[index]);
                }
            }

            props = filtered.ToArray();
        }

        return GetSpellingSuggestionForName(NodeAccessors.Text(name), props, SymbolFlags.Value);
    }

    private bool IsValidPropertyAccessForCompletions(Node node, Type type, Symbol property)
    {
        PropertyAccessExpression access = NodeCasts.AsPropertyAccessExpression(node);
        return IsPropertyAccessible(
            node,
            access.Expression?.Kind == Kind.SuperKeyword,
            isWrite: false,
            type,
            property);
    }

    private bool IsPropertyAccessible(Node node, bool isSuper, bool isWrite, Type containingType, Symbol property)
    {
        if (IsTypeAny(containingType))
        {
            return true;
        }

        Node? propertyDeclaration = property.ValueDeclaration();
        if (propertyDeclaration is not null && AstTools.IsPrivateIdentifierClassElementDeclaration(propertyDeclaration))
        {
            return !AstTools.IsOptionalChain(node) && IsNodeDescendantOf(node, propertyDeclaration.Parent);
        }

        return CheckPropertyAccessibilityAtLocation(node, isSuper, isWrite, containingType, property, errorNode: null);
    }

    private Symbol? GetSpellingSuggestionForName(string name, Symbol[] symbols, SymbolFlags meaning)
    {
        var candidates = new List<(string Name, Symbol Symbol)>(symbols.Length);
        for (int index = 0; index < symbols.Length; index++)
        {
            Symbol candidate = symbols[index];
            string candidateName = AstTools.SymbolName(candidate);
            if (candidateName.Length == 0 || candidateName[0] == '"' || candidateName[0] == '\u00fe')
            {
                continue;
            }

            if ((candidate.Flags() & meaning) != 0)
            {
                candidates.Add((candidateName, candidate));
            }
            else if ((candidate.Flags() & SymbolFlags.Alias) != 0)
            {
                throw UnsupportedPropertyAccessFeature("alias spelling suggestion resolution");
            }
        }

        int[] nameRunes = ToRunes(name);
        int maximumLengthDifference = Math.Max(2, (int)(nameRunes.Length * 0.34));
        double bestDistance = Math.Floor(nameRunes.Length * 0.4) + 0.9;
        Symbol? bestCandidate = null;
        bool hasBest = false;
        for (int index = 0; index < candidates.Count; index++)
        {
            (string candidateName, Symbol candidateSymbol) = candidates[index];
            int candidateByteLength = Encoding.UTF8.GetByteCount(candidateName);
            int maxLength = Math.Max(candidateByteLength, nameRunes.Length);
            int minLength = Math.Min(candidateByteLength, nameRunes.Length);
            if (candidateName.Length == 0 || maxLength - minLength > maximumLengthDifference)
            {
                continue;
            }

            if (string.Equals(candidateName, name, StringComparison.Ordinal))
            {
                continue;
            }

            if (candidateByteLength < 3 &&
                !string.Equals(candidateName, name, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            double distance = LevenshteinWithMax(nameRunes, ToRunes(candidateName), bestDistance);
            if (distance < 0)
            {
                continue;
            }

            if (distance < bestDistance)
            {
                bestDistance = distance;
                bestCandidate = candidateSymbol;
                hasBest = true;
            }
            else if (!hasBest || CompareSymbols(candidateSymbol, bestCandidate) < 0)
            {
                bestCandidate = candidateSymbol;
                hasBest = true;
            }
        }

        return hasBest ? bestCandidate : null;
    }

    private static int[] ToRunes(string value)
    {
        var result = new List<int>(value.Length);
        foreach (Rune rune in value.EnumerateRunes())
        {
            result.Add(rune.Value);
        }

        return result.ToArray();
    }

    private static double LevenshteinWithMax(int[] left, int[] right, double maxValue)
    {
        int bufferSize = right.Length + 1;
        var previous = new double[bufferSize];
        var current = new double[bufferSize];
        double big = maxValue + 0.01;
        for (int index = 0; index < previous.Length; index++)
        {
            previous[index] = index;
        }

        for (int i = 1; i <= left.Length; i++)
        {
            int c1 = left[i - 1];
            int minJ = Math.Max((int)Math.Ceiling(i - maxValue), 1);
            int maxJ = Math.Min((int)Math.Floor(maxValue + i), right.Length);
            double columnMin = i;
            current[0] = columnMin;
            for (int j = 1; j < minJ; j++)
            {
                current[j] = big;
            }

            for (int j = minJ; j <= maxJ; j++)
            {
                double substitutionDistance = ToLowerRune(left[i - 1]) == ToLowerRune(right[j - 1])
                    ? previous[j - 1] + 0.1
                    : previous[j - 1] + 2;
                double distance = c1 == right[j - 1]
                    ? previous[j - 1]
                    : Math.Min(previous[j] + 1, Math.Min(current[j - 1] + 1, substitutionDistance));
                current[j] = distance;
                columnMin = Math.Min(columnMin, distance);
            }

            for (int j = maxJ + 1; j <= right.Length; j++)
            {
                current[j] = big;
            }

            if (columnMin > maxValue)
            {
                return -1;
            }

            (previous, current) = (current, previous);
        }

        double result = previous[right.Length];
        return result > maxValue ? -1 : result;
    }

    private static int ToLowerRune(int value)
    {
        return Rune.IsValid(value) ? Rune.ToLowerInvariant(new Rune(value)).Value : value;
    }

    private string GetSuggestedLibForNonExistentProperty(string missingProperty, Type containingType)
    {
        _ = missingProperty;
        Symbol? container = GetApparentType(containingType).SymbolValue;
        if (container is not null && SuggestedLibContainerNames.Contains(container.Name()))
        {
            throw UnsupportedPropertyAccessFeature("target-library feature-map suggestions");
        }

        return string.Empty;
    }

    private Type? GetPromisedTypeOfPromiseForPropertyDiagnostics(Type type)
    {
        if (IsTypeAny(type))
        {
            return null;
        }

        if (GetTypeOfPropertyOfType(type, "then") is not null)
        {
            throw UnsupportedPropertyAccessFeature("Promise unwrapping property diagnostics");
        }

        return null;
    }

    private bool TypeHasStaticProperty(string propName, Type containingType)
    {
        Symbol? symbol = containingType.SymbolValue;
        if (symbol is null)
        {
            return false;
        }

        Symbol? prop = GetPropertyOfType(GetTypeOfSymbol(symbol), propName);
        return prop?.ValueDeclaration() is { } declaration && IsStaticDeclaration(declaration);
    }

    private Diagnostic? ElaborateNeverIntersection(Diagnostic? chain, Node propNode, Type containingType)
    {
        _ = propNode;
        if ((containingType.Flags() & TypeFlags.Intersection) != 0)
        {
            throw UnsupportedPropertyAccessFeature("never-intersection property elaboration");
        }

        return chain;
    }

    private bool ContainerSeemsToBeEmptyDomElement(Type containingType)
    {
        if (CompilerOptions?.Lib is { } lib && Array.IndexOf(lib, "lib.dom.d.ts") >= 0)
        {
            return false;
        }

        if (!EveryContainedType(containingType, HasCommonDomTypeName))
        {
            return false;
        }

        throw UnsupportedPropertyAccessFeature("empty DOM element property suggestion analysis");
    }

    private static bool EveryContainedType(Type type, Func<Type, bool> predicate)
    {
        if ((type.Flags() & TypeFlags.UnionOrIntersection) != 0)
        {
            Type[] types = type.Types() ?? [];
            for (int index = 0; index < types.Length; index++)
            {
                if (!EveryContainedType(types[index], predicate))
                {
                    return false;
                }
            }

            return true;
        }

        return predicate(type);
    }

    private static bool HasCommonDomTypeName(Type type)
    {
        string name = type.SymbolValue?.Name() ?? string.Empty;
        return name is "EventTarget" or "Node" or "Element" ||
               (name.StartsWith("HTML", StringComparison.Ordinal) &&
                name.EndsWith("Element", StringComparison.Ordinal));
    }

    private bool CheckAndReportErrorForExtendingInterface(Node errorLocation)
    {
        Node? expression = GetEntityNameForExtendingInterface(errorLocation);
        if (expression is not null)
        {
            throw UnsupportedPropertyAccessFeature("interface-extension heritage diagnostics");
        }

        return false;
    }

    private static Node? GetEntityNameForExtendingInterface(Node node)
    {
        for (Node? current = node; current is not null; current = current.Parent)
        {
            switch (current.Kind)
            {
                case Kind.Identifier:
                case Kind.QualifiedName:
                case Kind.PropertyAccessExpression:
                    if (current.Parent is null)
                    {
                        return null;
                    }

                    continue;
                case Kind.TypeReference:
                    return NodeCasts.AsTypeReferenceNode(current).TypeName;
                case Kind.ExpressionWithTypeArguments:
                {
                    Node? expression = NodeCasts.AsExpressionWithTypeArguments(current).Expression;
                    return expression is not null && AstTools.IsEntityNameExpression(expression) ? expression : null;
                }
                default:
                    return null;
            }
        }

        return null;
    }

    private void MarkLinkedReferenceForProperty(Node location, Symbol? propSymbol, Type? parentType)
    {
        if (!CanCollectSymbolAliasAccessibilityData)
        {
            return;
        }

        if ((location.Flags & NodeFlags.Ambient) != 0 &&
            !AstTools.IsPropertySignatureDeclaration(location) &&
            location.Kind != Kind.PropertyDeclaration)
        {
            return;
        }

        Node? left = location.Kind == Kind.PropertyAccessExpression
            ? NodeCasts.AsPropertyAccessExpression(location).Expression
            : NodeCasts.AsQualifiedName(location).Left;
        if (left is null || left.Kind == Kind.ThisKeyword || left.Kind != Kind.Identifier)
        {
            return;
        }

        Symbol? parentSymbol = GetResolvedSymbol(left);
        if (parentSymbol is null || ReferenceEquals(parentSymbol, UnknownSymbol))
        {
            return;
        }

        if ((parentSymbol.Flags() & SymbolFlags.Alias) != 0)
        {
            throw UnsupportedPropertyAccessFeature("alias accessibility tracking for property access");
        }

        _ = propSymbol;
        _ = parentType;
    }

    private void MarkLinkedReferences(Node location, ReferenceHint hint, Symbol? propSymbol, Type? parentType)
    {
        if (!CanCollectSymbolAliasAccessibilityData)
        {
            return;
        }

        if (hint == ReferenceHint.Property)
        {
            MarkLinkedReferenceForProperty(location, propSymbol, parentType);
            return;
        }

        throw UnsupportedPropertyAccessFeature("non-property linked-reference tracking");
    }

    private void MarkPropertyAsReferenced(Symbol prop, Node? nodeForCheckWriteOnly, bool isSelfTypeAccess)
    {
        if ((prop.Flags() & SymbolFlags.ClassMember) == 0 || prop.ValueDeclaration() is null)
        {
            return;
        }

        Node declaration = prop.ValueDeclaration()!;
        ModifierFlags modifiers = GetDeclarationModifierFlagsFromSymbol(prop);
        bool hasPrivateModifier = (modifiers & ModifierFlags.Private) != 0;
        Node? name = NodeAccessors.Name(declaration);
        bool hasPrivateIdentifier = name is not null && AstTools.IsPrivateIdentifier(name);
        if (!hasPrivateModifier && !hasPrivateIdentifier)
        {
            return;
        }

        if (nodeForCheckWriteOnly is not null &&
            IsWriteOnlyAccess(nodeForCheckWriteOnly) &&
            (prop.Flags() & SymbolFlags.SetAccessor) == 0)
        {
            return;
        }

        if (isSelfTypeAccess && nodeForCheckWriteOnly is not null)
        {
            // Find any FunctionLikeDeclaration because those create a new 'this' binding. But this
            // should only matter for methods (or getters/setters).
            Node? containingMethod = nodeForCheckWriteOnly;
            while (containingMethod is not null &&
                   !AstTools.IsFunctionLikeDeclarationKind(containingMethod.Kind))
            {
                containingMethod = containingMethod.Parent;
            }

            if (containingMethod is not null &&
                ReferenceEquals(GetSymbolOfDeclaration(containingMethod), prop))
            {
                return;
            }
        }

        Symbol target = prop;
        if ((prop.CheckFlags() & CheckFlags.Instantiated) != 0)
        {
            target = ValueSymbolLinks.Get(prop).Target
                ?? throw new InvalidOperationException("Instantiated symbol has no target.");
        }

        SymbolReferenceLinks.Get(target).ReferenceKinds |= SymbolFlags.All;
    }

    private bool IsSelfTypeAccess(Node name, Symbol? parent)
    {
        if (name.Kind == Kind.ThisKeyword)
        {
            return true;
        }

        if (parent is null || !AstTools.IsEntityNameExpression(name))
        {
            return false;
        }

        Node? first = GetFirstIdentifierInEntityName(name);
        return first is not null && ReferenceEquals(parent, GetResolvedSymbol(first));
    }

    private static Node? GetFirstIdentifierInEntityName(Node name)
    {
        Node current = name;
        while (current.Kind == Kind.QualifiedName)
        {
            current = NodeCasts.AsQualifiedName(current).Left
                ?? throw new InvalidOperationException("Qualified name has no left side.");
        }

        while (current.Kind == Kind.PropertyAccessExpression)
        {
            current = NodeCasts.AsPropertyAccessExpression(current).Expression
                ?? throw new InvalidOperationException("Property access expression has no expression.");
        }

        return current.Kind == Kind.Identifier ? current : null;
    }

    private Symbol ResolveAliasWithDeprecationCheck(Symbol symbol, Node location)
    {
        if ((symbol.Flags() & SymbolFlags.Alias) == 0)
        {
            return symbol;
        }

        _ = location;
        throw UnsupportedPropertyAccessFeature("alias resolution with deprecation checks");
    }

    private bool IsPossiblyDeprecated(Symbol symbol) => IsPossiblyDeprecated(symbol.ValueDeclaration());

    private static bool IsPossiblyDeprecated(Node? declaration) =>
        declaration is not null && (declaration.Flags & NodeFlags.PossiblyContainsDeprecatedTag) != 0;

    private bool IsUncalledFunctionReference(Node node, Symbol symbol)
    {
        _ = node;
        _ = symbol;
        throw UnsupportedPropertyAccessFeature("uncalled function deprecation reference analysis");
    }

    private void CheckPropertyNotUsedBeforeDeclaration(Symbol prop, Node node, Node right)
    {
        _ = right;
        Node? valueDeclaration = prop.ValueDeclaration();
        if (valueDeclaration is null ||
            AstTools.GetSourceFileOfNode(node)?.IsDeclarationFile == true)
        {
            return;
        }

        if (IsInPropertyInitializerOrClassStaticBlock(node, ignoreArrowFunctions: false))
        {
            throw UnsupportedPropertyAccessFeature("property use-before-initialization diagnostics");
        }

        if (valueDeclaration.Kind == Kind.ClassDeclaration)
        {
            throw UnsupportedPropertyAccessFeature("class use-before-declaration diagnostics");
        }
    }

    private static bool IsInPropertyInitializerOrClassStaticBlock(Node node, bool ignoreArrowFunctions)
    {
        for (Node? current = node; current is not null; current = current.Parent)
        {
            switch (current.Kind)
            {
                case Kind.PropertyDeclaration:
                case Kind.ClassStaticBlockDeclaration:
                    return true;
                case Kind.TypeQuery:
                case Kind.JsxClosingElement:
                    return false;
                case Kind.ArrowFunction:
                    if (ignoreArrowFunctions)
                    {
                        continue;
                    }

                    return false;
                case Kind.Block:
                    if (current.Parent is not null &&
                        AstTools.IsFunctionLikeDeclarationKind(current.Parent.Kind) &&
                        current.Parent.Kind != Kind.ArrowFunction)
                    {
                        return false;
                    }

                    continue;
            }
        }

        return false;
    }

    private bool CheckPropertyAccessibility(Node node, bool isSuper, bool writing, Type type, Symbol prop)
    {
        Node? errorNode = node.Kind switch
        {
            Kind.PropertyAccessExpression => NodeCasts.AsPropertyAccessExpression(node).Name,
            Kind.QualifiedName => NodeCasts.AsQualifiedName(node).Right,
            Kind.ImportType => node,
            _ => NodeAccessors.Name(node),
        };
        return CheckPropertyAccessibilityAtLocation(node, isSuper, writing, type, prop, errorNode);
    }

    private bool CheckPropertyAccessibilityAtLocation(
        Node location,
        bool isSuper,
        bool writing,
        Type containingType,
        Symbol prop,
        Node? errorNode)
    {
        ModifierFlags flags = GetDeclarationModifierFlagsFromSymbolEx(prop, writing);
        if (isSuper || (flags & ModifierFlags.Abstract) != 0)
        {
            throw UnsupportedPropertyAccessFeature("super or abstract property accessibility");
        }

        if ((flags & ModifierFlags.NonPublicAccessibilityModifier) == 0)
        {
            return true;
        }

        // Property is known to be private or protected at this point.
        // Private property is accessible if the property is within the declaring class.
        if ((flags & ModifierFlags.Private) != 0)
        {
            Symbol? parent = GetParentOfSymbol(prop);
            Node? declaringClassDeclaration = parent is null
                ? null
                : GetClassLikeDeclarationOfSymbolForNew(parent);
            if (declaringClassDeclaration is null ||
                !IsNodeWithinClassForNew(location, declaringClassDeclaration))
            {
                if (errorNode is not null)
                {
                    Type? declaringClass = null;
                    Symbol? rawParent = prop.Parent();
                    if (rawParent is not null &&
                        (rawParent.Flags() & SymbolFlags.Class) != 0 &&
                        parent is not null)
                    {
                        declaringClass = GetDeclaredTypeOfSymbol(parent);
                    }

                    Type classType = declaringClass ?? containingType;
                    _ = Error(
                        errorNode,
                        DiagnosticMessages.Property0IsPrivateAndOnlyAccessibleWithinClass1,
                        SymbolToString(prop),
                        TypeToStringForAccess(classType));
                }

                return false;
            }

            return true;
        }

        throw UnsupportedPropertyAccessFeature("protected property accessibility");
    }

    private bool IsAssignmentToReadonlyEntity(Node expr, Symbol symbol, AssignmentKind assignmentKind)
    {
        if (assignmentKind == AssignmentKind.None)
        {
            return false;
        }

        if (AstTools.IsAccessExpression(expr))
        {
            Node? receiver = NodeAccessors.Expression(expr);
            Node? node = receiver is null ? null : AstTools.SkipParentheses(receiver);
            if (node is not null && node.Kind == Kind.Identifier)
            {
                Symbol expressionSymbol = GetResolvedSymbol(node);
                if ((expressionSymbol.Flags() & SymbolFlags.ModuleExports) != 0)
                {
                    return false;
                }
            }
        }

        if (IsReadonlySymbolForRelation(symbol))
        {
            if ((symbol.Flags() & SymbolFlags.Property) != 0 &&
                AstTools.IsAccessExpression(expr) &&
                NodeAccessors.Expression(expr)?.Kind == Kind.ThisKeyword)
            {
                throw UnsupportedPropertyAccessFeature("readonly constructor property assignment analysis");
            }

            return true;
        }

        if (AstTools.IsAccessExpression(expr))
        {
            Node? receiver = NodeAccessors.Expression(expr);
            Node? node = receiver is null ? null : AstTools.SkipParentheses(receiver);
            if (node is not null && node.Kind == Kind.Identifier &&
                (GetResolvedSymbol(node).Flags() & SymbolFlags.Alias) != 0)
            {
                throw UnsupportedPropertyAccessFeature("namespace-import readonly reference analysis");
            }
        }

        return false;
    }

    private bool IsThisPropertyAccessInConstructor(Node node, Symbol prop)
    {
        if (NodeAccessors.Expression(node)?.Kind == Kind.ThisKeyword)
        {
            Node? declaration = prop.ValueDeclaration();
            if (declaration is not null && declaration.Kind == Kind.BinaryExpression)
            {
                throw UnsupportedPropertyAccessFeature("constructor-declared this property analysis");
            }

            if (IsAutoTypedProperty(prop))
            {
                throw UnsupportedPropertyAccessFeature("constructor auto-typed this property");
            }
        }

        return false;
    }

    private static bool IsWriteAccess(Node node) => GetAccessKind(node) != AccessKind.Read;

    private static bool IsDeleteTarget(Node node)
    {
        if (!AstTools.IsAccessExpression(node))
        {
            return false;
        }

        Node? parent = node.Parent;
        while (parent is not null && parent.Kind == Kind.ParenthesizedExpression)
        {
            parent = parent.Parent;
        }

        return parent is not null && parent.Kind == Kind.DeleteExpression;
    }

    private static bool IsConstEnumObjectType(Type type) =>
        (type.ObjectFlags() & ObjectFlags.Anonymous) != 0 &&
        type.SymbolValue is { } symbol &&
        (symbol.Flags() & SymbolFlags.ConstEnum) != 0;

    private static bool IsJSDocNameReferenceContext(Node node)
    {
        if ((node.Flags & NodeFlags.JSDoc) == 0)
        {
            return false;
        }

        for (Node? current = node; current is not null; current = current.Parent)
        {
            if (AstTools.IsJSDocNameReference(current) ||
                current.Kind is Kind.JSDocLink or Kind.JSDocLinkCode or Kind.JSDocLinkPlain)
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsNodeDescendantOf(Node node, Node? ancestor)
    {
        for (Node? current = node; current is not null; current = current.Parent)
        {
            if (ReferenceEquals(current, ancestor))
            {
                return true;
            }
        }

        return false;
    }

    private static NotSupportedException UnsupportedPropertyAccessFeature(string feature) =>
        new($"Checker/PropertyAccess feature '{feature}' is outside the ported slice.");
}
