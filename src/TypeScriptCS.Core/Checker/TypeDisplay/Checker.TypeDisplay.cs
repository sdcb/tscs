// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: internal/checker/printer.go (TypeToString, typeToString,
// toNodeBuilderFlags, TypeToStringEx, typeToStringEx, formatUnionTypes),
// internal/checker/nodebuilderimpl.go (typeToTypeNode, symbolToTypeNode,
// typeReferenceToTypeNode, createAccessFromSymbolChain,
// getNameOfSymbolAsWritten, appendReferenceToType,
// defaultMaximumTruncationLength, noTruncationMaximumTruncationLength,
// createAnonymousTypeNode, createAnonymousTypeNodeEx),
// internal/checker/symbolaccessibility.go (accessible symbol chains and
// qualification), and internal/checker/checker.go (symbol and alias lookup).
// Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: ports the typeToString pipeline for primitive,
// literal, union, intersection, alias, named/generic reference, array, tuple,
// and basic anonymous object types, including simple object-literal and
// binding-pattern property declarations. It retains upstream serialization-depth
// protection, UTF-8 byte limits, flag mapping, writer configuration, printer
// comment policy, alias expansion controls, and qualified-name collision
// recovery. SerializationLevel is shared with Checker/Diagnostics,
// CompilerOptions with Checker/Program, and checker links with the mainline
// symbol, type, and object slices. Import-type module specifier generation,
// late-bound symbol forms, signatures, mapped types, and other serialization
// dependencies outside this slice fail explicitly.

using System;
using System.Text;
using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.Printer.Emit;
using TypeScriptCS.Printer.Writer;
using AstApi = TypeScriptCS.Ast.Ast;
using PrinterImpl = TypeScriptCS.Printer.Emit.Printer;
using WriterImpl = TypeScriptCS.Printer.Writer.TextWriter;

namespace TypeScriptCS.Checker;

internal partial class Checker
{
    private const int DefaultMaximumTruncationLength = 160;
    private const int NoTruncationMaximumTruncationLength = 1_000_000;

    private TypeDisplayNodeBuilder? _typeDisplayNodeBuilder;

    /// <summary>Returns the basic display string for a checker type.</summary>
    internal string TypeToString(Type? type) =>
        TypeToStringEx(
            type,
            null,
            TypeFormatFlags.AllowUniqueESSymbolType | TypeFormatFlags.UseAliasDefinedOutsideCurrentScope,
            null);

    /// <summary>Returns a type display string with explicit format flags and verbosity state.</summary>
    internal string TypeToStringEx(
        Type? type,
        Node? enclosingDeclaration,
        TypeFormatFlags flags,
        VerbosityContext? vc)
    {
        if (SerializationLevel >= MaxSerializationLevel)
        {
            return "?";
        }

        string newLine = (flags & TypeFormatFlags.MultilineObjectLiterals) != 0 ? "\n" : string.Empty;
        EmitTextWriter writer = WriterImpl.NewTextWriter(newLine, 0);
        bool noTruncation =
            ((vc is null || vc.MaxTruncationLength == 0) &&
             CompilerOptions?.NoErrorTruncation == Tristate.TSTrue) ||
            (flags & TypeFormatFlags.NoTruncation) != 0;
        NodeBuilderFlags combinedFlags =
            (NodeBuilderFlags)((uint)flags & (uint)TypeFormatFlags.NodeBuilderFlagsMask) |
            NodeBuilderFlags.IgnoreErrors;
        if (noTruncation)
        {
            combinedFlags |= NodeBuilderFlags.NoTruncation;
        }

        TypeDisplayNodeBuilder nodeBuilder = GetTypeDisplayNodeBuilder();
        SerializationLevel++;
        Node? typeNode;
        try
        {
            typeNode = nodeBuilder.TypeToTypeNode(type, enclosingDeclaration, combinedFlags, vc);
        }
        finally
        {
            SerializationLevel--;
        }

        if (typeNode is null)
        {
            throw new InvalidOperationException("should always get typenode");
        }

        // The unresolved type gets a synthesized comment on `any` to hint to users
        // that it is not a plain any. Otherwise comments are stripped.
        PrinterImpl printer = ReferenceEquals(type, UnresolvedType)
            ? PrinterImpl.NewPrinter(new PrinterOptions(), new PrintHandlers(), nodeBuilder.EmitContext)
            : PrinterImpl.NewPrinter(
                new PrinterOptions { RemoveComments = true },
                new PrintHandlers(),
                nodeBuilder.EmitContext);
        SourceFile? sourceFile = enclosingDeclaration is not null
            ? AstApi.GetSourceFileOfNode(enclosingDeclaration)
            : null;
        printer.WriteTypeDisplay(typeNode, sourceFile, writer);
        string result = writer.ToString() ?? string.Empty;

        int maxLength = DefaultMaximumTruncationLength * 2;
        if (vc is not null && vc.MaxTruncationLength > 0)
        {
            maxLength = vc.MaxTruncationLength * 10;
        }

        if (noTruncation)
        {
            maxLength = NoTruncationMaximumTruncationLength * 2;
        }

        if (maxLength > 0 && result.Length != 0 && Encoding.UTF8.GetByteCount(result) >= maxLength)
        {
            if (vc is not null)
            {
                vc.Truncated = true;
            }

            return TruncateUtf8(result, maxLength - 3) + "...";
        }

        return result;
    }

    /// <summary>Constructs a basic type node using the upstream public wrapper semantics.</summary>
    internal Node? TypeToTypeNode(Type? type, Node? enclosingDeclaration, NodeBuilderFlags flags)
    {
        flags &= ~(NodeBuilderFlags.WriteTypeArgumentsOfSignature |
                   NodeBuilderFlags.UseInstantiationExpressions);
        var nodeBuilder = new TypeDisplayNodeBuilder(this, new EmitContext());
        return nodeBuilder.TypeToTypeNode(type, enclosingDeclaration, flags, null);
    }

    private TypeDisplayNodeBuilder GetTypeDisplayNodeBuilder()
    {
        return _typeDisplayNodeBuilder ??= new TypeDisplayNodeBuilder(this, new EmitContext());
    }

    /// <summary>Returns whether a type is an anonymous object handled by basic object display.</summary>
    internal static bool IsAnonymousObjectTypeForDisplay(Type type) =>
        (type.Flags() & TypeFlags.Object) != 0 &&
        type.Kind() == TypeKind.Object &&
        (type.ObjectFlags() & ObjectFlags.Anonymous) != 0;

    /// <summary>
    /// Resolves an anonymous object through the shared ObjectTypes member query and
    /// validates the empty-object or basic-property subset owned by TypeDisplay.
    /// Unresolved null-symbol allocations are rejected instead of being treated as empty.
    /// </summary>
    internal bool TryResolveSupportedAnonymousObjectForDisplay(
        Type type,
        out StructuredType? resolved,
        out string? unsupportedBranch)
    {
        resolved = null;
        unsupportedBranch = null;
        if (!IsAnonymousObjectTypeForDisplay(type))
        {
            return false;
        }

        const ObjectFlags unsupportedFlags =
            ObjectFlags.Instantiated |
            ObjectFlags.Mapped |
            ObjectFlags.ReverseMapped |
            ObjectFlags.EvolvingArray |
            ObjectFlags.JsxAttributes |
            ObjectFlags.ObjectLiteralPatternWithComputedProperties |
            ObjectFlags.JSLiteral |
            ObjectFlags.ContainsSpread |
            ObjectFlags.ObjectRestType |
            ObjectFlags.InstantiationExpressionType |
            ObjectFlags.SingleSignatureType;
        if ((type.ObjectFlags() & unsupportedFlags) != 0 || type.AliasValue is not null)
        {
            unsupportedBranch =
                "Structured anonymous object display requires member and signature services outside Checker/TypeDisplay.";
            return false;
        }

        Symbol? symbol = type.SymbolValue;
        if (symbol is null)
        {
            if ((type.ObjectFlags() & ObjectFlags.MembersResolved) == 0)
            {
                unsupportedBranch =
                    "Unresolved anonymous object display requires a type-literal symbol or resolved members.";
                return false;
            }
        }
        else
        {
            SymbolFlags symbolFlags = symbol.Flags();
            if ((symbolFlags & SymbolFlags.TypeLiteral) == 0 &&
                ((symbolFlags & SymbolFlags.ObjectLiteral) == 0 ||
                 (type.ObjectFlags() & ObjectFlags.MembersResolved) == 0))
            {
                unsupportedBranch =
                    "Anonymous function, class, enum, and module display requires symbol and signature services outside Checker/TypeDisplay.";
                return false;
            }

            if ((symbolFlags & SymbolFlags.TypeLiteral) != 0 &&
                GetMembersOfSymbol(symbol) is null)
            {
                unsupportedBranch =
                    "Anonymous type-literal display requires a resolved member table.";
                return false;
            }
        }

        resolved = ResolveStructuredTypeMembers(type);
        if ((resolved.CallSignatures()?.Length ?? 0) != 0 ||
            (resolved.ConstructSignatures()?.Length ?? 0) != 0 ||
            (resolved.GetIndexInfos()?.Length ?? 0) != 0)
        {
            unsupportedBranch =
                "Anonymous object signature and index display requires signature serialization outside Checker/TypeDisplay.";
            return false;
        }

        Symbol[]? properties = resolved.GetProperties();
        if (properties is not null)
        {
            for (int index = 0; index < properties.Length; index++)
            {
                if (!IsSupportedBasicPropertyForDisplay(properties[index], out unsupportedBranch))
                {
                    return false;
                }
            }
        }

        return true;
    }

    private bool IsSupportedBasicPropertyForDisplay(Symbol symbol, out string? unsupportedBranch)
    {
        unsupportedBranch = null;
        const SymbolFlags allowedFlags =
            SymbolFlags.Property | SymbolFlags.Optional | SymbolFlags.Transient;
        SymbolFlags flags = symbol.Flags();
        if ((flags & SymbolFlags.Property) == 0 || (flags & ~allowedFlags) != 0)
        {
            unsupportedBranch =
                "Anonymous object methods, accessors, and non-property members require signature serialization outside Checker/TypeDisplay.";
            return false;
        }

        if ((symbol.CheckFlags() & ~CheckFlags.Readonly) != 0)
        {
            unsupportedBranch =
                "Synthetic or reverse-mapped anonymous object properties require relation or mapped-type services outside Checker/TypeDisplay.";
            return false;
        }

        if (IsLateBoundName(symbol.Name()) ||
            ValueSymbolLinks.TryGet(symbol)?.GetNameType() is not null)
        {
            unsupportedBranch =
                "Computed anonymous object property names require symbol-chain services outside Checker/TypeDisplay.";
            return false;
        }

        Node[]? declarations = symbol.Declarations();
        if (declarations is not null)
        {
            for (int index = 0; index < declarations.Length; index++)
            {
                Node declaration = declarations[index];
                if (declaration.Kind is not (
                        Kind.PropertySignature or
                        Kind.PropertyDeclaration or
                        Kind.PropertyAssignment or
                        Kind.ShorthandPropertyAssignment or
                        Kind.BindingElement))
                {
                    unsupportedBranch =
                        "Anonymous object property declarations outside basic property signatures require checker services outside Checker/TypeDisplay.";
                    return false;
                }

                Node? name = NodeAccessors.Name(declaration);
                if (name is null ||
                    name.Kind is not (Kind.Identifier or Kind.StringLiteral or Kind.NumericLiteral))
                {
                    unsupportedBranch =
                        "Computed or private anonymous object property names require symbol-chain services outside Checker/TypeDisplay.";
                    return false;
                }
            }
        }

        return true;
    }

    internal Symbol? GetMergedSymbolForDisplay(Symbol? symbol) => GetMergedSymbol(symbol);

    internal Symbol? GetResolvedSymbolForDisplay(Symbol? symbol) => ResolveSymbolEx(symbol, dontResolveAlias: false);

    internal Symbol? GetParentOfSymbolForDisplay(Symbol symbol)
    {
        Symbol? parent = symbol.Parent();
        return parent is null
            ? null
            : GetMergedSymbol(GetLateBoundSymbol(parent));
    }

    internal Symbol? GetSymbolOfDeclarationForDisplay(Node declaration) =>
        GetSymbolOfDeclaration(declaration);

    internal SymbolTable? GetExportsOfSymbolForDisplay(Symbol symbol) =>
        GetExportsOfSymbolInternal(symbol);

    internal Symbol? ResolveNameForDisplay(Node location, string name, SymbolFlags meaning) =>
        ResolveName(
            location,
            name,
            meaning,
            nameNotFoundMessage: null,
            isUse: false,
            excludeGlobals: false);

    internal Type? GetDefaultFromTypeParameterForDisplay(Type typeParameter) =>
        GetDefaultFromTypeParameter(typeParameter);

    internal bool IsTupleTypeForDisplay(Type type) => IsTupleType(type);

    internal int CompareSymbolsForDisplay(Symbol? left, Symbol? right) =>
        CompareSymbols(left, right);

    internal bool IsLibSymbolForHoverVerbosityForDisplay(Symbol? symbol)
    {
        if (symbol is null || Program is null)
        {
            return false;
        }

        Node[]? declarations = symbol.Declarations();
        if (declarations is null)
        {
            return false;
        }

        for (int index = 0; index < declarations.Length; index++)
        {
            SourceFile? sourceFile = AstApi.GetSourceFileOfNode(declarations[index]);
            if (sourceFile is null)
            {
                continue;
            }

            foreach (TypeScriptCS.Compiler.Graph.ProgramGraphNode node in Program.Graph.Files)
            {
                if (ReferenceEquals(node.SourceFile, sourceFile) && node.IsDefaultLib)
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static string TruncateUtf8(string value, int byteCount)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(value);
        if (byteCount <= 0)
        {
            return string.Empty;
        }

        int boundary = byteCount;
        while (boundary > 0 && (bytes[boundary] & 0xC0) == 0x80)
        {
            boundary--;
        }

        if (boundary != byteCount)
        {
            throw new InvalidOperationException(
                "type display truncation split a non-ASCII UTF-8 scalar; upstream returns non-UTF-8 bytes that cannot be represented by System.String.");
        }

        return Encoding.UTF8.GetString(bytes, 0, boundary);
    }

    internal Type? GetNonDistributedTypeParameterForDisplay(Type type)
    {
        if ((type.Flags() & TypeFlags.TypeParameter) != 0 && type.AsTypeParameter().IsDistributed)
        {
            return type.AsTypeParameter().Constraint;
        }

        return type;
    }

    internal Type GetReducedTypeForDisplay(Type type)
    {
        TypeFlags flags = type.Flags();
        if ((flags & (TypeFlags.Union | TypeFlags.Intersection)) == 0)
        {
            return type;
        }

        if ((flags & TypeFlags.Union) != 0)
        {
            if ((type.ObjectFlags() & ObjectFlags.ContainsIntersections) != 0)
            {
                UnionType union = type.AsUnionType();
                if (union.ResolvedReducedType is not null)
                {
                    return union.ResolvedReducedType;
                }

                throw new NotSupportedException(
                    "Union reduction of intersections requires discriminant property resolution outside Checker/TypeDisplay.");
            }

            return type;
        }

        if ((type.ObjectFlags() & ObjectFlags.IsNeverIntersectionComputed) != 0)
        {
            return (type.ObjectFlags() & ObjectFlags.IsNeverIntersection) != 0
                ? RequireInitializedType(NeverType, nameof(NeverType))
                : type;
        }

        throw new NotSupportedException(
            "Intersection display reduction requires property or relation services outside Checker/TypeDisplay.");
    }

    internal Type[] FormatUnionTypesForDisplay(Type[]? types, bool expandingEnum)
    {
        var result = new System.Collections.Generic.List<Type>();
        TypeFlags flags = TypeFlags.None;
        Type[] source = types ?? [];
        for (int index = 0; index < source.Length; index++)
        {
            Type type = source[index];
            flags |= type.Flags();
            if ((type.Flags() & TypeFlags.Nullable) == 0)
            {
                if ((type.Flags() & TypeFlags.BooleanLiteral) != 0 ||
                    (!expandingEnum && (type.Flags() & TypeFlags.EnumLike) != 0))
                {
                    Type baseType;
                    if ((type.Flags() & TypeFlags.BooleanLiteral) != 0)
                    {
                        baseType = RequireInitializedType(BooleanType, nameof(BooleanType));
                    }
                    else
                    {
                        throw new NotSupportedException(
                            "Enum-like union display requires declared-enum base-type resolution outside Checker/TypeDisplay.");
                    }

                    if ((baseType.Flags() & TypeFlags.Union) != 0)
                    {
                        Type[] baseTypes = baseType.AsUnionType().TypesData ?? [];
                        int count = baseTypes.Length;
                        if (index + count <= source.Length &&
                            ReferenceEquals(
                                GetRegularTypeOfLiteralType(source[index + count - 1]),
                                GetRegularTypeOfLiteralType(baseTypes[count - 1])))
                        {
                            result.Add(baseType);
                            index += count - 1;
                            continue;
                        }
                    }
                }

                result.Add(type);
            }
        }

        if ((flags & TypeFlags.Null) != 0)
        {
            result.Add(RequireInitializedType(NullType, nameof(NullType)));
        }

        if ((flags & TypeFlags.Undefined) != 0)
        {
            result.Add(RequireInitializedType(UndefinedType, nameof(UndefinedType)));
        }

        return result.ToArray();
    }

    internal Type RemoveMissingTypeForDisplay(Type type, bool isOptional) =>
        RemoveMissingType(type, isOptional);
}
