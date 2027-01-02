// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream file: .reference/TypeScript/tsc/internal/checker/checker.go
// (the NewExpression portions of resolveCall, chooseOverload, hasCorrectArity,
// getEffectiveCallArguments, isSignatureApplicable, reportCallResolutionErrors,
// addImplementationSuccessElaboration, getArgumentArityError, and
// getTypeArgumentArityError).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: applies the shared signature ordering, overload
// selection, generic type-argument checking, inference and signature
// instantiation, contextual argument checking, relation tests, failure fallback,
// and diagnostic infrastructure to NewExpression nodes whose shared ordinary-call
// entry points intentionally reject non-CallExpression nodes. Spread argument
// expansion and non-array rest applicability remain explicit boundaries.

using System;
using System.Collections.Generic;
using System.Globalization;
using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.Diagnostics;
using AstTools = TypeScriptCS.Ast.Ast;
using BinderTools = TypeScriptCS.Binder.Binder;
using ScannerImpl = TypeScriptCS.Scanner.Scanner;

namespace TypeScriptCS.Checker;

internal partial class Checker
{
    /// <summary>
    /// Ports upstream <c>resolveCall</c> for a NewExpression over construct or
    /// call candidates, including generic candidate instantiation, diagnostic
    /// reporting on a null candidate-output list, and fallback selection on failure.
    /// </summary>
    private Signature ResolveNewCall(
        Node node,
        Signature[] signatures,
        List<Signature>? candidatesOutArray,
        CheckMode checkMode)
    {
        ArgumentNullException.ThrowIfNull(signatures);
        NewExpression newExpression = RequireNewExpressionForNewSlice(node);
        Node[]? typeArguments = NodeAccessors.TypeArguments(node);
        if (typeArguments is not null && newExpression.Expression?.Kind != Kind.SuperKeyword)
        {
            CheckSourceElements(typeArguments);
        }

        bool reportErrors = candidatesOutArray is null;
        var state = new CallState
        {
            Node = node,
            TypeArguments = typeArguments,
            SignatureHelpTrailingComma = false,
        };

        state.Candidates = ReorderCandidates(signatures, SignatureFlags.None);
        if (candidatesOutArray is not null)
        {
            candidatesOutArray.Clear();
            candidatesOutArray.AddRange(state.Candidates);
        }

        if (state.Candidates.Length == 0)
        {
            return GetUnknownCallSignature();
        }

        state.Args = GetEffectiveNewCallArguments(node);
        state.IsSingleNonGenericCandidate =
            state.Candidates.Length == 1 &&
            (state.Candidates[0].TypeParameters()?.Length ?? 0) == 0;
        state.ArgCheckMode =
            !state.IsSingleNonGenericCandidate && SomeCallArgumentsContextSensitive(state.Args)
                ? CheckMode.SkipContextSensitive
                : CheckMode.Normal;

        Signature? result = null;
        state.RecursiveResolution = ContainsCallResolutionNode(node);
        _callResolutionStack.Add(node);
        try
        {
            if (state.Candidates.Length > 1)
            {
                result = ChooseOverloadForNew(state, SubtypeRelation);
            }

            if (result is null)
            {
                result = ChooseOverloadForNew(state, AssignableRelation);
            }
        }
        finally
        {
            _callResolutionStack.RemoveAt(_callResolutionStack.Count - 1);
        }

        if (result is not null)
        {
            SyncNewCandidateOutput(candidatesOutArray, state.Candidates);
            return result;
        }

        result = GetNewCandidateForOverloadFailure(
            node,
            state.Candidates,
            state.Args,
            hasCandidatesOutArray: candidatesOutArray is not null,
            checkMode);
        SyncNewCandidateOutput(candidatesOutArray, state.Candidates);
        SignatureLinks.Get(node).ResolvedSignature = result;

        if (reportErrors)
        {
            ReportNewCallResolutionFailure(node, signatures, state);
        }

        return result;
    }

    private static void SyncNewCandidateOutput(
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

    /// <summary>Ports upstream <c>chooseOverload</c> for NewExpression candidates.</summary>
    private Signature? ChooseOverloadForNew(CallState state, Relation relation)
    {
        state.CandidatesForArgumentError.Clear();
        state.CandidateForArgumentArityError = null;
        state.CandidateForTypeArgumentError = null;
        Node node = state.Node ?? throw new InvalidOperationException("CallState has no node.");
        Node[] args = state.Args ?? [];
        if (state.IsSingleNonGenericCandidate)
        {
            Signature candidate = state.Candidates[0];
            if ((state.TypeArguments?.Length ?? 0) != 0 ||
                !HasCorrectArityForNew(node, args, candidate, state.SignatureHelpTrailingComma))
            {
                return null;
            }

            if (!IsNewSignatureApplicable(
                    node,
                    args,
                    candidate,
                    relation,
                    CheckMode.Normal,
                    reportErrors: false,
                    diagnosticOutput: null))
            {
                state.CandidatesForArgumentError = [candidate];
                return null;
            }

            return candidate;
        }

        for (int candidateIndex = 0; candidateIndex < state.Candidates.Length; candidateIndex++)
        {
            Signature candidate = state.Candidates[candidateIndex];
            if (!HasCorrectTypeArgumentArity(candidate, state.TypeArguments) ||
                !HasCorrectArityForNew(node, args, candidate, state.SignatureHelpTrailingComma))
            {
                continue;
            }

            Signature checkCandidate;
            InferenceContext? inferenceContext = null;
            if (candidate.TypeParameters() is { Length: > 0 } typeParameters)
            {
                Type[]? typeArgumentTypes;
                if (state.TypeArguments is { Length: > 0 } typeArguments)
                {
                    typeArgumentTypes = CheckInvocationTypeArguments(
                        candidate,
                        typeArguments,
                        reportErrors: false);
                    if (typeArgumentTypes is null)
                    {
                        state.CandidateForTypeArgumentError = candidate;
                        continue;
                    }
                }
                else
                {
                    InferenceFlags inferenceFlags =
                        (state.RecursiveResolution && state.Candidates.Length == 1
                            ? InferenceFlags.NoConstraintChecks
                            : InferenceFlags.None) |
                        (AstTools.IsInJSFile(node) ? InferenceFlags.AnyDefault : InferenceFlags.None);
                    inferenceContext = NewInferenceContext(
                        typeParameters,
                        candidate,
                        inferenceFlags,
                        compareTypes: null);
                    typeArgumentTypes = InferNewTypeArguments(
                        node,
                        candidate,
                        args,
                        state.ArgCheckMode | CheckMode.SkipGenericFunctions,
                        inferenceContext);
                    if ((inferenceContext.Flags & InferenceFlags.SkippedGenericFunction) != 0)
                    {
                        state.ArgCheckMode |= CheckMode.SkipGenericFunctions;
                    }
                }

                checkCandidate = GetSignatureInstantiation(
                    candidate,
                    typeArgumentTypes,
                    candidate.DeclarationValue is { } declaration && AstTools.IsInJSFile(declaration),
                    inferenceContext?.InferredTypeParameters);
                if (GetNonArrayRestType(candidate) is not null &&
                    !HasCorrectArityForNew(node, args, checkCandidate, state.SignatureHelpTrailingComma))
                {
                    state.CandidateForArgumentArityError = checkCandidate;
                    continue;
                }
            }
            else
            {
                checkCandidate = candidate;
            }

            if (!IsNewSignatureApplicable(
                    node,
                    args,
                    checkCandidate,
                    relation,
                    state.ArgCheckMode,
                    reportErrors: false,
                    diagnosticOutput: null))
            {
                state.CandidatesForArgumentError.Add(checkCandidate);
                continue;
            }

            if (state.ArgCheckMode != CheckMode.Normal)
            {
                state.ArgCheckMode = CheckMode.Normal;
                if (inferenceContext is not null)
                {
                    Type[] inferredTypeArguments = InferNewTypeArguments(
                        node,
                        candidate,
                        args,
                        state.ArgCheckMode,
                        inferenceContext);
                    checkCandidate = GetSignatureInstantiation(
                        candidate,
                        inferredTypeArguments,
                        candidate.DeclarationValue is { } declaration && AstTools.IsInJSFile(declaration),
                        inferenceContext.InferredTypeParameters);
                    if (GetNonArrayRestType(candidate) is not null &&
                        !HasCorrectArityForNew(node, args, checkCandidate, state.SignatureHelpTrailingComma))
                    {
                        state.CandidateForArgumentArityError = checkCandidate;
                        continue;
                    }
                }

                if (!IsNewSignatureApplicable(
                        node,
                        args,
                        checkCandidate,
                        relation,
                        state.ArgCheckMode,
                        reportErrors: false,
                        diagnosticOutput: null))
                {
                    state.CandidatesForArgumentError.Add(checkCandidate);
                    continue;
                }
            }

            state.Candidates[candidateIndex] = checkCandidate;
            return checkCandidate;
        }

        return null;
    }

    /// <summary>
    /// Ports upstream <c>inferTypeArguments</c> for NewExpression candidates,
    /// reusing the shared contextual-return and argument inference helpers.
    /// </summary>
    private Type[] InferNewTypeArguments(
        Node node,
        Signature signature,
        Node[] args,
        CheckMode checkMode,
        InferenceContext context)
    {
        _ = RequireNewExpressionForNewSlice(node);
        ArgumentNullException.ThrowIfNull(signature);
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(context);

        InferFromContextualReturnType(node, signature, context);
        if (GetNonArrayRestType(signature) is not null)
        {
            throw new NotSupportedException(
                "Non-array rest and tuple rest arguments require getSpreadArgumentType and iterable/tuple synthesis outside Checker/NewExpressions.");
        }

        Type? thisType = GetThisTypeOfSignature(signature);
        if (thisType is not null && CouldContainTypeVariables(thisType))
        {
            Node? thisArgumentNode = GetThisArgumentOfCall(node);
            InferTypes(
                context.Inferences,
                GetThisArgumentType(thisArgumentNode),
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

    /// <summary>Ports upstream <c>getCandidateForOverloadFailure</c> for NewExpression.</summary>
    private Signature GetNewCandidateForOverloadFailure(
        Node node,
        Signature[] candidates,
        Node[] args,
        bool hasCandidatesOutArray,
        CheckMode checkMode)
    {
        CheckNodeDeferred(node);
        if (hasCandidatesOutArray || candidates.Length == 1 || ContainsGenericCandidate(candidates))
        {
            return PickLongestNewCandidateSignature(node, candidates, args, checkMode);
        }

        return CreateUnionOfSignaturesForOverloadFailure(candidates);
    }

    /// <summary>Ports upstream <c>pickLongestCandidateSignature</c>, including generic instantiation.</summary>
    private Signature PickLongestNewCandidateSignature(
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
            Type[] argumentTypes = InferNewTypeArguments(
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

    /// <summary>
    /// Ports upstream <c>hasCorrectArity</c>, including the special syntax case
    /// where <c>new C</c> has no argument list and therefore only accepts a zero-
    /// argument signature.
    /// </summary>
    private bool HasCorrectArityForNew(
        Node node,
        Node[] args,
        Signature signature,
        bool signatureHelpTrailingComma)
    {
        NodeList? argumentList = NodeAccessors.ArgumentList(node);
        if (argumentList is null)
        {
            return GetMinArgumentCount(signature) == 0;
        }

        int effectiveParameterCount = GetParameterCount(signature);
        int effectiveMinimumArguments = GetMinArgumentCount(signature);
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

    /// <summary>Returns effective ordinary arguments for a NewExpression.</summary>
    private Node[] GetEffectiveNewCallArguments(Node node)
    {
        _ = RequireNewExpressionForNewSlice(node);
        Node[] args = NodeAccessors.Arguments(node) ?? [];
        if (GetSpreadArgumentIndex(args) >= 0)
        {
            throw new NotSupportedException(
                "Spread arguments require tuple expansion, iterable typing, and synthetic expressions outside Checker/NewExpressions.");
        }

        return args;
    }

    /// <summary>
    /// Ports upstream <c>isSignatureApplicable</c> for a NewExpression. Upstream
    /// skips the explicit <c>this</c> check for new expressions; contextual argument
    /// checking and relation tests use the shared checker implementations.
    /// </summary>
    private bool IsNewSignatureApplicable(
        Node node,
        Node[] args,
        Signature signature,
        Relation relation,
        CheckMode checkMode,
        bool reportErrors,
        List<Diagnostic>? diagnosticOutput)
    {
        _ = RequireNewExpressionForNewSlice(node);
        Message argumentHeadMessage = DiagnosticMessages.ArgumentOfType0IsNotAssignableToParameterOfType1;
        Type? restType = GetNonArrayRestType(signature);
        int argCount = restType is not null
            ? Math.Min(GetParameterCount(signature) - 1, args.Length)
            : args.Length;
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

        if (restType is not null)
        {
            throw new NotSupportedException(
                "Non-array rest parameter applicability requires getSpreadArgumentType, iterable typing, and tuple synthesis outside Checker/NewExpressions.");
        }

        return true;
    }

    /// <summary>Ports upstream <c>reportCallResolutionErrors</c> for NewExpression.</summary>
    private void ReportNewCallResolutionFailure(Node node, Signature[] signatures, CallState state)
    {
        if (state.CandidatesForArgumentError.Count != 0)
        {
            Signature last = state.CandidatesForArgumentError[^1];
            var diagnostics = new List<Diagnostic>();
            _ = IsNewSignatureApplicable(
                node,
                state.Args ?? [],
                last,
                AssignableRelation,
                CheckMode.Normal,
                reportErrors: true,
                diagnosticOutput: diagnostics);
            foreach (Diagnostic produced in diagnostics)
            {
                Diagnostic diagnostic = produced;
                if (state.CandidatesForArgumentError.Count > 1)
                {
                    diagnostic = AstTools.NewDiagnosticChain(
                        diagnostic,
                        DiagnosticMessages.TheLastOverloadGaveTheFollowingError);
                    diagnostic = AstTools.NewDiagnosticChain(
                        diagnostic,
                        DiagnosticMessages.NoOverloadMatchesThisCall);
                }

                if (last.DeclarationValue is not null && state.CandidatesForArgumentError.Count > 1)
                {
                    diagnostic.AddRelatedInfo(NewDiagnosticForNode(
                        last.DeclarationValue,
                        DiagnosticMessages.TheLastOverloadIsDeclaredHere));
                }

                AddImplementationSuccessElaborationForNew(state, last, diagnostic);
                _ = AddDiagnostic(diagnostic);
            }

            return;
        }

        if (state.CandidateForArgumentArityError is { } candidateForArgumentArityError)
        {
            _ = AddDiagnostic(GetArgumentArityError(
                node,
                [candidateForArgumentArityError],
                state.Args ?? []));
            return;
        }

        if (state.CandidateForTypeArgumentError is { } candidateForTypeArgumentError)
        {
            _ = CheckInvocationTypeArguments(
                candidateForTypeArgumentError,
                state.TypeArguments ?? [],
                reportErrors: true);
            return;
        }

        var signaturesWithCorrectTypeArgumentArity = new List<Signature>(signatures.Length);
        for (int index = 0; index < signatures.Length; index++)
        {
            if (HasCorrectTypeArgumentArity(signatures[index], state.TypeArguments))
            {
                signaturesWithCorrectTypeArgumentArity.Add(signatures[index]);
            }
        }

        if (signaturesWithCorrectTypeArgumentArity.Count == 0)
        {
            _ = AddDiagnostic(GetTypeArgumentArityErrorForNew(
                node,
                signatures,
                state.TypeArguments ?? []));
            return;
        }

        _ = AddDiagnostic(GetArgumentArityError(
            node,
            signaturesWithCorrectTypeArgumentArity.ToArray(),
            state.Args ?? []));
    }

    /// <summary>Ports upstream <c>addImplementationSuccessElaboration</c> using New rules.</summary>
    private void AddImplementationSuccessElaborationForNew(
        CallState state,
        Signature failed,
        Diagnostic diagnostic)
    {
        if (failed.DeclarationValue is not { } failedDeclaration)
        {
            return;
        }

        Symbol? symbol = GetSymbolOfDeclaration(failedDeclaration);
        Node[]? declarations = symbol?.Declarations();
        if (declarations is null || declarations.Length <= 1)
        {
            return;
        }

        Node? implementation = null;
        for (int index = 0; index < declarations.Length; index++)
        {
            Node declaration = declarations[index];
            if (AstTools.IsFunctionLikeDeclarationKind(declaration.Kind) &&
                NodeAccessors.Body(declaration) is { } body &&
                BinderTools.NodeIsPresent(body))
            {
                implementation = declaration;
                break;
            }
        }

        if (implementation is null)
        {
            return;
        }

        Signature candidate = GetSignatureFromDeclaration(implementation);
        var localState = new CallState
        {
            Node = state.Node,
            TypeArguments = state.TypeArguments,
            Args = state.Args,
            Candidates = [candidate],
            ArgCheckMode = state.ArgCheckMode,
            IsSingleNonGenericCandidate = (candidate.TypeParameters()?.Length ?? 0) == 0,
            SignatureHelpTrailingComma = state.SignatureHelpTrailingComma,
            RecursiveResolution = state.RecursiveResolution,
        };
        if (ChooseOverloadForNew(localState, AssignableRelation) is not null)
        {
            diagnostic.AddRelatedInfo(NewDiagnosticForNode(
                implementation,
                DiagnosticMessages.TheCallWouldHaveSucceededAgainstThisImplementationButImplementationSignaturesOfOverloadsAreNotExternallyVisible));
        }
    }

    /// <summary>Ports upstream <c>getTypeArgumentArityError</c> for non-generic New calls.</summary>
    private Diagnostic GetTypeArgumentArityErrorForNew(
        Node node,
        Signature[] signatures,
        Node[] typeArguments)
    {
        SourceFile sourceFile = AstTools.GetSourceFileOfNode(node)
            ?? throw new InvalidOperationException("New expression has no source file.");
        NodeList? typeArgumentList = NodeAccessors.TypeArgumentList(node);
        int start = typeArgumentList is null ? node.Pos() : typeArgumentList.Pos();
        int end = typeArgumentList is null ? node.End() : typeArgumentList.End();
        var loc = new TextRange(ScannerImpl.SkipTrivia(sourceFile.Text, start), end);
        int argCount = typeArguments.Length;
        Diagnostic diagnostic;
        if (signatures.Length == 1)
        {
            Signature signature = signatures[0];
            int minCount = GetMinTypeArgumentCount(signature.TypeParameters());
            int maxCount = signature.TypeParameters()?.Length ?? 0;
            string expected = minCount < maxCount
                ? minCount.ToString(CultureInfo.InvariantCulture) + "-" + maxCount.ToString(CultureInfo.InvariantCulture)
                : minCount.ToString(CultureInfo.InvariantCulture);
            diagnostic = AstTools.NewDiagnostic(
                sourceFile,
                loc,
                DiagnosticMessages.Expected0TypeArgumentsButGot1,
                expected,
                argCount);
        }
        else
        {
            int belowArgCount = int.MinValue;
            int aboveArgCount = int.MaxValue;
            for (int index = 0; index < signatures.Length; index++)
            {
                Signature signature = signatures[index];
                int minCount = GetMinTypeArgumentCount(signature.TypeParameters());
                int maxCount = signature.TypeParameters()?.Length ?? 0;
                if (minCount > argCount)
                {
                    aboveArgCount = Math.Min(aboveArgCount, minCount);
                }
                else if (maxCount < argCount)
                {
                    belowArgCount = Math.Max(belowArgCount, maxCount);
                }
            }

            if (belowArgCount != int.MinValue && aboveArgCount != int.MaxValue)
            {
                diagnostic = AstTools.NewDiagnostic(
                    sourceFile,
                    loc,
                    DiagnosticMessages.NoOverloadExpects0TypeArgumentsButOverloadsDoExistThatExpectEither1Or2TypeArguments,
                    argCount,
                    belowArgCount,
                    aboveArgCount);
            }
            else
            {
                diagnostic = AstTools.NewDiagnostic(
                    sourceFile,
                    loc,
                    DiagnosticMessages.Expected0TypeArgumentsButGot1,
                    belowArgCount == int.MinValue ? aboveArgCount : belowArgCount,
                    argCount);
            }
        }

        return diagnostic;
    }
}
