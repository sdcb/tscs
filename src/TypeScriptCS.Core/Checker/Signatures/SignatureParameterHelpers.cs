// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/relater.go,
// .reference/TypeScript/tsc/internal/checker/checker.go, and
// .reference/TypeScript/tsc/internal/checker/utilities.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: ported signature parameter counts, minimum argument-count
// caching, effective rest checks, tuple parameter labels, matching/arity helpers, and
// composite signature search to C# for TypeScriptCS.

using System;
using System.Globalization;
using TypeScriptCS.Ast;
using AstTools = TypeScriptCS.Ast.Ast;

namespace TypeScriptCS.Checker;

internal partial class Checker
{
    /// <summary>Enumerates a signature list, descending into union composites exactly as upstream.</summary>
    internal static bool SomeSignature(Signature[]? signatures, Func<Signature, bool> predicate)
    {
        if (signatures is null)
        {
            return false;
        }

        for (int index = 0; index < signatures.Length; index++)
        {
            Signature signature = signatures[index];
            CompositeSignature? composite = signature.GetComposite();
            if ((composite is not null &&
                 composite.IsUnionData &&
                 SomeSignatureSignatures(composite.SignaturesData, predicate)) ||
                (composite is null && predicate(signature)))
            {
                return true;
            }
        }

        return false;
    }

    private static bool SomeSignatureSignatures(Signature[]? signatures, Func<Signature, bool> predicate)
    {
        if (signatures is null)
        {
            return false;
        }

        for (int index = 0; index < signatures.Length; index++)
        {
            if (predicate(signatures[index]))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Returns the parameter count, expanding a trailing tuple rest parameter by its fixed tuple length.
    /// Parameter types must already be present in <see cref="ValueSymbolLinks.ResolvedType"/>.
    /// </summary>
    internal int GetParameterCount(Signature signature)
    {
        Symbol[]? parameters = signature.ParametersData;
        int length = parameters?.Length ?? 0;
        if (SignatureHasRestParameter(signature))
        {
            Type restType = GetResolvedSignatureSymbolType(parameters![length - 1]);
            if (restType.IsTupleType())
            {
                TupleType target = restType.TargetTupleType()!;
                return length + target.FixedLength() -
                    (((target.CombinedFlags & ElementFlags.Variable) != 0) ? 0 : 1);
            }
        }

        return length;
    }

    /// <summary>Returns the cached minimum argument count with default flags.</summary>
    internal int GetMinArgumentCount(Signature signature) =>
        GetMinArgumentCountEx(signature, MinArgumentCountFlags.None);

    /// <summary>
    /// Resolves and caches the signature's minimum argument count, honoring JS arity and void flags.
    /// Parameter types must already be present in <see cref="ValueSymbolLinks.ResolvedType"/>.
    /// </summary>
    internal int GetMinArgumentCountEx(Signature signature, MinArgumentCountFlags flags)
    {
        MinArgumentCountFlags strongArityForUntypedJS = flags & MinArgumentCountFlags.StrongArityForUntypedJS;
        MinArgumentCountFlags voidIsNonOptional = flags & MinArgumentCountFlags.VoidIsNonOptional;
        if (voidIsNonOptional != 0 || signature.ResolvedMinArgumentCountValue == -1)
        {
            int minArgumentCount = -1;
            if (SignatureHasRestParameter(signature))
            {
                Symbol[] parameters = signature.ParametersData!;
                Type restType = GetResolvedSignatureSymbolType(parameters[parameters.Length - 1]);
                if (restType.IsTupleType())
                {
                    TupleType target = restType.TargetTupleType()!;
                    TupleElementInfo[]? elementInfos = target.ElementInfosData;
                    int firstOptionalIndex = -1;
                    if (elementInfos is not null)
                    {
                        for (int index = 0; index < elementInfos.Length; index++)
                        {
                            if ((elementInfos[index].FlagsData & ElementFlags.Required) == 0)
                            {
                                firstOptionalIndex = index;
                                break;
                            }
                        }
                    }

                    int requiredCount = firstOptionalIndex;
                    if (firstOptionalIndex < 0)
                    {
                        requiredCount = target.FixedLength();
                    }

                    if (requiredCount > 0)
                    {
                        minArgumentCount = parameters.Length - 1 + requiredCount;
                    }
                }
            }

            if (minArgumentCount == -1)
            {
                if (strongArityForUntypedJS == 0 &&
                    (signature.FlagsValue & SignatureFlags.IsUntypedSignatureInJSFile) != 0)
                {
                    return 0;
                }

                minArgumentCount = signature.MinArgumentCountValue;
            }

            if (voidIsNonOptional != 0)
            {
                return minArgumentCount;
            }

            if (minArgumentCount > 0)
            {
                for (int index = minArgumentCount - 1; index >= 0; index--)
                {
                    Type type = GetTypeAtPositionForMinArgumentCount(signature, index);
                    if (!ContainsVoidType(type))
                    {
                        break;
                    }

                    minArgumentCount = index;
                }
            }

            signature.ResolvedMinArgumentCountValue = minArgumentCount;
        }

        return signature.ResolvedMinArgumentCountValue;
    }

    /// <summary>
    /// Returns whether the trailing rest parameter remains variadic after tuple expansion rules.
    /// Parameter types must already be present in <see cref="ValueSymbolLinks.ResolvedType"/>.
    /// </summary>
    internal bool HasEffectiveRestParameter(Signature signature)
    {
        if (SignatureHasRestParameter(signature))
        {
            Symbol[] parameters = signature.ParametersData!;
            Type restType = GetResolvedSignatureSymbolType(parameters[parameters.Length - 1]);
            return !restType.IsTupleType() ||
                (restType.TargetTupleType()!.CombinedFlags & ElementFlags.Variable) != 0;
        }

        return false;
    }

    /// <summary>Returns the parameter name, applying tuple element labels for trailing tuple rest parameters.</summary>
    internal string GetParameterNameAtPosition(Signature signature, int pos)
    {
        Symbol[] parameters = signature.ParametersData!;
        int parameterCount = parameters.Length - (SignatureHasRestParameter(signature) ? 1 : 0);
        if (pos < parameterCount)
        {
            return parameters[pos].Name();
        }

        Symbol restParameter = parameters[parameterCount];
        Type restType = GetResolvedSignatureSymbolType(restParameter);
        if (restType.IsTupleType())
        {
            int index = pos - parameterCount;
            TupleElementInfo elementInfo = restType.TargetTupleType()!.ElementInfosData![index];
            return GetTupleElementLabel(elementInfo, restParameter, index);
        }

        return restParameter.Name();
    }

    /// <summary>Returns the declaration used to derive a tuple label, or null when none is nameable.</summary>
    internal Node? GetNameableDeclarationAtPosition(Signature signature, int pos)
    {
        Symbol[] parameters = signature.ParametersData!;
        int parameterCount = parameters.Length - (SignatureHasRestParameter(signature) ? 1 : 0);
        if (pos < parameterCount)
        {
            Node? declaration = parameters[pos].ValueDeclaration();
            if (declaration is not null && IsValidDeclarationForTupleLabel(declaration))
            {
                return declaration;
            }

            return null;
        }

        if (SignatureHasRestParameter(signature))
        {
            Symbol restParameter = parameters[parameterCount];
            Type restType = GetResolvedSignatureSymbolType(restParameter);
            if (restType.IsTupleType())
            {
                TupleElementInfo[]? elementInfos = restType.TargetTupleType()!.ElementInfosData;
                int index = pos - parameterCount;
                if (index < (elementInfos?.Length ?? 0))
                {
                    return elementInfos![index].LabeledDeclarationData;
                }

                return null;
            }

            Node? restDeclaration = restParameter.ValueDeclaration();
            if (restDeclaration is not null && IsValidDeclarationForTupleLabel(restDeclaration))
            {
                return restDeclaration;
            }
        }

        return null;
    }

    /// <summary>Returns whether a declaration can supply a tuple element label.</summary>
    internal static bool IsValidDeclarationForTupleLabel(Node declaration)
    {
        return AstTools.IsNamedTupleMember(declaration) ||
            (AstTools.IsParameterDeclaration(declaration) &&
             NodeAccessors.Name(declaration) is { } name &&
             AstTools.IsIdentifier(name));
    }

    /// <summary>Computes a tuple element label using the labeled declaration, binding pattern, or rest name.</summary>
    internal string GetTupleElementLabel(TupleElementInfo elementInfo, Symbol? restSymbol, int index)
    {
        if (elementInfo.LabeledDeclarationData is { } labeledDeclaration)
        {
            return NodeAccessors.Text(NodeAccessors.Name(labeledDeclaration)!);
        }

        if (restSymbol is not null &&
            restSymbol.ValueDeclaration() is { } valueDeclaration &&
            AstTools.IsParameterDeclaration(valueDeclaration))
        {
            return GetTupleElementLabelFromBindingElement(valueDeclaration, index, elementInfo.FlagsData);
        }

        string rootName = restSymbol is not null ? restSymbol.Name() : "arg";
        return rootName + "_" + index.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>Computes a tuple label by inspecting parameter and binding-element names and rest markers.</summary>
    internal string GetTupleElementLabelFromBindingElement(Node node, int index, ElementFlags elementFlags)
    {
        Node? nodeName = NodeAccessors.Name(node);
        if (nodeName is not null)
        {
            switch (nodeName.Kind)
            {
                case Kind.Identifier:
                {
                    string name = NodeAccessors.Text(nodeName);
                    if (HasDotDotDotToken(node))
                    {
                        if ((elementFlags & ElementFlags.Variable) != 0)
                        {
                            return name;
                        }

                        return name + "_" + index.ToString(CultureInfo.InvariantCulture);
                    }

                    if ((elementFlags & ElementFlags.Fixed) != 0)
                    {
                        return name;
                    }

                    return name + "_n";
                }
                case Kind.ArrayBindingPattern:
                {
                    if (HasDotDotDotToken(node))
                    {
                        Node[]? elements = NodeAccessors.Elements(nodeName);
                        int elementLength = elements?.Length ?? 0;
                        Node? lastElement = elementLength > 0 ? elements![^1] : null;
                        bool lastElementIsBindingElementRest = lastElement is not null &&
                            AstTools.IsBindingElement(lastElement) &&
                            HasDotDotDotToken(lastElement!);
                        int elementCount = elementLength - (lastElementIsBindingElementRest ? 1 : 0);
                        if (index < elementCount)
                        {
                            Node element = elements![index];
                            if (AstTools.IsBindingElement(element))
                            {
                                return GetTupleElementLabelFromBindingElement(element, index, elementFlags);
                            }
                        }
                        else if (lastElementIsBindingElementRest)
                        {
                            return GetTupleElementLabelFromBindingElement(
                                lastElement!,
                                index - elementCount,
                                elementFlags);
                        }
                    }

                    break;
                }
            }
        }

        return "arg_" + index.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>Returns whether a node carries a dot-dot-dot token in any upstream-supported position.</summary>
    internal static bool HasDotDotDotToken(Node node)
    {
        return node.Kind switch
        {
            Kind.Parameter => ((ParameterDeclaration)node).DotDotDotToken is not null,
            Kind.BindingElement => ((BindingElement)node).DotDotDotToken is not null,
            Kind.NamedTupleMember => ((NamedTupleMember)node).DotDotDotToken is not null,
            Kind.JsxExpression => ((JsxExpression)node).DotDotDotToken is not null,
            _ => false,
        };
    }

    /// <summary>Returns whether a source signature matches a target signature by count, minimum, and rest shape.</summary>
    internal bool IsMatchingSignature(Signature source, Signature target, bool partialMatch)
    {
        int sourceParameterCount = GetParameterCount(source);
        int targetParameterCount = GetParameterCount(target);
        int sourceMinArgumentCount = GetMinArgumentCount(source);
        int targetMinArgumentCount = GetMinArgumentCount(target);
        bool sourceHasRestParameter = HasEffectiveRestParameter(source);
        bool targetHasRestParameter = HasEffectiveRestParameter(target);
        if (sourceParameterCount == targetParameterCount &&
            sourceMinArgumentCount == targetMinArgumentCount &&
            sourceHasRestParameter == targetHasRestParameter)
        {
            return true;
        }

        if (partialMatch && sourceMinArgumentCount <= targetMinArgumentCount)
        {
            return true;
        }

        return false;
    }

    /// <summary>Returns whether a signature has fewer effective parameters than a target declaration requires.</summary>
    internal bool IsAritySmaller(Signature signature, Node target)
    {
        Node[]? parameters = NodeAccessors.Parameters(target);
        int targetParameterCount = 0;
        int parameterLength = parameters?.Length ?? 0;
        while (targetParameterCount < parameterLength)
        {
            Node parameter = parameters![targetParameterCount];
            if (NodeAccessors.Initializer(parameter) is not null ||
                NodeAccessors.QuestionToken(parameter) is not null ||
                HasDotDotDotToken(parameter))
            {
                break;
            }

            targetParameterCount++;
        }

        if (parameterLength != 0 && AstTools.IsThisParameter(parameters![0]))
        {
            targetParameterCount--;
        }

        return !HasEffectiveRestParameter(signature) && GetParameterCount(signature) < targetParameterCount;
    }

    /// <summary>Returns a symbol type that the caller has already resolved into its real value links.</summary>
    private Type GetResolvedSignatureSymbolType(Symbol symbol)
    {
        ValueSymbolLinks? links = ValueSymbolLinks.TryGet(symbol);
        Type? resolvedType = links?.ResolvedType;
        if (resolvedType is null)
        {
            throw new NotSupportedException(
                "Signature parameter type resolution requires a populated ValueSymbolLinks.ResolvedType.");
        }

        return resolvedType;
    }

    /// <summary>
    /// Reads parameter types only at positions reached by getMinArgumentCountEx. Fixed parameters use
    /// their resolved symbol types; tuple rest positions use the resolved required tuple prefix.
    /// </summary>
    private Type GetTypeAtPositionForMinArgumentCount(Signature signature, int pos)
    {
        Symbol[] parameters = signature.ParametersData!;
        int parameterCount = parameters.Length - (SignatureHasRestParameter(signature) ? 1 : 0);
        if (pos < parameterCount)
        {
            return GetResolvedSignatureSymbolType(parameters[pos]);
        }

        if (SignatureHasRestParameter(signature))
        {
            Type restType = GetResolvedSignatureSymbolType(parameters[parameterCount]);
            int index = pos - parameterCount;
            if (restType.IsTupleType())
            {
                TupleType target = restType.TargetTupleType()!;
                if (index >= 0 && index < target.FixedLength())
                {
                    Type[]? typeArguments = restType.AsTypeReference()!.ResolvedTypeArguments;
                    if (typeArguments is not null && index < typeArguments.Length)
                    {
                        return typeArguments[index];
                    }
                }

                if ((target.CombinedFlags & ElementFlags.Variable) == 0 && index >= target.FixedLength())
                {
                    return AnyType ??
                        throw new NotSupportedException("AnyType is not initialized on this checker.");
                }
            }

            throw new NotSupportedException(
                "Non-prefix tuple rest positions require the indexed-access type slice.");
        }

        return AnyType ??
            throw new NotSupportedException("AnyType is not initialized on this checker.");
    }

    /// <summary>Returns whether a type or any direct union constituent has the void flag.</summary>
    private static bool ContainsVoidType(Type type)
    {
        if ((type.FlagsValue & TypeFlags.Union) != 0)
        {
            Type[]? types = type.Types();
            if (types is null)
            {
                return false;
            }

            for (int index = 0; index < types.Length; index++)
            {
                if ((types[index].FlagsValue & TypeFlags.Void) != 0)
                {
                    return true;
                }
            }

            return false;
        }

        return (type.FlagsValue & TypeFlags.Void) != 0;
    }
}
