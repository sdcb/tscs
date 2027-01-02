// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/checker.go
// (CallState, resolveCall, reorderCandidates, signatureHasLiteralTypes,
// getOptionalCallSignature, chooseOverload, hasCorrectArity, acceptsVoid,
// getEffectiveCallArguments, getSpreadArgumentIndex, isSpreadArgument,
// getCandidateForOverloadFailure, pickLongestCandidateSignature,
// getLongestCandidateIndex, createUnionOfSignaturesForOverloadFailure,
// createCombinedSymbolFromTypes, createCombinedSymbolForOverloadFailure,
// createSymbolWithType, checkNodeDeferred, resolveCallExpression, and the
// untyped/error call target boundary).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: ports ordinary non-generic call candidate collection,
// candidate ordering, arity filtering, subtype/assignable overload selection,
// failure-candidate selection, deferred-node recording, and error/any target
// delegation to C#. Generic inference, explicit type arguments, spread expansion,
// non-call call-like forms, and complete non-callable target diagnostics fail
// explicitly until their owning slices are available.

using System;
using System.Collections.Generic;
using TypeScriptCS.Ast;
using TypeScriptCS.Collections;
using TypeScriptCS.Diagnostics;
using AstTools = TypeScriptCS.Ast.Ast;

namespace TypeScriptCS.Checker;

/// <summary>Mutable state passed through one upstream call-resolution attempt.</summary>
internal sealed class CallState
{
    /// <summary>Call-like AST node being resolved.</summary>
    internal Node? Node;

    /// <summary>Explicit type-argument nodes, or null when absent.</summary>
    internal Node[]? TypeArguments;

    /// <summary>Effective argument nodes in evaluation order.</summary>
    internal Node[]? Args;

    /// <summary>Reordered candidate signatures.</summary>
    internal Signature[] Candidates = [];

    /// <summary>Check mode applied while testing candidate arguments.</summary>
    internal CheckMode ArgCheckMode;

    /// <summary>Whether there is exactly one non-generic candidate.</summary>
    internal bool IsSingleNonGenericCandidate;

    /// <summary>Whether signature help treats a trailing comma as another argument.</summary>
    internal bool SignatureHelpTrailingComma;

    /// <summary>Whether this call node is already active on the resolution stack.</summary>
    internal bool RecursiveResolution;

    /// <summary>Candidates that passed arity but failed argument applicability.</summary>
    internal List<Signature> CandidatesForArgumentError = new();

    /// <summary>Candidate that failed post-instantiation arity, when present.</summary>
    internal Signature? CandidateForArgumentArityError;

    /// <summary>Candidate that failed type-argument checking, when present.</summary>
    internal Signature? CandidateForTypeArgumentError;
}

internal partial class Checker
{
    private readonly List<Node> _callResolutionStack = new();
    private Signature? _unknownCallSignature;

    /// <summary>
    /// Ports the ordinary-call portion of upstream <c>resolveCallExpression</c> from the
    /// function-type boundary. Expression checking of the callee and invocation diagnostics
    /// remain explicit gaps.
    /// </summary>
    internal Signature ResolveCallExpression(
        Node node,
        List<Signature>? candidatesOutArray,
        CheckMode checkMode)
    {
        CallExpression call = RequireOrdinaryCallNode(node);
        Node callee = call.Expression
            ?? throw new InvalidOperationException("Call expression has no callee.");
        Type functionType = CheckExpression(callee);
        return ResolveCallExpressionFromFunctionType(node, functionType, candidatesOutArray, checkMode);
    }

    /// <summary>
    /// Resolves a call after the callee has already been reduced to its function type.
    /// This is the candidate-collection boundary immediately before upstream <c>resolveCall</c>.
    /// </summary>
    internal Signature ResolveCallExpressionFromFunctionType(
        Node node,
        Type functionType,
        List<Signature>? candidatesOutArray,
        CheckMode checkMode)
    {
        _ = RequireOrdinaryCallNode(node);
        if (IsErrorType(functionType))
        {
            return ResolveErrorCall(node);
        }

        if ((functionType.Flags() & TypeFlags.Any) != 0)
        {
            if (NodeAccessors.TypeArguments(node) is not null)
            {
                _ = Error(node, DiagnosticMessages.UntypedFunctionCallsMayNotAcceptTypeArguments);
            }

            return ResolveUntypedCall(node);
        }

        if ((functionType.Flags() & TypeFlags.Object) == 0)
        {
            throw new NotSupportedException(
                $"Call target type '{functionType.Flags()}' requires apparent-type and lib-object resolution outside Checker/Calls.");
        }

        Signature[] callSignatures = GetSignaturesOfType(functionType, SignatureKind.Call) ?? [];
        if (callSignatures.Length == 0)
        {
            throw new NotSupportedException(
                "Calls without call signatures require invocation diagnostics outside Checker/Calls.");
        }

        return ResolveCall(
            node,
            callSignatures,
            candidatesOutArray,
            checkMode,
            SignatureFlags.None);
    }

    /// <summary>
    /// Ports upstream <c>resolveCall</c> for ordinary calls and non-generic candidates.
    /// When all candidates fail, a non-null output list receives the upstream fallback
    /// candidate selection. A null output list requests diagnostic reporting in upstream,
    /// which is rejected explicitly until the call-diagnostics slice is connected.
    /// </summary>
    internal Signature ResolveCall(
        Node node,
        Signature[] signatures,
        List<Signature>? candidatesOutArray,
        CheckMode checkMode,
        SignatureFlags callChainFlags)
    {
        ArgumentNullException.ThrowIfNull(signatures);
        CallExpression call = RequireOrdinaryCallNode(node);
        Node[]? typeArguments = NodeAccessors.TypeArguments(node);
        if (typeArguments is { Length: > 0 })
        {
            throw new NotSupportedException(
                "Explicit type arguments require source-element checking and generic inference outside Checker/Calls.");
        }

        foreach (Signature signature in signatures)
        {
            if (signature.TypeParameters() is { Length: > 0 })
            {
                throw new NotSupportedException(
                    "Generic call candidates require inference, instantiation, and type-argument checking outside Checker/Calls.");
            }

            if ((signature.FlagsValue & SignatureFlags.Construct) != 0)
            {
                throw new NotSupportedException(
                    "Construct signatures are outside the ordinary CallExpression slice.");
            }
        }

        bool reportErrors = candidatesOutArray is null;
        var s = new CallState
        {
            Node = node,
            TypeArguments = typeArguments,
        };

        s.Candidates = ReorderCandidates(signatures, callChainFlags);
        if (candidatesOutArray is not null)
        {
            candidatesOutArray.Clear();
            candidatesOutArray.AddRange(s.Candidates);
        }

        if (s.Candidates.Length == 0)
        {
            return GetUnknownCallSignature();
        }

        s.Args = GetEffectiveCallArguments(node);
        s.IsSingleNonGenericCandidate =
            s.Candidates.Length == 1 &&
            (s.Candidates[0].TypeParameters()?.Length ?? 0) == 0;
        s.ArgCheckMode = !s.IsSingleNonGenericCandidate && SomeCallArgumentsContextSensitive(s.Args)
            ? CheckMode.SkipContextSensitive
            : CheckMode.Normal;
        s.SignatureHelpTrailingComma =
            (checkMode & CheckMode.IsForSignatureHelp) != 0 &&
            call.Arguments is { } argumentList &&
            argumentList.HasTrailingComma();

        Signature? result = null;
        s.RecursiveResolution = ContainsCallResolutionNode(node);
        _callResolutionStack.Add(node);
        try
        {
            if (s.Candidates.Length > 1)
            {
                result = ChooseOverload(s, SubtypeRelation);
            }

            if (result is null)
            {
                result = ChooseOverload(s, AssignableRelation);
            }
        }
        finally
        {
            _callResolutionStack.RemoveAt(_callResolutionStack.Count - 1);
        }

        if (result is not null)
        {
            return result;
        }

        if (reportErrors)
        {
            throw new NotSupportedException(
                "Failed call resolution with diagnostic reporting (null candidatesOutArray) is outside Checker/Calls; pass a candidates list to select the fallback candidate without reporting.");
        }

        return GetCandidateForOverloadFailure(
            node,
            s.Candidates,
            s.Args,
            hasCandidatesOutArray: true,
            checkMode);
    }

    /// <summary>Reorders call candidates using upstream literal-specialization and declaration grouping rules.</summary>
    internal Signature[] ReorderCandidates(Signature[] signatures, SignatureFlags callChainFlags)
    {
        ArgumentNullException.ThrowIfNull(signatures);
        Node? lastParent = null;
        Symbol? lastSymbol = null;
        int index = 0;
        int cutoffIndex = 0;
        int spliceIndex = 0;
        int specializedIndex = -1;
        var result = new List<Signature>(signatures.Length);
        foreach (Signature originalSignature in signatures)
        {
            Signature signature = originalSignature;
            Symbol? symbol = null;
            Node? parent = null;
            if (signature.DeclarationValue is { } declaration)
            {
                symbol = GetSymbolOfDeclaration(declaration);
                parent = declaration.Parent;
            }

            if (lastSymbol is null || ReferenceEquals(symbol, lastSymbol))
            {
                if (lastParent is not null && ReferenceEquals(parent, lastParent))
                {
                    index++;
                }
                else
                {
                    lastParent = parent;
                    index = cutoffIndex;
                }
            }
            else
            {
                index = result.Count;
                cutoffIndex = result.Count;
                lastParent = parent;
            }

            lastSymbol = symbol;
            if (SignatureHasLiteralTypes(signature))
            {
                specializedIndex++;
                spliceIndex = specializedIndex;
                cutoffIndex++;
            }
            else
            {
                spliceIndex = index;
            }

            if (callChainFlags != SignatureFlags.None)
            {
                signature = GetOptionalCallSignature(signature, callChainFlags);
            }

            result.Insert(spliceIndex, signature);
        }

        return result.ToArray();
    }

    /// <summary>Returns a cached clone of a signature carrying the requested call-chain flags.</summary>
    internal Signature GetOptionalCallSignature(Signature signature, SignatureFlags callChainFlags)
    {
        if ((signature.FlagsValue & SignatureFlags.CallChainFlags) == callChainFlags)
        {
            return signature;
        }

        var key = new CachedSignatureKey(
            signature,
            callChainFlags == SignatureFlags.IsInnerCallChain
                ? SignatureKeyInner
                : SignatureKeyOuter);
        CachedSignatures ??= new Dictionary<CachedSignatureKey, Signature>();
        if (CachedSignatures.TryGetValue(key, out Signature? cached))
        {
            return cached;
        }

        Signature result = CloneSignature(signature);
        result.FlagsValue |= callChainFlags;
        CachedSignatures[key] = result;
        return result;
    }

    /// <summary>Selects the first applicable overload candidate under one relation.</summary>
    internal Signature? ChooseOverload(CallState s, Relation relation)
    {
        s.CandidatesForArgumentError.Clear();
        s.CandidateForArgumentArityError = null;
        s.CandidateForTypeArgumentError = null;
        Node node = s.Node ?? throw new InvalidOperationException("CallState has no node.");
        Node[] args = s.Args ?? [];
        if (s.IsSingleNonGenericCandidate)
        {
            Signature candidate = s.Candidates[0];
            if ((s.TypeArguments?.Length ?? 0) != 0 ||
                !HasCorrectArity(node, args, candidate, s.SignatureHelpTrailingComma))
            {
                return null;
            }

            if (!IsSignatureApplicable(
                    node,
                    args,
                    candidate,
                    relation,
                    CheckMode.Normal,
                    reportErrors: false,
                    diagnosticOutput: null))
            {
                s.CandidatesForArgumentError = [candidate];
                return null;
            }

            return candidate;
        }

        for (int candidateIndex = 0; candidateIndex < s.Candidates.Length; candidateIndex++)
        {
            Signature candidate = s.Candidates[candidateIndex];
            if (candidate.TypeParameters() is { Length: > 0 })
            {
                throw new NotSupportedException(
                    "Generic overload candidates require inference and instantiation outside Checker/Calls.");
            }

            if (!HasCorrectTypeArgumentArity(candidate, s.TypeArguments) ||
                !HasCorrectArity(node, args, candidate, s.SignatureHelpTrailingComma))
            {
                continue;
            }

            Signature checkCandidate = candidate;
            if (!IsSignatureApplicable(
                    node,
                    args,
                    checkCandidate,
                    relation,
                    s.ArgCheckMode,
                    reportErrors: false,
                    diagnosticOutput: null))
            {
                s.CandidatesForArgumentError.Add(checkCandidate);
                continue;
            }

            if (s.ArgCheckMode != CheckMode.Normal)
            {
                s.ArgCheckMode = CheckMode.Normal;
                if (!IsSignatureApplicable(
                        node,
                        args,
                        checkCandidate,
                        relation,
                        s.ArgCheckMode,
                        reportErrors: false,
                        diagnosticOutput: null))
                {
                    s.CandidatesForArgumentError.Add(checkCandidate);
                    continue;
                }
            }

            s.Candidates[candidateIndex] = checkCandidate;
            return checkCandidate;
        }

        return null;
    }

    /// <summary>Ports upstream parameter-count arity checking for an ordinary call node.</summary>
    internal bool HasCorrectArity(
        Node node,
        Node[] args,
        Signature signature,
        bool signatureHelpTrailingComma)
    {
        _ = RequireOrdinaryCallNode(node);
        int effectiveParameterCount = GetParameterCount(signature);
        int effectiveMinimumArguments = GetMinArgumentCount(signature);
        CallExpression call = (CallExpression)node;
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

    /// <summary>Returns whether a type has the void flag, matching upstream <c>acceptsVoid</c>.</summary>
    internal static bool AcceptsVoid(Type type) => (type.FlagsValue & TypeFlags.Void) != 0;

    /// <summary>Returns the effective arguments of an ordinary call, rejecting unported tuple-spread expansion.</summary>
    internal Node[] GetEffectiveCallArguments(Node node)
    {
        _ = RequireOrdinaryCallNode(node);
        Node[] args = NodeAccessors.Arguments(node) ?? [];
        int spreadIndex = GetSpreadArgumentIndex(args);
        if (spreadIndex >= 0)
        {
            throw new NotSupportedException(
                "Spread arguments require tuple expansion, iterable typing, and synthetic expressions outside Checker/Calls.");
        }

        return args;
    }

    /// <summary>Returns the first spread-argument index, or -1 when no spread argument is present.</summary>
    internal static int GetSpreadArgumentIndex(Node[] args)
    {
        for (int index = 0; index < args.Length; index++)
        {
            if (IsSpreadArgument(args[index]))
            {
                return index;
            }
        }

        return -1;
    }

    /// <summary>Returns whether an argument node is a spread element or a spread synthetic expression.</summary>
    internal static bool IsSpreadArgument(Node arg)
    {
        return AstTools.IsSpreadElement(arg) ||
            (AstTools.IsSyntheticExpression(arg) &&
             NodeCasts.AsSyntheticExpression(arg).IsSpread);
    }

    /// <summary>Selects upstream's fallback signature after all overload candidates fail.</summary>
    internal Signature GetCandidateForOverloadFailure(
        Node node,
        Signature[] candidates,
        Node[] args,
        bool hasCandidatesOutArray,
        CheckMode checkMode)
    {
        CheckNodeDeferred(node);
        if (hasCandidatesOutArray || candidates.Length == 1 || ContainsGenericCandidate(candidates))
        {
            return PickLongestCandidateSignature(node, candidates, args, checkMode);
        }

        return CreateUnionOfSignaturesForOverloadFailure(candidates);
    }

    /// <summary>Picks the longest non-generic candidate for contextual typing after overload failure.</summary>
    internal Signature PickLongestCandidateSignature(
        Node node,
        Signature[] candidates,
        Node[] args,
        CheckMode checkMode)
    {
        _ = checkMode;
        int bestIndex = GetLongestCandidateIndex(candidates, args.Length);
        Signature candidate = candidates[bestIndex];
        if (candidate.TypeParameters() is { Length: > 0 })
        {
            throw new NotSupportedException(
                "Generic overload-failure instantiation requires inference outside Checker/Calls.");
        }

        candidates[bestIndex] = candidate;
        return candidate;
    }

    /// <summary>Returns the index of the first candidate with enough non-rest parameters or the longest candidate.</summary>
    internal int GetLongestCandidateIndex(Signature[] candidates, int argsCount)
    {
        int maxParamsIndex = -1;
        int maxParams = -1;
        for (int index = 0; index < candidates.Length; index++)
        {
            Signature candidate = candidates[index];
            int paramCount = GetParameterCount(candidate);
            if (HasEffectiveRestParameter(candidate) || paramCount >= argsCount)
            {
                return index;
            }

            if (paramCount > maxParams)
            {
                maxParams = paramCount;
                maxParamsIndex = index;
            }
        }

        return maxParamsIndex;
    }

    /// <summary>Combines non-generic overload signatures for an overload-failure result.</summary>
    internal Signature CreateUnionOfSignaturesForOverloadFailure(Signature[] candidates)
    {
        if (candidates.Length == 0)
        {
            throw new ArgumentException("At least one overload candidate is required.", nameof(candidates));
        }

        var thisParameters = new List<Symbol>();
        var thisParameterTypes = new List<Type>();
        foreach (Signature candidate in candidates)
        {
            if (candidate.TypeParameters() is { Length: > 0 })
            {
                throw new NotSupportedException(
                    "Generic overload-failure combination is outside Checker/Calls.");
            }

            if (candidate.ThisParameter() is { } thisParameter)
            {
                thisParameters.Add(thisParameter);
                thisParameterTypes.Add(GetTypeOfParameter(thisParameter));
            }
        }

        Symbol? combinedThisParameter = thisParameters.Count > 0
            ? CreateCombinedSymbolFromTypes(thisParameters.ToArray(), thisParameterTypes.ToArray())
            : null;
        int minArgumentCount = 0;
        int maxNonRestParam = 0;
        for (int index = 0; index < candidates.Length; index++)
        {
            int count = GetNonRestParameterCount(candidates[index]);
            if (index == 0)
            {
                minArgumentCount = count;
                maxNonRestParam = count;
            }
            else
            {
                minArgumentCount = Math.Min(minArgumentCount, count);
                maxNonRestParam = Math.Max(maxNonRestParam, count);
            }
        }

        var parameters = new List<Symbol>(maxNonRestParam);
        for (int parameterIndex = 0; parameterIndex < maxNonRestParam; parameterIndex++)
        {
            var symbols = new List<Symbol>();
            var types = new List<Type>();
            foreach (Signature candidate in candidates)
            {
                Symbol[]? candidateParameters = candidate.ParametersData;
                int parameterLength = candidateParameters?.Length ?? 0;
                Symbol? source = null;
                if (SignatureHasRestParameter(candidate))
                {
                    if (parameterIndex < parameterLength - 1)
                    {
                        source = candidateParameters![parameterIndex];
                    }
                    else if (parameterLength > 0)
                    {
                        source = candidateParameters![parameterLength - 1];
                    }
                }
                else if (parameterIndex < parameterLength)
                {
                    source = candidateParameters![parameterIndex];
                }

                if (source is not null)
                {
                    symbols.Add(source);
                }

                if (TryGetTypeAtPosition(candidate, parameterIndex) is { } type)
                {
                    types.Add(type);
                }
            }

            parameters.Add(CreateCombinedSymbolFromTypes(symbols.ToArray(), types.ToArray()));
        }

        var restParameterSymbols = new List<Symbol>();
        foreach (Signature candidate in candidates)
        {
            if (SignatureHasRestParameter(candidate) && candidate.ParametersData is { Length: > 0 } candidateParameters)
            {
                restParameterSymbols.Add(candidateParameters[^1]);
            }
        }

        SignatureFlags flags = SignatureFlags.IsSignatureCandidateForOverloadFailure;
        if (restParameterSymbols.Count > 0)
        {
            var restTypes = new List<Type>();
            foreach (Signature candidate in candidates)
            {
                if (TryGetRestTypeOfSignature(candidate) is { } restType)
                {
                    restTypes.Add(restType);
                }
            }

            Type combinedRestType = CreateArrayType(
                GetSubtypeReducedUnionTypeForCall(restTypes.ToArray()));
            parameters.Add(CreateCombinedSymbolForOverloadFailure(restParameterSymbols.ToArray(), combinedRestType));
            flags |= SignatureFlags.HasRestParameter;
        }

        foreach (Signature candidate in candidates)
        {
            if (SignatureHasLiteralTypes(candidate))
            {
                flags |= SignatureFlags.HasLiteralTypes;
            }
        }

        var returnTypes = new Type[candidates.Length];
        for (int index = 0; index < candidates.Length; index++)
        {
            returnTypes[index] = GetReturnTypeOfSignature(candidates[index]);
        }

        return NewSignature(
            flags,
            candidates[0].DeclarationValue,
            null,
            combinedThisParameter,
            parameters.ToArray(),
            GetIntersectionType(returnTypes),
            null,
            minArgumentCount);
    }

    /// <summary>Combines source symbols using the upstream subtype-reduced union of their types.</summary>
    private Symbol CreateCombinedSymbolFromTypes(Symbol[] sources, Type[] types)
    {
        Type combinedType = GetSubtypeReducedUnionTypeForCall(types);
        return CreateCombinedSymbolForOverloadFailure(sources, combinedType);
    }

    /// <summary>
    /// Constructs the subtype-reduced union used by overload-failure signatures. For primitive
    /// and literal constituents, upstream subtype reduction is the literal-reduced union plus
    /// removal of undefined when void is present; the existing union factory supplies that exact
    /// result. Relation-dependent structured subtype reduction fails explicitly.
    /// </summary>
    private Type GetSubtypeReducedUnionTypeForCall(Type[] types)
    {
        var flattened = new List<Type>();
        foreach (Type type in types)
        {
            FlattenCallUnionConstituents(type, flattened);
        }

        bool hasVoid = false;
        foreach (Type type in flattened)
        {
            if ((type.Flags() & TypeFlags.Void) != 0)
            {
                hasVoid = true;
                break;
            }
        }

        if (hasVoid)
        {
            flattened.RemoveAll(static type => (type.Flags() & TypeFlags.Undefined) != 0);
        }

        return GetUnionTypeEx(flattened.ToArray(), UnionReduction.Literal, null, null);
    }

    private static void FlattenCallUnionConstituents(Type type, List<Type> result)
    {
        const TypeFlags unsupported =
            TypeFlags.Enum |
            TypeFlags.EnumLiteral |
            TypeFlags.TypeParameter |
            TypeFlags.Object |
            TypeFlags.Index |
            TypeFlags.TemplateLiteral |
            TypeFlags.StringMapping |
            TypeFlags.Substitution |
            TypeFlags.IndexedAccess |
            TypeFlags.Conditional |
            TypeFlags.Intersection;
        if ((type.Flags() & unsupported) != 0)
        {
            throw new NotSupportedException(
                $"Subtype reduction for union constituent flags '{type.Flags()}' requires the relation-backed union slice.");
        }

        if ((type.Flags() & TypeFlags.Union) != 0)
        {
            Type[]? constituents = type.Types();
            if (constituents is not null)
            {
                foreach (Type constituent in constituents)
                {
                    FlattenCallUnionConstituents(constituent, result);
                }
            }

            return;
        }

        result.Add(type);
    }

    /// <summary>Clones the first source symbol with the supplied combined type.</summary>
    private Symbol CreateCombinedSymbolForOverloadFailure(Symbol[] sources, Type type)
    {
        if (sources.Length == 0 || sources[0] is null)
        {
            throw new NotSupportedException(
                "Combining overload parameters without a source symbol requires synthetic symbol construction outside Checker/Calls.");
        }

        return CreateSymbolWithType(sources[0], type);
    }

    /// <summary>Returns the rest element type of a signature, or null when no indexable rest type exists.</summary>
    internal Type? TryGetRestTypeOfSignature(Signature signature)
    {
        if (!SignatureHasRestParameter(signature))
        {
            return null;
        }

        Symbol[] parameters = signature.ParametersData!;
        Type restType = GetTypeOfSymbol(parameters[^1]);
        if (IsTupleType(restType))
        {
            Type? tupleRestType = GetRestTypeOfTupleType(restType);
            if (tupleRestType is null)
            {
                return null;
            }

            restType = tupleRestType;
        }

        return GetIndexTypeOfType(
            restType,
            RequireInitializedType(NumberType, nameof(NumberType)));
    }

    /// <summary>Returns the rest element type or any when no rest type is present.</summary>
    internal Type GetRestTypeOfSignature(Signature signature) =>
        TryGetRestTypeOfSignature(signature) ?? RequireInitializedType(AnyType, nameof(AnyType));

    /// <summary>Enqueues a call node for deferred checking when its source file has not been fully checked.</summary>
    private void CheckNodeDeferred(Node node)
    {
        SourceFile? enclosingFile = AstTools.GetSourceFileOfNode(node);
        if (enclosingFile is null)
        {
            return;
        }

        SourceFileLinks links = GetSourceFileLinks(enclosingFile);
        if (!links.TypeChecked)
        {
            links.DeferredNodes ??= new OrderedSet<Node>();
            links.DeferredNodes.Add(node);
        }
    }

    private Signature GetUnknownCallSignature()
    {
        return _unknownCallSignature ??= NewSignature(
            SignatureFlags.None,
            null,
            null,
            null,
            null,
            RequireInitializedType(ErrorType, nameof(ErrorType)),
            null,
            0);
    }

    private bool ContainsCallResolutionNode(Node node)
    {
        for (int index = 0; index < _callResolutionStack.Count; index++)
        {
            if (ReferenceEquals(_callResolutionStack[index], node))
            {
                return true;
            }
        }

        return false;
    }

    private static bool ContainsGenericCandidate(Signature[] candidates)
    {
        for (int index = 0; index < candidates.Length; index++)
        {
            if (candidates[index].TypeParameters() is { Length: > 0 })
            {
                return true;
            }
        }

        return false;
    }

    private static bool SomeCallArgumentsContextSensitive(Node[] args)
    {
        for (int index = 0; index < args.Length; index++)
        {
            if (IsCallArgumentContextSensitive(args[index]))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Ports the expression kinds inspected by upstream <c>isContextSensitive</c> for supported arguments.</summary>
    private static bool IsCallArgumentContextSensitive(Node node)
    {
        switch (node.Kind)
        {
            case Kind.FunctionExpression:
            case Kind.ArrowFunction:
            case Kind.MethodDeclaration:
            case Kind.FunctionDeclaration:
                throw new NotSupportedException(
                    "Context-sensitive function-like arguments require declaration context analysis outside Checker/Calls.");
            case Kind.ObjectLiteralExpression:
            case Kind.ArrayLiteralExpression:
                throw new NotSupportedException(
                    "Object and array literal arguments require contextual element checking outside Checker/Calls.");
            case Kind.ConditionalExpression:
            {
                ConditionalExpression conditional = NodeCasts.AsConditionalExpression(node);
                return IsCallArgumentContextSensitive(conditional.WhenTrue!) ||
                    IsCallArgumentContextSensitive(conditional.WhenFalse!);
            }
            case Kind.BinaryExpression:
            {
                BinaryExpression binary = NodeCasts.AsBinaryExpression(node);
                return binary.OperatorToken?.Kind is Kind.BarBarToken or Kind.QuestionQuestionToken &&
                    (IsCallArgumentContextSensitive(binary.Left!) || IsCallArgumentContextSensitive(binary.Right!));
            }
            case Kind.PropertyAssignment:
                throw new NotSupportedException(
                    "Property assignment arguments require object-literal contextual checking outside Checker/Calls.");
            case Kind.ParenthesizedExpression:
                return IsCallArgumentContextSensitive(NodeCasts.AsParenthesizedExpression(node).Expression!);
            case Kind.JsxAttributes:
            case Kind.JsxAttribute:
            case Kind.JsxExpression:
                throw new NotSupportedException(
                    "JSX arguments require JSX checking outside Checker/Calls.");
            case Kind.YieldExpression:
            {
                Node? expression = NodeAccessors.Expression(node);
                return expression is not null && IsCallArgumentContextSensitive(expression);
            }
            default:
                return false;
        }
    }

    private static CallExpression RequireOrdinaryCallNode(Node node)
    {
        ArgumentNullException.ThrowIfNull(node);
        if (node.Kind != Kind.CallExpression)
        {
            throw new NotSupportedException(
                $"Call-like node kind '{node.KindString()}' is outside the ordinary CallExpression slice.");
        }

        CallExpression call = (CallExpression)node;
        if (call.QuestionDotToken is not null || (node.Flags & NodeFlags.OptionalChain) != 0)
        {
            throw new NotSupportedException(
                "Optional call chains require optional-chain flags, expression types, and call-chain signatures outside Checker/Calls.");
        }

        if (call.Expression is { Kind: Kind.SuperKeyword })
        {
            throw new NotSupportedException(
                "Super calls require class heritage and constructor resolution outside Checker/Calls.");
        }

        if (call.Expression is { Kind: Kind.ImportKeyword })
        {
            throw new NotSupportedException(
                "Import calls require module resolution outside Checker/Calls.");
        }

        return call;
    }
}
