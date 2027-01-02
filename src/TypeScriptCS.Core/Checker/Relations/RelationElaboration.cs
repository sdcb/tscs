// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream file: .reference/TypeScript/tsc/internal/checker/relater.go (elaborateError,
// elaborateDidYouMeanToCallOrConstruct, elaborateObjectLiteral,
// elaborateArrayLiteral, elaborateElement, getBestMatchIndexedAccessTypeOrUndefined,
// checkExpressionForMutableLocationWithContextualType, elaborateArrowFunction,
// createPromiseType, getBestMatchingType, and findMatchingTypeReferenceOrTypeAliasReference).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: ports relation-error elaboration and its precise
// element/property diagnostic locations to TypeScriptCS using the shared AST,
// checker, relation, indexed-access, signature, and object-type slices. Structured
// fallback replays the relation with an error reporter so generic-reference
// type-argument failures preserve the upstream compatibility-pyramid chain.

using System;
using System.Collections.Generic;
using System.Globalization;
using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.Diagnostics;
using AstTools = TypeScriptCS.Ast.Ast;
using Diagnostic = TypeScriptCS.Ast.Diagnostic;
using JsNumber = TypeScriptCS.JsNum.Number;

namespace TypeScriptCS.Checker;

internal partial class Checker
{
    private Type? _globalPromiseTypeForArrowElaboration;
    private bool _globalPromiseTypeForArrowElaborationInitialized;
    private Symbol? _globalAwaitedSymbolForArrowElaboration;
    private bool _globalAwaitedSymbolForArrowElaborationInitialized;

    /// <summary>
    /// Ports upstream <c>elaborateError</c>, including the construct-before-call
    /// signature suggestion order and the object-literal/array-literal branches.
    /// The returned flag is true only when a more specific diagnostic was emitted.
    /// </summary>
    internal bool ElaborateErrorForRelation(
        Node? node,
        Type source,
        Type target,
        Relation relation,
        Message? headMessage,
        List<Diagnostic>? diagnosticOutput)
    {
        if (node is null || IsOrHasGenericConditional(target))
        {
            return false;
        }

        if (CompilerOptions?.NoCheck == Tristate.TSTrue)
        {
            return false;
        }

        if (ElaborateDidYouMeanToCallOrConstruct(
                node,
                source,
                target,
                relation,
                SignatureKind.Construct,
                headMessage,
                diagnosticOutput) ||
            ElaborateDidYouMeanToCallOrConstruct(
                node,
                source,
                target,
                relation,
                SignatureKind.Call,
                headMessage,
                diagnosticOutput))
        {
            return true;
        }

        switch (node.Kind)
        {
            case Kind.AsExpression:
                if (!IsConstAssertion(node))
                {
                    return false;
                }

                return ElaborateErrorForRelation(
                    NodeAccessors.Expression(node),
                    source,
                    target,
                    relation,
                    headMessage,
                    diagnosticOutput);

            case Kind.JsxExpression:
            case Kind.ParenthesizedExpression:
                return ElaborateErrorForRelation(
                    NodeAccessors.Expression(node),
                    source,
                    target,
                    relation,
                    headMessage,
                    diagnosticOutput);

            case Kind.BinaryExpression:
            {
                BinaryExpression binary = NodeCasts.AsBinaryExpression(node);
                Kind @operator = binary.OperatorToken?.Kind ?? Kind.Unknown;
                if (@operator is Kind.EqualsToken or Kind.CommaToken)
                {
                    return ElaborateErrorForRelation(
                        binary.Right,
                        source,
                        target,
                        relation,
                        headMessage,
                        diagnosticOutput);
                }

                return false;
            }

            case Kind.ObjectLiteralExpression:
                return ElaborateObjectLiteral(node, source, target, relation, diagnosticOutput);

            case Kind.ArrayLiteralExpression:
                return ElaborateArrayLiteral(node, source, target, relation, diagnosticOutput);

            case Kind.ArrowFunction:
                return ElaborateArrowFunction(node, source, target, relation, diagnosticOutput);

            case Kind.JsxAttributes:
                throw RelationDiagnosticReporter.UnsupportedRelationDiagnostic("JSX attribute elaboration");

            default:
                return false;
        }
    }

    /// <summary>
    /// Ports upstream <c>checkTypeRelatedToAndOptionallyElaborate</c>: tries the
    /// silent relation fast path, then expression elaboration, and finally the
    /// relation diagnostic fallback at the caller's error node.
    /// </summary>
    internal bool CheckTypeRelatedToAndOptionallyElaborateForRelation(
        Type source,
        Type target,
        Relation relation,
        Node? errorNode,
        Node? expr,
        Message? headMessage,
        List<Diagnostic>? diagnosticOutput)
    {
        if (IsTypeRelatedTo(source, target, relation))
        {
            return true;
        }

        if (errorNode is not null &&
            !ElaborateErrorForRelation(
                expr,
                source,
                target,
                relation,
                headMessage,
                diagnosticOutput))
        {
            return CheckTypeRelatedToForElaboration(
                source,
                target,
                relation,
                errorNode,
                headMessage,
                diagnosticOutput);
        }

        return false;
    }

    /// <summary>
    /// Ports upstream <c>elaborateDidYouMeanToCallOrConstruct</c>. A matching
    /// call or construct return type produces the ordinary relation diagnostic
    /// at the expression plus the upstream related message.
    /// </summary>
    private bool ElaborateDidYouMeanToCallOrConstruct(
        Node node,
        Type source,
        Type target,
        Relation relation,
        SignatureKind kind,
        Message? headMessage,
        List<Diagnostic>? diagnosticOutput)
    {
        // Primitive apparent types cannot contribute call/construct signatures in the
        // no-lib slice, and resolving them would require initialized wrapper globals.
        if ((source.Flags() &
             (TypeFlags.Object |
              TypeFlags.Union |
              TypeFlags.Intersection |
              TypeFlags.Instantiable)) == 0)
        {
            return false;
        }

        Signature[] signatures = GetSignaturesOfType(source, kind) ?? [];
        bool suggested = false;
        for (int index = 0; index < signatures.Length; index++)
        {
            Type returnType = GetReturnTypeOfSignature(signatures[index]);
            if ((returnType.Flags() & (TypeFlags.Any | TypeFlags.Never)) == 0 &&
                IsTypeRelatedTo(returnType, target, relation))
            {
                suggested = true;
                break;
            }
        }

        if (!suggested)
        {
            return false;
        }

        var diagnostics = new List<Diagnostic>();
        if (!CheckTypeRelatedToForElaboration(
                source,
                target,
                relation,
                node,
                headMessage,
                diagnostics))
        {
            if (diagnostics.Count == 0)
            {
                return false;
            }

            Diagnostic diagnostic = diagnostics[0];
            Message message = kind == SignatureKind.Construct
                ? DiagnosticMessages.DidYouMeanToUseNewWithThisExpression
                : DiagnosticMessages.DidYouMeanToCallThisExpression;
            diagnostic.AddRelatedInfo(CreateDiagnosticForNode(node, message));
            ReportDiagnostic(diagnostic, diagnosticOutput);
            return true;
        }

        return false;
    }

    /// <summary>
    /// Ports upstream <c>elaborateObjectLiteral</c>, checking each concrete
    /// non-spread property in source order and reporting at its initializer.
    /// </summary>
    private bool ElaborateObjectLiteral(
        Node node,
        Type source,
        Type target,
        Relation relation,
        List<Diagnostic>? diagnosticOutput)
    {
        if ((target.Flags() & (TypeFlags.Primitive | TypeFlags.Never)) != 0)
        {
            return false;
        }

        bool reportedError = false;
        Node[] properties = NodeCasts.AsObjectLiteralExpression(node).Properties?.Nodes ?? [];
        for (int index = 0; index < properties.Length; index++)
        {
            Node prop = properties[index];
            if (AstTools.IsSpreadAssignment(prop))
            {
                continue;
            }

            Symbol? propertySymbol = GetSymbolOfDeclaration(prop);
            if (propertySymbol is null)
            {
                continue;
            }

            Type nameType = GetLiteralTypeFromPropertyForRelation(
                propertySymbol,
                TypeFlags.StringOrNumberLiteralOrUnique);
            if ((nameType.Flags() & TypeFlags.Never) != 0)
            {
                continue;
            }

            Node? name = NodeAccessors.Name(prop);
            if (name is null)
            {
                continue;
            }

            switch (prop.Kind)
            {
                case Kind.SetAccessor:
                case Kind.GetAccessor:
                case Kind.MethodDeclaration:
                case Kind.ShorthandPropertyAssignment:
                    reportedError = ElaborateElement(
                        source,
                        target,
                        relation,
                        name,
                        next: null,
                        nameType,
                        errorMessage: null,
                        diagnosticFactory: null,
                        diagnosticOutput) || reportedError;
                    break;

                case Kind.PropertyAssignment:
                {
                    Message? message = IsComputedNonLiteralName(name)
                        ? DiagnosticMessages.TypeOfComputedPropertySValueIs0WhichIsNotAssignableToType1
                        : null;
                    reportedError = ElaborateElement(
                        source,
                        target,
                        relation,
                        name,
                        NodeAccessors.Initializer(prop),
                        nameType,
                        message,
                        diagnosticFactory: null,
                        diagnosticOutput) || reportedError;
                    break;
                }
            }
        }

        return reportedError;
    }

    /// <summary>
    /// Ports upstream <c>elaborateArrayLiteral</c>. Arrays without tuple-like
    /// types are rechecked under the contextual tuple/array target, then each
    /// present element is elaborated at its effective check node.
    /// </summary>
    private bool ElaborateArrayLiteral(
        Node node,
        Type source,
        Type target,
        Relation relation,
        List<Diagnostic>? diagnosticOutput)
    {
        if ((target.Flags() & (TypeFlags.Primitive | TypeFlags.Never)) != 0)
        {
            return false;
        }

        if (!IsTupleLikeType(source))
        {
            PushContextualType(node, target, isCache: false);
            try
            {
                source = CheckArrayLiteral(node, CheckMode.Contextual | CheckMode.ForceTuple);
            }
            finally
            {
                PopContextualType();
            }

            if (!IsTupleLikeType(source))
            {
                return false;
            }
        }

        bool reportedError = false;
        Node[] elements = NodeCasts.AsArrayLiteralExpression(node).Elements?.Nodes ?? [];
        bool targetIsTupleLike = IsTupleLikeType(target);
        for (int index = 0; index < elements.Length; index++)
        {
            Node element = elements[index];
            if (AstTools.IsOmittedExpression(element) ||
                (targetIsTupleLike &&
                 GetPropertyOfType(target, index.ToString(CultureInfo.InvariantCulture)) is null))
            {
                continue;
            }

            Type nameType = GetNumberLiteralType(new JsNumber(index));
            Node checkNode = GetEffectiveCheckNode(element);
            reportedError = ElaborateElement(
                source,
                target,
                relation,
                checkNode,
                checkNode,
                nameType,
                errorMessage: null,
                diagnosticFactory: null,
                diagnosticOutput) || reportedError;
        }

        return reportedError;
    }

    /// <summary>
    /// Ports upstream <c>elaborateElement</c>. The property or element node is
    /// selected only after nested elaboration cannot provide a more specific
    /// location, and non-default-library declarations are attached as related
    /// information using their UTF-8 ranges.
    /// </summary>
    private bool ElaborateElement(
        Type source,
        Type target,
        Relation relation,
        Node prop,
        Node? next,
        Type nameType,
        Message? errorMessage,
        Func<Node, Diagnostic>? diagnosticFactory,
        List<Diagnostic>? diagnosticOutput)
    {
        Type? targetPropType = GetBestMatchIndexedAccessTypeOrUndefinedForRelation(
            source,
            target,
            nameType);
        if (targetPropType is null || (targetPropType.Flags() & TypeFlags.IndexedAccess) != 0)
        {
            return false;
        }

        Type? sourcePropType = GetIndexedAccessTypeOrUndefined(
            source,
            nameType,
            AccessFlags.None,
            accessNode: null,
            alias: null);
        if (sourcePropType is null || IsTypeRelatedTo(sourcePropType, targetPropType, relation))
        {
            return false;
        }

        if (next is not null &&
            ElaborateErrorForRelation(
                next,
                sourcePropType,
                targetPropType,
                relation,
                headMessage: null,
                diagnosticOutput))
        {
            return true;
        }

        var diagnostics = new List<Diagnostic>();
        Type specificSource = sourcePropType;
        if (next is not null)
        {
            specificSource = CheckExpressionForMutableLocationWithContextualType(next, sourcePropType);
        }

        if (diagnosticFactory is not null)
        {
            diagnostics.Add(diagnosticFactory(prop));
        }
        else if (ExactOptionalPropertyTypes &&
                 IsExactOptionalPropertyMismatchForRelation(specificSource, targetPropType))
        {
            diagnostics.Add(CreateDiagnosticForNode(
                prop,
                DiagnosticMessages.Type0IsNotAssignableToType1WithExactOptionalPropertyTypesColonTrueConsiderAddingUndefinedToTheTypeOfTheTarget,
                TypeToString(specificSource),
                TypeToString(targetPropType)));
        }
        else
        {
            string indexedPropertyName = GetPropertyNameFromIndexForRelation(nameType, accessNode: null);
            Symbol? indexedTargetProp = GetPropertyOfType(target, indexedPropertyName);
            bool targetIsOptional =
                ((indexedTargetProp?.Flags() ?? SymbolFlags.None) & SymbolFlags.Optional) != 0;
            Symbol? indexedSourceProp = GetPropertyOfType(source, indexedPropertyName);
            bool sourceIsOptional =
                ((indexedSourceProp?.Flags() ?? SymbolFlags.None) & SymbolFlags.Optional) != 0;

            Type targetCheckType = RemoveMissingType(targetPropType, targetIsOptional);
            Type sourceCheckType = RemoveMissingType(
                sourcePropType,
                targetIsOptional && sourceIsOptional);

            bool result = CheckTypeRelatedToForElaboration(
                specificSource,
                targetCheckType,
                relation,
                prop,
                errorMessage,
                diagnostics);
            if (result && !ReferenceEquals(specificSource, sourcePropType))
            {
                _ = CheckTypeRelatedToForElaboration(
                    sourceCheckType,
                    targetCheckType,
                    relation,
                    prop,
                    errorMessage,
                    diagnostics);
            }
        }

        if (diagnostics.Count == 0)
        {
            return false;
        }

        Diagnostic diagnostic = diagnostics[0];
        string propertyName = string.Empty;
        Symbol? targetProp = null;
        if (IsTypeUsableAsPropertyNameForObjectLiteral(nameType))
        {
            propertyName = GetPropertyNameFromType(nameType);
            targetProp = GetPropertyOfType(target, propertyName);
        }

        bool issuedElaboration = false;
        if (targetProp is null)
        {
            IndexInfo? indexInfo = GetApplicableIndexInfo(target, nameType);
            if (indexInfo?.Declaration() is { } indexDeclaration &&
                !IsSourceFileDefaultLibraryForRelation(indexDeclaration))
            {
                issuedElaboration = true;
                diagnostic.AddRelatedInfo(CreateDiagnosticForNode(
                    indexDeclaration,
                    DiagnosticMessages.TheExpectedTypeComesFromThisIndexSignature));
            }
        }

        Node[]? targetPropDeclarations = targetProp?.Declarations();
        Node[]? targetDeclarations = target.SymbolValue?.Declarations();
        if (!issuedElaboration &&
            ((targetPropDeclarations is { Length: > 0 }) ||
             (targetDeclarations is { Length: > 0 })))
        {
            Node targetNode = targetPropDeclarations is { Length: > 0 }
                ? targetPropDeclarations[0]
                : targetDeclarations![0];
            if (propertyName.Length == 0 ||
                (nameType.Flags() & TypeFlags.UniqueESSymbol) != 0)
            {
                propertyName = TypeToString(nameType);
            }

            if (!IsSourceFileDefaultLibraryForRelation(targetNode))
            {
                diagnostic.AddRelatedInfo(CreateDiagnosticForNode(
                    targetNode,
                    DiagnosticMessages.TheExpectedTypeComesFromProperty0WhichIsDeclaredHereOnType1,
                    propertyName,
                    TypeToString(target)));
            }
        }

        ReportDiagnostic(diagnostic, diagnosticOutput);
        return true;
    }

    /// <summary>
    /// Ports upstream <c>getBestMatchIndexedAccessTypeOrUndefined</c>. Existing
    /// indexed access is preferred; union constituents use the relation-owned
    /// matching order before lookup is retried.
    /// </summary>
    private Type? GetBestMatchIndexedAccessTypeOrUndefinedForRelation(
        Type source,
        Type target,
        Type nameType)
    {
        Type? indexed = GetIndexedAccessTypeOrUndefined(
            target,
            nameType,
            AccessFlags.None,
            accessNode: null,
            alias: null);
        if (indexed is not null)
        {
            return indexed;
        }

        if ((target.Flags() & TypeFlags.Union) != 0)
        {
            Type? best = GetBestMatchingTypeForRelation(source, target);
            if (best is not null)
            {
                return GetIndexedAccessTypeOrUndefined(
                    best,
                    nameType,
                    AccessFlags.None,
                    accessNode: null,
                    alias: null);
            }
        }

        return null;
    }

    /// <summary>Ports the ordered constituent matching part of upstream <c>getBestMatchingType</c>.</summary>
    private Type? GetBestMatchingTypeForRelation(Type source, Type target)
    {
        Type? matching = GetMatchingUnionConstituentForType(target, source);
        if (matching is not null)
        {
            return matching;
        }

        ObjectFlags sourceObjectFlags = source.ObjectFlags();
        if ((sourceObjectFlags & (ObjectFlags.Reference | ObjectFlags.Anonymous)) != 0 &&
            (target.Flags() & TypeFlags.Union) != 0)
        {
            Type[] targets = target.Types() ?? [];
            for (int index = 0; index < targets.Length; index++)
            {
                Type candidate = targets[index];
                if ((candidate.Flags() & TypeFlags.Object) == 0)
                {
                    continue;
                }

                ObjectFlags overlap =
                    sourceObjectFlags & candidate.ObjectFlags();
                if ((overlap & ObjectFlags.Reference) != 0 &&
                    ReferenceEquals(source.Target(), candidate.Target()))
                {
                    return candidate;
                }

                if ((overlap & ObjectFlags.Anonymous) != 0 &&
                    source.Alias() is not null &&
                    candidate.Alias() is not null &&
                    ReferenceEquals(source.Alias()!.Symbol(), candidate.Alias()!.Symbol()))
                {
                    return candidate;
                }
            }
        }

        if (IsObjectLiteralTypeForRelation(source))
        {
            Type[] targets = target.Types() ?? [];
            bool hasArrayLike = false;
            for (int index = 0; index < targets.Length; index++)
            {
                if (IsArrayLikeType(targets[index]))
                {
                    hasArrayLike = true;
                    break;
                }
            }

            if (hasArrayLike)
            {
                for (int index = 0; index < targets.Length; index++)
                {
                    if (!IsArrayLikeType(targets[index]))
                    {
                        return targets[index];
                    }
                }
            }
        }

        Type[] unionTargets = target.Types() ?? [];
        if ((GetSignaturesOfType(source, SignatureKind.Call)?.Length ?? 0) != 0)
        {
            for (int index = 0; index < unionTargets.Length; index++)
            {
                if ((GetSignaturesOfType(unionTargets[index], SignatureKind.Call)?.Length ?? 0) != 0)
                {
                    return unionTargets[index];
                }
            }
        }

        if ((GetSignaturesOfType(source, SignatureKind.Construct)?.Length ?? 0) != 0)
        {
            for (int index = 0; index < unionTargets.Length; index++)
            {
                if ((GetSignaturesOfType(unionTargets[index], SignatureKind.Construct)?.Length ?? 0) != 0)
                {
                    return unionTargets[index];
                }
            }
        }

        if ((source.Flags() & (TypeFlags.Primitive | TypeFlags.InstantiablePrimitive)) == 0)
        {
            Type? bestMatch = null;
            int matchingCount = 0;
            Type sourceIndex = GetIndexType(source);
            for (int index = 0; index < unionTargets.Length; index++)
            {
                Type candidate = unionTargets[index];
                if ((candidate.Flags() & (TypeFlags.Primitive | TypeFlags.InstantiablePrimitive)) != 0)
                {
                    continue;
                }

                Type overlap = GetIntersectionType([sourceIndex, GetIndexType(candidate)]);
                if ((overlap.Flags() & TypeFlags.Index) != 0)
                {
                    return candidate;
                }

                if (IsUnitType(overlap) || (overlap.Flags() & TypeFlags.Union) != 0)
                {
                    int length = 1;
                    if ((overlap.Flags() & TypeFlags.Union) != 0)
                    {
                        Type[] overlapTypes = overlap.Types() ?? [];
                        length = 0;
                        for (int overlapIndex = 0; overlapIndex < overlapTypes.Length; overlapIndex++)
                        {
                            if (IsUnitType(overlapTypes[overlapIndex]))
                            {
                                length++;
                            }
                        }
                    }

                    if (length >= matchingCount)
                    {
                        bestMatch = candidate;
                        matchingCount = length;
                    }
                }
            }

            return bestMatch;
        }

        return null;
    }

    /// <summary>Ports upstream <c>checkExpressionForMutableLocationWithContextualType</c>.</summary>
    private Type CheckExpressionForMutableLocationWithContextualType(Node next, Type sourcePropType)
    {
        PushContextualType(next, sourcePropType, isCache: false);
        try
        {
            return CheckExpressionForMutableLocation(next, CheckMode.Contextual);
        }
        finally
        {
            PopContextualType();
        }
    }

    /// <summary>
    /// Ports upstream <c>elaborateArrowFunction</c> for expression-bodied arrows
    /// whose parameters are contextually typed. Return-expression elaboration runs
    /// before reporting the return mismatch, followed by the upstream expected-type
    /// and missing-async related diagnostics.
    /// </summary>
    private bool ElaborateArrowFunction(
        Node node,
        Type source,
        Type target,
        Relation relation,
        List<Diagnostic>? diagnosticOutput)
    {
        // Don't elaborate blocks or functions with annotated parameter types.
        Node? returnExpression = NodeAccessors.Body(node);
        if (returnExpression is null || AstTools.IsBlock(returnExpression))
        {
            return false;
        }

        Node[]? parameters = NodeAccessors.Parameters(node);
        if (parameters is not null)
        {
            for (int index = 0; index < parameters.Length; index++)
            {
                if (NodeAccessors.Type(parameters[index]) is not null)
                {
                    return false;
                }
            }
        }

        Signature? sourceSignature = GetSingleCallSignature(source);
        if (sourceSignature is null)
        {
            return false;
        }

        Signature[] targetSignatures = GetSignaturesOfType(target, SignatureKind.Call) ?? [];
        if (targetSignatures.Length == 0)
        {
            return false;
        }

        // Upstream getReturnTypeOfSignature infers arrow/function-expression returns
        // through FunctionExpressions; this bridge resolves the same cached signature.
        Type sourceReturn = GetFunctionExpressionReturnTypeOfSignature(sourceSignature);
        var targetReturnTypes = new Type[targetSignatures.Length];
        for (int index = 0; index < targetSignatures.Length; index++)
        {
            targetReturnTypes[index] = GetReturnTypeOfSignature(targetSignatures[index]);
        }

        Type targetReturn = GetUnionType(targetReturnTypes);
        if (CheckTypeRelatedTo(sourceReturn, targetReturn, relation, errorNode: null))
        {
            return false;
        }

        if (ElaborateErrorForRelation(
                returnExpression,
                sourceReturn,
                targetReturn,
                relation,
                headMessage: null,
                diagnosticOutput))
        {
            return true;
        }

        var diagnostics = new List<Diagnostic>();
        _ = CheckTypeRelatedToForElaboration(
            sourceReturn,
            targetReturn,
            relation,
            returnExpression,
            headMessage: null,
            diagnostics);
        if (diagnostics.Count == 0)
        {
            return false;
        }

        Diagnostic diagnostic = diagnostics[0];
        if (target.SymbolValue?.Declarations() is { Length: > 0 } targetDeclarations)
        {
            diagnostic.AddRelatedInfo(CreateDiagnosticForNode(
                targetDeclarations[0],
                DiagnosticMessages.TheExpectedTypeComesFromTheReturnTypeOfThisSignature));
        }

        if ((GetFunctionFlags(node) & FunctionFlags.Async) == 0 &&
            GetTypeOfPropertyOfType(sourceReturn, "then") is null &&
            CheckTypeRelatedTo(
                CreatePromiseTypeForArrowElaboration(sourceReturn),
                targetReturn,
                relation,
                errorNode: null))
        {
            diagnostic.AddRelatedInfo(CreateDiagnosticForNode(
                node,
                DiagnosticMessages.DidYouMeanToMarkThisFunctionAsAsync));
        }

        ReportDiagnostic(diagnostic, diagnosticOutput);
        return true;
    }

    /// <summary>
    /// Ports the Promise wrapper invocation in upstream <c>createPromiseType</c>.
    /// The checked Promise resolver is memoized for this checker identity; an
    /// uninitialized standalone checker mirrors the no-Promise fallback state.
    /// </summary>
    private Type CreatePromiseTypeForArrowElaboration(Type promisedType)
    {
        Type globalPromiseType = GetGlobalPromiseTypeForArrowElaboration();
        if (!ReferenceEquals(globalPromiseType, EmptyGenericType))
        {
            Type unwrappedType = UnwrapAwaitedTypeForArrowElaboration(promisedType);
            Type awaitedType = GetAwaitedTypeNoAliasForBinaryOperator(unwrappedType)
                ?? throw new InvalidOperationException("Awaited type resolution returned null.");
            return CreateTypeReference(globalPromiseType, [awaitedType]);
        }

        return RequireInitializedType(UnknownType, nameof(UnknownType));
    }

    /// <summary>Resolves and memoizes the checked global Promise type used by arrow elaboration.</summary>
    private Type GetGlobalPromiseTypeForArrowElaboration()
    {
        if (!_globalPromiseTypeForArrowElaborationInitialized)
        {
            Type value;
            if (_globalTypesInitialized)
            {
                value = GetGlobalType("Promise", arity: 1, reportErrors: true);
            }
            else
            {
                EmptyGenericType ??= NewAnonymousType(null, null, null, null, null);
                value = EmptyGenericType;
            }

            _globalPromiseTypeForArrowElaboration = value;
            _globalPromiseTypeForArrowElaborationInitialized = true;
        }

        return _globalPromiseTypeForArrowElaboration!;
    }

    /// <summary>Ports upstream <c>unwrapAwaitedType</c> for arrow Promise elaboration.</summary>
    private Type UnwrapAwaitedTypeForArrowElaboration(Type type)
    {
        if ((type.Flags() & TypeFlags.Union) != 0)
        {
            return MapType(type, UnwrapAwaitedTypeForArrowElaboration)!;
        }

        if ((type.Flags() & TypeFlags.Conditional) != 0 &&
            type.Alias() is { } alias &&
            alias.TypeArguments() is { Length: 1 } typeArguments &&
            ReferenceEquals(alias.Symbol(), GetGlobalAwaitedSymbolForArrowElaboration()))
        {
            return typeArguments[0];
        }

        return type;
    }

    /// <summary>Resolves and memoizes the global Awaited alias without reporting missing-name errors.</summary>
    private Symbol? GetGlobalAwaitedSymbolForArrowElaboration()
    {
        if (!_globalAwaitedSymbolForArrowElaborationInitialized)
        {
            _globalAwaitedSymbolForArrowElaboration = _globalTypesInitialized
                ? GetGlobalTypeAliasSymbol("Awaited", arity: 1, reportErrors: false)
                : null;
            _globalAwaitedSymbolForArrowElaborationInitialized = true;
        }

        return _globalAwaitedSymbolForArrowElaboration;
    }

    /// <summary>Returns whether exact optional property types make this pair a missing-versus-undefined mismatch.</summary>
    private bool IsExactOptionalPropertyMismatchForRelation(Type source, Type target) =>
        MaybeTypeOfKind(source, TypeFlags.Undefined) && ContainsMissingType(target);

    /// <summary>Ports upstream <c>getPropertyNameFromIndex</c> for a literal or AST property name.</summary>
    private static string GetPropertyNameFromIndexForRelation(Type indexType, Node? accessNode)
    {
        if (IsTypeUsableAsPropertyNameForObjectLiteral(indexType))
        {
            return GetPropertyNameFromType(indexType);
        }

        if (accessNode is not null && AstTools.IsPropertyName(accessNode))
        {
            return AstTools.GetPropertyNameForPropertyNameNode(accessNode);
        }

        return AstTools.InternalSymbolNameMissing;
    }

    /// <summary>
    /// Runs an elaboration relation check. Primitive relations retain the exact
    /// existing compatibility-pyramid reporter; structured mismatches use its
    /// ordered message selection without rejecting the relation at the reporter
    /// boundary before a top-level diagnostic can be produced.
    /// </summary>
    private bool CheckTypeRelatedToForElaboration(
        Type source,
        Type target,
        Relation relation,
        Node errorNode,
        Message? headMessage,
        List<Diagnostic>? diagnosticOutput)
    {
        const TypeFlags structured =
            TypeFlags.Object | TypeFlags.Instantiable;
        if (((source.Flags() | target.Flags()) & structured) == 0)
        {
            return CheckTypeRelatedToEx(
                source,
                target,
                relation,
                errorNode,
                headMessage,
                diagnosticOutput);
        }

        if (IsTypeRelatedTo(source, target, relation))
        {
            return true;
        }

        if (IsObjectLiteralTypeForRelation(source) &&
            (source.ObjectFlags() & ObjectFlags.FreshLiteral) != 0)
        {
            Symbol? excessProperty = FindExcessPropertyForRelation(source, target, relation);
            if (excessProperty is not null)
            {
                ReportExcessPropertyErrorForElaboration(
                    source,
                    target,
                    relation,
                    excessProperty,
                    errorNode,
                    diagnosticOutput);
                return false;
            }
        }

        if (IsTupleType(target) &&
            IsArrayOrTupleType(source) &&
            TryReportTupleArityErrorForElaboration(
                source,
                target,
                relation,
                errorNode,
                headMessage,
                diagnosticOutput))
        {
            return false;
        }

        if ((source.Flags() & TypeFlags.Object) != 0 &&
            (target.Flags() & TypeFlags.Object) != 0 &&
            !(IsTupleType(target) && IsArrayOrTupleType(source)) &&
            ShouldReportUnmatchedPropertyErrorForElaboration(source, target))
        {
            Symbol[] unmatchedProperties = GetUnmatchedPropertiesForRelation(
                source,
                target,
                requireOptionalProperties: false,
                matchDiscriminantProperties: false);
            if (unmatchedProperties.Length != 0)
            {
                ReportUnmatchedPropertyErrorForElaboration(
                    source,
                    target,
                    unmatchedProperties,
                    errorNode,
                    diagnosticOutput);
                return false;
            }
        }

        var reporter = new RelationDiagnosticReporter(this, relation, errorNode);
        Diagnostic? diagnostic;
        if (CanDisplayRelationErrorTypes(source, target))
        {
            var chainReporter = new RelationDiagnosticReporter(
                this,
                relation,
                errorNode,
                allowStructuredRelationDiagnostics: true);
            Relater relater = GetRelater();
            relater.Relation = relation;
            relater.RelationCount = (16_000_000 - relation.Size()) / 8;
            relater.DiagnosticReporter = chainReporter;
            _ = relater.IsRelatedToEx(
                source,
                target,
                RecursionFlags.Both,
                reportErrors: true,
                IntersectionState.None,
                headMessage);
            PutRelater(relater);
            if (chainReporter.ErrorChain is not null)
            {
                diagnostic = CreateDiagnosticChainFromErrorChain(
                    chainReporter.ErrorChain,
                    chainReporter.ErrorNode,
                    chainReporter.RelatedInfo?.ToArray());
            }
            else
            {
                ReportPrimitiveWrapperErrorIfNeededForElaboration(reporter, source, target);
                reporter.ReportRelationError(headMessage, source, target);
                diagnostic = CreateDiagnosticChainFromErrorChain(
                    reporter.ErrorChain,
                    reporter.ErrorNode,
                    reporter.RelatedInfo?.ToArray());
            }
        }
        else
        {
            Message message = headMessage ??
                (ReferenceEquals(relation, ComparableRelation)
                    ? DiagnosticMessages.Type0IsNotComparableToType1
                    : DiagnosticMessages.Type0IsNotAssignableToType1);
            ReportPrimitiveWrapperErrorIfNeededForElaboration(reporter, source, target);

            reporter.ReportError(
                message,
                GetTypeNameForElaborationError(source),
                GetTypeNameForElaborationError(target));
            diagnostic = CreateDiagnosticChainFromErrorChain(
                reporter.ErrorChain,
                reporter.ErrorNode,
                reporter.RelatedInfo?.ToArray());
        }

        ReportDiagnostic(diagnostic, diagnosticOutput);
        return false;
    }

    /// <summary>Ports the wrapper-object guidance performed by upstream reportErrorResults before its outer message.</summary>
    private void ReportPrimitiveWrapperErrorIfNeededForElaboration(
        RelationDiagnosticReporter reporter,
        Type source,
        Type target)
    {
        if ((ReferenceEquals(source, GlobalStringType) && ReferenceEquals(target, StringType)) ||
            (ReferenceEquals(source, GlobalNumberType) && ReferenceEquals(target, NumberType)) ||
            (ReferenceEquals(source, GlobalBooleanType) && ReferenceEquals(target, BooleanType)) ||
            (ReferenceEquals(source, GlobalESSymbolType) && ReferenceEquals(target, ESSymbolType)))
        {
            reporter.ReportError(
                DiagnosticMessages.X0IsAPrimitiveBut1IsAWrapperObjectPreferUsing0WhenPossible,
                GetTypeNameForElaborationError(target),
                GetTypeNameForElaborationError(source));
        }
    }

    /// <summary>
    /// Ports the tuple-arity diagnostic branches of upstream <c>propertiesRelatedTo</c>
    /// and composes their messages under the outer relation diagnostic chain.
    /// </summary>
    private bool TryReportTupleArityErrorForElaboration(
        Type source,
        Type target,
        Relation relation,
        Node errorNode,
        Message? headMessage,
        List<Diagnostic>? diagnosticOutput)
    {
        TupleType targetTuple = target.TargetTupleType()!;
        bool sourceIsTuple = IsTupleType(source);
        TupleType? sourceTuple = sourceIsTuple ? source.TargetTupleType() : null;
        int sourceArity = GetTypeReferenceArity(source);
        int targetArity = GetTypeReferenceArity(target);
        bool sourceRest = sourceIsTuple
            ? (sourceTuple!.CombinedFlags & ElementFlags.Rest) != 0
            : true;
        bool targetHasVariableElement = (targetTuple.CombinedFlags & ElementFlags.Variable) != 0;
        int sourceMinLength = sourceIsTuple ? sourceTuple!.MinLength : 0;
        int targetMinLength = targetTuple.MinLength;

        Message? arityMessage = null;
        object?[]? arityArgs = null;
        if (!sourceRest && sourceArity < targetMinLength)
        {
            arityMessage = DiagnosticMessages.SourceHas0ElementSButTargetRequires1;
            arityArgs = [sourceArity, targetMinLength];
        }
        else if (!targetHasVariableElement && targetArity < sourceMinLength)
        {
            arityMessage = DiagnosticMessages.SourceHas0ElementSButTargetAllowsOnly1;
            arityArgs = [sourceMinLength, targetArity];
        }
        else if (!targetHasVariableElement && (sourceRest || targetArity < sourceArity))
        {
            if (sourceMinLength < targetMinLength)
            {
                arityMessage = DiagnosticMessages.TargetRequires0ElementSButSourceMayHaveFewer;
                arityArgs = [targetMinLength];
            }
            else
            {
                arityMessage = DiagnosticMessages.TargetAllowsOnly0ElementSButSourceMayHaveMore;
                arityArgs = [targetArity];
            }
        }

        if (arityMessage is null || arityArgs is null)
        {
            return false;
        }

        var reporter = new RelationDiagnosticReporter(this, relation, errorNode);
        reporter.ReportError(arityMessage, arityArgs);
        (string sourceType, string targetType) = GetTypeNamesForElaborationError(source, target);
        Message outerMessage = headMessage ??
            (ReferenceEquals(relation, ComparableRelation)
                ? DiagnosticMessages.Type0IsNotComparableToType1
                : DiagnosticMessages.Type0IsNotAssignableToType1);
        reporter.ReportError(outerMessage, sourceType, targetType);
        Diagnostic? diagnostic = CreateDiagnosticChainFromErrorChain(
            reporter.ErrorChain,
            reporter.ErrorNode,
            reporter.RelatedInfo?.ToArray());
        ReportDiagnostic(diagnostic, diagnosticOutput);
        return true;
    }

    /// <summary>Ports the excess-property diagnostic location and message selection from upstream hasExcessProperties.</summary>
    private void ReportExcessPropertyErrorForElaboration(
        Type source,
        Type target,
        Relation relation,
        Symbol property,
        Node errorNode,
        List<Diagnostic>? diagnosticOutput)
    {
        Node propertyErrorNode = errorNode;
        Node[]? literalDeclarations = source.SymbolValue?.Declarations();
        Node? objectLiteralDeclaration = literalDeclarations is { Length: > 0 }
            ? literalDeclarations[0]
            : null;
        Node? valueDeclaration = property.ValueDeclaration();
        Node? propertyNameNode = valueDeclaration is null
            ? null
            : NodeAccessors.Name(valueDeclaration);
        if (valueDeclaration is not null &&
            propertyNameNode is not null &&
            AstTools.IsObjectLiteralElement(valueDeclaration) &&
            IsWithinAncestorForElaboration(valueDeclaration, objectLiteralDeclaration) &&
            ReferenceEquals(
                AstTools.GetSourceFileOfNode(objectLiteralDeclaration),
                AstTools.GetSourceFileOfNode(errorNode)))
        {
            propertyErrorNode = propertyNameNode;
        }

        var reporter = new RelationDiagnosticReporter(this, relation, propertyErrorNode);
        string suggestion = propertyNameNode is not null && AstTools.IsIdentifier(propertyNameNode)
            ? GetSuggestionForNonexistentProperty(
                NodeAccessors.Text(propertyNameNode),
                target)
            : string.Empty;
        string propertyName = SymbolToString(property);
        string targetType = TypeToString(target);
        if (suggestion.Length != 0)
        {
            reporter.ReportError(
                DiagnosticMessages.ObjectLiteralMayOnlySpecifyKnownPropertiesBut0DoesNotExistInType1DidYouMeanToWrite2,
                propertyName,
                targetType,
                suggestion);
        }
        else
        {
            reporter.ReportError(
                DiagnosticMessages.ObjectLiteralMayOnlySpecifyKnownPropertiesAnd0DoesNotExistInType1,
                propertyName,
                targetType);
        }

        Diagnostic? diagnostic = CreateDiagnosticChainFromErrorChain(
            reporter.ErrorChain,
            reporter.ErrorNode,
            reporter.RelatedInfo?.ToArray());
        ReportDiagnostic(diagnostic, diagnosticOutput);
    }

    /// <summary>Ports upstream <c>shouldReportUnmatchedPropertyError</c>.</summary>
    private bool ShouldReportUnmatchedPropertyErrorForElaboration(Type source, Type target)
    {
        Signature[] typeCallSignatures = GetSignaturesOfType(source, SignatureKind.Call) ?? [];
        Signature[] typeConstructSignatures = GetSignaturesOfType(source, SignatureKind.Construct) ?? [];
        Symbol[] typeProperties = GetPropertiesOfObjectType(source) ?? [];
        if ((typeCallSignatures.Length != 0 || typeConstructSignatures.Length != 0) &&
            typeProperties.Length == 0)
        {
            Signature[] targetCallSignatures = GetSignaturesOfType(target, SignatureKind.Call) ?? [];
            Signature[] targetConstructSignatures = GetSignaturesOfType(target, SignatureKind.Construct) ?? [];
            if ((targetCallSignatures.Length != 0 && typeCallSignatures.Length != 0) ||
                (targetConstructSignatures.Length != 0 && typeConstructSignatures.Length != 0))
            {
                return true;
            }

            return false;
        }

        return true;
    }

    /// <summary>Ports upstream <c>reportUnmatchedProperty</c> for one or multiple missing required properties.</summary>
    private void ReportUnmatchedPropertyErrorForElaboration(
        Type source,
        Type target,
        Symbol[] unmatchedProperties,
        Node errorNode,
        List<Diagnostic>? diagnosticOutput)
    {
        (string sourceType, string targetType) = GetTypeNamesForElaborationError(source, target);
        if (unmatchedProperties.Length == 1)
        {
            Symbol unmatchedProperty = unmatchedProperties[0];
            string propertyName = SymbolToString(unmatchedProperty);
            Diagnostic diagnostic = CreateDiagnosticForNode(
                errorNode,
                DiagnosticMessages.Property0IsMissingInType1ButRequiredInType2,
                propertyName,
                sourceType,
                targetType);
            Node[]? declarations = unmatchedProperty.Declarations();
            if (declarations is { Length: > 0 })
            {
                diagnostic.AddRelatedInfo(CreateDiagnosticForNode(
                    declarations[0],
                    DiagnosticMessages.X0IsDeclaredHere,
                    propertyName));
            }

            ReportDiagnostic(diagnostic, diagnosticOutput);
            return;
        }

        var propertyNames = new List<string>(Math.Min(unmatchedProperties.Length, 4));
        int count = Math.Min(unmatchedProperties.Length, 4);
        for (int index = 0; index < count; index++)
        {
            propertyNames.Add(SymbolToString(unmatchedProperties[index]));
        }

        string names = string.Join(", ", propertyNames);
        Diagnostic missing = unmatchedProperties.Length > 5
            ? CreateDiagnosticForNode(
                errorNode,
                DiagnosticMessages.Type0IsMissingTheFollowingPropertiesFromType1Colon2And3More,
                sourceType,
                targetType,
                names,
                unmatchedProperties.Length - 4)
            : CreateDiagnosticForNode(
                errorNode,
                DiagnosticMessages.Type0IsMissingTheFollowingPropertiesFromType1Colon2,
                sourceType,
                targetType,
                names);
        ReportDiagnostic(missing, diagnosticOutput);
    }

    private static bool IsWithinAncestorForElaboration(Node node, Node? ancestor)
    {
        if (ancestor is null)
        {
            return false;
        }

        Node? current = node;
        while (current is not null)
        {
            if (ReferenceEquals(current, ancestor))
            {
                return true;
            }

            current = current.Parent;
        }

        return false;
    }

    /// <summary>Tests whether the shared diagnostic formatter can name both relation operands.</summary>
    private bool CanDisplayRelationErrorTypes(Type source, Type target)
    {
        try
        {
            _ = GetTypeNamesForErrorDisplay(source, target);
            return true;
        }
        catch (NotSupportedException)
        {
            return false;
        }
    }

    /// <summary>Returns an upstream-style type name for relation errors, with a narrow signature-only fallback.</summary>
    private string GetTypeNameForElaborationError(Type type)
    {
        try
        {
            return TypeToString(type);
        }
        catch (NotSupportedException)
        {
            if (TryFormatSimpleSignatureTypeForElaboration(type, out string text))
            {
                return text;
            }

            if (TryFormatObjectLiteralTypeForElaboration(type, depth: 0, out text))
            {
                return text;
            }

            throw;
        }
    }

    /// <summary>
    /// Formats the basic property members of an object-literal type for relation
    /// errors when the shared type display cannot represent property-assignment
    /// declarations. Complex members and index signatures remain explicit gaps.
    /// </summary>
    private bool TryFormatObjectLiteralTypeForElaboration(Type type, int depth, out string text)
    {
        text = string.Empty;
        if (depth > 16 ||
            (type.Flags() & TypeFlags.Object) == 0 ||
            (type.ObjectFlags() & ObjectFlags.ObjectLiteral) == 0)
        {
            return false;
        }

        Symbol[] properties = GetPropertiesOfType(type) ?? [];
        if (properties.Length == 0)
        {
            text = "{}";
            return true;
        }

        var members = new List<string>(properties.Length);
        for (int index = 0; index < properties.Length; index++)
        {
            Symbol property = properties[index];
            if ((property.Flags() & SymbolFlags.Property) == 0 ||
                !TryFormatTypeForElaboration(
                    GetTypeOfSymbol(property),
                    depth + 1,
                    out string propertyType))
            {
                return false;
            }

            string readonlyPrefix = IsReadonlySymbolForRelation(property)
                ? "readonly "
                : string.Empty;
            string optional = (property.Flags() & SymbolFlags.Optional) != 0
                ? "?"
                : string.Empty;
            members.Add(
                readonlyPrefix +
                SymbolToString(property) +
                optional +
                ": " +
                propertyType +
                ";");
        }

        text = "{ " + string.Join(" ", members) + " }";
        return true;
    }

    private bool TryFormatTypeForElaboration(Type type, int depth, out string text)
    {
        try
        {
            text = TypeToString(type);
            return true;
        }
        catch (NotSupportedException)
        {
            return TryFormatObjectLiteralTypeForElaboration(type, depth, out text) ||
                   TryFormatSimpleSignatureTypeForElaboration(type, out text);
        }
    }

    /// <summary>
    /// Returns the diagnostic pair without the unported expression-symbol context-sensitive
    /// guard. Distinct spellings retain the ordinary display; equal spellings request the
    /// fully-qualified printer exactly as getTypeNamesForErrorDisplay does.
    /// </summary>
    private (string Source, string Target) GetTypeNamesForElaborationError(Type source, Type target)
    {
        string sourceText = GetTypeNameForElaborationError(source);
        string targetText = GetTypeNameForElaborationError(target);
        if (string.Equals(sourceText, targetText, StringComparison.Ordinal))
        {
            sourceText = TypeToStringEx(
                source,
                null,
                TypeFormatFlags.UseFullyQualifiedType,
                null);
            targetText = TypeToStringEx(
                target,
                null,
                TypeFormatFlags.UseFullyQualifiedType,
                null);
        }

        return (sourceText, targetText);
    }

    /// <summary>
    /// Formats a signature-only anonymous type as the upstream type printer does for
    /// the simple callable/constructable shapes used by did-you-mean diagnostics.
    /// More complex callable objects, generics, and overload sets remain explicit gaps.
    /// </summary>
    private bool TryFormatSimpleSignatureTypeForElaboration(Type type, out string text)
    {
        text = string.Empty;
        if ((type.Flags() & TypeFlags.Object) == 0 ||
            (GetPropertiesOfType(type)?.Length ?? 0) != 0 ||
            (GetIndexInfosOfType(type)?.Length ?? 0) != 0)
        {
            return false;
        }

        Signature[] callSignatures = GetSignaturesOfType(type, SignatureKind.Call) ?? [];
        Signature[] constructSignatures = GetSignaturesOfType(type, SignatureKind.Construct) ?? [];
        Signature signature;
        bool isConstruct;
        if (callSignatures.Length == 1 && constructSignatures.Length == 0)
        {
            signature = callSignatures[0];
            isConstruct = false;
        }
        else if (callSignatures.Length == 0 && constructSignatures.Length == 1)
        {
            signature = constructSignatures[0];
            isConstruct = true;
        }
        else
        {
            return false;
        }

        if ((signature.TypeParameters()?.Length ?? 0) != 0)
        {
            return false;
        }

        Symbol[] parameters = signature.Parameters() ?? [];
        bool hasRestParameter = SignatureHasRestParameter(signature);
        int minArgumentCount = GetMinArgumentCount(signature);
        var parameterTexts = new List<string>(parameters.Length);
        for (int index = 0; index < parameters.Length; index++)
        {
            Symbol parameter = parameters[index];
            Type parameterType = GetTypeOfSymbol(parameter);
            string parameterTypeText;
            try
            {
                parameterTypeText = TypeToString(parameterType);
            }
            catch (NotSupportedException) when (
                TryFormatSimpleSignatureTypeForElaboration(parameterType, out string nested))
            {
                parameterTypeText = nested;
            }
            catch (NotSupportedException)
            {
                return false;
            }

            bool isRest = hasRestParameter && index == parameters.Length - 1;
            string prefix = isRest ? "..." : string.Empty;
            string optional = !isRest && index >= minArgumentCount ? "?" : string.Empty;
            parameterTexts.Add(
                prefix + parameter.Name() + optional + ": " + parameterTypeText);
        }

        Type returnType = GetReturnTypeOfSignature(signature);
        string returnText;
        try
        {
            returnText = TypeToString(returnType);
        }
        catch (NotSupportedException) when (
            TryFormatSimpleSignatureTypeForElaboration(returnType, out string nested))
        {
            returnText = nested;
        }
        catch (NotSupportedException)
        {
            return false;
        }

        text = (isConstruct ? "new " : string.Empty) +
               "(" + string.Join(", ", parameterTexts) + ") => " + returnText;
        return true;
    }

    /// <summary>Returns whether the node belongs to the program's default library.</summary>
    private bool IsSourceFileDefaultLibraryForRelation(Node node)
    {
        SourceFile? sourceFile = AstTools.GetSourceFileOfNode(node);
        if (sourceFile is null ||
            Program is null ||
            !FileIndexMap.TryGetValue(sourceFile, out int fileIndex) ||
            fileIndex < 0 ||
            fileIndex >= Program.Graph.Files.Length)
        {
            return false;
        }

        return Program.Graph.Files[fileIndex].IsDefaultLib;
    }
}
