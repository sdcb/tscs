// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/checker.go
// (reportCallResolutionErrors, addImplementationSuccessElaboration,
// getArgumentArityError, isPromiseResolveArityError, and
// getErrorNodeForCallNode).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: reports ordinary call failures through the shared
// relation and diagnostic infrastructure, including TS2345 argument errors,
// TS2554/TS2555 arity errors, TS2344/TS2558 generic type-argument errors,
// overload chains, related missing-parameter information, and
// implementation-signature elaboration.

using System;
using System.Collections.Generic;
using System.Globalization;
using TypeScriptCS.Ast;
using TypeScriptCS.Diagnostics;
using AstTools = TypeScriptCS.Ast.Ast;
using BinderTools = TypeScriptCS.Binder.Binder;
using Diagnostic = TypeScriptCS.Ast.Diagnostic;
using ScannerImpl = TypeScriptCS.Scanner.Scanner;

namespace TypeScriptCS.Checker;

internal partial class Checker
{
    private sealed class InvocationCallFailureState
    {
        internal Node[] Args = [];
        internal Node[]? TypeArguments;
        internal bool SignatureHelpTrailingComma;
        internal List<Signature> CandidatesForArgumentError = new();
        internal Signature? CandidateForArgumentArityError;
        internal Signature? CandidateForTypeArgumentError;
    }

    private InvocationCallFailureState? GetInvocationCallFailureState(
        Node node,
        Signature[] candidates,
        CheckMode checkMode)
    {
        if (candidates.Length == 0)
        {
            return null;
        }

        CallExpression call = RequireInvocationCallExpression(node);
        Node[]? typeArguments = NodeAccessors.TypeArguments(node);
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

        var candidatesForArgumentError = new List<Signature>();
        Signature? candidateForArgumentArityError = null;
        Signature? candidateForTypeArgumentError = null;
        bool succeeded = false;
        for (int index = 0; index < candidates.Length; index++)
        {
            Signature candidate = candidates[index];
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
                    InferenceFlags.None,
                    out Signature checkCandidate,
                    out InferenceContext? inferenceContext,
                    out bool typeArgumentError))
            {
                if (typeArgumentError)
                {
                    candidateForTypeArgumentError = candidate;
                }

                continue;
            }

            if (GetNonArrayRestType(candidate) is not null &&
                !HasCorrectInvocationArity(node, args, checkCandidate, signatureHelpTrailingComma))
            {
                candidateForArgumentArityError = checkCandidate;
                continue;
            }

            if (!IsInvocationSignatureApplicable(
                    node,
                    args,
                    checkCandidate,
                    AssignableRelation,
                    argCheckMode,
                    reportErrors: false,
                    diagnosticOutput: null))
            {
                candidatesForArgumentError.Add(checkCandidate);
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
                        candidateForArgumentArityError = checkCandidate;
                        continue;
                    }
                }

                if (!IsInvocationSignatureApplicable(
                        node,
                        args,
                        checkCandidate,
                        AssignableRelation,
                        argCheckMode,
                        reportErrors: false,
                        diagnosticOutput: null))
                {
                    candidatesForArgumentError.Add(checkCandidate);
                    continue;
                }
            }

            succeeded = true;
            break;
        }

        if (succeeded)
        {
            return null;
        }

        return new InvocationCallFailureState
        {
            Args = args,
            TypeArguments = typeArguments,
            SignatureHelpTrailingComma = signatureHelpTrailingComma,
            CandidatesForArgumentError = candidatesForArgumentError,
            CandidateForArgumentArityError = candidateForArgumentArityError,
            CandidateForTypeArgumentError = candidateForTypeArgumentError,
        };
    }

    private void ReportCallResolutionFailure(
        Node node,
        Signature[] signatures,
        InvocationCallFailureState failure)
    {
        Node[]? typeArguments = failure.TypeArguments;
        Node[] args = failure.Args;
        List<Signature> candidatesForArgumentError = failure.CandidatesForArgumentError;

        if (candidatesForArgumentError.Count != 0)
        {
            Signature last = candidatesForArgumentError[^1];
            var diagnostics = new List<Diagnostic>();
            _ = IsInvocationSignatureApplicable(
                node,
                args,
                last,
                AssignableRelation,
                CheckMode.Normal,
                reportErrors: true,
                diagnosticOutput: diagnostics);
            foreach (Diagnostic produced in diagnostics)
            {
                Diagnostic diagnostic = produced;
                if (candidatesForArgumentError.Count > 1)
                {
                    diagnostic = AstTools.NewDiagnosticChain(
                        diagnostic,
                        DiagnosticMessages.TheLastOverloadGaveTheFollowingError);
                    diagnostic = AstTools.NewDiagnosticChain(
                        diagnostic,
                        DiagnosticMessages.NoOverloadMatchesThisCall);
                }

                if (last.DeclarationValue is not null && candidatesForArgumentError.Count > 1)
                {
                    diagnostic.AddRelatedInfo(NewDiagnosticForNode(
                        last.DeclarationValue,
                        DiagnosticMessages.TheLastOverloadIsDeclaredHere));
                }

                AddImplementationSuccessElaboration(
                    new CallState
                    {
                        Node = node,
                        TypeArguments = typeArguments,
                        Args = args,
                        ArgCheckMode = CheckMode.Normal,
                        IsSingleNonGenericCandidate = (last.TypeParameters()?.Length ?? 0) == 0,
                        SignatureHelpTrailingComma = failure.SignatureHelpTrailingComma,
                    },
                    last,
                    diagnostic);
                _ = AddDiagnostic(diagnostic);
            }

            return;
        }

        if (failure.CandidateForArgumentArityError is { } candidateForArgumentArityError)
        {
            _ = AddDiagnostic(GetArgumentArityError(
                node,
                [candidateForArgumentArityError],
                args));
            return;
        }

        if (failure.CandidateForTypeArgumentError is { } candidateForTypeArgumentError)
        {
            _ = CheckInvocationTypeArguments(
                candidateForTypeArgumentError,
                typeArguments ?? [],
                reportErrors: true);
            return;
        }

        var signaturesWithCorrectTypeArgumentArity = new List<Signature>(signatures.Length);
        foreach (Signature signature in signatures)
        {
            if (HasCorrectTypeArgumentArity(signature, typeArguments))
            {
                signaturesWithCorrectTypeArgumentArity.Add(signature);
            }
        }

        if (signaturesWithCorrectTypeArgumentArity.Count == 0)
        {
            _ = AddDiagnostic(GetTypeArgumentArityError(
                node,
                signatures,
                typeArguments ?? []));
            return;
        }

        _ = AddDiagnostic(GetArgumentArityError(
            node,
            signaturesWithCorrectTypeArgumentArity.ToArray(),
            args));
    }

    private void AddImplementationSuccessElaboration(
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
        foreach (Node declaration in declarations)
        {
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
        if (ChooseOverload(localState, AssignableRelation) is not null)
        {
            diagnostic.AddRelatedInfo(NewDiagnosticForNode(
                implementation,
                DiagnosticMessages.TheCallWouldHaveSucceededAgainstThisImplementationButImplementationSignaturesOfOverloadsAreNotExternallyVisible));
        }
    }

    private Diagnostic GetArgumentArityError(Node node, Signature[] signatures, Node[] args)
    {
        int spreadIndex = GetSpreadArgumentIndex(args);
        if (spreadIndex >= 0)
        {
            return NewDiagnosticForNode(
                args[spreadIndex],
                DiagnosticMessages.ASpreadArgumentMustEitherHaveATupleTypeOrBePassedToARestParameter);
        }

        int minCount = int.MaxValue;
        int maxCount = int.MinValue;
        int maxBelow = int.MinValue;
        int minAbove = int.MaxValue;
        Signature? closestSignature = null;
        foreach (Signature signature in signatures)
        {
            int minParameter = GetMinArgumentCount(signature);
            int maxParameter = GetParameterCount(signature);
            if (minParameter < minCount)
            {
                minCount = minParameter;
                closestSignature = signature;
            }

            maxCount = Math.Max(maxCount, maxParameter);
            if (minParameter < args.Length && minParameter > maxBelow)
            {
                maxBelow = minParameter;
            }

            if (args.Length < maxParameter && maxParameter < minAbove)
            {
                minAbove = maxParameter;
            }
        }

        bool hasRestParameter = SomeSignature(signatures, HasEffectiveRestParameter);
        string parameterRange = hasRestParameter
            ? minCount.ToString(CultureInfo.InvariantCulture)
            : minCount < maxCount
                ? minCount.ToString(CultureInfo.InvariantCulture) + "-" +
                  maxCount.ToString(CultureInfo.InvariantCulture)
                : minCount.ToString(CultureInfo.InvariantCulture);
        bool isVoidPromiseError = !hasRestParameter &&
            parameterRange == "1" &&
            args.Length == 0 &&
            IsPromiseResolveArityErrorForInvocation(node);
        Node errorNode = GetErrorNodeForCallNode(node);
        if (isVoidPromiseError && AstTools.IsInJSFile(node))
        {
            return NewDiagnosticForNode(
                errorNode,
                DiagnosticMessages.Expected1ArgumentButGot0NewPromiseNeedsAJSDocHintToProduceAResolveThatCanBeCalledWithoutArguments);
        }

        Message message = hasRestParameter
            ? DiagnosticMessages.ExpectedAtLeast0ArgumentsButGot1
            : isVoidPromiseError
                ? DiagnosticMessages.Expected0ArgumentsButGot1DidYouForgetToIncludeVoidInYourTypeArgumentToPromise
                : DiagnosticMessages.Expected0ArgumentsButGot1;

        if (minCount < args.Length && args.Length < maxCount)
        {
            return NewDiagnosticForNode(
                errorNode,
                DiagnosticMessages.NoOverloadExpects0ArgumentsButOverloadsDoExistThatExpectEither1Or2Arguments,
                args.Length,
                maxBelow,
                minAbove);
        }

        if (args.Length < minCount)
        {
            Diagnostic diagnostic = NewDiagnosticForNode(
                errorNode,
                message,
                parameterRange,
                args.Length);
            Node? parameter = null;
            if (closestSignature?.DeclarationValue is { } declaration)
            {
                Node[]? parameters = NodeAccessors.Parameters(declaration);
                int parameterIndex = args.Length + (closestSignature.ThisParameter() is not null ? 1 : 0);
                if (parameters is not null && parameterIndex >= 0 && parameterIndex < parameters.Length)
                {
                    parameter = parameters[parameterIndex];
                }
            }

            if (parameter is not null)
            {
                Node? name = NodeAccessors.Name(parameter);
                Diagnostic related;
                if (name is not null && AstTools.IsBindingPattern(name))
                {
                    related = NewDiagnosticForNode(
                        parameter,
                        DiagnosticMessages.AnArgumentMatchingThisBindingPatternWasNotProvided);
                }
                else if (IsRestParameter(parameter))
                {
                    related = NewDiagnosticForNode(
                        parameter,
                        DiagnosticMessages.ArgumentsForTheRestParameter0WereNotProvided,
                        name is not null ? NodeAccessors.Text(name) : string.Empty);
                }
                else
                {
                    related = NewDiagnosticForNode(
                        parameter,
                        DiagnosticMessages.AnArgumentFor0WasNotProvided,
                        name is not null ? NodeAccessors.Text(name) : string.Empty);
                }

                diagnostic.AddRelatedInfo(related);
            }

            return diagnostic;
        }

        if (maxCount >= args.Length)
        {
            return NewDiagnosticForNode(
                errorNode,
                message,
                parameterRange,
                args.Length);
        }

        SourceFile sourceFile = AstTools.GetSourceFileOfNode(node)
            ?? throw new InvalidOperationException("Call expression has no source file.");
        int pos = args[maxCount].Pos();
        int end = args[^1].End();
        if (end == pos)
        {
            end++;
        }

        pos = ScannerImpl.SkipTrivia(sourceFile.Text, pos);
        if (end < pos)
        {
            end = pos;
        }

        return AstTools.NewDiagnostic(
            sourceFile,
            new TypeScriptCS.Core.TextRange(pos, end),
            message,
            parameterRange,
            args.Length);
    }

    /// <summary>Ports upstream <c>getTypeArgumentArityError</c> for explicit type arguments.</summary>
    private Diagnostic GetTypeArgumentArityError(
        Node node,
        Signature[] signatures,
        Node[] typeArguments)
    {
        int argumentCount = typeArguments.Length;
        SourceFile sourceFile = AstTools.GetSourceFileOfNode(node)
            ?? throw new InvalidOperationException("Call expression has no source file.");
        NodeList typeArgumentList = NodeAccessors.TypeArgumentList(node)
            ?? throw new InvalidOperationException("Call expression has no type-argument list.");
        var location = new TypeScriptCS.Core.TextRange(
            ScannerImpl.SkipTrivia(sourceFile.Text, typeArgumentList.Loc.Pos),
            typeArgumentList.Loc.End);
        if (signatures.Length == 1)
        {
            Type[]? typeParameters = signatures[0].TypeParameters();
            int minCount = GetMinTypeArgumentCount(typeParameters);
            int maxCount = typeParameters?.Length ?? 0;
            string expected = minCount.ToString(CultureInfo.InvariantCulture);
            if (minCount < maxCount)
            {
                expected += "-" + maxCount.ToString(CultureInfo.InvariantCulture);
            }

            return AstTools.NewDiagnostic(
                sourceFile,
                location,
                DiagnosticMessages.Expected0TypeArgumentsButGot1,
                expected,
                argumentCount);
        }

        int belowArgumentCount = int.MinValue;
        int aboveArgumentCount = int.MaxValue;
        foreach (Signature signature in signatures)
        {
            Type[]? typeParameters = signature.TypeParameters();
            int minCount = GetMinTypeArgumentCount(typeParameters);
            int maxCount = typeParameters?.Length ?? 0;
            if (minCount > argumentCount)
            {
                aboveArgumentCount = Math.Min(aboveArgumentCount, minCount);
            }
            else if (maxCount < argumentCount)
            {
                belowArgumentCount = Math.Max(belowArgumentCount, maxCount);
            }
        }

        return belowArgumentCount != int.MinValue && aboveArgumentCount != int.MaxValue
            ? AstTools.NewDiagnostic(
                sourceFile,
                location,
                DiagnosticMessages.NoOverloadExpects0TypeArgumentsButOverloadsDoExistThatExpectEither1Or2TypeArguments,
                argumentCount,
                belowArgumentCount,
                aboveArgumentCount)
            : AstTools.NewDiagnostic(
                sourceFile,
                location,
                DiagnosticMessages.Expected0TypeArgumentsButGot1,
                belowArgumentCount == int.MinValue ? aboveArgumentCount : belowArgumentCount,
                argumentCount);
    }

    private bool IsPromiseResolveArityErrorForInvocation(Node node)
    {
        if (node is not CallExpression call ||
            call.Expression is not { Kind: Kind.Identifier } expression)
        {
            return false;
        }

        Symbol? symbol = GetResolvedSymbolOrNil(expression);
        Node? declaration = symbol?.ValueDeclaration();
        if (declaration is null ||
            !AstTools.IsParameterDeclaration(declaration) ||
            declaration.Parent is not { Kind: Kind.FunctionExpression or Kind.ArrowFunction } function ||
            function.Parent is not { Kind: Kind.NewExpression } newExpression ||
            NodeAccessors.Expression(newExpression) is not { Kind: Kind.Identifier })
        {
            return false;
        }

        // Global Promise constructor type lookup is not initialized in the
        // current checker context, so this otherwise-unreachable arity message
        // must not be approximated as an ordinary arity error.
        throw new NotSupportedException(
            "Promise.resolve JSDoc arity recovery requires global Promise constructor resolution outside Checker/Invocation.");
    }

    private static Node GetErrorNodeForCallNode(Node node)
    {
        if (node is CallExpression call)
        {
            Node errorNode = call.Expression
                ?? throw new InvalidOperationException("Call expression has no callee.");
            if (errorNode.Kind == Kind.PropertyAccessExpression)
            {
                return NodeAccessors.Name(errorNode) ?? errorNode;
            }

            return errorNode;
        }

        return node;
    }
}
