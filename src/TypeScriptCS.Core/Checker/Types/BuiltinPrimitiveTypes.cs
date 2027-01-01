// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream file: internal/checker/checker.go (primitive initialization, literal
// interning, fresh/regular literal handling, and widening basics).
// Apache-2.0 modifications: ported checker primitive singletons and caches;
// identity, allocation order, NaN special-casing, and nil-versus-empty behavior
// are preserved for TypeScriptCS.

using System;
using System.Collections.Generic;
using TypeScriptCS.Ast;
using TypeScriptCS.JsNum;

namespace TypeScriptCS.Checker;

/// <summary>Identifies an enum literal by enum symbol and underlying string or number value.</summary>
internal readonly record struct EnumLiteralKey(Symbol? EnumSymbol, object Value);

internal partial class Checker
{
    /// <summary>Whether strict null checking affects widening singletons and unions.</summary>
    internal bool StrictNullChecks;

    /// <summary>Whether missing optional properties differ from undefined.</summary>
    internal bool ExactOptionalPropertyTypes;

    /// <summary>Interned string literal types keyed by exact string value.</summary>
    internal Dictionary<string, Type>? StringLiteralTypes;

    /// <summary>Interned finite number literal types keyed by numeric value.</summary>
    internal Dictionary<Number, Type>? NumberLiteralTypes;

    /// <summary>Dedicated NaN literal cache because Go map keys treat NaN as always unequal.</summary>
    internal Type? NaNType;

    /// <summary>Interned bigint literal types keyed by canonical pseudo-bigint value.</summary>
    internal Dictionary<PseudoBigInt, Type>? BigIntLiteralTypes;

    /// <summary>Interned non-NaN enum literal types keyed by enum symbol and value.</summary>
    internal Dictionary<EnumLiteralKey, Type>? EnumLiteralTypes;

    /// <summary>Interned NaN enum literal types keyed by enum symbol reference.</summary>
    internal Dictionary<Symbol, Type>? EnumNaNLiteralTypes;

    private Type? _enumNaNNilLiteralType;

    // Built-in primitive singleton fields follow the upstream declaration order.
    internal Type? AnyType;
    internal Type? AutoType;
    internal Type? WildcardType;
    internal Type? BlockedStringType;
    internal Type? ErrorType;
    internal Type? UnresolvedType;
    internal Type? NonInferrableAnyType;
    internal Type? IntrinsicMarkerType;
    internal Type? UnknownType;
    internal Type? UndefinedType;
    internal Type? UndefinedWideningType;
    internal Type? MissingType;
    internal Type? UndefinedOrMissingType;
    internal Type? OptionalType;
    internal Type? NullType;
    internal Type? NullWideningType;
    internal Type? StringType;
    internal Type? NumberType;
    internal Type? BigIntType;
    internal Type? RegularFalseType;
    internal Type? FalseType;
    internal Type? RegularTrueType;
    internal Type? TrueType;
    internal Type? BooleanType;
    internal Type? ESSymbolType;
    internal Type? VoidType;
    internal Type? NeverType;
    internal Type? SilentNeverType;
    internal Type? ImplicitNeverType;
    internal Type? UnreachableNeverType;
    internal Type? NonPrimitiveType;
    internal Type? UniqueLiteralType;
    internal Type? EmptyStringType;
    internal Type? ZeroType;
    internal Type? ZeroBigIntType;

    /// <summary>
    /// Initializes the primitive singleton set and literal caches in upstream order.
    /// Composite union, template-literal, anonymous-object, and signature built-ins
    /// remain owned by their corresponding checker slices.
    /// </summary>
    internal void InitializePrimitiveTypes()
    {
        StringLiteralTypes = new Dictionary<string, Type>(StringComparer.Ordinal);
        NumberLiteralTypes = new Dictionary<Number, Type>();
        BigIntLiteralTypes = new Dictionary<PseudoBigInt, Type>();
        EnumLiteralTypes = new Dictionary<EnumLiteralKey, Type>();
        EnumNaNLiteralTypes = new Dictionary<Symbol, Type>();

        AnyType = NewIntrinsicType(TypeFlags.Any, "any");
        AutoType = NewIntrinsicTypeEx(TypeFlags.Any, "any", ObjectFlags.NonInferrableType);
        WildcardType = NewIntrinsicType(TypeFlags.Any, "any");
        BlockedStringType = NewIntrinsicType(TypeFlags.Any, "any");
        ErrorType = NewIntrinsicType(TypeFlags.Any, "error");
        UnresolvedType = NewIntrinsicType(TypeFlags.Any, "unresolved");
        NonInferrableAnyType = NewIntrinsicTypeEx(
            TypeFlags.Any,
            "any",
            ObjectFlags.ContainsWideningType);
        IntrinsicMarkerType = NewIntrinsicType(TypeFlags.Any, "intrinsic");
        UnknownType = NewIntrinsicType(TypeFlags.Unknown, "unknown");
        UndefinedType = NewIntrinsicType(TypeFlags.Undefined, "undefined");
        UndefinedWideningType = CreateWideningType(UndefinedType);
        MissingType = NewIntrinsicType(TypeFlags.Undefined, "undefined");
        UndefinedOrMissingType = ExactOptionalPropertyTypes ? MissingType : UndefinedType;
        OptionalType = NewIntrinsicType(TypeFlags.Undefined, "undefined");
        NullType = NewIntrinsicType(TypeFlags.Null, "null");
        NullWideningType = CreateWideningType(NullType);
        StringType = NewIntrinsicType(TypeFlags.String, "string");
        NumberType = NewIntrinsicType(TypeFlags.Number, "number");
        BigIntType = NewIntrinsicType(TypeFlags.BigInt, "bigint");

        RegularFalseType = NewLiteralType(TypeFlags.BooleanLiteral, false, null);
        FalseType = NewLiteralType(TypeFlags.BooleanLiteral, false, RegularFalseType);
        RegularFalseType.AsLiteralType().FreshTypeData = FalseType;
        FalseType.AsLiteralType().FreshTypeData = FalseType;

        RegularTrueType = NewLiteralType(TypeFlags.BooleanLiteral, true, null);
        TrueType = NewLiteralType(TypeFlags.BooleanLiteral, true, RegularTrueType);
        RegularTrueType.AsLiteralType().FreshTypeData = TrueType;
        TrueType.AsLiteralType().FreshTypeData = TrueType;

        // The boolean union has the exact canonical shape produced by getUnionType for
        // the two boolean literals. Union cache registration is added by the union slice.
        UnionType booleanUnion = NewUnionType(
            ObjectFlags.PrimitiveUnion,
            [RegularFalseType, RegularTrueType]).AsUnionType();
        booleanUnion.FlagsValue |= TypeFlags.Boolean;
        BooleanType = booleanUnion;

        ESSymbolType = NewIntrinsicType(TypeFlags.ESSymbol, "symbol");
        VoidType = NewIntrinsicType(TypeFlags.Void, "void");
        NeverType = NewIntrinsicType(TypeFlags.Never, "never");
        SilentNeverType = NewIntrinsicTypeEx(TypeFlags.Never, "never", ObjectFlags.NonInferrableType);
        ImplicitNeverType = NewIntrinsicType(TypeFlags.Never, "never");
        UnreachableNeverType = NewIntrinsicType(TypeFlags.Never, "never");
        NonPrimitiveType = NewIntrinsicType(TypeFlags.NonPrimitive, "object");
        UniqueLiteralType = NewIntrinsicType(TypeFlags.Never, "never");

        EmptyStringType = GetStringLiteralType(string.Empty);
        ZeroType = GetNumberLiteralType(new Number(0));
        ZeroBigIntType = GetBigIntLiteralType(default);
    }

    /// <summary>Creates a widening duplicate of an intrinsic type when strict null checks are off.</summary>
    internal Type CreateWideningType(Type nonWideningType)
    {
        if (StrictNullChecks)
        {
            return nonWideningType;
        }

        Type type = NewIntrinsicType(
            nonWideningType.Flags(),
            nonWideningType.AsIntrinsicType().IntrinsicName());
        type.ObjectFlagsValue |= ObjectFlags.ContainsWideningType;
        return type;
    }

    /// <summary>Returns the cached regular literal for a freshable type, or the type itself.</summary>
    internal Type? GetRegularTypeOfLiteralType(Type type)
    {
        if ((type.Flags() & TypeFlags.Freshable) != 0)
        {
            return type.AsLiteralType().RegularTypeData;
        }

        if ((type.Flags() & TypeFlags.Union) != 0)
        {
            throw new InvalidOperationException(
                "Union literal mapping requires the union-type and mapper slice.");
        }

        return type;
    }

    /// <summary>Returns or allocates the cached fresh literal for a freshable type.</summary>
    internal Type GetFreshTypeOfLiteralType(Type type)
    {
        if ((type.Flags() & TypeFlags.Freshable) != 0)
        {
            LiteralType data = type.AsLiteralType();
            if (data.FreshTypeData is null)
            {
                Type fresh = NewLiteralType(type.Flags(), data.ValueData, type);
                fresh.SymbolValue = type.SymbolValue;
                fresh.AsLiteralType().FreshTypeData = fresh;
                data.FreshTypeData = fresh;
            }

            return data.FreshTypeData!;
        }

        return type;
    }

    /// <summary>Returns whether a type is a freshable literal whose fresh version is itself.</summary>
    internal static bool IsFreshLiteralType(Type type)
    {
        return (type.Flags() & TypeFlags.Freshable) != 0 &&
               ReferenceEquals(type.AsLiteralType().FreshTypeData, type);
    }

    /// <summary>Returns the interned string literal type for the exact value.</summary>
    internal Type GetStringLiteralType(string value)
    {
        StringLiteralTypes ??= new Dictionary<string, Type>(StringComparer.Ordinal);
        if (!StringLiteralTypes.TryGetValue(value, out Type? type))
        {
            type = NewLiteralType(TypeFlags.StringLiteral, value, null);
            StringLiteralTypes[value] = type;
        }

        return type;
    }

    /// <summary>Returns the interned number literal type, with dedicated NaN caching.</summary>
    internal Type GetNumberLiteralType(Number value)
    {
        if (value.IsNaN())
        {
            NaNType ??= NewLiteralType(TypeFlags.NumberLiteral, value, null);
            return NaNType;
        }

        NumberLiteralTypes ??= new Dictionary<Number, Type>();
        if (!NumberLiteralTypes.TryGetValue(value, out Type? type))
        {
            type = NewLiteralType(TypeFlags.NumberLiteral, value, null);
            NumberLiteralTypes[value] = type;
        }

        return type;
    }

    /// <summary>Returns the interned bigint literal type for the canonical pseudo-bigint value.</summary>
    internal Type GetBigIntLiteralType(PseudoBigInt value)
    {
        BigIntLiteralTypes ??= new Dictionary<PseudoBigInt, Type>();
        if (!BigIntLiteralTypes.TryGetValue(value, out Type? type))
        {
            type = NewLiteralType(TypeFlags.BigIntLiteral, value, null);
            BigIntLiteralTypes[value] = type;
        }

        return type;
    }

    /// <summary>Parses a valid bigint literal text and interns the resulting literal.</summary>
    internal Type ParseBigIntLiteralType(string text)
    {
        return GetBigIntLiteralType(PseudoBigInt.ParseValidBigInt(text));
    }

    /// <summary>Returns a string literal value from a literal type using the upstream type assertion.</summary>
    internal static string GetStringLiteralValue(Type type)
    {
        if (type.AsLiteralType().ValueData is string value)
        {
            return value;
        }

        throw new InvalidCastException("literal value is not a string");
    }

    /// <summary>Returns a numeric literal value from a literal type using the upstream type assertion.</summary>
    internal static Number GetNumberLiteralValue(Type type)
    {
        if (type.AsLiteralType().ValueData is Number value)
        {
            return value;
        }

        throw new InvalidCastException("literal value is not a number");
    }

    /// <summary>Returns a bigint literal value from a literal type using the upstream type assertion.</summary>
    internal static PseudoBigInt GetBigIntLiteralValue(Type type)
    {
        if (type.AsLiteralType().ValueData is PseudoBigInt value)
        {
            return value;
        }

        throw new InvalidCastException("literal value is not a bigint");
    }

    /// <summary>Returns a boolean literal value from a literal type using the upstream type assertion.</summary>
    internal static bool GetBooleanLiteralValue(Type type)
    {
        if (type.AsLiteralType().ValueData is bool value)
        {
            return value;
        }

        throw new InvalidCastException("literal value is not a boolean");
    }

    /// <summary>Returns or allocates an interned string or number enum literal type.</summary>
    internal Type GetEnumLiteralType(object value, Symbol? enumSymbol, Symbol? symbol)
    {
        TypeFlags flags;
        switch (value)
        {
            case string:
                flags = TypeFlags.EnumLiteral | TypeFlags.StringLiteral;
                break;
            case Number number:
                flags = TypeFlags.EnumLiteral | TypeFlags.NumberLiteral;
                if (number.IsNaN())
                {
                    Type? nanType;
                    if (enumSymbol is null)
                    {
                        nanType = _enumNaNNilLiteralType;
                    }
                    else
                    {
                        EnumNaNLiteralTypes ??= new Dictionary<Symbol, Type>();
                        EnumNaNLiteralTypes.TryGetValue(enumSymbol, out nanType);
                    }

                    if (nanType is null)
                    {
                        nanType = NewLiteralType(flags, value, null);
                        nanType.SymbolValue = symbol;
                        if (enumSymbol is null)
                        {
                            _enumNaNNilLiteralType = nanType;
                        }
                        else
                        {
                            EnumNaNLiteralTypes![enumSymbol] = nanType;
                        }
                    }

                    return nanType;
                }

                break;
            default:
                throw new InvalidOperationException("Unhandled case in getEnumLiteralType");
        }

        EnumLiteralTypes ??= new Dictionary<EnumLiteralKey, Type>();
        var key = new EnumLiteralKey(enumSymbol, value);
        if (!EnumLiteralTypes.TryGetValue(key, out Type? type))
        {
            type = NewLiteralType(flags, value, null);
            type.SymbolValue = symbol;
            EnumLiteralTypes[key] = type;
        }

        return type;
    }

    /// <summary>Looks up the plain literal matching an enum literal without allocating.</summary>
    internal Type? GetMatchingNonEnumLiteral(Type type)
    {
        if ((type.Flags() & TypeFlags.EnumLiteral) != 0)
        {
            if ((type.Flags() & TypeFlags.StringLiteral) != 0)
            {
                string value = GetStringLiteralValue(type);
                return StringLiteralTypes is not null && StringLiteralTypes.TryGetValue(value, out Type? match)
                    ? match
                    : null;
            }

            if ((type.Flags() & TypeFlags.NumberLiteral) != 0)
            {
                Number value = GetNumberLiteralValue(type);
                if (value.IsNaN())
                {
                    return null;
                }

                return NumberLiteralTypes is not null && NumberLiteralTypes.TryGetValue(value, out Type? match)
                    ? match
                    : null;
            }
        }

        return null;
    }

    /// <summary>Returns whether a type is a literal type or a union of unit types.</summary>
    internal static bool IsLiteralType(Type type)
    {
        if ((type.Flags() & TypeFlags.Boolean) != 0)
        {
            return true;
        }

        if ((type.Flags() & TypeFlags.Union) != 0)
        {
            if ((type.Flags() & TypeFlags.EnumLiteral) != 0)
            {
                return true;
            }

            Type[] types = type.Types() ?? [];
            for (int index = 0; index < types.Length; index++)
            {
                if (!IsUnitType(types[index]))
                {
                    return false;
                }
            }

            return true;
        }

        return IsUnitType(type);
    }

    /// <summary>Returns whether a type is neither a unit type nor never.</summary>
    internal static bool IsNeitherUnitTypeNorNever(Type type) =>
        (type.Flags() & (TypeFlags.Unit | TypeFlags.Never)) == 0;

    /// <summary>Returns whether a type carries any unit flag.</summary>
    internal static bool IsUnitType(Type type) => (type.Flags() & TypeFlags.Unit) != 0;

    /// <summary>Extracts a unit constituent from a tagged intersection, or returns the input.</summary>
    internal Type ExtractUnitType(Type type)
    {
        if ((type.Flags() & TypeFlags.Intersection) != 0)
        {
            Type[] types = type.AsIntersectionType().TypesData ?? [];
            for (int index = 0; index < types.Length; index++)
            {
                if (IsUnitType(types[index]))
                {
                    return types[index];
                }
            }
        }

        return type;
    }

    /// <summary>Returns the primitive base for a literal type where resolution is self-contained.</summary>
    internal Type GetBaseTypeOfLiteralType(Type type)
    {
        if ((type.Flags() & TypeFlags.EnumLike) != 0)
        {
            throw new InvalidOperationException(
                "Enum-like base resolution requires declared enum symbol links.");
        }

        if ((type.Flags() & (TypeFlags.StringLiteral | TypeFlags.TemplateLiteral | TypeFlags.StringMapping)) != 0)
        {
            return StringType!;
        }

        if ((type.Flags() & TypeFlags.NumberLiteral) != 0)
        {
            return NumberType!;
        }

        if ((type.Flags() & TypeFlags.BigIntLiteral) != 0)
        {
            return BigIntType!;
        }

        if ((type.Flags() & TypeFlags.BooleanLiteral) != 0)
        {
            return BooleanType!;
        }

        if ((type.Flags() & TypeFlags.Union) != 0)
        {
            throw new InvalidOperationException(
                "Union literal mapping requires the union-type and mapper slice.");
        }

        return type;
    }

    /// <summary>Returns the primitive base used for literal comparisons.</summary>
    internal Type GetBaseTypeOfLiteralTypeForComparison(Type type)
    {
        if ((type.Flags() & (TypeFlags.StringLiteral | TypeFlags.TemplateLiteral | TypeFlags.StringMapping)) != 0)
        {
            return StringType!;
        }

        if ((type.Flags() & (TypeFlags.NumberLiteral | TypeFlags.Enum)) != 0)
        {
            return NumberType!;
        }

        if ((type.Flags() & TypeFlags.BigIntLiteral) != 0)
        {
            return BigIntType!;
        }

        if ((type.Flags() & TypeFlags.BooleanLiteral) != 0)
        {
            return BooleanType!;
        }

        if ((type.Flags() & TypeFlags.Union) != 0)
        {
            throw new InvalidOperationException(
                "Union literal mapping requires the union-type and mapper slice.");
        }

        return type;
    }

    /// <summary>Widens fresh literal types to their primitive base types.</summary>
    internal Type GetWidenedLiteralType(Type type)
    {
        TypeFlags flags = type.Flags();
        if ((flags & TypeFlags.EnumLike) != 0 && IsFreshLiteralType(type))
        {
            throw new InvalidOperationException(
                "Enum-like base resolution requires declared enum symbol links.");
        }

        if ((flags & TypeFlags.StringLiteral) != 0 && IsFreshLiteralType(type))
        {
            return StringType!;
        }

        if ((flags & TypeFlags.NumberLiteral) != 0 && IsFreshLiteralType(type))
        {
            return NumberType!;
        }

        if ((flags & TypeFlags.BigIntLiteral) != 0 && IsFreshLiteralType(type))
        {
            return BigIntType!;
        }

        if ((flags & TypeFlags.BooleanLiteral) != 0 && IsFreshLiteralType(type))
        {
            return BooleanType!;
        }

        if ((flags & TypeFlags.Union) != 0)
        {
            throw new InvalidOperationException(
                "Union literal mapping requires the union-type and mapper slice.");
        }

        return type;
    }

    /// <summary>Widens unique symbol types to the intrinsic symbol type.</summary>
    internal Type GetWidenedUniqueESSymbolType(Type type)
    {
        if ((type.Flags() & TypeFlags.UniqueESSymbol) != 0)
        {
            return ESSymbolType!;
        }

        if ((type.Flags() & TypeFlags.Union) != 0)
        {
            throw new InvalidOperationException(
                "Union literal mapping requires the union-type and mapper slice.");
        }

        return type;
    }
}
