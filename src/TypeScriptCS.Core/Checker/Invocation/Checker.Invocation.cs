// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/checker.go
// (checkCallExpression, isSymbolOrSymbolForCall, checkDeprecatedSignature, addDeprecatedSuggestionWithSignature,
// getDeprecatedSuggestionNode, tryGetPropertyAccessOrIdentifierToString,
// getResolvedSignature, resolveSignature, resolveCallExpression,
// the ordinary-call diagnostic branch of resolveCall, getOptionalCallSignature,
// getThisArgumentType, hasCorrectArity, getEffectiveCallArguments,
// resolveUntypedCall, resolveErrorCall,
// checkNonNullTypeWithReporter, reportCannotInvokePossiblyNullOrUndefinedError,
// isSignatureApplicable, getSpreadArgumentType, chooseOverload's generic
// candidate instantiation, checkTypeArguments, getTypeArgumentArityError,
// pickLongestCandidateSignature, getTypeArgumentsFromNodes, and
// createSyntheticExpression).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: connects parsed CallExpression nodes to the shared
// symbol, signature, call-candidate, relation, and diagnostics slices, preserving
// signature-link caching, fallback selection, any/error call resolution,
// nullable-call reporting, non-array rest applicability, generic inference and
// explicit type-argument checking, return-type identity, and UTF-8 diagnostic
// ranges. Optional-chain calls reuse the shared call-chain signature clones and
// optional-type markers, while deprecated signatures produce the upstream 6387
// suggestion with the declaration's @deprecated tag and printer-compatible
// signature text. Generic non-array rest inference, spread arguments, tuple-rest
// signature expansion, and complete non-callable-target diagnostics remain
// explicit boundaries.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using TypeScriptCS.Ast;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.Printer.Emit;
using TypeScriptCS.Printer.Writer;
using AstTools = TypeScriptCS.Ast.Ast;
using BinderTools = TypeScriptCS.Binder.Binder;
using PrinterImpl = TypeScriptCS.Printer.Emit.Printer;
using WriterImpl = TypeScriptCS.Printer.Writer.TextWriter;

namespace TypeScriptCS.Checker;

internal partial class Checker
{
    private const int InvocationSignatureMaximumLength = 160;

    private Signature? _resolvingSignature;
    private Signature? _anyCallSignature;
    private Func<Symbol?>? _getGlobalESSymbolConstructorSymbolOrNil;

    /// <summary>Ports upstream <c>checkCallExpression</c> for ordinary calls.</summary>
    internal Type CheckCallExpression(Node node, CheckMode checkMode)
    {
        ArgumentNullException.ThrowIfNull(node);
        CallExpression call = RequireInvocationCallExpression(node);
        Signature signature = GetResolvedSignature(node, null, checkMode);
        if (ReferenceEquals(signature, GetResolvingSignature()))
        {
            return RequireInitializedType(SilentNeverType, nameof(SilentNeverType));
        }

        CheckDeprecatedSignatureForInvocation(signature, node);
        Type returnType = GetReturnTypeOfSignature(signature);
        if ((returnType.Flags() & TypeFlags.ESSymbolLike) != 0 && IsSymbolOrSymbolForCallForInvocation(node))
        {
            return GetESSymbolLikeTypeForNode(WalkUpParenthesizedExpressions(call.Parent));
        }

        if (call.QuestionDotToken is null &&
            call.Parent is { Kind: Kind.ExpressionStatement } &&
            (returnType.Flags() & TypeFlags.Void) != 0 &&
            GetTypePredicateOfSignature(signature) is not null)
        {
            throw new NotSupportedException(
                "Assertion-signature expression-statement diagnostics are outside Checker/Invocation.");
        }

        return returnType;
    }

    /// <summary>
    /// Ports upstream <c>getResolvedSignature</c>. Resolution is cached in the
    /// shared signature links; a request with a candidate output list reruns
    /// resolution so the caller receives the reordered candidates.
    /// </summary>
    internal Signature GetResolvedSignature(
        Node node,
        List<Signature>? candidatesOutArray,
        CheckMode checkMode)
    {
        _ = RequireInvocationCallExpression(node);
        EnsureNoTypePredicateSentinel();
        SignatureLinks links = SignatureLinks.Get(node);
        Signature resolvingSignature = GetResolvingSignature();
        Signature? cached = links.ResolvedSignature;
        if (cached is not null &&
            !ReferenceEquals(cached, resolvingSignature) &&
            candidatesOutArray is null)
        {
            return cached;
        }

        int saveResolutionStart = _resolutionStart;
        if (cached is null)
        {
            _resolutionStart = _typeResolutions?.Count ?? 0;
        }

        links.ResolvedSignature = resolvingSignature;
        var resolvedCandidates = candidatesOutArray ?? new List<Signature>();
        Signature result = ResolveOrdinaryCallExpression(
            node,
            resolvedCandidates,
            checkMode,
            out Signature[] callSignatures,
            out SignatureFlags callChainFlags);
        _resolutionStart = saveResolutionStart;

        InvocationCallFailureState? failure = null;
        if (!ReferenceEquals(result, resolvingSignature) && candidatesOutArray is null)
        {
            Signature[] diagnosticCandidates = ReorderCandidates(callSignatures, callChainFlags);
            failure = GetInvocationCallFailureState(node, diagnosticCandidates, checkMode);
            if (failure is not null && diagnosticCandidates.Length > 1)
            {
                result = GetInvocationCandidateForOverloadFailure(
                    node,
                    diagnosticCandidates,
                    failure.Args,
                    hasCandidatesOutArray: false,
                    checkMode);
            }
        }

        if (!ReferenceEquals(result, resolvingSignature))
        {
            if (!ReferenceEquals(links.ResolvedSignature, resolvingSignature))
            {
                result = links.ResolvedSignature!;
            }

            links.ResolvedSignature = result;
            if (failure is not null)
            {
                ReportCallResolutionFailure(
                    node,
                    callSignatures,
                    failure);
            }
        }

        return result;
    }

    /// <summary>
    /// Resolves an ordinary call from its expression type into the shared call
    /// candidate and overload-resolution implementation.
    /// </summary>
    private Signature ResolveOrdinaryCallExpression(
        Node node,
        List<Signature> candidatesOutArray,
        CheckMode checkMode,
        out Signature[] callSignatures,
        out SignatureFlags callChainFlags)
    {
        CallExpression call = RequireInvocationCallExpression(node);
        Node callee = call.Expression
            ?? throw new InvalidOperationException("Call expression has no callee.");
        if (callee.Kind == Kind.SuperKeyword)
        {
            throw new NotSupportedException(
                "Super calls require class heritage and constructor resolution outside Checker/Invocation.");
        }

        if (callee.Kind == Kind.ImportKeyword)
        {
            throw new NotSupportedException(
                "Import calls require module resolution outside Checker/Invocation.");
        }

        if (callee.Kind == Kind.Identifier)
        {
            _ = TryReportInvocationCalleeSpellingSuggestion(callee);
        }

        Type functionType = CheckInvocationCalleeExpression(callee);
        bool isCallChain = IsCallChainForInvocation(node);
        callChainFlags = SignatureFlags.None;
        if (isCallChain)
        {
            Type nonOptionalType = GetOptionalExpressionTypeForInvocation(functionType, callee);
            callChainFlags = ReferenceEquals(nonOptionalType, functionType)
                ? SignatureFlags.None
                : AstTools.IsOutermostOptionalChain(node)
                    ? SignatureFlags.IsOuterCallChain
                    : SignatureFlags.IsInnerCallChain;
            functionType = nonOptionalType;
        }

        functionType = CheckNonNullTypeWithInvocationReporter(functionType, callee);
        callSignatures = (functionType.Flags() & TypeFlags.Object) != 0
            ? GetSignaturesOfType(functionType, SignatureKind.Call) ?? []
            : [];
        bool hasTypeArguments = NodeAccessors.TypeArguments(node) is not null;
        bool hasGenericCandidate = false;
        bool hasNonArrayRest = false;
        for (int index = 0; index < callSignatures.Length; index++)
        {
            hasGenericCandidate |= callSignatures[index].TypeParameters() is { Length: > 0 };
            hasNonArrayRest |= GetNonArrayRestType(callSignatures[index]) is not null;
        }

        if (isCallChain)
        {
            if (IsErrorType(functionType))
            {
                return ResolveErrorCall(node);
            }

            if ((functionType.Flags() & TypeFlags.Any) != 0)
            {
                if (hasTypeArguments)
                {
                    _ = Error(node, DiagnosticMessages.UntypedFunctionCallsMayNotAcceptTypeArguments);
                }

                return ResolveUntypedCall(node);
            }

            if ((functionType.Flags() & TypeFlags.Object) == 0)
            {
                throw new NotSupportedException(
                    $"Call target type '{functionType.Flags()}' requires apparent-type and lib-object resolution outside Checker/Invocation.");
            }

            if (callSignatures.Length == 0)
            {
                Type apparentType = GetApparentType(functionType);
                if (IsUntypedFunctionCallForInvocation(
                        functionType,
                        apparentType,
                        numCallSignatures: 0,
                        numConstructSignatures: 0))
                {
                    if (hasTypeArguments)
                    {
                        _ = Error(node, DiagnosticMessages.UntypedFunctionCallsMayNotAcceptTypeArguments);
                    }

                    return ResolveUntypedCall(node);
                }

                throw new NotSupportedException(
                    "Calls without call signatures require invocation diagnostics outside Checker/Invocation.");
            }

            return ResolveInvocationCall(
                node,
                callSignatures,
                candidatesOutArray,
                checkMode,
                callChainFlags);
        }

        if (hasTypeArguments || hasGenericCandidate || hasNonArrayRest)
        {
            return ResolveInvocationCall(
                node,
                callSignatures,
                candidatesOutArray,
                checkMode,
                callChainFlags);
        }

        return ResolveCallExpressionFromFunctionType(
            node,
            functionType,
            candidatesOutArray,
            checkMode);
    }

    /// <summary>
    /// Resolves ordinary calls that require inference-side handling: generic
    /// candidates, explicit type arguments, or non-array rest parameters.
    /// </summary>
    private Type[] InferTypeArgumentsForInvocation(
        Node node,
        Signature signature,
        Node[] args,
        CheckMode checkMode,
        InferenceContext context)
    {
        _ = RequireInvocationCallExpression(node);
        ArgumentNullException.ThrowIfNull(signature);
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(context);
        if (NodeAccessors.TypeArguments(node) is { Length: > 0 })
        {
            throw new NotSupportedException(
                "Explicit type-argument node resolution belongs to call instantiation and is outside Checker/Invocation inference dispatch.");
        }

        InferFromContextualReturnType(node, signature, context);
        Type? restType = GetNonArrayRestType(signature);
        if (restType is not null)
        {
            throw new NotSupportedException(
                "Non-array rest and tuple rest arguments require getSpreadArgumentType and iterable/tuple synthesis outside Checker/Invocation.");
        }

        Type? thisType = GetThisTypeOfSignature(signature);
        if (thisType is not null && CouldContainTypeVariables(thisType))
        {
            Node? thisArgumentNode = GetThisArgumentOfCall(node);
            InferTypes(
                context.Inferences,
                GetThisArgumentTypeForInvocation(thisArgumentNode),
                thisType,
                InferencePriority.None,
                contravariant: false);
        }

        for (int index = 0; index < args.Length; index++)
        {
            Node argument = args[index];
            if (AstTools.IsOmittedExpression(argument))
            {
                continue;
            }

            Type parameterType = GetTypeAtPosition(signature, index);
            if (!CouldContainTypeVariables(parameterType))
            {
                continue;
            }

            Type argumentType = CheckExpressionWithContextualTypeForInference(
                argument,
                parameterType,
                context,
                checkMode);
            InferTypes(
                context.Inferences,
                argumentType,
                parameterType,
                InferencePriority.None,
                contravariant: false);
        }

        return GetInferredTypes(context);
    }

    /// <summary>
    /// Resolves ordinary calls that require inference-side handling: generic
    /// candidates, explicit type arguments, or non-array rest parameters.
    /// </summary>
    private Signature ResolveInvocationCall(
        Node node,
        Signature[] signatures,
        List<Signature>? candidatesOutArray,
        CheckMode checkMode,
        SignatureFlags callChainFlags)
    {
        CallExpression call = RequireInvocationCallExpression(node);
        Node[]? typeArguments = NodeAccessors.TypeArguments(node);
        CheckInvocationTypeArgumentNodes(typeArguments);

        foreach (Signature signature in signatures)
        {
            if ((signature.FlagsValue & SignatureFlags.Construct) != 0)
            {
                throw new NotSupportedException(
                    "Construct signatures are outside the ordinary CallExpression slice.");
            }
        }

        Signature[] candidates = ReorderCandidates(signatures, callChainFlags);
        if (candidatesOutArray is not null)
        {
            candidatesOutArray.Clear();
            candidatesOutArray.AddRange(candidates);
        }

        if (candidates.Length == 0)
        {
            return GetUnknownCallSignature();
        }

        Node[] args = GetEffectiveInvocationCallArguments(node);
        bool isSingleNonGenericCandidate =
            candidates.Length == 1 &&
            (candidates[0].TypeParameters()?.Length ?? 0) == 0;
        CheckMode argCheckMode =
            !isSingleNonGenericCandidate && SomeCallArgumentsContextSensitive(args)
                ? CheckMode.SkipContextSensitive
                : CheckMode.Normal;
        bool signatureHelpTrailingComma =
            (checkMode & CheckMode.IsForSignatureHelp) != 0 &&
            call.Arguments is { } argumentList &&
            argumentList.HasTrailingComma();

        bool recursiveResolution = ContainsCallResolutionNode(node);
        InferenceFlags inferenceFlags =
            recursiveResolution && candidates.Length == 1
                ? InferenceFlags.NoConstraintChecks
                : InferenceFlags.None;
        Signature? result = null;
        _callResolutionStack.Add(node);
        try
        {
            if (candidates.Length > 1)
            {
                result = ChooseInvocationOverload(
                    node,
                    candidates,
                    args,
                    typeArguments,
                    SubtypeRelation,
                    ref argCheckMode,
                    signatureHelpTrailingComma,
                    inferenceFlags);
            }

            if (result is null)
            {
                result = ChooseInvocationOverload(
                    node,
                    candidates,
                    args,
                    typeArguments,
                    AssignableRelation,
                    ref argCheckMode,
                    signatureHelpTrailingComma,
                    inferenceFlags);
            }
        }
        finally
        {
            _callResolutionStack.RemoveAt(_callResolutionStack.Count - 1);
        }

        if (result is not null)
        {
            SyncInvocationCandidateOutput(candidatesOutArray, candidates);
            return result;
        }

        result = GetInvocationCandidateForOverloadFailure(
            node,
            candidates,
            args,
            hasCandidatesOutArray: candidatesOutArray is not null,
            checkMode);
        SyncInvocationCandidateOutput(candidatesOutArray, candidates);
        return result;
    }

    private static void SyncInvocationCandidateOutput(
        List<Signature>? candidatesOutArray,
        Signature[] candidates)
    {
        if (candidatesOutArray is null)
        {
            return;
        }

        candidatesOutArray.Clear();
        candidatesOutArray.AddRange(candidates);
    }

    private Signature? ChooseInvocationOverload(
        Node node,
        Signature[] candidates,
        Node[] args,
        Node[]? typeArguments,
        Relation relation,
        ref CheckMode argCheckMode,
        bool signatureHelpTrailingComma,
        InferenceFlags inferenceFlags)
    {
        if (candidates.Length == 1 && (candidates[0].TypeParameters()?.Length ?? 0) == 0)
        {
            Signature candidate = candidates[0];
            if ((typeArguments?.Length ?? 0) != 0 ||
                !HasCorrectInvocationArity(node, args, candidate, signatureHelpTrailingComma))
            {
                return null;
            }

            return IsInvocationSignatureApplicable(
                node,
                args,
                candidate,
                relation,
                CheckMode.Normal,
                reportErrors: false,
                diagnosticOutput: null)
                ? candidate
                : null;
        }

        for (int candidateIndex = 0; candidateIndex < candidates.Length; candidateIndex++)
        {
            Signature candidate = candidates[candidateIndex];
            if (!HasCorrectTypeArgumentArity(candidate, typeArguments) ||
                !HasCorrectInvocationArity(node, args, candidate, signatureHelpTrailingComma))
            {
                continue;
            }

            if (!TryPrepareInvocationCandidate(
                    node,
                    candidate,
                    args,
                    typeArguments,
                    argCheckMode,
                    inferenceFlags,
                    out Signature checkCandidate,
                    out InferenceContext? inferenceContext,
                    out _))
            {
                continue;
            }

            if (GetNonArrayRestType(candidate) is not null &&
                !HasCorrectInvocationArity(node, args, checkCandidate, signatureHelpTrailingComma))
            {
                continue;
            }

            if (!IsInvocationSignatureApplicable(
                    node,
                    args,
                    checkCandidate,
                    relation,
                    argCheckMode,
                    reportErrors: false,
                    diagnosticOutput: null))
            {
                continue;
            }

            if (argCheckMode != CheckMode.Normal)
            {
                argCheckMode = CheckMode.Normal;
                if (inferenceContext is not null)
                {
                    Type[] inferredTypeArguments = InferTypeArgumentsForInvocation(
                        node,
                        candidate,
                        args,
                        argCheckMode,
                        inferenceContext);
                    checkCandidate = InstantiateInvocationCandidate(
                        candidate,
                        inferredTypeArguments,
                        inferenceContext);
                    if (GetNonArrayRestType(candidate) is not null &&
                        !HasCorrectInvocationArity(node, args, checkCandidate, signatureHelpTrailingComma))
                    {
                        continue;
                    }
                }

                if (!IsInvocationSignatureApplicable(
                        node,
                        args,
                        checkCandidate,
                        relation,
                        argCheckMode,
                        reportErrors: false,
                        diagnosticOutput: null))
                {
                    continue;
                }
            }

            candidates[candidateIndex] = checkCandidate;
            return checkCandidate;
        }

        return null;
    }

    /// <summary>
    /// Instantiates one generic candidate using explicit type arguments when
    /// supplied and the shared inference helpers otherwise.
    /// </summary>
    private bool TryPrepareInvocationCandidate(
        Node node,
        Signature candidate,
        Node[] args,
        Node[]? typeArguments,
        CheckMode checkMode,
        InferenceFlags inferenceFlags,
        out Signature checkCandidate,
        out InferenceContext? inferenceContext,
        out bool typeArgumentError)
    {
        inferenceContext = null;
        typeArgumentError = false;
        Type[]? typeParameters = candidate.TypeParameters();
        if (typeParameters is not { Length: > 0 })
        {
            checkCandidate = candidate;
            return true;
        }

        Type[]? typeArgumentTypes;
        if (typeArguments is { Length: > 0 })
        {
            typeArgumentTypes = CheckInvocationTypeArguments(
                candidate,
                typeArguments,
                reportErrors: false);
            if (typeArgumentTypes is null)
            {
                typeArgumentError = true;
                checkCandidate = candidate;
                return false;
            }
        }
        else
        {
            InferenceFlags effectiveFlags = inferenceFlags |
                (AstTools.IsInJSFile(node) ? InferenceFlags.AnyDefault : InferenceFlags.None);
            inferenceContext = NewInferenceContext(
                typeParameters,
                candidate,
                effectiveFlags,
                compareTypes: null);
            typeArgumentTypes = InferTypeArgumentsForInvocation(
                node,
                candidate,
                args,
                checkMode | CheckMode.SkipGenericFunctions,
                inferenceContext);
        }

        checkCandidate = InstantiateInvocationCandidate(
            candidate,
            typeArgumentTypes,
            inferenceContext);
        return true;
    }

    private Signature InstantiateInvocationCandidate(
        Signature candidate,
        Type[] typeArgumentTypes,
        InferenceContext? inferenceContext)
    {
        bool isJavaScript = candidate.DeclarationValue is { } declaration &&
            AstTools.IsInJSFile(declaration);
        return GetSignatureInstantiation(
            candidate,
            typeArgumentTypes,
            isJavaScript,
            inferenceContext?.InferredTypeParameters);
    }

    /// <summary>Checks explicit type-argument nodes at the upstream resolveCall position.</summary>
    private void CheckInvocationTypeArgumentNodes(Node[]? typeArguments)
    {
        if (typeArguments is null)
        {
            return;
        }

        for (int index = 0; index < typeArguments.Length; index++)
        {
            CheckSourceElementForVariableTypeNode(typeArguments[index]);
        }
    }

    /// <summary>
    /// Ports upstream <c>checkTypeArguments</c>, including filled defaults and
    /// mapped constraints for dependent type parameters.
    /// </summary>
    private Type[]? CheckInvocationTypeArguments(
        Signature signature,
        Node[] typeArgumentNodes,
        bool reportErrors)
    {
        bool isJavaScript = signature.DeclarationValue is { } declaration &&
            AstTools.IsInJSFile(declaration);
        Type[]? typeParameters = signature.TypeParameters();
        var argumentTypes = new Type[typeArgumentNodes.Length];
        for (int index = 0; index < typeArgumentNodes.Length; index++)
        {
            argumentTypes[index] = GetTypeFromTypeNode(typeArgumentNodes[index]);
        }

        Type[] typeArgumentTypes = FillMissingInferenceTypeArguments(
            argumentTypes,
            typeParameters,
            GetMinTypeArgumentCount(typeParameters),
            isJavaScript);
        TypeMapper? mapper = null;
        for (int index = 0; index < typeArgumentNodes.Length; index++)
        {
            Type typeParameter = typeParameters![index];
            Type? constraint = GetInvocationTypeParameterConstraint(typeParameter);
            if (constraint is null)
            {
                continue;
            }

            mapper ??= NewTypeMapper(typeParameters, typeArgumentTypes);
            Type typeArgument = typeArgumentTypes[index];
            Type instantiatedConstraint = InstantiateType(constraint, mapper)
                ?? throw new InvalidOperationException("Instantiated type-argument constraint is null.");
            instantiatedConstraint = GetTypeWithThisArgument(
                instantiatedConstraint,
                typeArgument,
                needApparentType: false);
            List<Diagnostic>? diagnostics = reportErrors ? [] : null;
            bool related = CheckTypeAssignableToEx(
                typeArgument,
                instantiatedConstraint,
                reportErrors ? typeArgumentNodes[index] : null,
                DiagnosticMessages.Type0DoesNotSatisfyTheConstraint1,
                diagnostics);
            if (!related)
            {
                if (reportErrors && diagnostics is { Count: > 0 })
                {
                    _ = AddDiagnostic(diagnostics[0]);
                }

                return null;
            }
        }

        return typeArgumentTypes;
    }

    /// <summary>
    /// Resolves a type parameter's constraint for explicit type arguments. When
    /// the shared constraint walk treats an acyclic dependency on an unconstrained
    /// type parameter as circular, recover the direct constraint only after proving
    /// that the dependency chain contains no cycle.
    /// </summary>
    private Type? GetInvocationTypeParameterConstraint(Type typeParameter)
    {
        Type? constraint = GetConstraintOfTypeParameterForInference(typeParameter);
        if (constraint is not null)
        {
            return constraint;
        }

        Node? constraintNode = GetInferenceConstraintDeclaration(typeParameter);
        if (constraintNode is null)
        {
            return null;
        }

        Type? directConstraint = GetTypeFromTypeNode(constraintNode);
        var seen = new HashSet<Type>(ReferenceEqualityComparer.Instance)
        {
            typeParameter,
        };
        Type? current = directConstraint;
        while (current is not null && (current.Flags() & TypeFlags.TypeParameter) != 0)
        {
            if (!seen.Add(current))
            {
                return null;
            }

            Node? currentNode = GetInferenceConstraintDeclaration(current);
            if (currentNode is null)
            {
                return directConstraint;
            }

            current = GetTypeFromTypeNode(currentNode);
        }

        return current is null ? null : directConstraint;
    }

    /// <summary>Ports upstream <c>getTypeArgumentsFromNodes</c> for overload-failure signatures.</summary>
    private Type[] GetInvocationTypeArgumentsFromNodes(
        Node[] typeArgumentNodes,
        Type[] typeParameters)
    {
        int count = Math.Min(typeArgumentNodes.Length, typeParameters.Length);
        var typeArguments = new List<Type>(typeParameters.Length);
        for (int index = 0; index < count; index++)
        {
            typeArguments.Add(GetTypeFromTypeNode(typeArgumentNodes[index]));
        }

        while (typeArguments.Count < typeParameters.Length)
        {
            Type typeParameter = typeParameters[typeArguments.Count];
            Type? type = GetDefaultFromTypeParameterForInference(typeParameter) ??
                GetConstraintOfTypeParameterForInference(typeParameter) ??
                RequireInitializedType(UnknownType, nameof(UnknownType));
            typeArguments.Add(type);
        }

        return [.. typeArguments];
    }

    /// <summary>Ports upstream <c>getCandidateForOverloadFailure</c> for invocation-owned resolution.</summary>
    private Signature GetInvocationCandidateForOverloadFailure(
        Node node,
        Signature[] candidates,
        Node[] args,
        bool hasCandidatesOutArray,
        CheckMode checkMode)
    {
        CheckNodeDeferred(node);
        bool containsGeneric = false;
        for (int index = 0; index < candidates.Length; index++)
        {
            if (candidates[index].TypeParameters() is { Length: > 0 })
            {
                containsGeneric = true;
                break;
            }
        }

        if (hasCandidatesOutArray || candidates.Length == 1 || containsGeneric)
        {
            return PickLongestInvocationCandidateSignature(node, candidates, args, checkMode);
        }

        return CreateUnionOfSignaturesForOverloadFailure(candidates);
    }

    /// <summary>Ports upstream <c>pickLongestCandidateSignature</c> including generic instantiation.</summary>
    private Signature PickLongestInvocationCandidateSignature(
        Node node,
        Signature[] candidates,
        Node[] args,
        CheckMode checkMode)
    {
        int bestIndex = GetLongestCandidateIndex(candidates, args.Length);
        Signature candidate = candidates[bestIndex];
        Type[]? typeParameters = candidate.TypeParameters();
        if (typeParameters is not { Length: > 0 })
        {
            return candidate;
        }

        Signature instantiated;
        Node[]? typeArgumentNodes = NodeAccessors.TypeArguments(node);
        if (typeArgumentNodes is { Length: > 0 })
        {
            Type[] argumentTypes = GetInvocationTypeArgumentsFromNodes(
                typeArgumentNodes,
                typeParameters);
            instantiated = CreateSignatureInstantiation(candidate, argumentTypes);
        }
        else
        {
            InferenceFlags flags = AstTools.IsInJSFile(node)
                ? InferenceFlags.AnyDefault
                : InferenceFlags.None;
            InferenceContext context = NewInferenceContext(
                typeParameters,
                candidate,
                flags,
                compareTypes: null);
            Type[] argumentTypes = InferTypeArgumentsForInvocation(
                node,
                candidate,
                args,
                checkMode | CheckMode.SkipContextSensitive | CheckMode.SkipGenericFunctions,
                context);
            instantiated = CreateSignatureInstantiation(candidate, argumentTypes);
        }

        candidates[bestIndex] = instantiated;
        return instantiated;
    }

    private bool IsInvocationSignatureApplicable(
        Node node,
        Node[] args,
        Signature signature,
        Relation relation,
        CheckMode checkMode,
        bool reportErrors,
        List<Diagnostic>? diagnosticOutput)
    {
        Type? restType = GetNonArrayRestType(signature);
        if (restType is not null)
        {
            return IsSignatureApplicableWithNonArrayRest(
                node,
                args,
                signature,
                restType,
                relation,
                checkMode,
                reportErrors,
                diagnosticOutput);
        }

        Type? thisType = GetThisTypeOfSignature(signature);
        if (thisType is not null &&
            !ReferenceEquals(thisType, RequireInitializedType(VoidType, nameof(VoidType))))
        {
            Node? thisArgumentNode = GetThisArgumentOfCall(node);
            Type thisArgumentType = GetThisArgumentTypeForInvocation(thisArgumentNode);
            Node? thisErrorNode = reportErrors ? thisArgumentNode ?? node : null;
            Message thisHeadMessage =
                DiagnosticMessages.TheThisContextOfType0IsNotAssignableToMethodSThisOfType1;
            if (!CheckTypeRelatedToEx(
                    thisArgumentType,
                    thisType,
                    relation,
                    thisErrorNode,
                    thisHeadMessage,
                    diagnosticOutput))
            {
                return false;
            }
        }

        Message argumentHeadMessage =
            DiagnosticMessages.ArgumentOfType0IsNotAssignableToParameterOfType1;
        int argCount = args.Length;
        for (int index = 0; index < argCount; index++)
        {
            Node arg = args[index];
            if (AstTools.IsOmittedExpression(arg))
            {
                continue;
            }

            Type paramType = GetTypeAtPosition(signature, index);
            Type argType = CheckExpressionWithContextualType(arg, paramType, checkMode);
            Type checkArgType = (checkMode & CheckMode.SkipContextSensitive) != 0
                ? GetRegularTypeOfObjectLiteral(argType)
                : argType;
            Node effectiveCheckArgumentNode = GetEffectiveCheckNode(arg);
            Node? errorNode = reportErrors ? effectiveCheckArgumentNode : null;
            if (!CheckTypeRelatedToAndOptionallyElaborate(
                    checkArgType,
                    paramType,
                    relation,
                    errorNode,
                    effectiveCheckArgumentNode,
                    argumentHeadMessage,
                    diagnosticOutput))
            {
                MaybeAddMissingAwaitInfo(
                    errorNode,
                    checkArgType,
                    paramType,
                    relation,
                    reportErrors,
                    diagnosticOutput);
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Ports upstream <c>isSignatureApplicable</c> for signatures whose rest
    /// parameter is a non-array type, including the <c>getSpreadArgumentType</c>
    /// tuple synthesis and relation check for the remaining arguments.
    /// </summary>
    private bool IsSignatureApplicableWithNonArrayRest(
        Node node,
        Node[] args,
        Signature signature,
        Type restType,
        Relation relation,
        CheckMode checkMode,
        bool reportErrors,
        List<Diagnostic>? diagnosticOutput)
    {
        Type? thisType = GetThisTypeOfSignature(signature);
        if (thisType is not null &&
            !ReferenceEquals(thisType, RequireInitializedType(VoidType, nameof(VoidType))))
        {
            Node? thisArgumentNode = GetThisArgumentOfCall(node);
            Type thisArgumentType = GetThisArgumentTypeForInvocation(thisArgumentNode);
            Node? thisErrorNode = reportErrors ? thisArgumentNode ?? node : null;
            Message thisHeadMessage =
                DiagnosticMessages.TheThisContextOfType0IsNotAssignableToMethodSThisOfType1;
            if (!CheckTypeRelatedToEx(
                    thisArgumentType,
                    thisType,
                    relation,
                    thisErrorNode,
                    thisHeadMessage,
                    diagnosticOutput))
            {
                return false;
            }
        }

        Message argumentHeadMessage =
            DiagnosticMessages.ArgumentOfType0IsNotAssignableToParameterOfType1;
        int argCount = Math.Min(GetParameterCount(signature) - 1, args.Length);
        for (int index = 0; index < argCount; index++)
        {
            Node arg = args[index];
            if (AstTools.IsOmittedExpression(arg))
            {
                continue;
            }

            Type paramType = GetTypeAtPosition(signature, index);
            Type argType = CheckExpressionWithContextualType(arg, paramType, checkMode);
            Type checkArgType = (checkMode & CheckMode.SkipContextSensitive) != 0
                ? GetRegularTypeOfObjectLiteral(argType)
                : argType;
            Node effectiveCheckArgumentNode = GetEffectiveCheckNode(arg);
            Node? errorNode = reportErrors ? effectiveCheckArgumentNode : null;
            if (!CheckTypeRelatedToAndOptionallyElaborate(
                    checkArgType,
                    paramType,
                    relation,
                    errorNode,
                    effectiveCheckArgumentNode,
                    argumentHeadMessage,
                    diagnosticOutput))
            {
                MaybeAddMissingAwaitInfo(
                    errorNode,
                    checkArgType,
                    paramType,
                    relation,
                    reportErrors,
                    diagnosticOutput);
                return false;
            }
        }

        Type spreadType = GetSpreadArgumentTypeForInvocation(
            args,
            argCount,
            args.Length,
            restType,
            checkMode);
        int restArgCount = args.Length - argCount;
        Node? restErrorNode = null;
        if (reportErrors)
        {
            switch (restArgCount)
            {
                case 0:
                    restErrorNode = node;
                    break;
                case 1:
                    restErrorNode = GetEffectiveCheckNode(args[argCount]);
                    break;
                default:
                {
                    Node synthetic = CreateSyntheticExpressionForInvocation(
                        node,
                        spreadType,
                        isSpread: false,
                        tupleNameSource: null);
                    synthetic.Loc = new TypeScriptCS.Core.TextRange(
                        args[argCount].Pos(),
                        args[^1].End());
                    restErrorNode = synthetic;
                    break;
                }
            }
        }

        if (!CheckTypeRelatedToEx(
                spreadType,
                restType,
                relation,
                restErrorNode,
                argumentHeadMessage,
                diagnosticOutput))
        {
            MaybeAddMissingAwaitInfo(
                restErrorNode,
                spreadType,
                restType,
                relation,
                reportErrors,
                diagnosticOutput);
            return false;
        }

        return true;
    }

    /// <summary>
    /// Ports the non-spread argument path of upstream <c>getSpreadArgumentType</c>.
    /// Spread elements remain an explicit boundary because effective-call
    /// argument expansion has not been ported.
    /// </summary>
    private Type GetSpreadArgumentTypeForInvocation(
        Node[] args,
        int index,
        int argCount,
        Type restType,
        CheckMode checkMode)
    {
        bool inConstContext = IsConstTypeVariable(restType, 0);
        if (argCount > 0 && index >= argCount - 1 && IsSpreadArgument(args[argCount - 1]))
        {
            throw new NotSupportedException(
                "Spread tails in getSpreadArgumentType require synthetic spread typing and iterable resolution outside Checker/Invocation.");
        }

        var types = new List<Type>();
        var infos = new List<TupleElementInfo>();
        for (int argIndex = index; argIndex < argCount; argIndex++)
        {
            Node arg = args[argIndex];
            if (IsSpreadArgument(arg))
            {
                throw new NotSupportedException(
                    "Spread rest arguments require iterable typing and tuple synthesis outside Checker/Invocation.");
            }

            Type? contextualType;
            if (IsTupleType(restType))
            {
                contextualType = GetContextualTypeForElementExpression(
                    restType,
                    argIndex - index,
                    argCount - index,
                    -1,
                    -1) ?? RequireInitializedType(UnknownType, nameof(UnknownType));
            }
            else
            {
                contextualType = GetContextualTypeForRestIndexedAccessForInvocation(
                    restType,
                    argIndex - index);
            }

            Type argType = CheckExpressionWithContextualType(arg, contextualType, checkMode);
            bool hasPrimitiveContextualType = inConstContext ||
                MaybeTypeOfKind(
                    contextualType,
                    TypeFlags.Primitive |
                    TypeFlags.Index |
                    TypeFlags.TemplateLiteral |
                    TypeFlags.StringMapping);
            Type elementType = hasPrimitiveContextualType
                ? GetRegularTypeOfLiteralType(argType) ?? argType
                : GetWidenedLiteralType(argType);
            types.Add(elementType);
            infos.Add(new TupleElementInfo(ElementFlags.Required));
        }

        return CreateTupleTypeEx(
            types.ToArray(),
            infos.ToArray(),
            inConstContext && !SomeType(restType, IsMutableArrayLikeType));
    }

    /// <summary>
    /// Ports the contextual-indexed-access branch used by
    /// <c>getSpreadArgumentType</c>, falling back to any when no contextual
    /// property is available for the numeric rest index.
    /// </summary>
    private Type GetContextualTypeForRestIndexedAccessForInvocation(Type restType, int index)
    {
        string propertyName = index.ToString(CultureInfo.InvariantCulture);
        Type? contextual = GetTypeOfPropertyOfContextualType(restType, propertyName, nameType: null);
        return contextual ?? RequireInitializedType(AnyType, nameof(AnyType));
    }

    /// <summary>Creates an upstream-shaped synthetic expression parented to the call node.</summary>
    private static Node CreateSyntheticExpressionForInvocation(
        Node parent,
        Type type,
        bool isSpread,
        Node? tupleNameSource)
    {
        Node result = new NodeFactory().NewSyntheticExpression(type, isSpread, tupleNameSource);
        result.Loc = parent.Loc;
        result.Parent = parent;
        return result;
    }

    /// <summary>
    /// Reports the supported Go spelling-suggestion branch for an unresolved
    /// identifier call target. Branches requiring class-member prefix checks,
    /// type-only value errors, or JavaScript unchecked suggestions stay on the
    /// normal expression-checking path.
    /// </summary>
    private bool TryReportInvocationCalleeSpellingSuggestion(Node callee)
    {
        if (BinderTools.NodeIsMissing(callee) ||
            SymbolNodeLinks.TryGet(callee)?.ResolvedSymbol is not null)
        {
            return false;
        }

        Message cannotFindMessage = GetCannotFindNameDiagnosticForName(callee);
        if (!ReferenceEquals(cannotFindMessage, DiagnosticMessages.CannotFindName0))
        {
            return false;
        }

        string name = NodeAccessors.Text(callee);
        SymbolFlags valueMeaning = SymbolFlags.Value | SymbolFlags.ExportValue;
        if (ResolveName(callee, name, valueMeaning, null, isUse: false, excludeGlobals: false) is not null)
        {
            return false;
        }

        SymbolFlags typeMeaning = SymbolFlags.Type | SymbolFlags.Namespace;
        if (ResolveName(callee, name, typeMeaning, null, isUse: false, excludeGlobals: false) is not null)
        {
            return false;
        }

        for (Node? parent = callee.Parent; parent is not null; parent = parent.Parent)
        {
            if (AstTools.IsClassLike(parent))
            {
                return false;
            }
        }

        if (AstTools.IsInJSFile(callee))
        {
            return false;
        }

        Symbol? suggestion = GetSuggestedSymbolForNonexistentInvocationName(
            callee,
            name,
            valueMeaning);
        if (suggestion is null ||
            (suggestion.ValueDeclaration() is { } suggestedDeclaration &&
             AstTools.IsAmbientModule(suggestedDeclaration) &&
             AstTools.IsGlobalScopeAugmentation(suggestedDeclaration)))
        {
            return false;
        }

        string declarationName = BinderTools.DeclarationNameToString(callee);
        string suggestionName = SymbolToString(suggestion);
        Diagnostic diagnostic = NewDiagnosticForNode(
            callee,
            DiagnosticMessages.CannotFindName0DidYouMean1,
            declarationName,
            suggestionName);
        if (suggestion.ValueDeclaration() is { } declaration)
        {
            diagnostic.AddRelatedInfo(NewDiagnosticForNode(
                declaration,
                DiagnosticMessages.X0IsDeclaredHere,
                suggestionName));
        }

        _ = AddDiagnostic(diagnostic);
        SymbolNodeLinks.Get(callee).ResolvedSymbol = GetUnknownSymbol();
        return true;
    }

    private Symbol? GetSuggestedSymbolForNonexistentInvocationName(
        Node location,
        string outerName,
        SymbolFlags meaning)
    {
        NameResolver resolver = CreateNameResolver();
        resolver.OnFailedToResolveSymbol = null;
        resolver.OnSuccessfullyResolvedSymbol = null;
        resolver.Lookup = GetSuggestionForInvocationSymbolName;
        return resolver.Resolve(
            location,
            outerName,
            meaning,
            nameNotFoundMessage: null,
            isUse: false,
            excludeGlobals: false);
    }

    private Symbol? GetSuggestionForInvocationSymbolName(
        SymbolTable? symbols,
        string name,
        SymbolFlags meaning)
    {
        if (symbols is null)
        {
            return null;
        }

        Symbol? symbol = GetSymbol(symbols, name, meaning);
        if (symbol is not null)
        {
            return symbol;
        }

        return GetSpellingSuggestionForInvocationName(name, symbols, meaning);
    }

    private Symbol? GetSpellingSuggestionForInvocationName(
        string name,
        SymbolTable symbols,
        SymbolFlags meaning)
    {
        var candidates = new List<Symbol>();
        foreach ((_, Symbol? symbol) in symbols.All())
        {
            if (symbol is not null)
            {
                candidates.Add(symbol);
            }
        }

        if ((meaning & SymbolFlags.GlobalLookup) != 0)
        {
            (string Builtin, string Primitive)[] primitiveAliases =
            [
                ("String", "string"),
                ("Number", "number"),
                ("Boolean", "boolean"),
                ("Object", "object"),
                ("BigInt", "bigint"),
                ("Symbol", "symbol"),
            ];
            foreach ((string builtin, string primitive) in primitiveAliases)
            {
                if (symbols.Lookup(builtin).Ok)
                {
                    Symbol alias = Symbol.NewSymbol();
                    alias.SetFlags(SymbolFlags.TypeAlias | SymbolFlags.Transient);
                    alias.SetName(primitive);
                    candidates.Add(alias);
                }
            }
        }

        int[] runeName = ToInvocationSuggestionRunes(name);
        int maximumLengthDifference = Math.Max(2, (int)(runeName.Length * 0.34));
        double bestDistance = Math.Floor(runeName.Length * 0.4) + 0.9;
        Symbol? bestCandidate = null;
        bool hasBest = false;
        foreach (Symbol candidate in candidates)
        {
            string? candidateName = GetInvocationSuggestionCandidateName(candidate, meaning);
            if (candidateName is null)
            {
                continue;
            }

            int candidateLength = Encoding.UTF8.GetByteCount(candidateName);
            int maxLength = Math.Max(candidateLength, runeName.Length);
            int minLength = Math.Min(candidateLength, runeName.Length);
            if (maxLength - minLength > maximumLengthDifference ||
                string.Equals(candidateName, name, StringComparison.Ordinal) ||
                (candidateLength < 3 &&
                 !string.Equals(candidateName, name, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            double distance = LevenshteinWithMaxForInvocation(
                runeName,
                ToInvocationSuggestionRunes(candidateName),
                bestDistance);
            if (distance < 0)
            {
                continue;
            }

            if (distance < bestDistance ||
                !hasBest ||
                (distance == bestDistance && CompareSymbols(candidate, bestCandidate!) < 0))
            {
                bestDistance = distance;
                bestCandidate = candidate;
                hasBest = true;
            }
        }

        return bestCandidate;
    }

    private string? GetInvocationSuggestionCandidateName(Symbol candidate, SymbolFlags meaning)
    {
        string candidateName = candidate.Name();
        if (candidateName.Length == 0 || candidateName[0] is '"' or '\u00FE')
        {
            return null;
        }

        if ((candidate.Flags() & meaning) != 0)
        {
            return candidateName;
        }

        if ((candidate.Flags() & SymbolFlags.Alias) != 0)
        {
            Symbol? alias = TryResolveAlias(candidate);
            if (alias is not null && (alias.Flags() & meaning) != 0)
            {
                return candidateName;
            }
        }

        return null;
    }

    private static int[] ToInvocationSuggestionRunes(string value)
    {
        var runes = new List<int>(value.Length);
        foreach (Rune rune in value.EnumerateRunes())
        {
            runes.Add(rune.Value);
        }

        return [.. runes];
    }

    private static double LevenshteinWithMaxForInvocation(
        int[] left,
        int[] right,
        double maxValue)
    {
        int bufferSize = right.Length + 1;
        var previous = new double[bufferSize];
        var current = new double[bufferSize];
        double big = maxValue + 0.01;
        for (int index = 0; index < previous.Length; index++)
        {
            previous[index] = index;
        }

        for (int leftIndex = 1; leftIndex <= left.Length; leftIndex++)
        {
            int codePoint = left[leftIndex - 1];
            int minRight = Math.Max((int)Math.Ceiling(leftIndex - maxValue), 1);
            int maxRight = Math.Min((int)Math.Floor(maxValue + leftIndex), right.Length);
            double columnMinimum = leftIndex;
            current[0] = columnMinimum;
            for (int rightIndex = 1; rightIndex < minRight; rightIndex++)
            {
                current[rightIndex] = big;
            }

            for (int rightIndex = minRight; rightIndex <= maxRight; rightIndex++)
            {
                double substitutionDistance = ToLowerInvocationSuggestionRune(left[leftIndex - 1]) ==
                    ToLowerInvocationSuggestionRune(right[rightIndex - 1])
                    ? previous[rightIndex - 1] + 0.1
                    : previous[rightIndex - 1] + 2;
                double distance = codePoint == right[rightIndex - 1]
                    ? previous[rightIndex - 1]
                    : Math.Min(
                        previous[rightIndex] + 1,
                        Math.Min(current[rightIndex - 1] + 1, substitutionDistance));
                current[rightIndex] = distance;
                columnMinimum = Math.Min(columnMinimum, distance);
            }

            for (int rightIndex = maxRight + 1; rightIndex <= right.Length; rightIndex++)
            {
                current[rightIndex] = big;
            }

            if (columnMinimum > maxValue)
            {
                return -1;
            }

            (previous, current) = (current, previous);
        }

        double result = previous[right.Length];
        return result > maxValue ? -1 : result;
    }

    private static int ToLowerInvocationSuggestionRune(int value)
    {
        return Rune.IsValid(value)
            ? Rune.ToLowerInvariant(new Rune(value)).Value
            : value;
    }

    /// <summary>
    /// Ports upstream <c>checkNonNullTypeWithReporter</c> using the invocation
    /// reporter for ordinary call targets.
    /// </summary>
    private Type CheckNonNullTypeWithInvocationReporter(Type type, Node node)
    {
        if (StrictNullChecks && (type.Flags() & TypeFlags.Unknown) != 0)
        {
            if (AstTools.IsEntityNameExpression(node))
            {
                if (node.Kind != Kind.Identifier)
                {
                    throw new NotSupportedException(
                        "Dotted entity-name unknown call targets require qualified-name expression checking outside Checker/Invocation.");
                }

                string nodeText = NodeAccessors.Text(node);
                if (System.Text.Encoding.UTF8.GetByteCount(nodeText) < 100)
                {
                    _ = Error(node, DiagnosticMessages.X0IsOfTypeUnknown, nodeText);
                    return RequireInitializedType(ErrorType, nameof(ErrorType));
                }
            }

            _ = Error(node, DiagnosticMessages.ObjectIsOfTypeUnknown);
            return RequireInitializedType(ErrorType, nameof(ErrorType));
        }

        TypeFacts facts = GetTypeFactsForSignatureParameter(type, TypeFacts.IsUndefinedOrNull);
        if ((facts & TypeFacts.IsUndefinedOrNull) != 0)
        {
            ReportCannotInvokePossiblyNullOrUndefinedErrorForInvocation(node, facts);
            Type nonNullable = GetNonNullableTypeForInvocation(type);
            if ((nonNullable.Flags() & (TypeFlags.Nullable | TypeFlags.Never)) != 0)
            {
                return RequireInitializedType(ErrorType, nameof(ErrorType));
            }

            return nonNullable;
        }

        return type;
    }

    /// <summary>Ports upstream <c>reportCannotInvokePossiblyNullOrUndefinedError</c>.</summary>
    private void ReportCannotInvokePossiblyNullOrUndefinedErrorForInvocation(Node node, TypeFacts facts)
    {
        Message message = (facts & TypeFacts.IsUndefined) != 0
            ? ((facts & TypeFacts.IsNull) != 0
                ? DiagnosticMessages.CannotInvokeAnObjectWhichIsPossiblyNullOrUndefined
                : DiagnosticMessages.CannotInvokeAnObjectWhichIsPossiblyUndefined)
            : DiagnosticMessages.CannotInvokeAnObjectWhichIsPossiblyNull;
        _ = Error(node, message);
    }

    /// <summary>
    /// Filters null and undefined for the supported primitive and object
    /// constituents while preserving object/function types in nullable unions.
    /// </summary>
    private Type GetNonNullableTypeForInvocation(Type type)
    {
        if (!StrictNullChecks)
        {
            return type;
        }

        if ((type.Flags() & TypeFlags.Object) != 0)
        {
            return type;
        }

        if ((type.Flags() & TypeFlags.Union) != 0)
        {
            Type[] types = type.Types() ?? [];
            bool containsObject = false;
            for (int index = 0; index < types.Length; index++)
            {
                containsObject |= (types[index].Flags() & TypeFlags.Object) != 0;
            }

            if (containsObject)
            {
                return FilterTypeCore(type, IsNonNullableInvocationConstituent);
            }
        }

        return GetNonNullableType(type);
    }

    private static bool IsNonNullableInvocationConstituent(Checker checker, Type type)
    {
        if ((type.Flags() & TypeFlags.Object) != 0)
        {
            return true;
        }

        return checker.HasTypeFacts(type, TypeFacts.NEUndefinedOrNull);
    }

    private Signature GetResolvingSignature()
    {
        return _resolvingSignature ??= NewSignature(
            SignatureFlags.None,
            null,
            null,
            null,
            null,
            RequireInitializedType(AnyType, nameof(AnyType)),
            null,
            0);
    }

    /// <summary>
    /// Ports upstream <c>resolveUntypedCall</c> for ordinary calls. Type arguments
    /// are checked first, followed by every argument in source order, and the
    /// cached checker-wide any signature is returned.
    /// </summary>
    internal Signature ResolveUntypedCall(Node node)
    {
        CallExpression call = RequireInvocationCallExpression(node);
        Node[]? typeArguments = NodeAccessors.TypeArguments(call);
        if (typeArguments is not null)
        {
            CheckSourceElements(typeArguments);
        }

        Node[] arguments = NodeAccessors.Arguments(call) ?? [];
        for (int index = 0; index < arguments.Length; index++)
        {
            _ = CheckExpression(arguments[index]);
        }

        return GetAnyCallSignature();
    }

    /// <summary>Ports upstream <c>resolveErrorCall</c> and returns the cached unknown signature.</summary>
    internal Signature ResolveErrorCall(Node node)
    {
        _ = ResolveUntypedCall(node);
        return GetUnknownCallSignature();
    }

    private Signature GetAnyCallSignature()
    {
        return _anyCallSignature ??= NewSignature(
            SignatureFlags.None,
            null,
            null,
            null,
            null,
            RequireInitializedType(AnyType, nameof(AnyType)),
            null,
            0);
    }

    /// <summary>
    /// Initializes the shared no-predicate sentinel used by signature flags when a
    /// caller has not already supplied one, matching upstream checker initialization.
    /// </summary>
    private void EnsureNoTypePredicateSentinel()
    {
        NoTypePredicate ??= TypePredicate.NewTypePredicate(
            TypePredicateKind.Identifier,
            "<<unresolved>>",
            0,
            RequireInitializedType(AnyType, nameof(AnyType)));
    }

    /// <summary>Ports upstream <c>isCallChain</c> for CallExpression optional chains.</summary>
    private static bool IsCallChainForInvocation(Node node) =>
        node.Kind == Kind.CallExpression && (node.Flags & NodeFlags.OptionalChain) != 0;

    /// <summary>Ports upstream <c>getThisArgumentType</c>, preserving optional-chain receiver markers.</summary>
    private Type GetThisArgumentTypeForInvocation(Node? node)
    {
        if (node is null)
        {
            return RequireInitializedType(VoidType, nameof(VoidType));
        }

        Type thisArgumentType = CheckExpression(node);
        if (node.Parent is { } parent)
        {
            if (AstTools.IsOptionalChainRoot(parent))
            {
                return GetNonNullableAccessTypeForInvocation(thisArgumentType);
            }

            if (AstTools.IsOptionalChain(parent))
            {
                return RemoveOptionalTypeMarker(thisArgumentType);
            }
        }

        return thisArgumentType;
    }

    /// <summary>
    /// Ports upstream <c>getOptionalExpressionType</c> for optional calls, including
    /// strict-null adjustment of a standalone unknown receiver to the empty object type.
    /// </summary>
    private Type GetOptionalExpressionTypeForInvocation(Type exprType, Node expression)
    {
        if (AstTools.IsExpressionOfOptionalChainRoot(expression))
        {
            return GetNonNullableAccessTypeForInvocation(exprType);
        }

        if (AstTools.IsOptionalChain(expression))
        {
            return RemoveOptionalTypeMarker(exprType);
        }

        return exprType;
    }

    private Type GetNonNullableAccessTypeForInvocation(Type type)
    {
        if (StrictNullChecks && (type.Flags() & TypeFlags.Unknown) != 0)
        {
            return RequireInitializedType(EmptyObjectType, nameof(EmptyObjectType));
        }

        return GetNonNullableAccessType(type);
    }

    /// <summary>Ports upstream <c>isUntypedFunctionCall</c> for optional calls that remain callable through Function.</summary>
    private bool IsUntypedFunctionCallForInvocation(
        Type functionType,
        Type apparentType,
        int numCallSignatures,
        int numConstructSignatures)
    {
        return (functionType.Flags() & TypeFlags.Any) != 0 ||
            ((apparentType.Flags() & TypeFlags.Any) != 0 &&
             (functionType.Flags() & TypeFlags.TypeParameter) != 0) ||
            (numCallSignatures == 0 &&
             numConstructSignatures == 0 &&
             (apparentType.Flags() & TypeFlags.Union) == 0 &&
             (GetReducedType(apparentType).Flags() & TypeFlags.Never) == 0 &&
             IsTypeAssignableTo(
                 functionType,
                 RequireInitializedType(GlobalFunctionType, nameof(GlobalFunctionType))));
    }

    /// <summary>Ports upstream <c>hasCorrectArity</c> without the ordinary-call-node guard.</summary>
    private bool HasCorrectInvocationArity(
        Node node,
        Node[] args,
        Signature signature,
        bool signatureHelpTrailingComma)
    {
        CallExpression call = RequireInvocationCallExpression(node);
        int effectiveParameterCount = GetParameterCount(signature);
        int effectiveMinimumArguments = GetMinArgumentCount(signature);
        NodeList argumentList = call.Arguments
            ?? throw new InvalidOperationException("Call expression has no argument list.");
        int argCount = signatureHelpTrailingComma ? args.Length + 1 : args.Length;
        bool callIsIncomplete = argumentList.End() == node.End();
        int spreadArgIndex = GetSpreadArgumentIndex(args);
        if (spreadArgIndex >= 0)
        {
            return spreadArgIndex >= GetMinArgumentCount(signature) &&
                (HasEffectiveRestParameter(signature) ||
                 spreadArgIndex < GetParameterCount(signature));
        }

        if (!HasEffectiveRestParameter(signature) && argCount > effectiveParameterCount)
        {
            return false;
        }

        if (callIsIncomplete || argCount >= effectiveMinimumArguments)
        {
            return true;
        }

        for (int index = argCount; index < effectiveMinimumArguments; index++)
        {
            Type type = GetTypeAtPosition(signature, index);
            if ((FilterType(type, AcceptsVoid).Flags() & TypeFlags.Never) != 0)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Ports upstream <c>getEffectiveCallArguments</c> while retaining CallExpression optional-chain nodes.</summary>
    private Node[] GetEffectiveInvocationCallArguments(Node node)
    {
        _ = RequireInvocationCallExpression(node);
        Node[] args = NodeAccessors.Arguments(node) ?? [];
        int spreadIndex = GetSpreadArgumentIndex(args);
        if (spreadIndex >= 0)
        {
            throw new NotSupportedException(
                "Spread arguments require tuple expansion, iterable typing, and synthetic expressions outside Checker/Invocation.");
        }

        return args;
    }

    private static CallExpression RequireInvocationCallExpression(Node node)
    {
        ArgumentNullException.ThrowIfNull(node);
        if (node.Kind != Kind.CallExpression)
        {
            throw new NotSupportedException(
                $"Call-like node kind '{node.KindString()}' is outside the Checker/Invocation ordinary-call slice.");
        }

        CallExpression call = NodeCasts.AsCallExpression(node);
        if (call.Expression is null)
        {
            throw new InvalidOperationException("Call expression has no callee.");
        }

        return call;
    }

    /// <summary>
    /// Checks a call target. Property and element access intentionally reject
    /// deprecated-access suggestion analysis in their owning slice; for a call
    /// target, this method ports the upstream suggestion check and retries the
    /// access with only the direct deprecation flag temporarily masked.
    /// </summary>
    private Type CheckInvocationCalleeExpression(Node callee)
    {
        try
        {
            return CheckExpression(callee);
        }
        catch (NotSupportedException exception) when (
            (callee.Kind is Kind.PropertyAccessExpression or Kind.ElementAccessExpression) &&
            (exception.Message.Contains("deprecated property suggestions", StringComparison.Ordinal) ||
             exception.Message.Contains("uncalled function deprecation reference analysis", StringComparison.Ordinal) ||
             exception.Message.Contains("deprecated index-signature suggestions", StringComparison.Ordinal) ||
             exception.Message.Contains("deprecated indexed-access property suggestions", StringComparison.Ordinal)))
        {
            Type? result = TryCheckDeprecatedInvocationAccess(callee);
            if (result is not null)
            {
                return result;
            }

            throw;
        }
    }

    private Type? TryCheckDeprecatedInvocationAccess(Node callee)
    {
        Node? declarationToMask = null;
        if (callee.Kind == Kind.PropertyAccessExpression)
        {
            PropertyAccessExpression access = NodeCasts.AsPropertyAccessExpression(callee);
            Node expression = access.Expression
                ?? throw new InvalidOperationException("Property access expression has no receiver.");
            Node name = access.Name
                ?? throw new InvalidOperationException("Property access expression has no name.");
            Type leftType = CheckInvocationAccessLeftType(access, expression);
            Type widenedType = IsMethodAccessForCall(access) ? GetWidenedType(leftType) : leftType;
            Type apparentType = GetApparentType(widenedType);
            string nameText = NodeAccessors.Text(name);
            Symbol? prop = GetPropertyOfTypeEx(
                apparentType,
                nameText,
                IsConstEnumObjectType(apparentType),
                access.Kind == Kind.QualifiedName);
            if (prop is not null)
            {
                Symbol targetSymbol = ResolveAliasWithDeprecationCheck(prop, name);
                Node[]? targetDeclarations = targetSymbol.Declarations();
                if (IsDeprecatedSymbol(targetSymbol) &&
                    IsUncalledFunctionReferenceForInvocation(access, targetSymbol) &&
                    targetDeclarations is { Length: > 0 })
                {
                    _ = AddDeprecatedSuggestion(name, targetDeclarations, nameText);
                }

                declarationToMask = targetSymbol.ValueDeclaration() ?? prop.ValueDeclaration();
            }
            else
            {
                IndexInfo? indexInfo = GetApplicableIndexInfoForName(apparentType, nameText);
                if (indexInfo?.DeclarationData is { } indexDeclaration &&
                    IsDeprecatedDeclaration(indexDeclaration))
                {
                    _ = AddDeprecatedSuggestion(name, [indexDeclaration], nameText);
                    declarationToMask = indexDeclaration;
                }
            }
        }
        else if (callee.Kind == Kind.ElementAccessExpression)
        {
            ElementAccessExpression access = NodeCasts.AsElementAccessExpression(callee);
            Node expression = access.Expression
                ?? throw new InvalidOperationException("Element access expression has no receiver.");
            Node argument = access.ArgumentExpression
                ?? throw new InvalidOperationException("Element access expression has no argument.");
            Type objectType = CheckInvocationAccessLeftType(access, expression);
            if (IsMethodAccessForCall(access))
            {
                objectType = GetWidenedType(objectType);
            }

            Type indexType = CheckExpression(argument);
            string propName = GetPropertyNameFromIndex(indexType, access);
            Type apparentType = GetReducedApparentType(objectType);
            Symbol? prop = GetPropertyOfType(apparentType, propName);
            if (prop is not null)
            {
                Node[]? propDeclarations = prop.Declarations();
                if (IsDeprecatedSymbol(prop) &&
                    IsUncalledFunctionReferenceForInvocation(access, prop) &&
                    propDeclarations is { Length: > 0 })
                {
                    _ = AddDeprecatedSuggestion(argument, propDeclarations, propName);
                }

                declarationToMask = prop.ValueDeclaration();
            }
        }

        if (declarationToMask is null)
        {
            return null;
        }

        NodeFlags savedFlags = declarationToMask.Flags;
        declarationToMask.Flags = savedFlags & ~NodeFlags.PossiblyContainsDeprecatedTag;
        try
        {
            return CheckExpression(callee);
        }
        finally
        {
            declarationToMask.Flags = savedFlags;
        }
    }

    private Type CheckInvocationAccessLeftType(Node access, Node expression)
    {
        if ((access.Flags & NodeFlags.OptionalChain) != 0)
        {
            Type expressionType = CheckExpression(expression);
            Type nonOptionalType = GetOptionalExpressionType(expressionType, expression);
            return CheckNonNullAccessType(nonOptionalType, expression);
        }

        return CheckNonNullExpression(expression);
    }

    /// <summary>Ports upstream <c>isUncalledFunctionReference</c> for call-target accesses.</summary>
    private bool IsUncalledFunctionReferenceForInvocation(Node node, Symbol symbol)
    {
        if ((symbol.Flags() & (SymbolFlags.Function | SymbolFlags.Method)) == 0)
        {
            return true;
        }

        Node? parent = node.Parent;
        while (parent is not null && AstTools.IsAccessExpression(parent))
        {
            parent = parent.Parent;
        }

        parent ??= node.Parent;
        if (parent is not null && IsCallLikeExpressionForIdentifier(parent))
        {
            return IsCallOrNewExpressionForIdentifier(parent) &&
                node.Kind == Kind.Identifier &&
                HasMatchingArgumentForIdentifier(parent, node);
        }

        Node[]? declarations = symbol.Declarations();
        if (declarations is null)
        {
            return true;
        }

        for (int index = 0; index < declarations.Length; index++)
        {
            Node declaration = declarations[index];
            if (AstTools.IsFunctionLikeDeclarationKind(declaration.Kind) &&
                !IsDeprecatedDeclaration(declaration))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Ports upstream <c>checkDeprecatedSignature</c>.</summary>
    private void CheckDeprecatedSignatureForInvocation(Signature signature, Node node)
    {
        if ((signature.FlagsValue & SignatureFlags.IsSignatureCandidateForOverloadFailure) != 0)
        {
            return;
        }

        if (signature.DeclarationValue is { } declaration &&
            IsDeprecatedDeclaration(declaration))
        {
            Node suggestionNode = GetDeprecatedSuggestionNode(node);
            string name = TryGetPropertyAccessOrIdentifierToStringForInvocation(
                GetInvokedExpressionForInvocation(node));
            _ = AddDeprecatedSuggestionWithSignature(
                suggestionNode,
                declaration,
                name,
                SignatureToStringForInvocation(signature));
        }
    }

    /// <summary>Keeps the unported NewExpression deprecated-call branch explicitly bounded.</summary>
    private static void CheckDeprecatedSignatureForInvocation(Signature signature)
    {
        if ((signature.FlagsValue & SignatureFlags.IsSignatureCandidateForOverloadFailure) != 0)
        {
            return;
        }

        if (signature.DeclarationValue is { } declaration &&
            (declaration.Flags & (NodeFlags.HasJSDoc | NodeFlags.PossiblyContainsDeprecatedTag)) != 0)
        {
            throw new NotSupportedException(
                "Deprecated-call suggestions are outside Checker/Invocation.");
        }
    }

    /// <summary>Ports upstream <c>addDeprecatedSuggestionWithSignature</c>.</summary>
    private Diagnostic AddDeprecatedSuggestionWithSignature(
        Node location,
        Node declaration,
        string deprecatedEntity,
        string signatureString)
    {
        Message message = deprecatedEntity.Length != 0
            ? DiagnosticMessages.TheSignature0Of1IsDeprecated
            : DiagnosticMessages.X0IsDeprecated;
        Diagnostic diagnostic = NewDiagnosticForNode(
            location,
            message,
            signatureString,
            deprecatedEntity);
        return AddDeprecatedSuggestionWorker([declaration], diagnostic);
    }

    /// <summary>Ports upstream <c>ast.GetInvokedExpression</c> for call-like suggestion nodes.</summary>
    private static Node GetInvokedExpressionForInvocation(Node node)
    {
        switch (node.Kind)
        {
            case Kind.TaggedTemplateExpression:
                return NodeCasts.AsTaggedTemplateExpression(node).Tag
                    ?? throw new InvalidOperationException("Tagged template expression has no tag.");
            case Kind.JsxOpeningElement:
            case Kind.JsxSelfClosingElement:
                return NodeAccessors.TagName(node)
                    ?? throw new InvalidOperationException("JSX opening-like element has no tag name.");
            case Kind.BinaryExpression:
                return NodeCasts.AsBinaryExpression(node).Right
                    ?? throw new InvalidOperationException("Binary expression has no right operand.");
            case Kind.JsxOpeningFragment:
                return node;
            default:
                return NodeAccessors.Expression(node)
                    ?? throw new InvalidOperationException("Invoked expression has no callee.");
        }
    }

    /// <summary>Ports upstream <c>tryGetPropertyAccessOrIdentifierToString</c>.</summary>
    private static string TryGetPropertyAccessOrIdentifierToStringForInvocation(Node expr)
    {
        switch (expr.Kind)
        {
            case Kind.PropertyAccessExpression:
            {
                PropertyAccessExpression access = NodeCasts.AsPropertyAccessExpression(expr);
                string baseString = TryGetPropertyAccessOrIdentifierToStringForInvocation(
                    access.Expression
                    ?? throw new InvalidOperationException("Property access expression has no receiver."));
                if (baseString.Length != 0)
                {
                    return baseString + "." + EntityNameToString(
                        access.Name
                        ?? throw new InvalidOperationException("Property access expression has no name."));
                }

                break;
            }
            case Kind.ElementAccessExpression:
            {
                ElementAccessExpression access = NodeCasts.AsElementAccessExpression(expr);
                string baseString = TryGetPropertyAccessOrIdentifierToStringForInvocation(
                    access.Expression
                    ?? throw new InvalidOperationException("Element access expression has no receiver."));
                Node argument = access.ArgumentExpression
                    ?? throw new InvalidOperationException("Element access expression has no argument.");
                if (baseString.Length != 0 && AstTools.IsPropertyName(argument))
                {
                    return baseString + "." + AstTools.GetPropertyNameForPropertyNameNode(argument);
                }

                break;
            }
            case Kind.Identifier:
                return NodeAccessors.Text(expr);
            case Kind.JsxNamespacedName:
                return EntityNameToString(expr);
        }

        return string.Empty;
    }

    /// <summary>
    /// Ports upstream <c>signatureToString</c> using the shared printer and type-node
    /// builder for the declaration forms needed by deprecated-call suggestions.
    /// </summary>
    private string SignatureToStringForInvocation(Signature signature)
    {
        var display = new InvocationSignatureDisplay(this);
        Node declaration = display.CreateCallSignatureNode(signature);
        EmitTextWriter writer = WriterImpl.NewTextWriter(string.Empty, 0);
        PrinterImpl printer = PrinterImpl.NewPrinter(
            new PrinterOptions
            {
                RemoveComments = true,
                OmitTrailingSemicolon = true,
                NeverAsciiEscape = true,
            },
            new PrintHandlers(),
            display.EmitContext);
        printer.Write(declaration, null, writer, null);
        string result = writer.ToString() ?? string.Empty;
        if (Encoding.UTF8.GetByteCount(result) >= InvocationSignatureMaximumLength)
        {
            throw new NotSupportedException(
                "Deprecated-call signatures that reach the default truncation budget are outside Checker/Invocation.");
        }

        return result;
    }

    /// <summary>
    /// Builds synthetic signature and function-type nodes for deprecated-call
    /// messages, delegating leaf type nodes to the shared TypeDisplay builder.
    /// </summary>
    private sealed class InvocationSignatureDisplay
    {
        private const NodeBuilderFlags DisplayFlags =
            NodeBuilderFlags.IgnoreErrors |
            NodeBuilderFlags.WriteTypeParametersInQualifiedName;

        private readonly Checker _checker;
        private readonly EmitContext _emitter;
        private readonly NodeFactory _factory;
        private readonly TypeDisplayNodeBuilder _typeBuilder;
        private readonly HashSet<Type> _typeStack = new(ReferenceEqualityComparer.Instance);

        internal InvocationSignatureDisplay(Checker checker)
        {
            _checker = checker;
            _emitter = new EmitContext();
            _factory = _emitter.Factory;
            _typeBuilder = new TypeDisplayNodeBuilder(checker, _emitter);
        }

        internal EmitContext EmitContext => _emitter;

        internal Node CreateCallSignatureNode(Signature signature)
        {
            Kind kind = (signature.FlagsValue & SignatureFlags.Construct) != 0
                ? Kind.ConstructSignature
                : Kind.CallSignature;
            return CreateSignatureNode(signature, kind);
        }

        private Node CreateSignatureNode(Signature signature, Kind kind)
        {
            NodeList? typeParameters = CreateTypeParameterList(signature.TypeParameters());
            NodeList parameters = CreateParameterList(signature);
            Type returnType = _checker.GetReturnTypeOfSignature(signature);
            TypePredicate? typePredicate = _checker.GetTypePredicateOfSignature(signature);
            Node? returnTypeNode = typePredicate is null
                ? TypeToNode(returnType)
                : CreateTypePredicateNode(typePredicate);
            return kind switch
            {
                Kind.CallSignature => _factory.NewCallSignatureDeclaration(
                    typeParameters,
                    parameters,
                    returnTypeNode),
                Kind.ConstructSignature => _factory.NewConstructSignatureDeclaration(
                    typeParameters,
                    parameters,
                    returnTypeNode),
                Kind.FunctionType => _factory.NewFunctionTypeNode(
                    typeParameters,
                    parameters,
                    returnTypeNode),
                Kind.ConstructorType => _factory.NewConstructorTypeNode(
                    null,
                    typeParameters,
                    parameters,
                    returnTypeNode),
                _ => throw new NotSupportedException(
                    $"Signature node kind '{kind}' is outside deprecated-call signature display."),
            };
        }

        private Node CreateTypePredicateNode(TypePredicate predicate)
        {
            bool asserts = predicate.Kind() is
                TypePredicateKind.AssertsIdentifier or TypePredicateKind.AssertsThis;
            bool identifier = predicate.Kind() is
                TypePredicateKind.Identifier or TypePredicateKind.AssertsIdentifier;
            Node? assertsModifier = asserts ? _factory.NewToken(Kind.AssertsKeyword) : null;
            Node parameterName;
            if (identifier)
            {
                parameterName = _factory.NewIdentifier(predicate.ParameterName());
                _emitter.AddEmitFlags(parameterName, EmitFlags.NoAsciiEscaping);
            }
            else
            {
                parameterName = _factory.NewThisTypeNode();
            }

            Node? predicateType = predicate.TypeData is { } type ? TypeToNode(type) : null;
            return _factory.NewTypePredicateNode(assertsModifier, parameterName, predicateType);
        }

        private NodeList? CreateTypeParameterList(Type[]? typeParameters)
        {
            if (typeParameters is not { Length: > 0 })
            {
                return null;
            }

            var nodes = new Node[typeParameters.Length];
            for (int index = 0; index < typeParameters.Length; index++)
            {
                Type typeParameter = typeParameters[index];
                Symbol symbol = typeParameter.SymbolValue
                    ?? throw new NotSupportedException(
                        "Synthetic type-parameter display in a deprecated signature is unsupported.");
                Node? declaration = AstTools.GetDeclarationOfKind(symbol, Kind.TypeParameter);
                if (declaration is TypeParameterDeclaration { Modifiers.Nodes: { Length: > 0 } })
                {
                    throw new NotSupportedException(
                        "Modified type parameters in deprecated-call signature display are outside Checker/Invocation.");
                }

                Node? declarationName = declaration is null ? null : NodeAccessors.Name(declaration);
                Node name = CreateNameIdentifier(
                    declarationName,
                    symbol.Name());
                Type? constraint = _checker.GetConstraintOfTypeParameter(typeParameter) ??
                    _checker.GetInvocationTypeParameterConstraint(typeParameter);
                Node? constraintNode = constraint is null ? null : TypeToNode(constraint);
                Type? defaultType = _checker.GetDefaultFromTypeParameter(typeParameter);
                Node? defaultNode = defaultType is null ? null : TypeToNode(defaultType);
                nodes[index] = _factory.NewTypeParameterDeclaration(
                    null,
                    name,
                    constraintNode,
                    null,
                    defaultNode);
            }

            return _factory.NewNodeList(nodes);
        }

        private NodeList CreateParameterList(Signature signature)
        {
            Symbol[] parameters = signature.ParametersData ?? [];
            if (SignatureHasRestParameter(signature) &&
                parameters.Length > 0 &&
                _checker.GetTypeOfSymbol(parameters[^1]).IsTupleType())
            {
                throw new NotSupportedException(
                    "Tuple rest parameter expansion in deprecated-call signature display is outside Checker/Invocation.");
            }

            var nodes = new List<Node>(parameters.Length + (signature.ThisParameter() is null ? 0 : 1));
            if (signature.ThisParameter() is { } thisParameter)
            {
                nodes.Add(CreateParameterNode(thisParameter, isThis: true));
            }

            for (int index = 0; index < parameters.Length; index++)
            {
                nodes.Add(CreateParameterNode(parameters[index], isThis: false));
            }

            return _factory.NewNodeList(nodes.ToArray());
        }

        private Node CreateParameterNode(
            Symbol symbol,
            bool isThis)
        {
            Node? declaration = GetParameterDeclaration(symbol);
            Node? declarationName = declaration is null ? null : NodeAccessors.Name(declaration);
            Node name = isThis
                ? CreateNameIdentifier(declarationName, symbol.Name())
                : CreateParameterNameIdentifier(declarationName, declaration, symbol.Name());
            bool isRest = !isThis &&
                ((declaration is not null && IsRestParameter(declaration)) ||
                 (symbol.CheckFlags() & CheckFlags.RestParameter) != 0);
            bool isOptional = !isThis &&
                IsOptionalParameterForSignature(declaration, symbol);
            Type parameterType = _checker.GetTypeOfSymbol(symbol);
            Node typeNode = TypeToNode(parameterType);
            return _factory.NewParameterDeclaration(
                null,
                isRest ? _factory.NewToken(Kind.DotDotDotToken) : null,
                name,
                isOptional ? _factory.NewToken(Kind.QuestionToken) : null,
                typeNode,
                null);
        }

        private static Node? GetParameterDeclaration(Symbol symbol)
        {
            Node? declaration = AstTools.GetDeclarationOfKind(symbol, Kind.Parameter);
            if (declaration is not null)
            {
                return declaration;
            }

            return symbol.ValueDeclaration() is { Kind: Kind.Parameter } valueDeclaration
                ? valueDeclaration
                : null;
        }

        private bool IsOptionalParameterForSignature(
            Node? declaration,
            Symbol symbol)
        {
            if ((symbol.CheckFlags() & CheckFlags.OptionalParameter) != 0)
            {
                return true;
            }

            if (declaration is not null)
            {
                if (AstTools.IsParameterDeclaration(declaration))
                {
                    if (NodeAccessors.QuestionToken(declaration) is { Kind: Kind.QuestionToken })
                    {
                        return true;
                    }

                    if (NodeAccessors.Initializer(declaration) is not null)
                    {
                        Node parent = declaration.Parent
                            ?? throw new InvalidOperationException("Parameter declaration has no parent.");
                        Signature parentSignature = _checker.GetSignatureFromDeclaration(parent);
                        int parameterIndex = FindParameterIndex(parent, declaration);
                        return parameterIndex >= _checker.GetMinArgumentCountEx(
                            parentSignature,
                            MinArgumentCountFlags.StrongArityForUntypedJS |
                            MinArgumentCountFlags.VoidIsNonOptional);
                    }

                    if (declaration.Parent is { } parentNode &&
                        BinderTools.GetImmediatelyInvokedFunctionExpression(parentNode) is { } iife)
                    {
                        int parameterIndex = FindParameterIndex(parentNode, declaration);
                        return NodeAccessors.Type(declaration) is null &&
                            ((ParameterDeclaration)declaration).DotDotDotToken is null &&
                            parameterIndex >= _checker.GetEffectiveInvocationCallArguments(iife).Length;
                    }
                }
            }

            return false;
        }

        private static int FindParameterIndex(Node parent, Node parameter)
        {
            Node[]? parameters = NodeAccessors.Parameters(parent);
            if (parameters is null)
            {
                return -1;
            }

            for (int index = 0; index < parameters.Length; index++)
            {
                if (ReferenceEquals(parameters[index], parameter))
                {
                    return index;
                }
            }

            return -1;
        }

        private Node CreateParameterNameIdentifier(
            Node? declarationName,
            Node? declaration,
            string symbolName)
        {
            if (declaration is null || declarationName is null)
            {
                return CreateNameIdentifier(null, symbolName);
            }

            if (declarationName.Kind is Kind.Identifier)
            {
                return CreateNameIdentifier(declarationName, symbolName);
            }

            if (declarationName.Kind == Kind.QualifiedName)
            {
                return CreateNameIdentifier(
                    NodeCasts.AsQualifiedName(declarationName).Right,
                    symbolName);
            }

            throw new NotSupportedException(
                "Binding-pattern parameters in deprecated-call signature display are outside Checker/Invocation.");
        }

        private Node CreateNameIdentifier(Node? source, string fallbackName)
        {
            string text;
            if (source is null)
            {
                text = fallbackName;
            }
            else if (source.Kind == Kind.Identifier &&
                     source.Pos() >= 0 &&
                     AstTools.GetSourceFileOfNode(source) is { } sourceFile)
            {
                text = BinderTools.GetSourceTextOfNodeFromSourceFile(
                    sourceFile,
                    source,
                    includeTrivia: false);
            }
            else
            {
                text = NodeAccessors.Text(source);
            }

            Node identifier = _factory.NewIdentifier(text);
            _emitter.AddEmitFlags(identifier, EmitFlags.NoAsciiEscaping);
            return identifier;
        }

        private Node TypeToNode(Type type)
        {
            type = _checker.GetNonDistributedTypeParameterForDisplay(type)
                ?? throw new InvalidOperationException("Display type unexpectedly resolved to null.");
            if (!_typeStack.Add(type))
            {
                throw new NotSupportedException(
                    "Recursive types in deprecated-call signature display are outside Checker/Invocation.");
            }

            try
            {
                try
                {
                    Node? displayed = _typeBuilder.TypeToTypeNode(
                        type,
                        null,
                        DisplayFlags,
                        null);
                    if (displayed is not null)
                    {
                        return displayed;
                    }
                }
                catch (NotSupportedException)
                {
                    Node? expanded = TryCreateExpandedFunctionTypeNode(type);
                    if (expanded is not null)
                    {
                        return expanded;
                    }

                    throw;
                }

                Node? fallback = TryCreateExpandedFunctionTypeNode(type);
                if (fallback is not null)
                {
                    return fallback;
                }

                throw new NotSupportedException(
                    "Deprecated-call signature type display encountered an unsupported type.");
            }
            finally
            {
                _typeStack.Remove(type);
            }
        }

        private Node? TryCreateExpandedFunctionTypeNode(Type type)
        {
            TypeFlags flags = type.Flags();
            if ((flags & TypeFlags.Union) != 0)
            {
                Type[] constituents = _checker.FormatUnionTypesForDisplay(
                    type.AsUnionType().TypesData,
                    expandingEnum: false);
                if (constituents.Length == 0)
                {
                    return null;
                }

                var nodes = new Node[constituents.Length];
                for (int index = 0; index < constituents.Length; index++)
                {
                    nodes[index] = TypeToNode(constituents[index]);
                }

                return _factory.NewUnionTypeNode(_factory.NewNodeList(nodes));
            }

            if ((flags & TypeFlags.Intersection) != 0)
            {
                Type[] constituents = type.AsIntersectionType().TypesData ?? [];
                if (constituents.Length == 0)
                {
                    return null;
                }

                var nodes = new Node[constituents.Length];
                for (int index = 0; index < constituents.Length; index++)
                {
                    nodes[index] = TypeToNode(constituents[index]);
                }

                return _factory.NewIntersectionTypeNode(_factory.NewNodeList(nodes));
            }

            if ((flags & TypeFlags.Object) == 0)
            {
                return null;
            }

            StructuredType resolved = _checker.ResolveStructuredTypeMembers(type);
            Signature[] callSignatures = resolved.CallSignatures() ?? [];
            Signature[] constructSignatures = resolved.ConstructSignatures() ?? [];
            Symbol[] properties = resolved.GetProperties() ?? [];
            IndexInfo[] indexInfos = resolved.GetIndexInfos() ?? [];
            if (properties.Length != 0 || indexInfos.Length != 0 ||
                callSignatures.Length + constructSignatures.Length == 0)
            {
                return null;
            }

            if (callSignatures.Length == 1 && constructSignatures.Length == 0)
            {
                return CreateSignatureNode(callSignatures[0], Kind.FunctionType);
            }

            if (constructSignatures.Length == 1 && callSignatures.Length == 0)
            {
                if ((constructSignatures[0].FlagsValue & SignatureFlags.Abstract) != 0)
                {
                    throw new NotSupportedException(
                        "Abstract construct signatures in deprecated-call signature display are outside Checker/Invocation.");
                }

                return CreateSignatureNode(constructSignatures[0], Kind.ConstructorType);
            }

            var members = new List<Node>(callSignatures.Length + constructSignatures.Length);
            for (int index = 0; index < callSignatures.Length; index++)
            {
                members.Add(CreateSignatureNode(callSignatures[index], Kind.CallSignature));
            }

            for (int index = 0; index < constructSignatures.Length; index++)
            {
                if ((constructSignatures[index].FlagsValue & SignatureFlags.Abstract) != 0)
                {
                    throw new NotSupportedException(
                        "Abstract construct signatures in deprecated-call signature display are outside Checker/Invocation.");
                }

                members.Add(CreateSignatureNode(constructSignatures[index], Kind.ConstructSignature));
            }

            Node literal = _factory.NewTypeLiteralNode(_factory.NewNodeList(members.ToArray()));
            _emitter.SetEmitFlags(literal, EmitFlags.SingleLine);
            return literal;
        }
    }

    /// <summary>Ports upstream <c>isSymbolOrSymbolForCall</c>.</summary>
    private bool IsSymbolOrSymbolForCallForInvocation(Node node)
    {
        if (node is not CallExpression call)
        {
            return false;
        }

        Node? left = call.Expression;
        if (left is null)
        {
            return false;
        }

        if (left.Kind == Kind.PropertyAccessExpression &&
            NodeAccessors.Name(left) is { } propertyName &&
            NodeAccessors.Text(propertyName) == "for")
        {
            left = NodeAccessors.Expression(left);
        }

        if (left is null || left.Kind != Kind.Identifier || NodeAccessors.Text(left) != "Symbol")
        {
            return false;
        }

        Symbol? globalESSymbol = GetGlobalESSymbolConstructorSymbolOrNil();
        if (globalESSymbol is null)
        {
            return false;
        }

        return ReferenceEquals(
            globalESSymbol,
            ResolveName(left, "Symbol", SymbolFlags.Value, null, isUse: false, excludeGlobals: false));
    }

    /// <summary>Resolves and memoizes the global <c>Symbol</c> value symbol without diagnostics.</summary>
    private Symbol? GetGlobalESSymbolConstructorSymbolOrNil()
    {
        _getGlobalESSymbolConstructorSymbolOrNil ??= GetGlobalValueSymbolResolver("Symbol", reportErrors: false);
        return _getGlobalESSymbolConstructorSymbolOrNil();
    }
}
