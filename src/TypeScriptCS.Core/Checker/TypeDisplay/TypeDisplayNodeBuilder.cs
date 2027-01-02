// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: internal/checker/nodebuilderimpl.go (typeToTypeNode,
// mapToTypeNodes, arrayOrTupleTypeToNode, newStringLiteral/newStringLiteralEx,
// checkTruncationLength, createAnonymousTypeNode, createAnonymousTypeNodeEx,
// createTypeNodeFromObjectType, createTypeNodesFromResolvedType,
// addPropertyToElementList, getPropertyNameNodeForSymbol,
// getPropertyNameNodeForSymbolFromNameType,
// createPropertyNameNodeForIdentifierOrLiteral, classifyPropertyName,
// isStringNamed, isSingleQuotedStringNamed, serializeTypeForDeclaration),
// internal/checker/nodebuilderimpl.go (typeToTypeNode, symbolToTypeNode,
// typeReferenceToTypeNode, createAccessFromSymbolChain,
// createEntityNameFromSymbolChain, getNameOfSymbolAsWritten,
// getNameOfSymbolFromNameType, appendReferenceToType, shouldExpandType,
// isExpandableType, isTypeOnStack), internal/checker/symbolaccessibility.go
// (accessible symbol chains, containers, qualification, and accessibility),
// internal/checker/checker.go (getNonDistributedTypeParameter,
// getAliasForTypeNode, getSymbolIfSameReference, isReferenceToType), and
// internal/checker/printer.go (formatUnionTypes).
// Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: ports type-node construction for primitive,
// literal, union, intersection, type alias, named and generic type reference,
// array, tuple, type parameter, empty anonymous object, and basic-property
// anonymous object display. Node order, UTF-8 approximate lengths, truncation
// elisions, alias expansion, symbol spelling and escaping, qualified-name
// collision recovery, property-name classification, optional/readonly markers,
// tuple label handling, reference identity checks, and emit flags are
// preserved. Import types, enum, signatures, index signatures, mapped types,
// late-bound symbol forms, and complex objects remain explicit boundaries.

using System;
using System.Collections.Generic;
using System.Text;
using TypeScriptCS.Ast;
using TypeScriptCS.Binder;
using TypeScriptCS.Collections;
using TypeScriptCS.Core;
using TypeScriptCS.JsNum;
using TypeScriptCS.Printer.Emit;
using AstApi = TypeScriptCS.Ast.Ast;
using BinderApi = TypeScriptCS.Binder.Binder;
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
    private readonly List<Type> _typeStack = new();

    private NodeBuilderFlags _flags;
    private Node? _enclosingDeclaration;
    private int _approximateLength;
    private int _maxTruncationLength;
    private int _maxExpansionDepth = -1;
    private int _depth;
    private bool _truncating;
    private bool _encounteredError;
    private bool _canIncreaseExpansionDepth;
    private bool _expansionTruncated;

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
        _enclosingDeclaration = enclosingDeclaration;
        _approximateLength = 0;
        _maxTruncationLength = verbosity?.MaxTruncationLength ?? 0;
        _maxExpansionDepth = verbosity?.Level ?? -1;
        _depth = 0;
        _typeStack.Clear();
        _truncating = false;
        _encounteredError = false;
        _canIncreaseExpansionDepth = false;
        _expansionTruncated = false;

        Node? result = TypeToTypeNodeCore(type);
        if (verbosity is not null)
        {
            if (_canIncreaseExpansionDepth)
            {
                verbosity.CanIncreaseVerbosity = true;
            }

            if (_expansionTruncated)
            {
                verbosity.Truncated = true;
            }
        }

        return _encounteredError ? null : result;
    }

    private Node? TypeToTypeNodeCore(Type? type)
    {
        if (_maxExpansionDepth >= 0 && type is not null)
        {
            _typeStack.Add(type);
            try
            {
                return TypeToTypeNodeCoreWorker(type);
            }
            finally
            {
                _typeStack.RemoveAt(_typeStack.Count - 1);
            }
        }

        return TypeToTypeNodeCoreWorker(type, skipAlias: false);
    }

    private Node? TypeToTypeNodeCoreWorker(Type? type, bool skipAlias = false)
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
                return CreateTypeReferenceNodeForAlias(type.AliasValue);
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

        if (!skipAlias &&
            inTypeAlias == NodeBuilderFlags.None &&
            type.AliasValue is not null &&
            ((_flags & NodeBuilderFlags.UseAliasDefinedOutsideCurrentScope) != 0 ||
             IsTypeSymbolAccessibleForDisplay(type.AliasValue.Symbol())))
        {
            // If we should expand this type alias, skip the alias and fall through
            // to expand the underlying type. Hover expansion is the only caller
            // that enables expansion via a positive verbosity level.
            if (!ShouldExpandTypeForDisplay(type, isAlias: true))
            {
                Symbol symbol = type.AliasValue.Symbol()
                    ?? throw new InvalidOperationException("Type alias has no symbol.");
                NodeList? typeArgumentNodes = MapToTypeNodes(
                    type.AliasValue.TypeArguments(),
                    isBareList: false);
                if (IsReservedMemberName(symbol.Name()) &&
                    (symbol.Flags() & SymbolFlags.Class) == 0)
                {
                    return _factory.NewTypeReferenceNode(
                        _factory.NewIdentifier(string.Empty),
                        typeArgumentNodes);
                }

                if (typeArgumentNodes?.Nodes is { Length: 1 } &&
                    ReferenceEquals(symbol, _checker.GlobalArrayType?.SymbolValue))
                {
                    return _factory.NewArrayTypeNode(typeArgumentNodes.Nodes[0]);
                }

                return SymbolToTypeNodeForDisplay(symbol, SymbolFlags.Type, typeArgumentNodes);
            }

            _depth++;
            try
            {
                // Expand to the underlying type while the expansion depth is
                // increased, matching Go's fall-through with a deferred decrement.
                return TypeToTypeNodeCoreWorker(type, skipAlias: true);
            }
            finally
            {
                _depth--;
            }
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

            if (ShouldExpandTypeForDisplay(type, isAlias: false))
            {
                _depth++;
                try
                {
                    return CreateAnonymousTypeNode(type);
                }
                finally
                {
                    _depth--;
                }
            }

            return TypeReferenceToNode(type);
        }

        if ((flags & TypeFlags.TypeParameter) != 0 ||
            (objectFlags & ObjectFlags.ClassOrInterface) != 0)
        {
            if ((objectFlags & ObjectFlags.ClassOrInterface) != 0)
            {
                if (ShouldExpandTypeForDisplay(type, isAlias: false))
                {
                    _depth++;
                    try
                    {
                        return CreateAnonymousTypeNode(type);
                    }
                    finally
                    {
                        _depth--;
                    }
                }

                if (type.SymbolValue is not null)
                {
                    return SymbolToTypeNodeForDisplay(
                        type.SymbolValue,
                        SymbolFlags.Type,
                        typeArguments: null);
                }

                throw new NotSupportedException(
                    "Unnamed class and interface display requires marker-type services outside Checker/TypeDisplay.");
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

        return SymbolToTypeNodeForDisplay(symbol, SymbolFlags.Type, typeArguments: null)
            ?? throw new InvalidOperationException("Type-parameter display produced no type node.");
    }

    private Node CreateTypeReferenceNodeForAlias(TypeAlias alias)
    {
        Symbol symbol = alias.Symbol()
            ?? throw new InvalidOperationException("Type alias has no symbol.");
        return _factory.NewTypeReferenceNode(
            CreateEntityNameFromSymbolParentChain(symbol),
            MapToTypeNodes(alias.TypeArguments(), isBareList: false));
    }

    private Node CreateEntityNameFromSymbolParentChain(Symbol symbol)
    {
        Node identifier = _factory.NewIdentifier(symbol.Name());
        Symbol? parent = symbol.Parent();
        return parent is null
            ? identifier
            : _factory.NewQualifiedName(CreateEntityNameFromSymbolParentChain(parent), identifier);
    }

    private Node? TypeReferenceToNode(Type type)
    {
        Type[]? typeArguments = _checker.GetTypeArguments(type);
        Type target = type.Target()
            ?? throw new InvalidOperationException("Type reference has no target.");
        InterfaceType targetInterface = target.AsInterfaceType()
            ?? throw new InvalidCastException("Type reference target is not an interface type.");

        Type[]? outerTypeParameters = targetInterface.OuterTypeParameters();
        int index = 0;
        Node? resultType = null;
        if (outerTypeParameters is not null)
        {
            if (typeArguments is null || typeArguments.Length < outerTypeParameters.Length)
            {
                throw new InvalidOperationException(
                    "Type reference has fewer arguments than its outer type parameters.");
            }

            int length = outerTypeParameters.Length;
            while (index < length)
            {
                int start = index;
                Symbol? parent = GetParentSymbolOfTypeParameterForDisplay(outerTypeParameters[index]);
                do
                {
                    index++;
                }
                while (index < length &&
                       ReferenceEquals(
                           GetParentSymbolOfTypeParameterForDisplay(outerTypeParameters[index]),
                           parent));

                if (!TypeArraysEqualByIdentity(
                        outerTypeParameters.AsSpan(start, index - start),
                        typeArguments.AsSpan(start, index - start)))
                {
                    NodeList? typeArgumentSlice = MapToTypeNodes(
                        typeArguments[start..index],
                        isBareList: false);
                    NodeBuilderFlags restoreFlags = _flags;
                    _flags |= NodeBuilderFlags.ForbidIndexedAccessSymbolReferences;
                    Node? reference;
                    try
                    {
                        if (parent is null)
                        {
                            throw new NotSupportedException(
                                "Outer type-parameter symbol references require declaration-bound type parameters.");
                        }

                        reference = SymbolToTypeNodeForDisplay(parent, SymbolFlags.Type, typeArgumentSlice);
                    }
                    finally
                    {
                        _flags = restoreFlags;
                    }

                    if (reference is null)
                    {
                        throw new InvalidOperationException(
                            "Outer type reference produced no type node.");
                    }

                    resultType = resultType is null
                        ? reference
                        : AppendReferenceToTypeForDisplay(resultType, reference);
                }
            }
        }

        NodeList? typeArgumentNodes = null;
        if (typeArguments is { Length: > 0 })
        {
            int typeParameterCount = 0;
            Type[]? typeParams = targetInterface.TypeParameters();
            if (typeParams is not null)
            {
                typeParameterCount = Math.Min(typeParams.Length, typeArguments.Length);
                if (_checker.GlobalIterableType is not null &&
                    ReferenceEquals(target, _checker.GlobalIterableType))
                {
                    TypeReference reference = type.AsTypeReference()
                        ?? throw new InvalidCastException("Expected a type reference.");
                    Node[]? existingArguments = reference.Node is TypeReferenceNode existingReference
                        ? existingReference.TypeArguments?.Nodes
                        : null;
                    if (existingArguments is null || existingArguments.Length < typeParameterCount)
                    {
                        while (typeParameterCount > 0)
                        {
                            Type typeArgument = typeArguments[typeParameterCount - 1];
                            Type typeParameter = typeParams[typeParameterCount - 1];
                            Type? defaultType = _checker.GetDefaultFromTypeParameterForDisplay(typeParameter);
                            if (defaultType is null ||
                                !_checker.IsTypeIdenticalTo(typeArgument, defaultType))
                            {
                                break;
                            }

                            typeParameterCount--;
                        }
                    }
                }
            }

            if (typeParameterCount > index)
            {
                typeArgumentNodes = MapToTypeNodes(
                    typeArguments[index..typeParameterCount],
                    isBareList: false);
            }
        }

        NodeBuilderFlags restore = _flags;
        _flags |= NodeBuilderFlags.ForbidIndexedAccessSymbolReferences;
        Node? finalReference;
        try
        {
            Symbol symbol = type.SymbolValue
                ?? throw new InvalidOperationException("Type reference has no symbol.");
            finalReference = SymbolToTypeNodeForDisplay(symbol, SymbolFlags.Type, typeArgumentNodes);
        }
        finally
        {
            _flags = restore;
        }

        if (finalReference is null)
        {
            throw new InvalidOperationException("Type reference display produced no type node.");
        }

        return resultType is null
            ? finalReference
            : AppendReferenceToTypeForDisplay(resultType, finalReference);
    }

    private Symbol? GetParentSymbolOfTypeParameterForDisplay(Type type)
    {
        TypeParameter parameter = type.AsTypeParameter();
        Symbol? symbol = parameter.SymbolValue;
        if (symbol is null)
        {
            throw new InvalidOperationException("Type parameter has no symbol.");
        }

        Node? declaration = AstApi.GetDeclarationOfKind(symbol, Kind.TypeParameter);
        Node? host = declaration?.Parent;
        if (host is null)
        {
            return null;
        }

        return _checker.GetMergedSymbolForDisplay(
            _checker.GetSymbolOfDeclarationForDisplay(host));
    }

    private static bool TypeArraysEqualByIdentity(ReadOnlySpan<Type> left, ReadOnlySpan<Type> right)
    {
        if (left.Length != right.Length)
        {
            return false;
        }

        for (int index = 0; index < left.Length; index++)
        {
            if (!ReferenceEquals(left[index], right[index]))
            {
                return false;
            }
        }

        return true;
    }

    private Node AppendReferenceToTypeForDisplay(Node root, Node reference)
    {
        if (root.Kind != Kind.TypeReference || reference.Kind != Kind.TypeReference)
        {
            throw new NotSupportedException(
                "Import-type reference composition requires module-specifier serialization outside Checker/TypeDisplay.");
        }

        TypeReferenceNode rootReference = (TypeReferenceNode)root;
        TypeReferenceNode appendedReference = (TypeReferenceNode)reference;
        Node? typeName = rootReference.TypeName;
        if (typeName is null || appendedReference.TypeName is null)
        {
            throw new InvalidOperationException("Type reference has no type name.");
        }

        if ((_flags & NodeBuilderFlags.UseInstantiationExpressions) != 0 &&
            rootReference.TypeArguments?.Nodes is { Length: > 0 })
        {
            _emitter.SetDisplayTypeArguments(
                GetLastIdentifierForDisplay(typeName),
                rootReference.TypeArguments);
        }

        Node[] access = GetAccessStackForDisplay(appendedReference.TypeName);
        for (int index = 0; index < access.Length; index++)
        {
            typeName = _factory.NewQualifiedName(typeName, access[index]);
        }

        return _factory.UpdateTypeReferenceNode(
            rootReference,
            typeName,
            appendedReference.TypeArguments);
    }

    private static Node GetLastIdentifierForDisplay(Node name) =>
        name.Kind == Kind.QualifiedName
            ? ((QualifiedName)name).Right
                ?? throw new InvalidOperationException("Qualified name is missing its right operand.")
            : name;

    private static Node[] GetAccessStackForDisplay(Node? reference)
    {
        Node state = reference
            ?? throw new InvalidOperationException("Type reference is missing its entity name.");
        var stack = new List<Node>();
        while (state.Kind != Kind.Identifier)
        {
            QualifiedName qualified = (QualifiedName)state;
            Node right = qualified.Right
                ?? throw new InvalidOperationException("Qualified name is missing its right operand.");
            stack.Add(right);
            state = qualified.Left
                ?? throw new InvalidOperationException("Qualified name is missing its left operand.");
        }

        stack.Add(state);
        stack.Reverse();
        return stack.ToArray();
    }

    private Node? SymbolToTypeNodeForDisplay(
        Symbol symbol,
        SymbolFlags meaning,
        NodeList? typeArguments)
    {
        Symbol[] chain = LookupSymbolChainForDisplay(
            symbol,
            meaning,
            yieldModuleSymbol: (_flags & NodeBuilderFlags.UseAliasDefinedOutsideCurrentScope) == 0);
        if (chain.Length == 0)
        {
            return null;
        }

        if (HasNonGlobalAugmentationExternalModuleSymbol(chain[0]))
        {
            throw new NotSupportedException(
                "Import-type reference display requires module-specifier services outside Checker/TypeDisplay.");
        }

        if (meaning == SymbolFlags.Value)
        {
            throw new NotSupportedException(
                "Value-symbol query-reference display requires expression serialization outside Checker/TypeDisplay.");
        }

        Node entityName = CreateAccessFromSymbolChainForDisplay(
            chain,
            chain.Length - 1,
            stopper: 0,
            overrideTypeArguments: typeArguments);
        if (entityName.Kind == Kind.IndexedAccessType)
        {
            return entityName;
        }

        return _factory.NewTypeReferenceNode(entityName, typeArguments);
    }

    private Symbol[] LookupSymbolChainForDisplay(
        Symbol symbol,
        SymbolFlags meaning,
        bool yieldModuleSymbol)
    {
        bool isTypeParameter = (symbol.Flags() & SymbolFlags.TypeParameter) != 0;
        if (!isTypeParameter &&
            (_enclosingDeclaration is not null ||
             (_flags & NodeBuilderFlags.UseFullyQualifiedType) != 0))
        {
            return GetSymbolChainForDisplay(
                symbol,
                meaning,
                endOfChain: true,
                yieldModuleSymbol,
                new HashSet<Symbol>(ReferenceEqualityComparer.Instance));
        }

        return [symbol];
    }

    private Symbol[] GetSymbolChainForDisplay(
        Symbol symbol,
        SymbolFlags meaning,
        bool endOfChain,
        bool yieldModuleSymbol,
        HashSet<Symbol> visiting)
    {
        if (!visiting.Add(symbol))
        {
            return [];
        }

        try
        {
            Symbol[] accessibleSymbolChain = GetAccessibleSymbolChainForDisplay(
                symbol,
                meaning,
                useOnlyExternalAliasing:
                    (_flags & NodeBuilderFlags.UseOnlyExternalAliasing) != 0);
            SymbolFlags qualifierMeaning = accessibleSymbolChain.Length > 1
                ? GetQualifiedLeftMeaningForDisplay(meaning)
                : meaning;
            if (accessibleSymbolChain.Length == 0 ||
                NeedsQualificationForDisplay(accessibleSymbolChain[0], qualifierMeaning))
            {
                Symbol root = accessibleSymbolChain.Length > 0
                    ? accessibleSymbolChain[0]
                    : symbol;
                Symbol[] parents = GetContainersOfSymbolForDisplay(root, meaning);
                if (parents.Length > 0)
                {
                    for (int index = 0; index < parents.Length; index++)
                    {
                        if (HasNonGlobalAugmentationExternalModuleSymbol(parents[index]))
                        {
                            throw new NotSupportedException(
                                "Module-qualified symbol chains require module-specifier serialization outside Checker/TypeDisplay.");
                        }
                    }

                    if (parents.Length > 1)
                    {
                        Array.Sort(
                            parents,
                            (left, right) => _checker.CompareSymbolsForDisplay(left, right));
                    }

                    for (int index = 0; index < parents.Length; index++)
                    {
                        Symbol parent = parents[index];
                        Symbol[] parentChain = GetSymbolChainForDisplay(
                            parent,
                            GetQualifiedLeftMeaningForDisplay(meaning),
                            endOfChain: false,
                            yieldModuleSymbol,
                            visiting);
                        if (parentChain.Length == 0)
                        {
                            continue;
                        }

                        Symbol? exportEquals = parent.Exports()?.Get(AstApi.InternalSymbolNameExportEquals);
                        if (exportEquals is not null &&
                            SymbolsReferToSameTarget(exportEquals, symbol))
                        {
                            accessibleSymbolChain = parentChain;
                            break;
                        }

                        Symbol[] nextSymbols = accessibleSymbolChain;
                        if (nextSymbols.Length == 0)
                        {
                            Symbol? fallback = GetAliasForSymbolInContainerForDisplay(parent, symbol)
                                ?? symbol;
                            nextSymbols = [fallback];
                        }

                        var combined = new Symbol[parentChain.Length + nextSymbols.Length];
                        Array.Copy(parentChain, combined, parentChain.Length);
                        Array.Copy(nextSymbols, 0, combined, parentChain.Length, nextSymbols.Length);
                        accessibleSymbolChain = combined;
                        break;
                    }
                }
            }

            if (accessibleSymbolChain.Length > 0)
            {
                return accessibleSymbolChain;
            }

            if (endOfChain ||
                (symbol.Flags() & (SymbolFlags.TypeLiteral | SymbolFlags.ObjectLiteral)) == 0)
            {
                if (!endOfChain &&
                    !yieldModuleSymbol &&
                    HasNonGlobalAugmentationExternalModuleSymbol(symbol))
                {
                    return [];
                }

                return [symbol];
            }

            return [];
        }
        finally
        {
            visiting.Remove(symbol);
        }
    }

    private Node CreateAccessFromSymbolChainForDisplay(
        Symbol[] chain,
        int index,
        int stopper,
        NodeList? overrideTypeArguments)
    {
        NodeList? typeParameterNodes = overrideTypeArguments;
        if (index != chain.Length - 1 &&
            (_flags & NodeBuilderFlags.WriteTypeParametersInQualifiedName) != 0)
        {
            throw new NotSupportedException(
                "Type parameters in qualified names require signature-scope serialization outside Checker/TypeDisplay.");
        }

        Symbol symbol = chain[index];
        Symbol? parent = index > 0 ? chain[index - 1] : null;
        string symbolName;
        if (index == 0)
        {
            _flags |= NodeBuilderFlags.InInitialEntityName;
            symbolName = GetNameOfSymbolAsWrittenForDisplay(symbol);
            _approximateLength += Encoding.UTF8.GetByteCount(symbolName) + 1;
            _flags ^= NodeBuilderFlags.InInitialEntityName;
        }
        else
        {
            symbolName = string.Empty;
            if (parent is not null)
            {
                SymbolTable? exports = _checker.GetExportsOfSymbolForDisplay(parent);
                if (exports is not null)
                {
                    if (exports.Get(symbol.Name()) is { } direct &&
                        symbol.Name() != AstApi.InternalSymbolNameExportEquals &&
                        !Checker.IsLateBoundName(symbol.Name()) &&
                        SymbolsReferToSameTarget(direct, symbol))
                    {
                        symbolName = symbol.Name();
                    }
                    else
                    {
                        var candidateSymbols = new List<Symbol>();
                        var candidateNames = new Dictionary<Symbol, string>(ReferenceEqualityComparer.Instance);
                        foreach ((string name, Symbol? exported) in exports.All())
                        {
                            if (exported is { } exportedSymbol &&
                                !Checker.IsLateBoundName(name) &&
                                name != AstApi.InternalSymbolNameExportEquals &&
                                SymbolsReferToSameTarget(exportedSymbol, symbol))
                            {
                                candidateNames[exportedSymbol] = name;
                                candidateSymbols.Add(exportedSymbol);
                            }
                        }

                        if (candidateSymbols.Count > 0)
                        {
                            candidateSymbols.Sort(
                                (left, right) => _checker.CompareSymbolsForDisplay(left, right));
                            symbolName = candidateNames[candidateSymbols[0]];
                        }
                    }
                }
            }
        }

        string exportName = symbolName;
        if (symbolName.Length == 0)
        {
            Node? declarationName = null;
            Node[]? declarations = symbol.Declarations();
            if (declarations is not null)
            {
                for (int declarationIndex = 0; declarationIndex < declarations.Length; declarationIndex++)
                {
                    declarationName = AstApi.GetNameOfDeclaration(declarations[declarationIndex]);
                    if (declarationName is not null)
                    {
                        break;
                    }
                }
            }

            if (declarationName?.Kind == Kind.ComputedPropertyName)
            {
                throw new NotSupportedException(
                    "Computed symbol reference display requires expression serialization outside Checker/TypeDisplay.");
            }

            symbolName = GetNameOfSymbolAsWrittenForDisplay(symbol);
            exportName = symbol.Name();
        }

        _approximateLength += Encoding.UTF8.GetByteCount(symbolName) + 1;

        if ((_flags & NodeBuilderFlags.ForbidIndexedAccessSymbolReferences) == 0 &&
            parent is not null &&
            _checker.GetMembersOfSymbol(parent) is { } parentMembers &&
            parentMembers.Get(symbol.Name()) is { } parentMember &&
            SymbolsReferToSameTarget(parentMember, symbol))
        {
            throw new NotSupportedException(
                "Indexed-access symbol references require type-query serialization outside Checker/TypeDisplay.");
        }

        if (index > stopper && !IsIdentifierTextForDisplay(exportName))
        {
            throw new NotSupportedException(
                "Element-access symbol references require type-query serialization outside Checker/TypeDisplay.");
        }

        Node identifier = _factory.NewIdentifier(symbolName);
        _emitter.AddEmitFlags(identifier, EmitFlags.NoAsciiEscaping);
        if (index > stopper)
        {
            Node left = CreateAccessFromSymbolChainForDisplay(
                chain,
                index - 1,
                stopper,
                overrideTypeArguments);
            if (left.Kind == Kind.IndexedAccessType)
            {
                throw new NotSupportedException(
                    "Element-access symbol references require literal type-node serialization outside Checker/TypeDisplay.");
            }

            if ((_flags & NodeBuilderFlags.UseInstantiationExpressions) != 0 &&
                index < chain.Length - 1 &&
                typeParameterNodes?.Nodes is { Length: > 0 })
            {
                _emitter.SetDisplayTypeArguments(identifier, typeParameterNodes);
            }

            return _factory.NewQualifiedName(left, identifier);
        }

        return identifier;
    }

    private string GetNameOfSymbolAsWrittenForDisplay(Symbol symbol)
    {
        if (symbol.Name() == AstApi.InternalSymbolNameDefault &&
            (_flags & NodeBuilderFlags.UseAliasDefinedOutsideCurrentScope) == 0 &&
            ((_flags & NodeBuilderFlags.InInitialEntityName) == 0 ||
             symbol.Declarations() is not { Length: > 0 } ||
             (_enclosingDeclaration is not null &&
              !ReferenceEquals(
                  FindDefaultBindingContextForDisplay(symbol.Declarations()![0]),
                  FindDefaultBindingContextForDisplay(_enclosingDeclaration)))))
        {
            return "default";
        }

        Node[]? declarations = symbol.Declarations();
        if (declarations is { Length: > 0 })
        {
            for (int index = 0; index < declarations.Length; index++)
            {
                Node? name = AstApi.GetNameOfDeclaration(declarations[index]);
                if (name is null)
                {
                    continue;
                }

                if (name.Kind == Kind.ComputedPropertyName &&
                    (symbol.CheckFlags() & CheckFlags.Late) == 0 &&
                    _checker.ValueSymbolLinks.TryGet(symbol)?.GetNameType() is { } nameType &&
                    (nameType.Flags() & TypeFlags.StringOrNumberLiteral) != 0)
                {
                    string result = GetNameOfSymbolFromNameTypeForDisplay(symbol);
                    if (result.Length > 0)
                    {
                        return result;
                    }
                }

                return BinderApi.DeclarationNameToString(name);
            }

            Node declaration = declarations[0];
            if (declaration.Parent?.Kind == Kind.VariableDeclaration)
            {
                return BinderApi.DeclarationNameToString(
                    NodeAccessors.Name(declaration.Parent));
            }

            if (declaration.Kind is Kind.ClassExpression or Kind.FunctionExpression or Kind.ArrowFunction)
            {
                if ((_flags & NodeBuilderFlags.AllowAnonymousIdentifier) == 0)
                {
                    _encounteredError = true;
                }

                return declaration.Kind == Kind.ClassExpression
                    ? "(Anonymous class)"
                    : "(Anonymous function)";
            }
        }

        string nameTypeName = GetNameOfSymbolFromNameTypeForDisplay(symbol);
        if (nameTypeName.Length > 0)
        {
            return nameTypeName;
        }

        return AstApi.EscapeInternalSymbolName(symbol.Name());
    }

    private string GetNameOfSymbolFromNameTypeForDisplay(Symbol symbol)
    {
        Type? nameType = _checker.ValueSymbolLinks.TryGet(symbol)?.GetNameType();
        if (nameType is null)
        {
            return string.Empty;
        }

        if ((nameType.Flags() & TypeFlags.StringOrNumberLiteral) != 0)
        {
            bool isString = (nameType.Flags() & TypeFlags.StringLiteral) != 0;
            object value = isString
                ? Checker.GetStringLiteralValue(nameType)
                : Checker.GetNumberLiteralValue(nameType);
            string name = isString
                ? (string)value
                : Checker.ValueToString(value);
            if (!IsIdentifierTextForDisplay(name) && !JsNumber.IsNumericLiteralName(name))
            {
                return Checker.ValueToString(value);
            }

            if (JsNumber.IsNumericLiteralName(name) && name.StartsWith('-', StringComparison.Ordinal))
            {
                return "[" + name + "]";
            }

            return name;
        }

        if ((nameType.Flags() & TypeFlags.UniqueESSymbol) != 0)
        {
            Symbol? uniqueSymbol = nameType.SymbolValue
                ?? throw new InvalidOperationException("Unique symbol type has no symbol.");
            return "[" + GetNameOfSymbolAsWrittenForDisplay(uniqueSymbol) + "]";
        }

        return string.Empty;
    }

    private static Node? FindDefaultBindingContextForDisplay(Node? node)
    {
        while (node is not null &&
               node.Kind != Kind.SourceFile &&
               !AstApi.IsAmbientModule(node))
        {
            node = node.Parent;
        }

        return node;
    }

    private Symbol[] GetAccessibleSymbolChainForDisplay(
        Symbol symbol,
        SymbolFlags meaning,
        bool useOnlyExternalAliasing)
    {
        if (_enclosingDeclaration is null || IsPropertyOrMethodDeclarationSymbol(symbol))
        {
            return [];
        }

        Symbol? resolved = _checker.ResolveNameForDisplay(
            _enclosingDeclaration,
            symbol.Name(),
            meaning);
        if (resolved is null || !SymbolsReferToSameTarget(resolved, symbol))
        {
            return [];
        }

        if ((resolved.Flags() & SymbolFlags.Alias) != 0)
        {
            if (useOnlyExternalAliasing && !HasExternalModuleImportEqualsDeclaration(resolved))
            {
                return [];
            }

            return CanQualifySymbolForDisplay(resolved, meaning)
                ? [resolved]
                : [];
        }

        return CanQualifySymbolForDisplay(symbol, meaning)
            ? [symbol]
            : [];
    }

    private bool NeedsQualificationForDisplay(Symbol symbol, SymbolFlags meaning)
    {
        if (_enclosingDeclaration is null)
        {
            return false;
        }

        Symbol? resolved = _checker.ResolveNameForDisplay(
            _enclosingDeclaration,
            symbol.Name(),
            meaning);
        if (resolved is null)
        {
            return false;
        }

        Symbol? merged = _checker.GetMergedSymbolForDisplay(resolved) ?? resolved;
        if (ReferenceEquals(merged, _checker.GetMergedSymbolForDisplay(symbol) ?? symbol))
        {
            return false;
        }

        Symbol? resolvedAlias = (merged.Flags() & SymbolFlags.Alias) != 0
            ? _checker.GetResolvedSymbolForDisplay(merged)
            : null;
        Symbol symbolForFlags = resolvedAlias is not null
            ? _checker.GetMergedSymbolForDisplay(resolvedAlias) ?? resolvedAlias
            : merged;
        return (symbolForFlags.Flags() & meaning) != 0;
    }

    private bool CanQualifySymbolForDisplay(Symbol symbol, SymbolFlags meaning)
    {
        if (!NeedsQualificationForDisplay(symbol, meaning))
        {
            return true;
        }

        Symbol? parent = _checker.GetParentOfSymbolForDisplay(symbol);
        return parent is not null &&
               GetAccessibleSymbolChainForDisplay(
                   parent,
                   GetQualifiedLeftMeaningForDisplay(meaning),
                   useOnlyExternalAliasing:
                       (_flags & NodeBuilderFlags.UseOnlyExternalAliasing) != 0).Length > 0;
    }

    private Symbol[] GetContainersOfSymbolForDisplay(Symbol symbol, SymbolFlags meaning)
    {
        Symbol? container = _checker.GetParentOfSymbolForDisplay(symbol);
        if (container is not null && (symbol.Flags() & SymbolFlags.TypeParameter) == 0)
        {
            return GetWithAlternativeContainersForDisplay(container, symbol, meaning);
        }

        var candidates = new List<Symbol>();
        Node[]? declarations = symbol.Declarations();
        if (declarations is not null)
        {
            for (int index = 0; index < declarations.Length; index++)
            {
                Node declaration = declarations[index];
                Node? parent = declaration.Parent;
                if (parent is null || AstApi.IsAmbientModule(declaration))
                {
                    continue;
                }

                if (HasNonGlobalAugmentationExternalModuleSymbol(parent))
                {
                    Symbol? candidate = _checker.GetMergedSymbolForDisplay(
                        _checker.GetSymbolOfDeclarationForDisplay(parent));
                    if (candidate is not null && !candidates.Contains(candidate))
                    {
                        candidates.Add(candidate);
                    }
                }
            }
        }

        if (candidates.Count == 0)
        {
            return [];
        }

        return candidates.ToArray();
    }

    private Symbol[] GetWithAlternativeContainersForDisplay(
        Symbol container,
        Symbol symbol,
        SymbolFlags meaning)
    {
        _ = symbol;
        _ = meaning;
        return [container];
    }

    private Symbol? GetAliasForSymbolInContainerForDisplay(Symbol container, Symbol symbol)
    {
        if (ReferenceEquals(container, _checker.GetParentOfSymbolForDisplay(symbol)))
        {
            return symbol;
        }

        if (container.Exports()?.Get(AstApi.InternalSymbolNameExportEquals) is { } exportEquals &&
            SymbolsReferToSameTarget(exportEquals, symbol))
        {
            return container;
        }

        SymbolTable? exports = _checker.GetExportsOfSymbolForDisplay(container);
        if (exports is null)
        {
            return null;
        }

        Symbol? quick = exports.Get(symbol.Name());
        if (quick is not null &&
            IsIdentifierTextForDisplay(quick.Name()) &&
            SymbolsReferToSameTarget(quick, symbol))
        {
            return quick;
        }

        var candidates = new List<Symbol>();
        foreach ((string name, Symbol? exported) in exports.All())
        {
            if (exported is not null &&
                IsIdentifierTextForDisplay(name) &&
                SymbolsReferToSameTarget(exported, symbol))
            {
                candidates.Add(exported);
            }
        }

        if (candidates.Count == 0)
        {
            return null;
        }

        candidates.Sort((left, right) => _checker.CompareSymbolsForDisplay(left, right));
        return candidates[0];
    }

    private bool SymbolsReferToSameTarget(Symbol left, Symbol right)
    {
        Symbol? leftResolved = _checker.GetResolvedSymbolForDisplay(
            _checker.GetMergedSymbolForDisplay(left) ?? left);
        Symbol? rightResolved = _checker.GetResolvedSymbolForDisplay(
            _checker.GetMergedSymbolForDisplay(right) ?? right);
        leftResolved = _checker.GetMergedSymbolForDisplay(leftResolved) ?? leftResolved;
        rightResolved = _checker.GetMergedSymbolForDisplay(rightResolved) ?? rightResolved;
        return ReferenceEquals(leftResolved, rightResolved);
    }

    private bool IsTypeSymbolAccessibleForDisplay(Symbol? symbol)
    {
        if (symbol is null || _enclosingDeclaration is null)
        {
            return true;
        }

        return IsAnySymbolAccessibleForDisplay(symbol, symbol, SymbolFlags.Type);
    }

    private bool IsAnySymbolAccessibleForDisplay(
        Symbol symbol,
        Symbol initialSymbol,
        SymbolFlags meaning)
    {
        if (GetAccessibleSymbolChainForDisplay(
                symbol,
                meaning,
                useOnlyExternalAliasing: false).Length > 0)
        {
            return true;
        }

        Symbol[] containers = GetContainersOfSymbolForDisplay(symbol, meaning);
        if (containers.Length == 0)
        {
            return false;
        }

        SymbolFlags nextMeaning = ReferenceEquals(initialSymbol, symbol)
            ? GetQualifiedLeftMeaningForDisplay(meaning)
            : meaning;
        for (int index = 0; index < containers.Length; index++)
        {
            if (IsAnySymbolAccessibleForDisplay(containers[index], initialSymbol, nextMeaning))
            {
                return true;
            }
        }

        return false;
    }

    private static SymbolFlags GetQualifiedLeftMeaningForDisplay(SymbolFlags rightMeaning) =>
        rightMeaning == SymbolFlags.Value ? SymbolFlags.Value : SymbolFlags.Namespace;

    private static bool IsPropertyOrMethodDeclarationSymbol(Symbol symbol)
    {
        Node[]? declarations = symbol.Declarations();
        if (declarations is not { Length: > 0 })
        {
            return false;
        }

        for (int index = 0; index < declarations.Length; index++)
        {
            if (declarations[index].Kind is not (
                    Kind.PropertyDeclaration or
                    Kind.MethodDeclaration or
                    Kind.GetAccessor or
                    Kind.SetAccessor))
            {
                return false;
            }
        }

        return true;
    }

    private static bool HasExternalModuleImportEqualsDeclaration(Symbol symbol)
    {
        Node[]? declarations = symbol.Declarations();
        if (declarations is null)
        {
            return false;
        }

        for (int index = 0; index < declarations.Length; index++)
        {
            if (declarations[index].Kind == Kind.ImportEqualsDeclaration &&
                NodeCasts.AsImportEqualsDeclaration(declarations[index]).ModuleReference?.Kind ==
                    Kind.ExternalModuleReference)
            {
                return true;
            }
        }

        return false;
    }

    private static bool HasNonGlobalAugmentationExternalModuleSymbol(Symbol symbol)
    {
        Node[]? declarations = symbol.Declarations();
        if (declarations is null)
        {
            return false;
        }

        for (int index = 0; index < declarations.Length; index++)
        {
            Node declaration = declarations[index];
            if (AstApi.IsModuleWithStringLiteralName(declaration) ||
                (declaration.Kind == Kind.SourceFile &&
                 AstApi.IsExternalOrCommonJSModule((SourceFile)declaration)))
            {
                return true;
            }
        }

        return false;
    }

    private static bool HasNonGlobalAugmentationExternalModuleSymbol(Node declaration)
    {
        return AstApi.IsModuleWithStringLiteralName(declaration) ||
               (declaration.Kind == Kind.SourceFile &&
                AstApi.IsExternalOrCommonJSModule((SourceFile)declaration));
    }

    private bool ShouldExpandTypeForDisplay(Type type, bool isAlias)
    {
        if (_maxExpansionDepth < 0 ||
            !IsExpandableTypeForDisplay(type, isAlias) ||
            IsTypeOnStackForDisplay(type))
        {
            return false;
        }

        if (_depth < _maxExpansionDepth)
        {
            return true;
        }

        _canIncreaseExpansionDepth = true;
        return false;
    }

    private bool IsExpandableTypeForDisplay(Type type, bool isAlias)
    {
        if (isAlias)
        {
            return !_checker.IsLibSymbolForHoverVerbosityForDisplay(type.AliasValue?.Symbol());
        }

        Symbol? symbol = (type.ObjectFlags() & ObjectFlags.Reference) != 0
            ? type.Target()?.SymbolValue
            : type.SymbolValue;
        if (_checker.IsLibSymbolForHoverVerbosityForDisplay(symbol) ||
            _checker.IsTupleTypeForDisplay(type))
        {
            return false;
        }

        ObjectFlags objectFlags = type.ObjectFlags();
        if ((type.Flags() & TypeFlags.EnumLike) != 0 ||
            (objectFlags & (ObjectFlags.Reference | ObjectFlags.ClassOrInterface)) != 0)
        {
            return true;
        }

        return (objectFlags & ObjectFlags.Anonymous) != 0 &&
               type.SymbolValue is not null &&
               (type.SymbolValue.Flags() &
                (SymbolFlags.Class |
                 SymbolFlags.Enum |
                 SymbolFlags.ValueModule |
                 SymbolFlags.Function |
                 SymbolFlags.Method)) != 0;
    }

    private bool IsTypeOnStackForDisplay(Type type)
    {
        for (int index = 0; index < _typeStack.Count - 1; index++)
        {
            if (ReferenceEquals(_typeStack[index], type))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsIdentifierTextForDisplay(string text) =>
        ScannerUtilities.IsIdentifierText(text, LanguageVariant.Standard);

    private static bool IsReservedMemberName(string name) =>
        name.Length >= 2 &&
        name[0] == AstApi.InternalSymbolNamePrefix[0] &&
        name[1] != '@' &&
        name[1] != '#';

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
                    NodeBuilderFlags restoreFlags = _flags;
                    _flags |= NodeBuilderFlags.UseFullyQualifiedType;
                    try
                    {
                        for (int index = 0; index < entries.Count; index++)
                        {
                            (Type collisionType, int resultIndex) = entries[index];
                            result[resultIndex] = TypeToTypeNodeCore(collisionType)
                                ?? throw new InvalidOperationException(
                                    "Fully qualified collision recovery produced no type node.");
                        }
                    }
                    finally
                    {
                        _flags = restoreFlags;
                    }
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

}
