// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: internal/checker/nodebuilderimpl.go (typeToTypeNode,
// mapToTypeNodes, arrayOrTupleTypeToNode, newStringLiteral/newStringLiteralEx,
// checkTruncationLength, createAnonymousTypeNode, createAnonymousTypeNodeEx,
// createTypeNodeFromObjectType, createTypeNodesFromResolvedType,
// addPropertyToElementList, getPropertyNameNodeForSymbol,
// getPropertyNameNodeForSymbolFromNameType,
// createPropertyNameNodeForIdentifierOrLiteral, classifyPropertyName,
// isStringNamed, isSingleQuotedStringNamed, serializeTypeForDeclaration),
// internal/checker/checker.go
// (getNonDistributedTypeParameter), and internal/checker/printer.go
// (formatUnionTypes).
// Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: ports the basic type-node construction path for
// primitive, literal, union, intersection, array, tuple, simple type parameter,
// empty anonymous object, and basic-property anonymous object display. Node
// order, UTF-8 approximate lengths, truncation elisions, property-name
// classification, optional/readonly markers, tuple label handling, reference
// identity checks, and emit flags are preserved. Unported symbol, alias, enum,
// signature, index-signature, mapped, and complex object branches throw.

using System;
using System.Collections.Generic;
using System.Text;
using TypeScriptCS.Ast;
using TypeScriptCS.Collections;
using TypeScriptCS.Core;
using TypeScriptCS.JsNum;
using TypeScriptCS.Printer.Emit;
using AstApi = TypeScriptCS.Ast.Ast;
using JsNumber = TypeScriptCS.JsNum.Number;
using ScannerUtilities = TypeScriptCS.Scanner.Scanner;

namespace TypeScriptCS.Checker;

/// <summary>Builds serializable type nodes for the supported basic TypeDisplay slice.</summary>
internal sealed class TypeDisplayNodeBuilder
{
    private const int DefaultMaximumTruncationLength = 160;
    private const int NoTruncationMaximumTruncationLength = 1_000_000;

    private readonly Checker _checker;
    private readonly EmitContext _emitter;
    private readonly NodeFactory _factory;
    private readonly HashSet<Type> _anonymousTypeStack = new();

    private NodeBuilderFlags _flags;
    private int _approximateLength;
    private int _maxTruncationLength;
    private bool _truncating;
    private bool _encounteredError;

    internal TypeDisplayNodeBuilder(Checker checker, EmitContext emitter)
    {
        _checker = checker;
        _emitter = emitter;
        _factory = emitter.Factory;
    }

    internal EmitContext EmitContext => _emitter;

    internal Node? TypeToTypeNode(
        Type? type,
        Node? enclosingDeclaration,
        NodeBuilderFlags flags,
        VerbosityContext? verbosity)
    {
        _flags = flags;
        _approximateLength = 0;
        _maxTruncationLength = verbosity?.MaxTruncationLength ?? 0;
        _truncating = false;
        _encounteredError = false;

        Node? result = TypeToTypeNodeCore(type);
        return _encounteredError ? null : result;
    }

    private Node? TypeToTypeNodeCore(Type? type)
    {
        NodeBuilderFlags inTypeAlias = _flags & NodeBuilderFlags.InTypeAlias;
        _flags &= ~NodeBuilderFlags.InTypeAlias;

        if (type is null)
        {
            if ((_flags & NodeBuilderFlags.AllowEmptyUnionOrIntersection) == 0)
            {
                _encounteredError = true;
                return null;
            }

            _approximateLength += 3;
            return _factory.NewKeywordTypeNode(Kind.AnyKeyword);
        }

        type = _checker.GetNonDistributedTypeParameterForDisplay(type)
            ?? throw new InvalidOperationException(
                "A distributed type parameter was expected to have a constraint type.");

        if ((_flags & NodeBuilderFlags.NoTypeReduction) == 0)
        {
            type = _checker.GetReducedTypeForDisplay(type);
        }

        TypeFlags flags = type.Flags();
        if ((flags & TypeFlags.Any) != 0)
        {
            if (type.AliasValue is not null)
            {
                throw UnsupportedAlias();
            }

            if (ReferenceEquals(type, _checker.UnresolvedType))
            {
                Node unresolvedAny = _factory.NewKeywordTypeNode(Kind.AnyKeyword);
                return _emitter.AddSyntheticLeadingComment(
                    unresolvedAny,
                    Kind.MultiLineCommentTrivia,
                    "unresolved",
                    false);
            }

            _approximateLength += 3;
            return _factory.NewKeywordTypeNode(
                ReferenceEquals(type, _checker.IntrinsicMarkerType)
                    ? Kind.IntrinsicKeyword
                    : Kind.AnyKeyword);
        }

        if ((flags & TypeFlags.Unknown) != 0)
        {
            return _factory.NewKeywordTypeNode(Kind.UnknownKeyword);
        }

        if ((flags & TypeFlags.String) != 0)
        {
            _approximateLength += 6;
            return _factory.NewKeywordTypeNode(Kind.StringKeyword);
        }

        if ((flags & TypeFlags.Number) != 0)
        {
            _approximateLength += 6;
            return _factory.NewKeywordTypeNode(Kind.NumberKeyword);
        }

        if ((flags & TypeFlags.BigInt) != 0)
        {
            _approximateLength += 6;
            return _factory.NewKeywordTypeNode(Kind.BigIntKeyword);
        }

        if ((flags & TypeFlags.Boolean) != 0 && type.AliasValue is null)
        {
            _approximateLength += 7;
            return _factory.NewKeywordTypeNode(Kind.BooleanKeyword);
        }

        if ((flags & TypeFlags.EnumLike) != 0)
        {
            throw new NotSupportedException(
                "Enum type display requires declared-enum symbol resolution outside Checker/TypeDisplay.");
        }

        if ((flags & TypeFlags.StringLiteral) != 0)
        {
            string value = Checker.GetStringLiteralValue(type);
            _approximateLength += Encoding.UTF8.GetByteCount(value) + 2;
            Node literal = NewStringLiteralEx(value, false);
            _emitter.AddEmitFlags(literal, EmitFlags.NoAsciiEscaping);
            return _factory.NewLiteralTypeNode(literal);
        }

        if ((flags & TypeFlags.NumberLiteral) != 0)
        {
            Number value = Checker.GetNumberLiteralValue(type);
            string text = value.ToString();
            _approximateLength += Encoding.UTF8.GetByteCount(text);
            if (value.Value < 0)
            {
                return _factory.NewLiteralTypeNode(
                    _factory.NewPrefixUnaryExpression(
                        Kind.MinusToken,
                        _factory.NewNumericLiteral(text[1..], TokenFlags.None)));
            }

            return _factory.NewLiteralTypeNode(
                _factory.NewNumericLiteral(text, TokenFlags.None));
        }

        if ((flags & TypeFlags.BigIntLiteral) != 0)
        {
            string text = Checker.GetBigIntLiteralValue(type).ToString();
            _approximateLength += Encoding.UTF8.GetByteCount(text) + 1;
            return _factory.NewLiteralTypeNode(
                _factory.NewBigIntLiteral(text + "n", TokenFlags.None));
        }

        if ((flags & TypeFlags.BooleanLiteral) != 0)
        {
            bool value = Checker.GetBooleanLiteralValue(type);
            _approximateLength += value ? 4 : 5;
            return _factory.NewLiteralTypeNode(
                _factory.NewKeywordExpression(value ? Kind.TrueKeyword : Kind.FalseKeyword));
        }

        if ((flags & TypeFlags.UniqueESSymbol) != 0)
        {
            if ((_flags & NodeBuilderFlags.AllowUniqueESSymbolType) == 0)
            {
                throw new NotSupportedException(
                    "Accessible unique-symbol value references require symbol accessibility and chain services outside Checker/TypeDisplay.");
            }

            _approximateLength += 13;
            return _factory.NewTypeOperatorNode(
                Kind.UniqueKeyword,
                _factory.NewKeywordTypeNode(Kind.SymbolKeyword));
        }

        if ((flags & TypeFlags.Void) != 0)
        {
            _approximateLength += 4;
            return _factory.NewKeywordTypeNode(Kind.VoidKeyword);
        }

        if ((flags & TypeFlags.Undefined) != 0)
        {
            _approximateLength += 9;
            return _factory.NewKeywordTypeNode(Kind.UndefinedKeyword);
        }

        if ((flags & TypeFlags.Null) != 0)
        {
            _approximateLength += 4;
            return _factory.NewLiteralTypeNode(_factory.NewKeywordExpression(Kind.NullKeyword));
        }

        if ((flags & TypeFlags.Never) != 0)
        {
            _approximateLength += 5;
            return _factory.NewKeywordTypeNode(Kind.NeverKeyword);
        }

        if ((flags & TypeFlags.ESSymbol) != 0)
        {
            _approximateLength += 6;
            return _factory.NewKeywordTypeNode(Kind.SymbolKeyword);
        }

        if ((flags & TypeFlags.NonPrimitive) != 0)
        {
            _approximateLength += 6;
            return _factory.NewKeywordTypeNode(Kind.ObjectKeyword);
        }

        if (Checker.IsThisTypeParameter(type))
        {
            _approximateLength += 4;
            return _factory.NewThisTypeNode();
        }

        if ((inTypeAlias & NodeBuilderFlags.InTypeAlias) == 0 && type.AliasValue is not null)
        {
            throw UnsupportedAlias();
        }

        ObjectFlags objectFlags = type.ObjectFlags();
        if ((objectFlags & ObjectFlags.Reference) != 0)
        {
            if ((flags & TypeFlags.Object) == 0)
            {
                throw new InvalidOperationException(
                    "Type with ObjectFlags.Reference must carry TypeFlags.Object.");
            }

            if (_checker.IsArrayOrTupleType(type))
            {
                return ArrayOrTupleTypeToNode(type);
            }

            throw new NotSupportedException(
                "Named or generic TypeReference display requires symbol-chain and accessibility services outside Checker/TypeDisplay.");
        }

        if ((flags & TypeFlags.TypeParameter) != 0 ||
            (objectFlags & ObjectFlags.ClassOrInterface) != 0)
        {
            if ((objectFlags & ObjectFlags.ClassOrInterface) != 0)
            {
                throw new NotSupportedException(
                    "Class and interface type display requires structural member serialization outside Checker/TypeDisplay.");
            }

            return TypeParameterReferenceToNode(type);
        }

        if ((flags & TypeFlags.Union) != 0 && type.AsUnionType().OriginData is not null)
        {
            type = type.AsUnionType().OriginData!;
        }

        if ((flags & (TypeFlags.Union | TypeFlags.Intersection)) != 0)
        {
            Type[] types = (flags & TypeFlags.Union) != 0
                ? _checker.FormatUnionTypesForDisplay(type.AsUnionType().TypesData, expandingEnum: false)
                : type.AsIntersectionType().TypesData ?? [];
            if (types.Length == 1)
            {
                return TypeToTypeNodeCore(types[0]);
            }

            NodeList? typeNodes = MapToTypeNodes(types, isBareList: true);
            if (typeNodes?.Nodes is { Length: > 0 })
            {
                return (flags & TypeFlags.Union) != 0
                    ? _factory.NewUnionTypeNode(typeNodes)
                    : _factory.NewIntersectionTypeNode(typeNodes);
            }

            if (!_encounteredError &&
                (_flags & NodeBuilderFlags.AllowEmptyUnionOrIntersection) == 0)
            {
                _encounteredError = true;
            }

            return null;
        }

        if ((objectFlags & (ObjectFlags.Anonymous | ObjectFlags.Mapped)) != 0)
        {
            if ((objectFlags & ObjectFlags.Mapped) != 0 ||
                (objectFlags & ObjectFlags.Anonymous) == 0)
            {
                throw new NotSupportedException(
                    "Anonymous and mapped object display requires member and signature serialization outside Checker/TypeDisplay.");
            }

            return CreateAnonymousTypeNode(type);
        }

        if ((flags & TypeFlags.Index) != 0)
        {
            throw new NotSupportedException(
                "Index/keyof type display requires target reduction outside Checker/TypeDisplay.");
        }

        if ((flags & TypeFlags.TemplateLiteral) != 0)
        {
            throw new NotSupportedException(
                "Template literal type display requires template-type-node construction outside Checker/TypeDisplay.");
        }

        if ((flags & TypeFlags.StringMapping) != 0)
        {
            throw new NotSupportedException(
                "String-mapping type display requires symbol-chain services outside Checker/TypeDisplay.");
        }

        if ((flags & TypeFlags.IndexedAccess) != 0)
        {
            throw new NotSupportedException(
                "Indexed-access type display requires indexed-access node construction outside Checker/TypeDisplay.");
        }

        if ((flags & TypeFlags.Conditional) != 0)
        {
            throw new NotSupportedException(
                "Conditional type display requires conditional node construction outside Checker/TypeDisplay.");
        }

        if ((flags & TypeFlags.Substitution) != 0)
        {
            throw new NotSupportedException(
                "Substitution type display requires substitution node construction outside Checker/TypeDisplay.");
        }

        throw new InvalidOperationException("Should be unreachable.");
    }

    private Node TypeParameterReferenceToNode(Type type)
    {
        Symbol? symbol = type.SymbolValue;
        if (symbol is null)
        {
            throw new NotSupportedException(
                "Synthetic type-parameter display requires marker-symbol tracking outside Checker/TypeDisplay.");
        }

        string name = AstApi.SymbolName(symbol);
        Node identifier = _factory.NewIdentifier(name);
        _emitter.AddEmitFlags(identifier, EmitFlags.NoAsciiEscaping);
        _approximateLength += 2 * (Encoding.UTF8.GetByteCount(name) + 1);
        return _factory.NewTypeReferenceNode(identifier, null);
    }

    private Node? ArrayOrTupleTypeToNode(Type type)
    {
        Type[]? typeArguments = _checker.GetTypeArguments(type);
        if (ReferenceEquals(type.Target(), _checker.GlobalArrayType) ||
            ReferenceEquals(type.Target(), _checker.GlobalReadonlyArrayType))
        {
            if (typeArguments is null || typeArguments.Length == 0)
            {
                throw new InvalidOperationException("Array type has no element type argument.");
            }

            if ((_flags & NodeBuilderFlags.WriteArrayAsGenericType) != 0)
            {
                Node elementTypeNode = TypeToTypeNodeCore(typeArguments[0])
                    ?? throw new InvalidOperationException("Array element produced no type node.");
                bool isReadonly = ReferenceEquals(type.Target(), _checker.GlobalReadonlyArrayType);
                Node identifier = _factory.NewIdentifier(isReadonly ? "ReadonlyArray" : "Array");
                return _factory.NewTypeReferenceNode(
                    identifier,
                    _factory.NewNodeList([elementTypeNode]));
            }

            Node elementType = TypeToTypeNodeCore(typeArguments[0])
                ?? throw new InvalidOperationException("Array element produced no type node.");
            Node arrayType = _factory.NewArrayTypeNode(elementType);
            return ReferenceEquals(type.Target(), _checker.GlobalArrayType)
                ? arrayType
                : _factory.NewTypeOperatorNode(Kind.ReadonlyKeyword, arrayType);
        }

        Type target = type.Target()
            ?? throw new InvalidOperationException("Tuple reference has no target.");
        if ((target.ObjectFlags() & ObjectFlags.Tuple) == 0)
        {
            throw new InvalidOperationException("Array-or-tuple display reached a non-tuple target.");
        }

        TupleType tupleTarget = target.AsTupleType();
        TupleElementInfo[] elementInfos = tupleTarget.ElementInfosData ?? [];
        if (typeArguments is not null)
        {
            var normalizedArguments = new Type[typeArguments.Length];
            for (int index = 0; index < typeArguments.Length; index++)
            {
                bool isOptional = index < elementInfos.Length &&
                    (elementInfos[index].FlagsData & ElementFlags.Optional) != 0;
                normalizedArguments[index] = _checker.RemoveMissingTypeForDisplay(
                    typeArguments[index],
                    isOptional);
            }

            typeArguments = normalizedArguments;
        }

        if (typeArguments is { Length: > 0 })
        {
            int arity = GetTypeReferenceArity(type);
            if (arity > typeArguments.Length)
            {
                throw new InvalidOperationException(
                    "Tuple reference has fewer type arguments than its target arity.");
            }

            Type[] elementArguments = typeArguments[..arity];
            NodeList? tupleConstituentNodes = MapToTypeNodes(elementArguments, isBareList: false);
            if (tupleConstituentNodes?.Nodes is { Length: > 0 } nodes)
            {
                if (elementInfos.Length < nodes.Length)
                {
                    throw new InvalidOperationException(
                        "Tuple reference has more constituent nodes than target element metadata.");
                }

                for (int index = 0; index < nodes.Length; index++)
                {
                    ElementFlags elementFlags = elementInfos[index].FlagsData;
                    Node? labeledElementDeclaration = elementInfos[index].LabeledDeclarationData;
                    if (labeledElementDeclaration is not null)
                    {
                        Node labelType = (elementFlags & ElementFlags.Rest) != 0
                            ? _factory.NewArrayTypeNode(nodes[index])
                            : nodes[index];
                        nodes[index] = _factory.NewNamedTupleMember(
                            (elementFlags & ElementFlags.Variable) != 0
                                ? _factory.NewToken(Kind.DotDotDotToken)
                                : null,
                            _factory.NewIdentifier(
                                _checker.GetTupleElementLabel(
                                    elementInfos[index],
                                    null,
                                    index)),
                            (elementFlags & ElementFlags.Optional) != 0
                                ? _factory.NewToken(Kind.QuestionToken)
                                : null,
                            labelType);
                    }
                    else if ((elementFlags & ElementFlags.Variable) != 0)
                    {
                        Node restType = (elementFlags & ElementFlags.Rest) != 0
                            ? _factory.NewArrayTypeNode(nodes[index])
                            : nodes[index];
                        nodes[index] = _factory.NewRestTypeNode(restType);
                    }
                    else if ((elementFlags & ElementFlags.Optional) != 0)
                    {
                        nodes[index] = _factory.NewOptionalTypeNode(nodes[index]);
                    }
                }

                Node tupleTypeNode = _factory.NewTupleTypeNode(tupleConstituentNodes);
                _emitter.SetEmitFlags(tupleTypeNode, EmitFlags.SingleLine);
                return tupleTarget.Readonly
                    ? _factory.NewTypeOperatorNode(Kind.ReadonlyKeyword, tupleTypeNode)
                    : tupleTypeNode;
            }
        }

        if (_encounteredError || (_flags & NodeBuilderFlags.AllowEmptyTuple) != 0)
        {
            Node tupleTypeNode = _factory.NewTupleTypeNode(
                _factory.NewNodeList(Array.Empty<Node>()));
            _emitter.SetEmitFlags(tupleTypeNode, EmitFlags.SingleLine);
            return tupleTarget.Readonly
                ? _factory.NewTypeOperatorNode(Kind.ReadonlyKeyword, tupleTypeNode)
                : tupleTypeNode;
        }

        _encounteredError = true;
        return null;
    }

    private Node CreateAnonymousTypeNode(Type type)
    {
        if (!_anonymousTypeStack.Add(type))
        {
            throw new NotSupportedException(
                "Recursive anonymous object display requires cycle-elision services outside Checker/TypeDisplay.");
        }

        try
        {
            if (!_checker.TryResolveSupportedAnonymousObjectForDisplay(
                    type,
                    out StructuredType? resolved,
                    out string? unsupportedBranch) ||
                resolved is null)
            {
                throw new NotSupportedException(
                    unsupportedBranch ??
                    "Anonymous and mapped object display requires member and signature serialization outside Checker/TypeDisplay.");
            }

            return CreateTypeNodeFromObjectType(resolved);
        }
        finally
        {
            _anonymousTypeStack.Remove(type);
        }
    }

    private Node CreateTypeNodeFromObjectType(StructuredType resolved)
    {
        Signature[] callSignatures = resolved.CallSignatures() ?? [];
        Signature[] constructSignatures = resolved.ConstructSignatures() ?? [];
        Symbol[] properties = resolved.GetProperties() ?? [];
        IndexInfo[] indexInfos = resolved.GetIndexInfos() ?? [];
        if (properties.Length == 0 && indexInfos.Length == 0)
        {
            if (callSignatures.Length == 0 && constructSignatures.Length == 0)
            {
                _approximateLength += 2;
                Node emptyObject = _factory.NewTypeLiteralNode(
                    _factory.NewNodeList(Array.Empty<Node>()));
                _emitter.SetEmitFlags(emptyObject, EmitFlags.SingleLine);
                return emptyObject;
            }

            throw new NotSupportedException(
                "Anonymous function and constructor type display requires signature serialization outside Checker/TypeDisplay.");
        }

        if (callSignatures.Length != 0 || constructSignatures.Length != 0 || indexInfos.Length != 0)
        {
            throw new NotSupportedException(
                "Anonymous object signature and index display requires signature serialization outside Checker/TypeDisplay.");
        }

        NodeBuilderFlags restoreFlags = _flags;
        NodeList members;
        _flags |= NodeBuilderFlags.InObjectTypeLiteral;
        try
        {
            members = CreateTypeNodesFromResolvedType(resolved);
        }
        finally
        {
            _flags = restoreFlags;
        }

        Node typeLiteral = _factory.NewTypeLiteralNode(members);
        _approximateLength += 2;
        _emitter.SetEmitFlags(
            typeLiteral,
            (_flags & NodeBuilderFlags.MultilineObjectLiterals) != 0
                ? EmitFlags.None
                : EmitFlags.SingleLine);
        return typeLiteral;
    }

    private NodeList CreateTypeNodesFromResolvedType(StructuredType resolvedType)
    {
        if (CheckTruncationLength())
        {
            if ((_flags & NodeBuilderFlags.NoTruncation) != 0)
            {
                Node elem = _factory.NewNotEmittedTypeElement();
                return _factory.NewNodeList(
                [
                    _emitter.AddSyntheticTrailingComment(
                        elem,
                        Kind.MultiLineCommentTrivia,
                        "elided",
                        false),
                ]);
            }

            return _factory.NewNodeList(
            [
                _factory.NewPropertySignatureDeclaration(
                    null,
                    _factory.NewIdentifier("..."),
                    null,
                    null,
                    null),
            ]);
        }

        Symbol[] properties = resolvedType.GetProperties() ?? [];
        if (properties.Length == 0)
        {
            return _factory.NewNodeList(Array.Empty<Node>());
        }

        var typeElements = new List<Node>(properties.Length);
        int propertyIndex = 0;
        for (int index = 0; index < properties.Length; index++)
        {
            Symbol propertySymbol = properties[index];
            propertyIndex++;
            if (CheckTruncationLength() && propertyIndex + 2 < properties.Length - 1)
            {
                int remaining = properties.Length - propertyIndex;
                if ((_flags & NodeBuilderFlags.NoTruncation) != 0)
                {
                    typeElements[^1] = _emitter.AddSyntheticTrailingComment(
                        typeElements[^1],
                        Kind.MultiLineCommentTrivia,
                        $"... {remaining} more elided ...",
                        false);
                }
                else
                {
                    typeElements.Add(
                        _factory.NewPropertySignatureDeclaration(
                            null,
                            _factory.NewIdentifier($"... {remaining} more ..."),
                            null,
                            null,
                            null));
                }

                AddPropertyToElementList(properties[^1], typeElements);
                break;
            }

            AddPropertyToElementList(propertySymbol, typeElements);
        }

        if (typeElements.Count == 0)
        {
            return _factory.NewNodeList(Array.Empty<Node>());
        }

        return _factory.NewNodeList(typeElements.ToArray());
    }

    private void AddPropertyToElementList(Symbol propertySymbol, List<Node> typeElements)
    {
        Type propertyType = _checker.GetNonMissingTypeOfSymbol(propertySymbol);
        Node propertyName = GetPropertyNameNodeForSymbol(propertySymbol, null);
        _approximateLength += Encoding.UTF8.GetByteCount(propertySymbol.Name()) + 1;

        Node? optionalToken = (propertySymbol.Flags() & SymbolFlags.Optional) != 0
            ? _factory.NewToken(Kind.QuestionToken)
            : null;
        Node propertyTypeNode = SerializeTypeForDeclaration(propertyType, propertySymbol);

        ModifierList? modifiers = null;
        if (_checker.IsReadonlySymbolForRelation(propertySymbol))
        {
            modifiers = _factory.NewModifierList([_factory.NewToken(Kind.ReadonlyKeyword)]);
            _approximateLength += 9;
        }

        Node propertySignature = _factory.NewPropertySignatureDeclaration(
            modifiers,
            propertyName,
            optionalToken,
            propertyTypeNode,
            null);
        typeElements.Add(propertySignature);
    }

    private Node SerializeTypeForDeclaration(Type type, Symbol symbol)
    {
        NodeBuilderFlags restoreFlags = _flags;
        if ((type.Flags() & TypeFlags.UniqueESSymbol) != 0 &&
            ReferenceEquals(type.SymbolValue, symbol))
        {
            _flags |= NodeBuilderFlags.AllowUniqueESSymbolType;
        }

        try
        {
            return TypeToTypeNodeCore(type) ??
                _factory.NewKeywordTypeNode(Kind.AnyKeyword);
        }
        finally
        {
            _flags = restoreFlags;
        }
    }

    private Node GetPropertyNameNodeForSymbol(Symbol symbol, Node? enclosingDeclaration)
    {
        _ = enclosingDeclaration;
        if (symbol.ValueDeclaration() is { } valueDeclaration &&
            NodeAccessors.Name(valueDeclaration) is { Kind: Kind.PrivateIdentifier })
        {
            throw new NotSupportedException(
                "Private identifier property display requires declaration cloning outside Checker/TypeDisplay.");
        }

        bool stringNamed = IsStringNamed(symbol);
        bool singleQuote = IsSingleQuotedStringNamed(symbol);
        bool isMethod = (symbol.Flags() & SymbolFlags.Method) != 0;
        Node? fromNameType = GetPropertyNameNodeForSymbolFromNameType(
            symbol,
            enclosingDeclaration,
            singleQuote,
            stringNamed,
            isMethod);
        if (fromNameType is not null)
        {
            return fromNameType;
        }

        string name = symbol.Name();
        string privateNamePrefix = AstApi.InternalSymbolNamePrefix + "#";
        if (name.StartsWith(privateNamePrefix, StringComparison.Ordinal))
        {
            throw new NotSupportedException(
                "Private symbol-name normalization requires symbol-chain services outside Checker/TypeDisplay.");
        }

        return CreatePropertyNameNodeForIdentifierOrLiteral(
            name,
            singleQuote,
            stringNamed,
            isMethod,
            symbol);
    }

    private Node? GetPropertyNameNodeForSymbolFromNameType(
        Symbol symbol,
        Node? enclosingDeclaration,
        bool singleQuote,
        bool stringNamed,
        bool isMethod)
    {
        _ = enclosingDeclaration;
        ValueSymbolLinks? links = _checker.ValueSymbolLinks.TryGet(symbol);
        Type? nameType = links?.GetNameType();
        if (nameType is null)
        {
            return null;
        }

        throw new NotSupportedException(
            "Computed property-name display requires symbol and expression construction outside Checker/TypeDisplay for " +
            $"singleQuote={singleQuote}, stringNamed={stringNamed}, isMethod={isMethod}.");
    }

    private static bool IsStringNamed(Symbol symbol)
    {
        Node[]? declarations = symbol.Declarations();
        if (declarations is null || declarations.Length == 0)
        {
            return false;
        }

        for (int index = 0; index < declarations.Length; index++)
        {
            Node? name = NodeAccessors.Name(declarations[index]);
            if (name is null)
            {
                return false;
            }

            if (name.Kind == Kind.ComputedPropertyName ||
                name.Kind == Kind.ElementAccessExpression)
            {
                throw new NotSupportedException(
                    "Computed property-name classification requires expression checking outside Checker/TypeDisplay.");
            }

            if (name.Kind != Kind.StringLiteral)
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsSingleQuotedStringNamed(Symbol symbol)
    {
        Node[]? declarations = symbol.Declarations();
        if (declarations is null || declarations.Length == 0)
        {
            return false;
        }

        for (int index = 0; index < declarations.Length; index++)
        {
            Node? name = NodeAccessors.Name(declarations[index]);
            if (name is not StringLiteral stringLiteral ||
                (stringLiteral.TokenFlags & TokenFlags.SingleQuote) == 0)
            {
                return false;
            }
        }

        return true;
    }

    private static PropertyNameNodeKind ClassifyPropertyName(
        string name,
        bool stringNamed,
        bool isMethod)
    {
        if (isMethod && string.Equals(name, "new", StringComparison.Ordinal))
        {
            return PropertyNameNodeKind.StringLiteral;
        }

        if (ScannerUtilities.IsIdentifierText(name, LanguageVariant.Standard))
        {
            return PropertyNameNodeKind.Identifier;
        }

        return !stringNamed &&
               JsNumber.IsNumericLiteralName(name) &&
               JsNumber.FromString(name).Value >= 0
            ? PropertyNameNodeKind.NumericLiteral
            : PropertyNameNodeKind.StringLiteral;
    }

    private Node CreatePropertyNameNodeForIdentifierOrLiteral(
        string name,
        bool singleQuote,
        bool stringNamed,
        bool isMethod,
        Symbol symbol)
    {
        _ = symbol;
        return ClassifyPropertyName(name, stringNamed, isMethod) switch
        {
            PropertyNameNodeKind.Identifier => _factory.NewIdentifier(name),
            PropertyNameNodeKind.NumericLiteral => _factory.NewNumericLiteral(name, TokenFlags.None),
            _ => _factory.NewStringLiteral(
                name,
                singleQuote ? TokenFlags.SingleQuote : TokenFlags.None),
        };
    }

    private int GetTypeReferenceArity(Type type)
    {
        return type.TargetInterfaceType()?.TypeParameters()?.Length ?? 0;
    }

    private NodeList? MapToTypeNodes(Type[]? list, bool isBareList)
    {
        if (list is null || list.Length == 0)
        {
            return null;
        }

        if (CheckTruncationLength())
        {
            if (!isBareList)
            {
                Node node = (_flags & NodeBuilderFlags.NoTruncation) != 0
                    ? _emitter.AddSyntheticLeadingComment(
                        _factory.NewKeywordTypeNode(Kind.AnyKeyword),
                        Kind.MultiLineCommentTrivia,
                        "elided",
                        false)
                    : _factory.NewTypeReferenceNode(_factory.NewIdentifier("..."), null);
                return _factory.NewNodeList([node]);
            }

            if (list.Length > 2)
            {
                Node first = TypeToTypeNodeCore(list[0])
                    ?? throw new InvalidOperationException("Truncated union produced no first type node.");
                Node middle;
                if ((_flags & NodeBuilderFlags.NoTruncation) != 0)
                {
                    middle = _emitter.AddSyntheticLeadingComment(
                        _factory.NewKeywordTypeNode(Kind.AnyKeyword),
                        Kind.MultiLineCommentTrivia,
                        $"... {list.Length - 2} more elided ...",
                        false);
                }
                else
                {
                    middle = _factory.NewTypeReferenceNode(
                        _factory.NewIdentifier($"... {list.Length - 2} more ..."),
                        null);
                }

                Node last = TypeToTypeNodeCore(list[^1])
                    ?? throw new InvalidOperationException("Truncated union produced no final type node.");
                return _factory.NewNodeList([first, middle, last]);
            }
        }

        bool mayHaveNameCollisions = (_flags & NodeBuilderFlags.UseFullyQualifiedType) == 0;
        MultiMap<string, (Type Type, int Index)>? seenNames = mayHaveNameCollisions
            ? new MultiMap<string, (Type Type, int Index)>()
            : null;
        var result = new List<Node>(list.Length);
        for (int index = 0; index < list.Length; index++)
        {
            int displayIndex = index + 1;
            if (CheckTruncationLength() && displayIndex + 2 < list.Length - 1)
            {
                int remaining = list.Length - displayIndex;
                if ((_flags & NodeBuilderFlags.NoTruncation) != 0)
                {
                    result.Add(_emitter.AddSyntheticLeadingComment(
                        _factory.NewKeywordTypeNode(Kind.AnyKeyword),
                        Kind.MultiLineCommentTrivia,
                        $"... {remaining} more elided ...",
                        false));
                }
                else
                {
                    result.Add(_factory.NewTypeReferenceNode(
                        _factory.NewIdentifier($"... {remaining} more ..."),
                        null));
                }

                Node? lastNode = TypeToTypeNodeCore(list[^1]);
                if (lastNode is not null)
                {
                    result.Add(lastNode);
                }

                break;
            }

            _approximateLength += 2;
            Node? typeNode = TypeToTypeNodeCore(list[index]);
            if (typeNode is not null)
            {
                result.Add(typeNode);
                if (seenNames is not null && IsIdentifierTypeReference(typeNode))
                {
                    var reference = (TypeReferenceNode)typeNode;
                    string name = NodeAccessors.Text(reference.TypeName!);
                    seenNames.Add(name, (list[index], result.Count - 1));
                }
            }
        }

        if (seenNames is not null)
        {
            foreach (List<(Type Type, int Index)> entries in seenNames.Values())
            {
                if (!ArrayIsHomogeneous(
                    entries,
                    static (left, right) => TypesAreSameReference(left.Type, right.Type)))
                {
                    throw new NotSupportedException(
                        "Type display of distinct colliding identifier references requires fully qualified symbol-chain construction outside Checker/TypeDisplay.");
                }
            }
        }

        return _factory.NewNodeList(result.ToArray());
    }

    private bool CheckTruncationLength()
    {
        if (_truncating)
        {
            return true;
        }

        int maxLength;
        if ((_flags & NodeBuilderFlags.NoTruncation) != 0)
        {
            maxLength = NoTruncationMaximumTruncationLength;
        }
        else if (_maxTruncationLength > 0)
        {
            maxLength = _maxTruncationLength;
        }
        else
        {
            maxLength = DefaultMaximumTruncationLength;
        }

        _truncating = _approximateLength > maxLength;
        return _truncating;
    }

    private Node NewStringLiteralEx(string text, bool isSingleQuote)
    {
        TokenFlags flags = TokenFlags.None;
        if (isSingleQuote ||
            (_flags & NodeBuilderFlags.UseSingleQuotesForStringLiteralType) != 0)
        {
            flags |= TokenFlags.SingleQuote;
        }

        return _factory.NewStringLiteral(text, flags);
    }

    private static bool IsIdentifierTypeReference(Node node) =>
        node.Kind == Kind.TypeReference &&
        ((TypeReferenceNode)node).TypeName?.Kind == Kind.Identifier;

    private static bool ArrayIsHomogeneous(
        IReadOnlyList<(Type Type, int Index)> entries,
        Func<(Type Type, int Index), (Type Type, int Index), bool> comparer)
    {
        if (entries.Count < 2)
        {
            return true;
        }

        (Type Type, int Index) first = entries[0];
        for (int index = 1; index < entries.Count; index++)
        {
            if (!comparer(first, entries[index]))
            {
                return false;
            }
        }

        return true;
    }

    private static bool TypesAreSameReference(Type a, Type b)
    {
        return ReferenceEquals(a, b) ||
            (a.SymbolValue is not null && ReferenceEquals(a.SymbolValue, b.SymbolValue)) ||
            (a.AliasValue is not null && ReferenceEquals(a.AliasValue, b.AliasValue));
    }

    private static NotSupportedException UnsupportedAlias() =>
        new("Type-alias reference display requires symbol and type-reference construction outside Checker/TypeDisplay.");
}
