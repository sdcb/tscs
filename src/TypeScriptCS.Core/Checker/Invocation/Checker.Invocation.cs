// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/checker.go
// (checkCallExpression, getResolvedSignature, resolveSignature, the ordinary-call
// diagnostic branch of resolveCall, resolveUntypedCall, resolveErrorCall,
// checkNonNullTypeWithReporter, and reportCannotInvokePossiblyNullOrUndefinedError).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: connects parsed CallExpression nodes to the shared
// symbol, signature, call-candidate, relation, and diagnostics slices, preserving
// signature-link caching, fallback selection, any/error call resolution,
// nullable-call reporting, return-type identity, and UTF-8 diagnostic ranges.
// Generic inference, spread arguments, optional calls, and complete
// non-callable-target diagnostics remain explicit boundaries.

using System;
using System.Collections.Generic;
using System.Text;
using TypeScriptCS.Ast;
using TypeScriptCS.Diagnostics;
using AstTools = TypeScriptCS.Ast.Ast;
using BinderTools = TypeScriptCS.Binder.Binder;

namespace TypeScriptCS.Checker;

internal partial class Checker
{
    private Signature? _resolvingSignature;
    private Signature? _anyCallSignature;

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

        CheckDeprecatedSignatureForInvocation(signature);
        Type returnType = GetReturnTypeOfSignature(signature);
        if ((returnType.Flags() & TypeFlags.ESSymbolLike) != 0 && IsSymbolOrSymbolForCallForInvocation(node))
        {
            throw new NotSupportedException(
                "Global Symbol call unique-symbol freshness requires global Symbol-constructor resolution outside Checker/Invocation.");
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
            out Signature[] callSignatures);
        _resolutionStart = saveResolutionStart;

        InvocationCallFailureState? failure = null;
        if (!ReferenceEquals(result, resolvingSignature) && candidatesOutArray is null)
        {
            failure = GetInvocationCallFailureState(node, resolvedCandidates, checkMode);
            if (failure is not null && resolvedCandidates.Count > 1)
            {
                result = GetCandidateForOverloadFailure(
                    node,
                    resolvedCandidates.ToArray(),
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
        out Signature[] callSignatures)
    {
        CallExpression call = RequireInvocationCallExpression(node);
        Node callee = call.Expression
            ?? throw new InvalidOperationException("Call expression has no callee.");
        if (callee.Kind == Kind.Identifier)
        {
            _ = TryReportInvocationCalleeSpellingSuggestion(callee);
        }

        Type functionType = CheckExpression(callee);
        functionType = CheckNonNullTypeWithInvocationReporter(functionType, callee);
        callSignatures = (functionType.Flags() & TypeFlags.Object) != 0
            ? GetSignaturesOfType(functionType, SignatureKind.Call) ?? []
            : [];
        return ResolveCallExpressionFromFunctionType(
            node,
            functionType,
            candidatesOutArray,
            checkMode);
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

    private static bool IsSymbolOrSymbolForCallForInvocation(Node node)
    {
        if (node is not CallExpression call || call.Expression is null)
        {
            return false;
        }

        Node left = call.Expression;
        if (left.Kind == Kind.PropertyAccessExpression &&
            NodeAccessors.Name(left) is { } propertyName &&
            NodeAccessors.Text(propertyName) == "for")
        {
            left = NodeAccessors.Expression(left)!;
        }

        return left.Kind == Kind.Identifier && NodeAccessors.Text(left) == "Symbol";
    }
}
