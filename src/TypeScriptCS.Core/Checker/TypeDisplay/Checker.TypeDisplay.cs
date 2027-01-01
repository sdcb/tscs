// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: internal/checker/printer.go (TypeToString, typeToString,
// toNodeBuilderFlags, TypeToStringEx, typeToStringEx), internal/checker/printer.go
// (formatUnionTypes), and internal/checker/nodebuilderimpl.go
// (defaultMaximumTruncationLength, noTruncationMaximumTruncationLength).
// Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: ports the basic typeToString pipeline for
// primitive, literal, union, intersection, array, and tuple types. It retains
// upstream serialization-depth protection, UTF-8 byte limits, flag mapping,
// writer configuration, and printer comment policy. Object, symbol, and alias
// serialization dependencies outside this slice fail explicitly.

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
    private const int MaxSerializationLevel = 2;
    private const int DefaultMaximumTruncationLength = 160;
    private const int NoTruncationMaximumTruncationLength = 1_000_000;

    private int _typeDisplaySerializationLevel;
    private TypeDisplayNodeBuilder? _typeDisplayNodeBuilder;

    /// <summary>
    /// Mirrors the checker-side NoErrorTruncation option for callers that have
    /// not attached a full CompilerOptions instance to this checker slice.
    /// </summary>
    internal Tristate CompilerNoErrorTruncation = Tristate.TSUnknown;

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
        if (_typeDisplaySerializationLevel >= MaxSerializationLevel)
        {
            return "?";
        }

        string newLine = (flags & TypeFormatFlags.MultilineObjectLiterals) != 0 ? "\n" : string.Empty;
        EmitTextWriter writer = WriterImpl.NewTextWriter(newLine, 0);
        bool noTruncation =
            ((vc is null || vc.MaxTruncationLength == 0) && CompilerNoErrorTruncation == Tristate.TSTrue) ||
            (flags & TypeFormatFlags.NoTruncation) != 0;
        NodeBuilderFlags combinedFlags =
            (NodeBuilderFlags)((uint)flags & (uint)TypeFormatFlags.NodeBuilderFlagsMask) |
            NodeBuilderFlags.IgnoreErrors;
        if (noTruncation)
        {
            combinedFlags |= NodeBuilderFlags.NoTruncation;
        }

        TypeDisplayNodeBuilder nodeBuilder = GetTypeDisplayNodeBuilder();
        _typeDisplaySerializationLevel++;
        Node? typeNode;
        try
        {
            typeNode = nodeBuilder.TypeToTypeNode(type, enclosingDeclaration, combinedFlags, vc);
        }
        finally
        {
            _typeDisplaySerializationLevel--;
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
