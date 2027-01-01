// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: internal/checker/checker.go (type allocation helpers),
// internal/checker/utilities.go (ValueToString), and internal/printer/utilities.go
// (EscapeString for the default double-quoted literal form).
// Apache-2.0 modifications: establishes the partial Checker type-allocation contract;
// allocation order, identity, flag masking, and 32-bit counter wrap are preserved.

using System;
using System.Globalization;
using System.Text;
using TypeScriptCS.Ast;
using TypeScriptCS.JsNum;

namespace TypeScriptCS.Checker;

internal partial class Checker
{
    /// <summary>Counts allocated types; exposed across checker partial slices.</summary>
    internal uint TypeCount;

    /// <summary>Initializes one concrete type object after incrementing the checker type counter.</summary>
    internal Type NewType(TypeFlags flags, ObjectFlags objectFlags, Type type, TypeKind kind)
    {
        unchecked
        {
            TypeCount++;
        }

        type.FlagsValue = flags;
        type.ObjectFlagsValue = objectFlags &
            ~(ObjectFlags.CouldContainTypeVariablesComputed |
              ObjectFlags.CouldContainTypeVariables |
              ObjectFlags.MembersResolved);
        type.IdValue = new TypeId(TypeCount);
        type.KindValue = kind;
        type.CheckerValue = this;
        return type;
    }

    /// <summary>Creates an intrinsic type with no object flags.</summary>
    internal Type NewIntrinsicType(TypeFlags flags, string intrinsicName)
    {
        return NewIntrinsicTypeEx(flags, intrinsicName, ObjectFlags.None);
    }

    /// <summary>Creates an intrinsic type with explicit object flags.</summary>
    internal Type NewIntrinsicTypeEx(TypeFlags flags, string intrinsicName, ObjectFlags objectFlags)
    {
        var data = new IntrinsicType();
        data.IntrinsicNameData = intrinsicName;
        return NewType(flags, objectFlags, data.AsType(), TypeKind.Intrinsic);
    }

    /// <summary>Creates a literal type and assigns its regular version.</summary>
    internal Type NewLiteralType(TypeFlags flags, object? value, Type? regularType)
    {
        var data = new LiteralType();
        data.ValueData = value;
        Type type = NewType(flags, ObjectFlags.None, data.AsType(), TypeKind.Literal);
        if (regularType is not null)
        {
            data.RegularTypeData = regularType;
        }
        else
        {
            data.RegularTypeData = type;
        }

        return type;
    }

    /// <summary>Creates a unique symbol type and attaches its symbol after initialization.</summary>
    internal Type NewUniqueESSymbolType(Symbol? symbol, string name)
    {
        var data = new UniqueESSymbolType();
        data.NameData = name;
        Type type = NewType(
            TypeFlags.UniqueESSymbol,
            ObjectFlags.None,
            data.AsType(),
            TypeKind.UniqueESSymbol);
        type.SymbolValue = symbol;
        return type;
    }

    /// <summary>Creates the concrete object type selected by object flags.</summary>
    internal Type NewObjectType(ObjectFlags objectFlags, Symbol? symbol)
    {
        Type type;
        TypeKind kind;
        if ((objectFlags & ObjectFlags.ClassOrInterface) != 0)
        {
            type = new InterfaceType().AsType();
            kind = TypeKind.Interface;
        }
        else if ((objectFlags & ObjectFlags.Tuple) != 0)
        {
            type = new TupleType().AsType();
            kind = TypeKind.Tuple;
        }
        else if ((objectFlags & ObjectFlags.Reference) != 0)
        {
            type = new TypeReference().AsType();
            kind = TypeKind.TypeReference;
        }
        else if ((objectFlags & ObjectFlags.Mapped) != 0)
        {
            type = new MappedType().AsType();
            kind = TypeKind.Mapped;
        }
        else if ((objectFlags & ObjectFlags.ReverseMapped) != 0)
        {
            type = new ReverseMappedType().AsType();
            kind = TypeKind.ReverseMapped;
        }
        else if ((objectFlags & ObjectFlags.EvolvingArray) != 0)
        {
            type = new EvolvingArrayType().AsType();
            kind = TypeKind.EvolvingArray;
        }
        else if ((objectFlags & ObjectFlags.InstantiationExpressionType) != 0)
        {
            type = new InstantiationExpressionType().AsType();
            kind = TypeKind.InstantiationExpression;
        }
        else if ((objectFlags & ObjectFlags.Anonymous) != 0)
        {
            type = new ObjectType().AsType();
            kind = TypeKind.Object;
        }
        else
        {
            throw new InvalidOperationException("Unhandled case in newObjectType");
        }

        NewType(TypeFlags.Object, objectFlags, type, kind);
        type.SymbolValue = symbol;
        return type;
    }

    /// <summary>Creates a type parameter with its symbol initialized after the common header.</summary>
    internal Type NewTypeParameter(Symbol? symbol)
    {
        Type type = NewType(
            TypeFlags.TypeParameter,
            ObjectFlags.None,
            new TypeParameter().AsType(),
            TypeKind.TypeParameter);
        type.SymbolValue = symbol;
        return type;
    }

    /// <summary>Creates a union type that owns a shallow copy of its constituent slice.</summary>
    internal Type NewUnionType(ObjectFlags objectFlags, Type[]? types)
    {
        var data = new UnionType();
        data.TypesData = CloneTypeList(types);
        return NewType(TypeFlags.Union, objectFlags, data.AsType(), TypeKind.Union);
    }

    /// <summary>Creates an intersection type that owns a shallow copy of its constituent slice.</summary>
    internal Type NewIntersectionType(ObjectFlags objectFlags, Type[]? types)
    {
        var data = new IntersectionType();
        data.TypesData = CloneTypeList(types);
        return NewType(TypeFlags.Intersection, objectFlags, data.AsType(), TypeKind.Intersection);
    }

    /// <summary>Creates an indexed-access type.</summary>
    internal Type NewIndexedAccessType(Type objectType, Type indexType, AccessFlags accessFlags)
    {
        var data = new IndexedAccessType();
        data.ObjectTypeData = objectType;
        data.IndexTypeData = indexType;
        data.AccessFlags = accessFlags;
        return NewType(
            TypeFlags.IndexedAccess,
            ObjectFlags.None,
            data.AsType(),
            TypeKind.IndexedAccess);
    }

    /// <summary>Creates an index type.</summary>
    internal Type NewIndexType(Type target, IndexFlags indexFlags)
    {
        var data = new IndexType();
        data.TargetData = target;
        data.IndexFlags = indexFlags;
        return NewType(TypeFlags.Index, ObjectFlags.None, data.AsType(), TypeKind.Index);
    }

    /// <summary>Creates a template literal type, retaining the supplied slices.</summary>
    internal Type NewTemplateLiteralType(string[]? texts, Type[]? types)
    {
        var data = new TemplateLiteralType();
        data.TextsData = texts;
        data.TypesData = types;
        return NewType(
            TypeFlags.TemplateLiteral,
            ObjectFlags.None,
            data.AsType(),
            TypeKind.TemplateLiteral);
    }

    /// <summary>Creates a string mapping type and assigns its symbol after initialization.</summary>
    internal Type NewStringMappingType(Symbol? symbol, Type target)
    {
        var data = new StringMappingType();
        data.TargetData = target;
        Type type = NewType(
            TypeFlags.StringMapping,
            ObjectFlags.None,
            data.AsType(),
            TypeKind.StringMapping);
        type.SymbolValue = symbol;
        return type;
    }

    /// <summary>Creates a substitution type.</summary>
    internal Type NewSubstitutionType(Type baseType, Type constraint)
    {
        var data = new SubstitutionType();
        data.BaseTypeData = baseType;
        data.Constraint = constraint;
        return NewType(
            TypeFlags.Substitution,
            ObjectFlags.None,
            data.AsType(),
            TypeKind.Substitution);
    }

    private static Type[]? CloneTypeList(Type[]? types) =>
        types is null || types.Length == 0 ? null : (Type[])types.Clone();

    /// <summary>Formats a literal value following the upstream ValueToString switch.</summary>
    internal static string ValueToString(object? value)
    {
        switch (value)
        {
            case string text:
                return "\"" + EscapeString(text, '"') + "\"";
            case Number number:
                return number.ToString();
            case bool boolean:
                return boolean ? "true" : "false";
            case PseudoBigInt bigInt:
                return bigInt.ToString() + "n";
            default:
                throw new InvalidOperationException("unhandled value type in valueToString");
        }
    }

    /// <summary>Escapes a JS string literal body using the upstream default printer rules.</summary>
    private static string EscapeString(string value, char quoteChar)
    {
        var builder = new StringBuilder(value.Length + 2);
        int position = 0;
        int index = 0;
        while (index < value.Length)
        {
            int codePoint;
            int size;
            if (char.IsHighSurrogate(value[index]) &&
                index + 1 < value.Length &&
                char.IsLowSurrogate(value[index + 1]))
            {
                codePoint = char.ConvertToUtf32(value[index], value[index + 1]);
                size = 2;
            }
            else
            {
                codePoint = value[index];
                size = 1;
            }

            bool escape = codePoint is >= 0xD800 and <= 0xDFFF;
            switch (codePoint)
            {
                case '\\':
                    escape = true;
                    break;
                case '$':
                    escape = quoteChar == '`' && index + 1 < value.Length && value[index + 1] == '{';
                    break;
                case '\u2028':
                case '\u2029':
                case '\u0085':
                case '\r':
                case '\n':
                    escape = true;
                    break;
                default:
                    if (codePoint == quoteChar || codePoint <= 0x1F)
                    {
                        escape = true;
                    }

                    break;
            }

            if (escape)
            {
                if (position < index)
                {
                    builder.Append(value, position, index - position);
                }

                AppendEscapedCodePoint(builder, codePoint, value, index);
                position = index + size;
            }

            index += size;
        }

        if (position < index)
        {
            builder.Append(value, position, index - position);
        }

        return builder.ToString();
    }

    private static void AppendEscapedCodePoint(
        StringBuilder builder,
        int codePoint,
        string source,
        int index)
    {
        switch (codePoint)
        {
            case '\t':
                builder.Append("\\t");
                break;
            case '\v':
                builder.Append("\\v");
                break;
            case '\f':
                builder.Append("\\f");
                break;
            case '\b':
                builder.Append("\\b");
                break;
            case '\r':
                builder.Append("\\r");
                break;
            case '\n':
                builder.Append("\\n");
                break;
            case '\\':
                builder.Append("\\\\");
                break;
            case '"':
                builder.Append("\\\"");
                break;
            case '\'':
                builder.Append("\\'");
                break;
            case '`':
                builder.Append("\\`");
                break;
            case '$':
                builder.Append("\\$");
                break;
            case '\u2028':
                builder.Append("\\u2028");
                break;
            case '\u2029':
                builder.Append("\\u2029");
                break;
            case '\u0085':
                builder.Append("\\u0085");
                break;
            case 0:
                if (index + 1 < source.Length && source[index + 1] is >= '0' and <= '9')
                {
                    builder.Append("\\x00");
                }
                else
                {
                    builder.Append("\\0");
                }

                break;
            default:
                builder.Append("\\u")
                    .Append(codePoint.ToString("X4", CultureInfo.InvariantCulture));
                break;
        }
    }
}
