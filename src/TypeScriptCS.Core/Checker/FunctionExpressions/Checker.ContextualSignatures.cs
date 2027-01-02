// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/checker.go
// (getContextualSignature, getContextualCallSignature, getIntersectedSignatures,
// assignContextualParameterTypes, assignNonContextualParameterTypes,
// assignParameterType, getContextualReturnType, getContextualTypeForReturnExpression,
// and getWidenedLiteralLikeTypeForContextualReturnTypeIfNeeded),
// .reference/TypeScript/tsc/internal/checker/relater.go (compareSignaturesIdentical,
// compareTypeParametersIdentical), and
// .reference/TypeScript/tsc/internal/checker/checker.go (getReturnTypeOfSignature).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: ports contextual signature selection, union
// signatures, generic type-parameter contextual comparison, contextual
// parameter assignment, return-expression contexts, and body-return resolution
// for function expressions and arrow functions. It reuses Functions.GetFunctionFlags,
// Signatures position/rest helpers, ObjectLiterals contextual-type mapping, and
// ReturnTypes base resolution. The full generic inference stack and unsupported
// async/generator paths fail explicitly.

using System;
using System.Collections.Generic;
using TypeScriptCS.Ast;
using TypeScriptCS.Diagnostics;
using AstTools = TypeScriptCS.Ast.Ast;
using BinderTools = TypeScriptCS.Binder.Binder;

namespace TypeScriptCS.Checker;

internal partial class Checker
{
    /// <summary>
    /// Ports upstream <c>getContextualSignature</c>. A non-union contextual type
    /// supplies its single applicable call signature; a union supplies a composite
    /// signature only when all call signatures match ignoring this and return types.
    /// </summary>
    internal Signature? GetContextualSignature(Node node)
    {
        Type? type = GetFunctionExpressionApparentTypeOfContextualType(node, ContextFlags.Signature);
        if (type is null)
        {
            return null;
        }

        if ((type.Flags() & TypeFlags.Union) == 0)
        {
            return GetContextualCallSignature(type, node);
        }

        List<Signature>? signatureList = null;
        Type[]? types = type.Types();
        if (types is not null)
        {
            for (int index = 0; index < types.Length; index++)
            {
                Signature? signature = GetContextualCallSignature(types[index], node);
                if (signature is null)
                {
                    continue;
                }

                if (signatureList is { Count: > 0 } &&
                    CompareSignaturesIdentical(
                        signatureList[0],
                        signature,
                        partialMatch: false,
                        ignoreThisTypes: true,
                        ignoreReturnTypes: true,
                        CompareTypesIdentical) == Ternary.False)
                {
                    return null;
                }

                (signatureList ??= []).Add(signature);
            }
        }

        return signatureList?.Count switch
        {
            null or 0 => null,
            1 => signatureList[0],
            _ => CreateUnionSignature(signatureList[0], signatureList.ToArray()),
        };
    }

    /// <summary>Returns the contextual signature only for arrows and function expressions.</summary>
    internal Signature? GetContextualSignatureForFunctionLikeDeclaration(Node node)
    {
        if (node.Kind is Kind.FunctionExpression or Kind.ArrowFunction)
        {
            return GetContextualSignature(node);
        }

        if (AstTools.IsObjectLiteralMethod(node))
        {
            throw UnsupportedFunctionExpressionFeature("object-literal method contextual signature");
        }

        return null;
    }

    /// <summary>Selects one arity-compatible call signature, or an intersection when implicit any is enabled.</summary>
    internal Signature? GetContextualCallSignature(Type type, Node node)
    {
        Signature[]? signatures = GetSignaturesOfType(type, SignatureKind.Call);
        if (signatures is null || signatures.Length == 0)
        {
            return null;
        }

        List<Signature>? applicable = null;
        for (int index = 0; index < signatures.Length; index++)
        {
            if (!IsAritySmaller(signatures[index], node))
            {
                (applicable ??= []).Add(signatures[index]);
            }
        }

        if (applicable is { Count: 1 })
        {
            return applicable[0];
        }

        return GetIntersectedSignatures(applicable?.ToArray() ?? []);
    }

    private Signature? GetIntersectedSignatures(Signature[] signatures)
    {
        if (!NoImplicitAny)
        {
            return null;
        }

        Signature? combined = null;
        for (int index = 0; index < signatures.Length; index++)
        {
            Signature signature = signatures[index];
            if (combined is null || ReferenceEquals(combined, signature))
            {
                combined = signature;
            }
            else if (CompareTypeParametersIdenticalForFunctionExpressions(
                         combined.TypeParameters(),
                         signature.TypeParameters()))
            {
                throw UnsupportedFunctionExpressionFeature("combining intersected contextual signatures");
            }
            else
            {
                return null;
            }
        }

        return combined;
    }

    private bool CompareTypeParametersIdenticalForFunctionExpressions(
        Type[]? sourceParameters,
        Type[]? targetParameters)
    {
        int sourceLength = sourceParameters?.Length ?? 0;
        if (sourceLength != (targetParameters?.Length ?? 0))
        {
            return false;
        }

        if (sourceLength == 0)
        {
            return true;
        }

        TypeMapper mapper = NewTypeMapper(targetParameters, sourceParameters);
        for (int index = 0; index < sourceLength; index++)
        {
            Type source = sourceParameters![index];
            Type target = targetParameters![index];
            if (ReferenceEquals(source, target))
            {
                continue;
            }

            Type sourceConstraint = GetFunctionExpressionConstraintOrUnknown(source);
            Type targetConstraint = InstantiateType(
                GetFunctionExpressionConstraintOrUnknown(target),
                mapper) ?? throw new InvalidOperationException("Type-parameter constraint instantiation returned null.");
            if (!ReferenceEquals(sourceConstraint, targetConstraint) &&
                !IsTypeIdenticalTo(sourceConstraint, targetConstraint))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Ports the signature identity comparison used by union contextual signatures.
    /// The function-expression path compares non-generic signatures and ignores this
    /// and return types; generic or return-inclusive comparisons fail explicitly.
    /// </summary>
    private Ternary CompareSignaturesIdentical(
        Signature source,
        Signature target,
        bool partialMatch,
        bool ignoreThisTypes,
        bool ignoreReturnTypes,
        Func<Type, Type, Ternary> compareTypes)
    {
        if (ReferenceEquals(source, target))
        {
            return Ternary.True;
        }

        if (!IsMatchingSignature(source, target, partialMatch))
        {
            return Ternary.False;
        }

        int sourceTypeParameterCount = source.TypeParameters()?.Length ?? 0;
        int targetTypeParameterCount = target.TypeParameters()?.Length ?? 0;
        if (sourceTypeParameterCount != targetTypeParameterCount)
        {
            return Ternary.False;
        }

        if (targetTypeParameterCount != 0)
        {
            Type[] sourceTypeParameters = source.TypeParameters()!;
            Type[] targetTypeParameters = target.TypeParameters()!;
            TypeMapper mapper = NewTypeMapper(sourceTypeParameters, targetTypeParameters);
            for (int index = 0; index < targetTypeParameterCount; index++)
            {
                Type sourceTypeParameter = sourceTypeParameters[index];
                Type targetTypeParameter = targetTypeParameters[index];
                if (ReferenceEquals(sourceTypeParameter, targetTypeParameter))
                {
                    continue;
                }

                Type sourceConstraint = InstantiateType(
                    GetFunctionExpressionConstraintOrUnknown(sourceTypeParameter),
                    mapper) ?? throw new InvalidOperationException("Source constraint instantiation returned null.");
                Type targetConstraint = GetFunctionExpressionConstraintOrUnknown(targetTypeParameter);
                if (!ReferenceEquals(sourceConstraint, targetConstraint) &&
                    compareTypes(sourceConstraint, targetConstraint) == Ternary.False)
                {
                    return Ternary.False;
                }

                Type sourceDefault = InstantiateType(
                    GetFunctionExpressionDefaultOrUnknown(sourceTypeParameter),
                    mapper) ?? throw new InvalidOperationException("Source default instantiation returned null.");
                Type targetDefault = GetFunctionExpressionDefaultOrUnknown(targetTypeParameter);
                if (!ReferenceEquals(sourceDefault, targetDefault) &&
                    compareTypes(sourceDefault, targetDefault) == Ternary.False)
                {
                    return Ternary.False;
                }
            }

            source = InstantiateSignatureEx(source, mapper, eraseTypeParameters: true);
        }

        if (!ignoreThisTypes)
        {
            throw UnsupportedFunctionExpressionFeature("this-type contextual signature comparison");
        }

        Ternary result = Ternary.True;
        int targetParameterCount = GetParameterCount(target);
        for (int index = 0; index < targetParameterCount; index++)
        {
            Type sourceParameterType = GetTypeAtPosition(source, index);
            Type targetParameterType = GetTypeAtPosition(target, index);
            Ternary related = ReferenceEquals(targetParameterType, sourceParameterType)
                ? Ternary.True
                : compareTypes(targetParameterType, sourceParameterType);
            if (related == Ternary.False)
            {
                return Ternary.False;
            }

            result &= related;
        }

        if (!ignoreReturnTypes)
        {
            throw UnsupportedFunctionExpressionFeature("return-type-inclusive signature comparison");
        }

        return result;
    }

    /// <summary>
    /// Reuses ObjectLiterals' apparent contextual-type mapping and adds only the
    /// return-expression context that TemplatesAndContext does not dispatch yet.
    /// </summary>
    private Type? GetFunctionExpressionApparentTypeOfContextualType(
        Node node,
        ContextFlags contextFlags)
    {
        Type? apparentType = GetApparentTypeOfContextualType(node, contextFlags);
        if (apparentType is not null)
        {
            return apparentType;
        }

        Node current = node;
        while (current.Parent is ParenthesizedExpression parenthesized &&
               ReferenceEquals(parenthesized.Expression, current))
        {
            current = parenthesized;
        }

        if (current.Parent?.Kind is not (Kind.ArrowFunction or Kind.ReturnStatement))
        {
            return null;
        }

        Type? contextualReturnType = GetContextualTypeForReturnExpression(current, contextFlags);
        if (contextualReturnType is null)
        {
            return null;
        }

        PushContextualType(node, contextualReturnType, isCache: false);
        try
        {
            return GetApparentTypeOfContextualType(node, contextFlags);
        }
        finally
        {
            PopContextualType();
        }
    }

    /// <summary>Returns the contextual return type for return statements and arrow expression bodies.</summary>
    internal Type? GetContextualReturnType(Node functionDecl, ContextFlags contextFlags)
    {
        Type? returnType = GetReturnTypeFromAnnotation(functionDecl);
        if (returnType is not null)
        {
            return returnType;
        }

        Signature? signature = GetContextualSignatureForFunctionLikeDeclaration(functionDecl);
        if (signature is not null && !IsResolvingReturnTypeOfSignature(signature))
        {
            FunctionFlags functionFlags = GetFunctionFlags(functionDecl);
            if ((functionFlags & FunctionFlags.Generator) != 0)
            {
                throw UnsupportedFunctionExpressionFeature("generator contextual return type");
            }

            if ((functionFlags & FunctionFlags.Async) != 0)
            {
                throw UnsupportedFunctionExpressionFeature("async contextual return type");
            }

            return GetFunctionExpressionReturnTypeOfSignature(signature);
        }

        Node? iife = BinderTools.GetImmediatelyInvokedFunctionExpression(functionDecl);
        if (iife is not null)
        {
            if (iife.Parent is { Kind: Kind.CallExpression } call &&
                ReferenceEquals(NodeCasts.AsCallExpression(call).Expression, iife))
            {
                return null;
            }

            return GetContextualType(iife);
        }

        return null;
    }

    /// <summary>Ports upstream <c>getContextualTypeForReturnExpression</c> for arrows and function expressions.</summary>
    internal Type? GetContextualTypeForReturnExpression(Node node, ContextFlags contextFlags)
    {
        Node? function = GetContainingFunctionForFunctionExpressions(node);
        if (function is null)
        {
            return null;
        }

        Type? contextualReturnType = GetContextualReturnType(function, contextFlags);
        if (contextualReturnType is null)
        {
            return null;
        }

        FunctionFlags functionFlags = GetFunctionFlags(function);
        if ((functionFlags & FunctionFlags.Generator) != 0)
        {
            throw UnsupportedFunctionExpressionFeature("generator return-expression context");
        }

        if ((functionFlags & FunctionFlags.Async) != 0)
        {
            throw UnsupportedFunctionExpressionFeature("async return-expression context");
        }

        return contextualReturnType;
    }

    private static Node? GetContainingFunctionForFunctionExpressions(Node node)
    {
        for (Node? current = node.Parent; current is not null; current = current.Parent)
        {
            if (AstTools.IsFunctionLikeKind(current.Kind))
            {
                return current;
            }
        }

        return null;
    }

    /// <summary>
    /// Returns the parameter symbol's resolved type without the initializer/optionality wrapper
    /// applied by <c>getTypeOfParameter</c>; identifier returns consume this symbol-level type.
    /// </summary>
    private Type GetParameterSymbolTypeForFunctionExpressions(Symbol parameter)
    {
        ValueSymbolLinks links = ValueSymbolLinks.Get(parameter);
        Node? declaration = parameter.ValueDeclaration();
        Type type;
        if (links.ResolvedType is not null)
        {
            type = links.ResolvedType;
        }
        else if (declaration is not null && NodeAccessors.Type(declaration) is not null)
        {
            bool contextSensitiveParameter = declaration.Parent is { } parent &&
                parent.Kind is Kind.FunctionExpression or Kind.ArrowFunction &&
                IsContextSensitiveFunctionExpression(parent);
            type = GetWidenedTypeForVariableLikeDeclaration(
                declaration,
                reportErrors: !contextSensitiveParameter);
            if (!contextSensitiveParameter)
            {
                links.ResolvedType = type;
            }
        }
        else if (declaration is not null)
        {
            throw UnsupportedFunctionExpressionFeature("implicit any parameter type resolution");
        }
        else
        {
            type = GetTypeOfSymbol(parameter);
        }

        return type;
    }

    /// <summary>Ports upstream <c>assignContextualParameterTypes</c>.</summary>
    private void AssignContextualParameterTypes(Signature signature, Signature context)
    {
        if ((context.TypeParameters()?.Length ?? 0) != 0)
        {
            if ((signature.TypeParameters()?.Length ?? 0) != 0)
            {
                return;
            }

            signature.SetTypeParameters(this, context.TypeParameters());
        }

        if (context.ThisParameter() is { } contextThisParameter)
        {
            Symbol? parameter = signature.ThisParameter();
            Node? parameterDeclaration = parameter?.ValueDeclaration();
            if (parameter is null ||
                (parameterDeclaration is not null && NodeAccessors.Type(parameterDeclaration) is null))
            {
                if (parameter is null)
                {
                    signature.SetThisParameter(
                        this,
                        CreateSymbolWithType(contextThisParameter, null));
                }

                AssignParameterType(
                    signature.ThisParameter()!,
                    GetTypeOfSymbol(contextThisParameter));
            }
        }

        Symbol[]? parameters = signature.ParametersData;
        int length = (parameters?.Length ?? 0) - (SignatureHasRestParameter(signature) ? 1 : 0);
        for (int index = 0; index < length; index++)
        {
            Symbol parameter = parameters![index];
            Node declaration = parameter.ValueDeclaration()
                ?? throw new InvalidOperationException("Signature parameter has no value declaration.");
            if (NodeAccessors.Type(declaration) is not null)
            {
                continue;
            }

            Type? type = TryGetTypeAtPosition(context, index);
            if (type is not null && NodeAccessors.Initializer(declaration) is not null)
            {
                Type initializerType = CheckParameterInitializerForFunctionExpression(declaration);
                if (!IsTypeAssignableTo(initializerType, type))
                {
                    initializerType = WidenTypeInferredFromInitializer(declaration, initializerType);
                    if (IsTypeAssignableTo(type, initializerType))
                    {
                        type = initializerType;
                    }
                }
            }

            AssignParameterType(parameter, type);
        }

        if (SignatureHasRestParameter(signature))
        {
            Symbol parameter = parameters![^1];
            Node? declaration = parameter.ValueDeclaration();
            if ((declaration is not null && NodeAccessors.Type(declaration) is null) ||
                (declaration is null && (parameter.CheckFlags() & CheckFlags.DeferredType) != 0))
            {
                Type contextualParameterType = GetRestTypeAtPosition(context, length, isReadonly: false);
                AssignParameterType(parameter, contextualParameterType);
            }
        }
    }

    /// <summary>
    /// Checks an identifier parameter initializer through the existing Expression slice. The
    /// Declarations slice rejects every parameter before its binding-pattern padding branch;
    /// identifier parameters have no padding, so the supported core reaches the same cached type.
    /// </summary>
    private Type CheckParameterInitializerForFunctionExpression(Node declaration)
    {
        Node initializer = NodeAccessors.Initializer(declaration)
            ?? throw new InvalidOperationException("Parameter declaration has no initializer.");
        Type? type = GetQuickTypeOfExpression(initializer);
        return type ?? CheckReturnExpressionCachedEx(initializer, CheckMode.Normal);
    }

    /// <summary>Ports upstream <c>assignNonContextualParameterTypes</c>.</summary>
    private void AssignNonContextualParameterTypes(Signature signature)
    {
        if (signature.ThisParameter() is { } thisParameter)
        {
            AssignParameterType(thisParameter, null);
        }

        Symbol[]? parameters = signature.ParametersData;
        if (parameters is null)
        {
            return;
        }

        for (int index = 0; index < parameters.Length; index++)
        {
            AssignParameterType(parameters[index], null);
        }
    }

    /// <summary>Ports upstream <c>assignParameterType</c> for identifier parameters.</summary>
    private void AssignParameterType(Symbol parameter, Type? contextualType)
    {
        ValueSymbolLinks links = ValueSymbolLinks.Get(parameter);
        if (links.ResolvedType is not null)
        {
            return;
        }

        Node? declaration = parameter.ValueDeclaration();
        Type type = contextualType ??
            (declaration is not null
                ? GetWidenedTypeForVariableLikeDeclaration(declaration, reportErrors: true)
                : GetTypeOfSymbol(parameter));
        links.ResolvedType = AddOptionalityEx(
            type,
            isProperty: false,
            isOptional: declaration is not null &&
                NodeAccessors.Initializer(declaration) is null &&
                IsOptionalDeclaration(declaration));

        if (declaration is not null &&
            NodeAccessors.Name(declaration) is { } name &&
            !AstTools.IsIdentifier(name))
        {
            if (ReferenceEquals(links.ResolvedType, UnknownType))
            {
                throw UnsupportedFunctionExpressionFeature("binding-pattern fallback type");
            }

            throw UnsupportedFunctionExpressionFeature("recursive binding-element parameter types");
        }
    }

    /// <summary>
    /// Resolves a signature return type through Symbols.ReturnTypes, adding only the
    /// body-inference and union-contextual-signature bridges that the shared
    /// signature-return slice still rejects.
    /// </summary>
    internal Type GetFunctionExpressionReturnTypeOfSignature(Signature signature)
    {
        ArgumentNullException.ThrowIfNull(signature);
        if (signature.ResolvedReturnType is not null)
        {
            return signature.ResolvedReturnType;
        }

        CompositeSignature? composite = signature.GetComposite();
        if (composite is not null && !composite.IsUnionData)
        {
            return GetReturnTypeOfSignature(signature);
        }

        bool hasBodyInference = signature.Target() is null &&
            composite is null &&
            signature.Declaration() is { } declaration &&
            GetReturnTypeFromAnnotation(declaration) is null &&
            NodeAccessors.Body(declaration) is { } body &&
            !BinderTools.NodeIsMissing(body);
        if (!hasBodyInference && composite is null)
        {
            return GetReturnTypeOfSignature(signature);
        }

        if (!PushTypeResolution(signature, TypeSystemPropertyName.ResolvedReturnType))
        {
            return RequireInitializedType(ErrorType, nameof(ErrorType));
        }

        Type type;
        try
        {
            if (composite is not null)
            {
                Signature[] constituentSignatures = composite.SignaturesData ?? [];
                var returnTypes = new Type[constituentSignatures.Length];
                for (int index = 0; index < constituentSignatures.Length; index++)
                {
                    returnTypes[index] = GetReturnTypeOfSignature(constituentSignatures[index]);
                }

                type = returnTypes.Length == 1
                    ? returnTypes[0]
                    : GetSubtypeReducedPrimitiveUnion(returnTypes);
                if (signature.Mapper is not null)
                {
                    type = InstantiateType(type, signature.Mapper)
                        ?? throw new InvalidOperationException("Instantiated composite return type resolved to null.");
                }
            }
            else
            {
                Node bodyDeclaration = signature.Declaration()!;
                type = GetReturnTypeFromBody(bodyDeclaration, CheckMode.Normal);
            }

            if ((signature.FlagsValue & SignatureFlags.IsInnerCallChain) != 0)
            {
                if (StrictNullChecks)
                {
                    type = GetUnionType(
                    [
                        type,
                        RequireInitializedType(OptionalType, nameof(OptionalType)),
                    ]);
                }
            }
            else if ((signature.FlagsValue & SignatureFlags.IsOuterCallChain) != 0)
            {
                type = GetOptionalType(type, isProperty: false);
            }

            if (!PopTypeResolution())
            {
                if (signature.Declaration() is { } circularDeclaration)
                {
                    Node? typeNode = NodeAccessors.Type(circularDeclaration);
                    if (typeNode is not null)
                    {
                        Error(typeNode, DiagnosticMessages.ReturnTypeAnnotationCircularlyReferencesItself);
                    }
                    else if (NoImplicitAny)
                    {
                        Node? name = AstTools.GetNameOfDeclaration(circularDeclaration);
                        if (name is not null)
                        {
                            Error(
                                name,
                                DiagnosticMessages.X0ImplicitlyHasReturnTypeAnyBecauseItDoesNotHaveAReturnTypeAnnotationAndIsReferencedDirectlyOrIndirectlyInOneOfItsReturnExpressions,
                                BinderTools.DeclarationNameToString(name));
                        }
                        else
                        {
                            Error(
                                circularDeclaration,
                                DiagnosticMessages.FunctionImplicitlyHasReturnTypeAnyBecauseItDoesNotHaveAReturnTypeAnnotationAndIsReferencedDirectlyOrIndirectlyInOneOfItsReturnExpressions);
                        }
                    }
                }

                type = RequireInitializedType(AnyType, nameof(AnyType));
            }
        }
        catch
        {
            PopTypeResolutionAfterFailure(signature, TypeSystemPropertyName.ResolvedReturnType);
            throw;
        }

        signature.ResolvedReturnType ??= type;
        return signature.ResolvedReturnType;
    }

    /// <summary>Widens a unit return type only when the contextual return does not preserve its literal.</summary>
    private Type GetWidenedLiteralLikeTypeForContextualReturnTypeIfNeeded(
        Type type,
        Type? contextualSignatureReturnType,
        bool isAsync)
    {
        if (IsUnitType(type))
        {
            Type? contextualType;
            if (contextualSignatureReturnType is null)
            {
                contextualType = null;
            }
            else if (isAsync)
            {
                throw UnsupportedFunctionExpressionFeature("promised contextual return type");
            }
            else
            {
                contextualType = contextualSignatureReturnType;
            }

            type = GetWidenedLiteralLikeTypeForContextualType(type, contextualType);
        }

        return type;
    }
}
