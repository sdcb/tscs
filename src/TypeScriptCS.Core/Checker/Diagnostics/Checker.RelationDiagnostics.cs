// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: internal/checker/relater.go (checkTypeAssignableTo,
// checkTypeAssignableToEx, checkTypeComparableTo, checkTypeRelatedTo,
// checkTypeRelatedToEx, createDiagnosticChainFromErrorChain, reportDiagnostic,
// checkTypeAssignableToAndOptionallyElaborate,
// checkTypeRelatedToAndOptionallyElaborate, elaborateError, isOrHasGenericConditional,
// reportErrorResults, reportRelationError, reportError, getChainMessage,
// chainArgsMatch, getPropertyNameArg, addToDottedName,
// isConversionOrInterfaceImplementationMessage,
// tryElaborateErrorsForPrimitivesAndObjects, ErrorChain).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: ports diagnostic reporting and error-chain composition
// over the existing primitive-capable relation engine. Resolved anonymous objects
// with empty or basic property member sets can report against primitive targets;
// nested relation elaboration that requires
// Relater-owned error state is currently reported at the outer relation boundary, and
// unsupported structured, object-literal, signature, generic, and JSX branches fail
// explicitly.

using System;
using System.Collections.Generic;
using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.Diagnostics;
using AstTools = TypeScriptCS.Ast.Ast;
using Diagnostic = TypeScriptCS.Ast.Diagnostic;

namespace TypeScriptCS.Checker;

/// <summary>One message in an upstream compatibility-pyramid error chain.</summary>
internal sealed class ErrorChain
{
    internal ErrorChain? Next;
    internal Message Message = null!;
    internal object?[] Args = [];

    internal ErrorChain(ErrorChain? next, Message message, object?[] args)
    {
        Next = next;
        Message = message;
        Args = args;
    }
}

internal partial class Checker
{
    /// <summary>Checks assignability and reports diagnostics when an error node is supplied.</summary>
    internal bool CheckTypeAssignableTo(Type source, Type target, Node? errorNode, Message? headMessage) =>
        CheckTypeRelatedToEx(source, target, AssignableRelation, errorNode, headMessage, null);

    /// <summary>Checks assignability, capturing its single diagnostic instead of storing it.</summary>
    internal bool CheckTypeAssignableToEx(
        Type source,
        Type target,
        Node? errorNode,
        Message? headMessage,
        List<Diagnostic>? diagnosticOutput) =>
        CheckTypeRelatedToEx(source, target, AssignableRelation, errorNode, headMessage, diagnosticOutput);

    /// <summary>Checks comparability and reports diagnostics when an error node is supplied.</summary>
    internal bool CheckTypeComparableTo(Type source, Type target, Node? errorNode, Message? headMessage) =>
        CheckTypeRelatedToEx(source, target, ComparableRelation, errorNode, headMessage, null);

    /// <summary>Checks a relation and reports diagnostics when an error node is supplied.</summary>
    internal bool CheckTypeRelatedTo(Type source, Type target, Relation relation, Node? errorNode) =>
        CheckTypeRelatedToEx(source, target, relation, errorNode, null, null);

    /// <summary>
    /// Runs the existing relation pipeline and, on a reported failure, formats the upstream
    /// compatibility-pyramid diagnostic through the current diagnostic sidecar.
    /// </summary>
    internal bool CheckTypeRelatedToEx(
        Type source,
        Type target,
        Relation relation,
        Node? errorNode,
        Message? headMessage,
        List<Diagnostic>? diagnosticOutput)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(relation);

        Relater relater = GetRelater();
        relater.Relation = relation;
        relater.RelationCount = (16_000_000 - relation.Size()) / 8;
        Ternary result = relater.IsRelatedToEx(
            source,
            target,
            RecursionFlags.Both,
            reportErrors: false,
            IntersectionState.None);
        bool overflow = relater.Overflow;
        PutRelater(relater);

        if (overflow)
        {
            CacheHashKey key = GetRelationKey(
                source,
                target,
                IntersectionState.None,
                ReferenceEquals(relation, IdentityRelation),
                ignoreConstraints: false).Key;
            relation.Set(
                key,
                RelationComparisonResult.Failed | RelationComparisonResult.ComplexityOverflow);
            if (errorNode is null)
            {
                throw new NotSupportedException(
                    "Overflow diagnostic location requires currentNode from the checker core slice.");
            }

            ReportDiagnostic(
                NewDiagnosticForNode(
                    errorNode,
                    DiagnosticMessages.ExcessiveComplexityComparingTypes0And1,
                    TypeToString(source),
                    TypeToString(target)),
                diagnosticOutput);
        }
        else if (result == Ternary.False &&
                 errorNode is not null &&
                 !ReferenceEquals(relation, IdentityRelation))
        {
            Type normalizedSource = GetNormalizedType(source, writing: false);
            Type normalizedTarget = GetNormalizedType(target, writing: true);
            // IsRelatedToEx replaces a nullable union with its sole non-nullable
            // candidate before the final reportErrorResults call. The relation
            // itself still runs through Checker.Relations; mirror that local
            // diagnostic target here because Relater does not expose it.
            if ((normalizedSource.Flags() & TypeFlags.DefinitelyNonNullable) != 0 &&
                (normalizedTarget.Flags() & TypeFlags.Union) != 0)
            {
                Type[] targetTypes = normalizedTarget.Types() ?? [];
                Type? candidate = null;
                if (targetTypes.Length == 2 &&
                    (targetTypes[0].Flags() & TypeFlags.Nullable) != 0)
                {
                    candidate = targetTypes[1];
                }
                else if (targetTypes.Length == 3 &&
                         (targetTypes[0].Flags() & TypeFlags.Nullable) != 0 &&
                         (targetTypes[1].Flags() & TypeFlags.Nullable) != 0)
                {
                    candidate = targetTypes[2];
                }

                if (candidate is not null && (candidate.Flags() & TypeFlags.Nullable) == 0)
                {
                    normalizedTarget = GetNormalizedType(candidate, writing: true);
                }
            }

            var reporter = new RelationDiagnosticReporter(this, relation, errorNode);
            reporter.ReportErrorResults(
                source,
                target,
                normalizedSource,
                normalizedTarget,
                headMessage);
            Diagnostic? diagnostic = CreateDiagnosticChainFromErrorChain(
                reporter.ErrorChain,
                reporter.ErrorNode,
                reporter.RelatedInfo?.ToArray());
            ReportDiagnostic(diagnostic, diagnosticOutput);
        }

        return result != Ternary.False;
    }

    /// <summary>Builds the diagnostic chain rooted at the supplied node, eliding pyramid-only entries.</summary>
    internal static Diagnostic? CreateDiagnosticChainFromErrorChain(
        ErrorChain? chain,
        Node? errorNode,
        Diagnostic[]? relatedInfo)
    {
        while (chain is not null && chain.Message.ElidedInCompatibilityPyramid)
        {
            chain = chain.Next;
        }

        if (chain is null)
        {
            return null;
        }

        Diagnostic? next = CreateDiagnosticChainFromErrorChain(chain.Next, errorNode, relatedInfo);
        if (next is null)
        {
            return NewDiagnosticForNode(errorNode, chain.Message, chain.Args).SetRelatedInfo(relatedInfo);
        }

        return AstTools.NewDiagnosticChain(next, chain.Message, chain.Args);
    }

    /// <summary>Appends a diagnostic to an explicit output list or adds it to the checker collection.</summary>
    internal void ReportDiagnostic(Diagnostic? diagnostic, List<Diagnostic>? diagnosticOutput)
    {
        if (diagnostic is null)
        {
            return;
        }

        if (diagnosticOutput is not null)
        {
            diagnosticOutput.Add(diagnostic);
        }
        else
        {
            AddDiagnostic(diagnostic);
        }
    }

    /// <summary>Checks assignability after attempting the existing optional elaboration path.</summary>
    internal bool CheckTypeAssignableToAndOptionallyElaborate(
        Type source,
        Type target,
        Node? errorNode,
        Node? expr,
        Message? headMessage,
        List<Diagnostic>? diagnosticOutput) =>
        CheckTypeRelatedToAndOptionallyElaborate(
            source,
            target,
            AssignableRelation,
            errorNode,
            expr,
            headMessage,
            diagnosticOutput);

    /// <summary>Ports the ordered relation fast path, optional elaboration, and error fallback.</summary>
    internal bool CheckTypeRelatedToAndOptionallyElaborate(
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
            !ElaborateError(expr, source, target, relation, headMessage, diagnosticOutput))
        {
            return CheckTypeRelatedToEx(
                source,
                target,
                relation,
                errorNode,
                headMessage,
                diagnosticOutput);
        }

        return false;
    }

    /// <summary>Ports the supported expression elaboration branches; structured elaborators remain explicit gaps.</summary>
    internal bool ElaborateError(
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

        if ((source.Flags() & (TypeFlags.Object | TypeFlags.Instantiable)) != 0)
        {
            throw RelationDiagnosticReporter.UnsupportedRelationDiagnostic(
                "did-you-mean-to-call/construct signature elaboration");
        }

        switch (node.Kind)
        {
            case Kind.AsExpression:
                if (!IsConstAssertion(node))
                {
                    return false;
                }

                return ElaborateError(
                    NodeAccessors.Expression(node),
                    source,
                    target,
                    relation,
                    headMessage,
                    diagnosticOutput);

            case Kind.JsxExpression:
            case Kind.ParenthesizedExpression:
                return ElaborateError(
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
                    return ElaborateError(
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
                if ((target.Flags() & (TypeFlags.Primitive | TypeFlags.Never)) != 0)
                {
                    return false;
                }

                throw RelationDiagnosticReporter.UnsupportedRelationDiagnostic("object literal elaboration");

            case Kind.ArrayLiteralExpression:
                throw RelationDiagnosticReporter.UnsupportedRelationDiagnostic("array literal elaboration");

            case Kind.ArrowFunction:
                throw RelationDiagnosticReporter.UnsupportedRelationDiagnostic("arrow function elaboration");

            case Kind.JsxAttributes:
                throw RelationDiagnosticReporter.UnsupportedRelationDiagnostic("JSX attribute elaboration");

            default:
                return false;
        }
    }

    /// <summary>Returns whether a type itself is, or contains, a generic conditional type.</summary>
    internal bool IsOrHasGenericConditional(Type type)
    {
        if ((type.Flags() & TypeFlags.Conditional) != 0)
        {
            return true;
        }

        if ((type.Flags() & TypeFlags.Intersection) != 0)
        {
            Type[] types = type.Types() ?? [];
            for (int index = 0; index < types.Length; index++)
            {
                if (IsOrHasGenericConditional(types[index]))
                {
                    return true;
                }
            }
        }

        return false;
    }

}

/// <summary>
/// Diagnostic sidecar for one relation traversal. It ports the reporting half of
/// upstream Relater without duplicating any assignability decision logic.
/// </summary>
internal sealed class RelationDiagnosticReporter
{
    internal readonly Checker Checker;
    internal readonly Relation Relation;
    internal Node? ErrorNode;
    internal ErrorChain? ErrorChain;
    internal List<Diagnostic>? RelatedInfo;

    internal RelationDiagnosticReporter(Checker checker, Relation relation, Node? errorNode)
    {
        Checker = checker;
        Relation = relation;
        ErrorNode = errorNode;
    }

    /// <summary>Ports the supported portion of Relater.reportErrorResults.</summary>
    internal void ReportErrorResults(
        Type originalSource,
        Type originalTarget,
        Type source,
        Type target,
        Message? headMessage)
    {
        bool basicObjectToPrimitiveCandidate =
            (originalSource.Flags() & TypeFlags.Object) != 0 &&
            Checker.IsAnonymousObjectTypeForDisplay(originalSource) &&
            (source.Flags() & TypeFlags.Object) != 0 &&
            Checker.IsAnonymousObjectTypeForDisplay(source) &&
            (target.Flags() & TypeFlags.Primitive) != 0 &&
            (originalTarget.Flags() & (TypeFlags.Object | TypeFlags.Instantiable)) == 0;
        bool basicObjectToPrimitive = false;
        if (basicObjectToPrimitiveCandidate)
        {
            if (!Checker.TryResolveSupportedAnonymousObjectForDisplay(
                    originalSource,
                    out _,
                    out string? unsupportedBranch) ||
                !Checker.TryResolveSupportedAnonymousObjectForDisplay(
                    source,
                    out _,
                    out unsupportedBranch))
            {
                throw UnsupportedRelationDiagnostic(
                    unsupportedBranch ?? "structured object, generic, or JSX relation diagnostics");
            }

            basicObjectToPrimitive = true;
        }

        if (!basicObjectToPrimitive &&
            ((originalSource.Flags() & (TypeFlags.Object | TypeFlags.Instantiable)) != 0 ||
             (originalTarget.Flags() & (TypeFlags.Object | TypeFlags.Instantiable)) != 0))
        {
            throw UnsupportedRelationDiagnostic(
                "structured object, generic, or JSX relation diagnostics");
        }

        if ((originalTarget.Flags() & TypeFlags.Intersection) != 0 &&
            (originalTarget.ObjectFlags() & ObjectFlags.IsNeverIntersection) != 0)
        {
            throw UnsupportedRelationDiagnostic("reduced-never intersection diagnostics");
        }

        if (originalSource.Alias() is not null)
        {
            source = originalSource;
        }

        if (originalTarget.Alias() is not null)
        {
            target = originalTarget;
        }

        if ((source.Flags() & TypeFlags.Object) != 0 &&
            (target.Flags() & TypeFlags.Primitive) != 0)
        {
            TryElaborateErrorsForPrimitivesAndObjects(source, target);
        }

        ReportRelationError(headMessage, source, target);

        if ((source.Flags() & TypeFlags.TypeParameter) != 0)
        {
            throw UnsupportedRelationDiagnostic("type parameter constraint related information");
        }
    }

    /// <summary>Ports upstream primitive and global wrapper-object diagnostic elaboration.</summary>
    private void TryElaborateErrorsForPrimitivesAndObjects(Type source, Type target)
    {
        if ((ReferenceEquals(source, Checker.GlobalStringType) &&
             ReferenceEquals(target, Checker.StringType)) ||
            (ReferenceEquals(source, Checker.GlobalNumberType) &&
             ReferenceEquals(target, Checker.NumberType)) ||
            (ReferenceEquals(source, Checker.GlobalBooleanType) &&
             ReferenceEquals(target, Checker.BooleanType)) ||
            (ReferenceEquals(source, Checker.GlobalESSymbolType) &&
             ReferenceEquals(target, Checker.ESSymbolType)))
        {
            ReportError(
                DiagnosticMessages.X0IsAPrimitiveBut1IsAWrapperObjectPreferUsing0WhenPossible,
                Checker.TypeToString(target),
                Checker.TypeToString(source));
        }
    }

    /// <summary>Selects and pushes the compatibility-pyramid relation message.</summary>
    internal void ReportRelationError(Message? message, Type source, Type target)
    {
        (string sourceType, string targetType) = Checker.GetTypeNamesForErrorDisplay(source, target);
        Type generalizedSource = source;
        string generalizedSourceType = sourceType;

        if ((target.Flags() & TypeFlags.Never) == 0 &&
            Checker.IsLiteralType(source) &&
            !Checker.TypeCouldHaveTopLevelSingletonTypes(target))
        {
            generalizedSource = Checker.GetBaseTypeOfLiteralTypeForDiagnostic(source);
            generalizedSourceType = Checker.GetTypeNameForErrorDisplay(generalizedSource);
        }

        if ((target.Flags() & TypeFlags.IndexedAccess) != 0 &&
            (source.Flags() & TypeFlags.IndexedAccess) == 0)
        {
            throw UnsupportedRelationDiagnostic("indexed-access target display flags");
        }

        if ((target.Flags() & TypeFlags.TypeParameter) != 0)
        {
            throw UnsupportedRelationDiagnostic("type parameter target relation message");
        }

        if (message is null)
        {
            if (ReferenceEquals(Relation, Checker.ComparableRelation))
            {
                message = DiagnosticMessages.Type0IsNotComparableToType1;
            }
            else if (string.Equals(sourceType, targetType, StringComparison.Ordinal))
            {
                message = DiagnosticMessages.Type0IsNotAssignableToType1TwoDifferentTypesWithThisNameExistButTheyAreUnrelated;
            }
            else if (Checker.ExactOptionalPropertyTypes &&
                     GetExactOptionalUnassignablePropertyCount(source, target) != 0)
            {
                message = DiagnosticMessages.Type0IsNotAssignableToType1WithExactOptionalPropertyTypesColonTrueConsiderAddingUndefinedToTheTypesOfTheTargetSProperties;
            }
            else
            {
                if ((source.Flags() & TypeFlags.StringLiteral) != 0 &&
                    (target.Flags() & TypeFlags.Union) != 0)
                {
                    Type? suggestedType = Checker.GetSuggestedTypeForNonexistentStringLiteralType(source, target);
                    if (suggestedType is not null)
                    {
                        ReportError(
                            DiagnosticMessages.Type0IsNotAssignableToType1DidYouMean2,
                            generalizedSourceType,
                            targetType,
                            Checker.TypeToString(suggestedType));
                        return;
                    }
                }

                message = DiagnosticMessages.Type0IsNotAssignableToType1;
            }
        }
        else if (ReferenceEquals(message, DiagnosticMessages.ArgumentOfType0IsNotAssignableToParameterOfType1) &&
                 Checker.ExactOptionalPropertyTypes &&
                 GetExactOptionalUnassignablePropertyCount(source, target) > 0)
        {
            message = DiagnosticMessages.ArgumentOfType0IsNotAssignableToParameterOfType1WithExactOptionalPropertyTypesColonTrueConsiderAddingUndefinedToTheTypesOfTheTargetSProperties;
        }

        Message? chainMessage = GetChainMessage(0);
        if (ReferenceEquals(chainMessage, DiagnosticMessages.ObjectLiteralMayOnlySpecifyKnownPropertiesAnd0DoesNotExistInType1) ||
            ReferenceEquals(chainMessage, DiagnosticMessages.ObjectLiteralMayOnlySpecifyKnownPropertiesBut0DoesNotExistInType1DidYouMeanToWrite2))
        {
            return;
        }

        if (ReferenceEquals(chainMessage, DiagnosticMessages.ExcessiveComplexityComparingTypes0And1) ||
            ReferenceEquals(chainMessage, DiagnosticMessages.TheType0IsReadonlyAndCannotBeAssignedToTheMutableType1))
        {
            if (ChainArgsMatch(generalizedSourceType, targetType))
            {
                return;
            }
        }

        if (ReferenceEquals(chainMessage, DiagnosticMessages.Property0IsMissingInType1ButRequiredInType2) &&
            !IsConversionOrInterfaceImplementationMessage(message) &&
            ChainArgsMatch(null, generalizedSourceType, targetType))
        {
            return;
        }

        if ((ReferenceEquals(chainMessage, DiagnosticMessages.Type0IsMissingTheFollowingPropertiesFromType1Colon2And3More) ||
             ReferenceEquals(chainMessage, DiagnosticMessages.Type0IsMissingTheFollowingPropertiesFromType1Colon2)) &&
            !IsConversionOrInterfaceImplementationMessage(message) &&
            ChainArgsMatch(generalizedSourceType, targetType))
        {
            return;
        }

        ReportError(message, generalizedSourceType, targetType);
    }

    /// <summary>Pushes one message and applies upstream property/signature chain fusion.</summary>
    internal void ReportError(Message message, params object?[] args)
    {
        ArgumentNullException.ThrowIfNull(message);
        if (ReferenceEquals(message, DiagnosticMessages.TypesOfProperty0AreIncompatible))
        {
            Message? next = GetChainMessage(0);
            if (ReferenceEquals(next, DiagnosticMessages.ObjectLiteralMayOnlySpecifyKnownPropertiesAnd0DoesNotExistInType1) ||
                ReferenceEquals(next, DiagnosticMessages.ObjectLiteralMayOnlySpecifyKnownPropertiesBut0DoesNotExistInType1DidYouMeanToWrite2))
            {
                return;
            }

            string property = getPropertyNameArg(args[0]);
            string fusedName = string.Empty;
            Message? following = GetChainMessage(1);
            if (ReferenceEquals(following, DiagnosticMessages.CallSignaturesWithNoArgumentsHaveIncompatibleReturnTypes0And1))
            {
                fusedName = property + "()";
            }
            else if (ReferenceEquals(following, DiagnosticMessages.ConstructSignaturesWithNoArgumentsHaveIncompatibleReturnTypes0And1))
            {
                fusedName = "new " + property + "()";
            }
            else if (ReferenceEquals(following, DiagnosticMessages.CallSignatureReturnTypes0And1AreIncompatible))
            {
                fusedName = property + "(...)";
            }
            else if (ReferenceEquals(following, DiagnosticMessages.ConstructSignatureReturnTypes0And1AreIncompatible))
            {
                fusedName = "new " + property + "(...)";
            }

            if (fusedName.Length != 0)
            {
                message = DiagnosticMessages.TheTypesReturnedBy0AreIncompatibleBetweenTheseTypes;
                args[0] = fusedName;
                ErrorChain = ErrorChain!.Next!.Next;
            }

            following = GetChainMessage(1);
            if (ReferenceEquals(following, DiagnosticMessages.TypesOfProperty0AreIncompatible) ||
                ReferenceEquals(following, DiagnosticMessages.TheTypesOf0AreIncompatibleBetweenTheseTypes) ||
                ReferenceEquals(following, DiagnosticMessages.TheTypesReturnedBy0AreIncompatibleBetweenTheseTypes))
            {
                string head = getPropertyNameArg(args[0]);
                string tail = getPropertyNameArg(ErrorChain!.Next!.Args[0]);
                string combined = addToDottedName(head, tail);
                ErrorChain = ErrorChain.Next.Next;
                if (ReferenceEquals(message, DiagnosticMessages.TypesOfProperty0AreIncompatible))
                {
                    message = DiagnosticMessages.TheTypesOf0AreIncompatibleBetweenTheseTypes;
                }

                ReportError(message, combined);
                return;
            }
        }

        ErrorChain = new ErrorChain(ErrorChain, message, args);
    }

    /// <summary>Returns the indexed compatibility-pyramid message, or null past the end.</summary>
    internal Message? GetChainMessage(int index)
    {
        ErrorChain? entry = ErrorChain;
        while (true)
        {
            if (entry is null)
            {
                return null;
            }

            if (index == 0)
            {
                return entry.Message;
            }

            entry = entry.Next;
            index--;
        }
    }

    /// <summary>Compares chain arguments with null acting as a wildcard.</summary>
    internal bool ChainArgsMatch(params object?[] args)
    {
        ErrorChain chain = ErrorChain
            ?? throw new InvalidOperationException("Cannot match arguments without an error chain.");
        for (int index = 0; index < args.Length; index++)
        {
            object? expected = args[index];
            if (expected is not null && !Equals(expected, chain.Args[index]))
            {
                return false;
            }
        }

        return true;
    }

    private int GetExactOptionalUnassignablePropertyCount(Type source, Type target)
    {
        // Go filters target properties by whether the source has a property type;
        // a basic anonymous object therefore has no exact-optional mismatches here.
        if (Checker.TryResolveSupportedAnonymousObjectForDisplay(
                source,
                out _,
                out _) &&
            (target.Flags() & TypeFlags.Primitive) != 0)
        {
            return 0;
        }

        if ((source.Flags() & (TypeFlags.Object | TypeFlags.Instantiable)) != 0 ||
            (target.Flags() & (TypeFlags.Object | TypeFlags.Instantiable)) != 0)
        {
            throw UnsupportedRelationDiagnostic(
                "exactOptionalPropertyTypes property comparison");
        }

        return 0;
    }

    private static string getPropertyNameArg(object? arg)
    {
        string value = arg as string
            ?? throw new InvalidCastException("Property name chain argument is not a string.");
        return value.Length != 0 && value[0] is '"' or '\'' or '`'
            ? "[" + value + "]"
            : value;
    }

    private static string addToDottedName(string head, string tail)
    {
        if (tail.StartsWith("new ", StringComparison.Ordinal))
        {
            head = "(" + head + ")";
        }

        int position = 0;
        while (true)
        {
            if (tail.AsSpan(position).StartsWith("(", StringComparison.Ordinal))
            {
                position++;
            }
            else if (tail.AsSpan(position).StartsWith("new ", StringComparison.Ordinal))
            {
                position += 4;
            }
            else
            {
                break;
            }
        }

        string prefix = tail[..position];
        string suffix = tail[position..];
        return suffix.StartsWith("[", StringComparison.Ordinal)
            ? prefix + head + suffix
            : prefix + head + "." + suffix;
    }

    private static bool IsConversionOrInterfaceImplementationMessage(Message? message) =>
        ReferenceEquals(message, DiagnosticMessages.Class0IncorrectlyImplementsInterface1) ||
        ReferenceEquals(message, DiagnosticMessages.Class0IncorrectlyImplementsClass1DidYouMeanToExtend1AndInheritItsMembersAsASubclass) ||
        ReferenceEquals(message, DiagnosticMessages.ConversionOfType0ToType1MayBeAMistakeBecauseNeitherTypeSufficientlyOverlapsWithTheOtherIfThisWasIntentionalConvertTheExpressionToUnknownFirst) ||
        ReferenceEquals(message, DiagnosticMessages.ItsInstanceType0IsNotAValidJSXElement) ||
        ReferenceEquals(message, DiagnosticMessages.ItsReturnType0IsNotAValidJSXElement) ||
        ReferenceEquals(message, DiagnosticMessages.ItsElementType0IsNotAValidJSXElement);

    internal static NotSupportedException UnsupportedRelationDiagnostic(string branch) =>
        new($"Checker relation diagnostic branch '{branch}' is outside the primitive, literal, union, intersection, and basic anonymous object slice.");
}
