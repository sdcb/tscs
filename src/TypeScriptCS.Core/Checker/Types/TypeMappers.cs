// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream file: internal/checker/mapper.go.
// Apache-2.0 modifications: ported the mapper hierarchy and factories to C#
// classes with the same kind dispatch, source/target identity, and composition.
// Inference mapper behavior remains owned by the inference slice.

using System;

namespace TypeScriptCS.Checker;

/// <summary>Base mapper header with kind-based dispatch matching Go embedded structs.</summary>
internal partial class TypeMapper
{
    /// <summary>Immutable concrete mapper kind.</summary>
    internal TypeMapperKind KindValue;

    internal TypeMapper(TypeMapperKind kind = TypeMapperKind.Unknown)
    {
        KindValue = kind;
    }

    /// <summary>Returns the concrete mapper kind.</summary>
    internal TypeMapperKind Kind() => KindValue;

    /// <summary>Maps a type according to the concrete mapper kind.</summary>
    internal Type? Map(Type? type)
    {
        return KindValue switch
        {
            TypeMapperKind.Simple => ((SimpleTypeMapper)this).Map(type),
            TypeMapperKind.Array => ((ArrayTypeMapper)this).Map(type),
            TypeMapperKind.ArrayToSingle => ((ArrayToSingleTypeMapper)this).Map(type),
            TypeMapperKind.Deferred => ((DeferredTypeMapper)this).Map(type),
            TypeMapperKind.Function => ((FunctionTypeMapper)this).Map(type),
            TypeMapperKind.Merged => ((MergedTypeMapper)this).Map(type),
            TypeMapperKind.Composite => ((CompositeTypeMapper)this).Map(type),
            TypeMapperKind.Inference => throw new InvalidOperationException(
                "Inference type mapper requires the inference context slice."),
            _ => throw new InvalidOperationException("Invalid type mapper kind"),
        };
    }

    /// <summary>Returns whether this mapper only maps the special this type.</summary>
    internal bool MapsThisOnly()
    {
        return KindValue switch
        {
            TypeMapperKind.Simple => ((SimpleTypeMapper)this).MapsThisOnly(),
            TypeMapperKind.Array => ((ArrayTypeMapper)this).MapsThisOnly(),
            TypeMapperKind.ArrayToSingle => ((ArrayToSingleTypeMapper)this).MapsThisOnly(),
            TypeMapperKind.Deferred => ((DeferredTypeMapper)this).MapsThisOnly(),
            _ => false,
        };
    }
}

/// <summary>Base for concrete mappers; identity mapping unless overridden.</summary>
internal partial class TypeMapperBase : TypeMapper
{
    protected TypeMapperBase(TypeMapperKind kind)
        : base(kind)
    {
    }

    internal new Type? Map(Type? type) => type;

    internal new bool MapsThisOnly() => false;
}

/// <summary>Maps one exact source type to one target type.</summary>
internal partial class SimpleTypeMapper : TypeMapperBase
{
    internal Type? Source;
    internal Type? Target;

    internal SimpleTypeMapper(Type? source, Type? target)
        : base(TypeMapperKind.Simple)
    {
        Source = source;
        Target = target;
    }

    internal new Type? Map(Type? type) => ReferenceEquals(type, Source) ? Target : type;

    internal new bool MapsThisOnly() => Source is not null && Checker.IsThisTypeParameter(Source);
}

/// <summary>Maps parallel source and target lists by reference identity.</summary>
internal partial class ArrayTypeMapper : TypeMapperBase
{
    internal Type[]? Sources;
    internal Type[]? Targets;

    internal ArrayTypeMapper(Type[]? sources, Type[]? targets)
        : base(TypeMapperKind.Array)
    {
        Sources = sources;
        Targets = targets;
    }

    internal new Type? Map(Type? type)
    {
        Type[]? sources = Sources;
        if (sources is null)
        {
            return type;
        }

        Type[] targets = Targets!;
        for (int index = 0; index < sources.Length; index++)
        {
            if (ReferenceEquals(type, sources[index]))
            {
                return targets[index];
            }
        }

        return type;
    }

    internal new bool MapsThisOnly() =>
        Sources is { Length: 1 } && Checker.IsThisTypeParameter(Sources[0]);
}

/// <summary>Maps every source in a list to the same target type.</summary>
internal partial class ArrayToSingleTypeMapper : TypeMapperBase
{
    internal Type[]? Sources;
    internal Type? Target;

    internal ArrayToSingleTypeMapper(Type[]? sources, Type? target)
        : base(TypeMapperKind.ArrayToSingle)
    {
        Sources = sources;
        Target = target;
    }

    internal new Type? Map(Type? type)
    {
        Type[]? sources = Sources;
        if (sources is not null)
        {
            for (int index = 0; index < sources.Length; index++)
            {
                if (ReferenceEquals(sources[index], type))
                {
                    return Target;
                }
            }
        }

        return type;
    }

    internal new bool MapsThisOnly() =>
        Sources is { Length: 1 } && Checker.IsThisTypeParameter(Sources[0]);
}

/// <summary>Lazily evaluates a target factory when its source is encountered.</summary>
internal partial class DeferredTypeMapper : TypeMapperBase
{
    internal Type[]? Sources;
    internal Func<Type?>?[]? Targets;

    internal DeferredTypeMapper(Type[]? sources, Func<Type?>?[]? targets)
        : base(TypeMapperKind.Deferred)
    {
        Sources = sources;
        Targets = targets;
    }

    internal new Type? Map(Type? type)
    {
        Type[]? sources = Sources;
        if (sources is null)
        {
            return type;
        }

        Func<Type?>?[] targets = Targets!;
        for (int index = 0; index < sources.Length; index++)
        {
            if (ReferenceEquals(type, sources[index]))
            {
                return targets[index]!();
            }
        }

        return type;
    }

    internal new bool MapsThisOnly() =>
        Sources is { Length: 1 } && Checker.IsThisTypeParameter(Sources[0]);
}

/// <summary>Delegates mapping to a function.</summary>
internal partial class FunctionTypeMapper : TypeMapperBase
{
    internal Func<Type?, Type?>? Fn;

    internal FunctionTypeMapper(Func<Type?, Type?> fn)
        : base(TypeMapperKind.Function)
    {
        Fn = fn;
    }

    internal new Type? Map(Type? type) => Fn!(type);
}

/// <summary>Applies the first mapper and then the second.</summary>
internal partial class MergedTypeMapper : TypeMapperBase
{
    internal TypeMapper? M1;
    internal TypeMapper? M2;

    internal MergedTypeMapper(TypeMapper? m1, TypeMapper? m2)
        : base(TypeMapperKind.Merged)
    {
        M1 = m1;
        M2 = m2;
    }

    internal new Type? Map(Type? type) => M2!.Map(M1!.Map(type));
}

/// <summary>Applies the first mapper, then instantiates a changed result with the second.</summary>
internal partial class CompositeTypeMapper : TypeMapperBase
{
    internal Checker? Owner;
    internal TypeMapper? M1;
    internal TypeMapper? M2;

    internal CompositeTypeMapper(Checker checker, TypeMapper? m1, TypeMapper? m2)
        : base(TypeMapperKind.Composite)
    {
        Owner = checker;
        M1 = m1;
        M2 = m2;
    }

    internal new Type? Map(Type? type)
    {
        Type? mapped = M1!.Map(type);
        if (!ReferenceEquals(mapped, type))
        {
            return Owner!.InstantiateType(mapped, M2);
        }

        return M2!.Map(type);
    }
}

internal partial class Checker
{
    /// <summary>Maps the non-distributed form of a type variable through the mapper.</summary>
    internal static Type? GetMappedType(Type? type, TypeMapper mapper) =>
        mapper.Map(type is null ? null : GetNonDistributedTypeParameter(type));

    /// <summary>Creates a simple mapper for one pair or an array mapper for multiple pairs.</summary>
    internal static TypeMapper NewTypeMapper(Type[]? sources, Type[]? targets)
    {
        if (sources is { Length: 1 })
        {
            return NewSimpleTypeMapper(sources[0], targets![0]);
        }

        return NewArrayTypeMapper(sources, targets);
    }

    internal static TypeMapper NewSimpleTypeMapper(Type? source, Type? target) =>
        new SimpleTypeMapper(source, target);

    internal static TypeMapper NewArrayTypeMapper(Type[]? sources, Type[]? targets) =>
        new ArrayTypeMapper(sources, targets);

    internal static TypeMapper NewArrayToSingleTypeMapper(Type[]? sources, Type? target) =>
        new ArrayToSingleTypeMapper(sources, target);

    internal static TypeMapper NewDeferredTypeMapper(Type[]? sources, Func<Type?>?[]? targets) =>
        new DeferredTypeMapper(sources, targets);

    internal static TypeMapper NewFunctionTypeMapper(Func<Type?, Type?> fn) =>
        new FunctionTypeMapper(fn);

    internal static TypeMapper NewMergedTypeMapper(TypeMapper? m1, TypeMapper? m2) =>
        new MergedTypeMapper(m1, m2);

    internal static TypeMapper NewCompositeTypeMapper(Checker checker, TypeMapper? m1, TypeMapper? m2) =>
        new CompositeTypeMapper(checker, m1, m2);

    /// <summary>Combines an outer mapper with an inner mapper, or returns the inner mapper.</summary>
    internal TypeMapper? CombineTypeMappers(TypeMapper? m1, TypeMapper? m2) =>
        m1 is not null ? NewCompositeTypeMapper(this, m1, m2) : m2;

    /// <summary>Maps through m1 and instantiates a changed result with m2.</summary>
    internal Type? MapTypeWithCompositeMapper(Type type, TypeMapper? m1, TypeMapper? m2)
    {
        if (m1 is null)
        {
            return GetMappedType(type, m2!);
        }

        Type? mapped = GetMappedType(type, m1);
        if (!ReferenceEquals(mapped, type))
        {
            return InstantiateType(mapped, m2);
        }

        return GetMappedType(type, m2!);
    }

    /// <summary>Merges two mappers in application order, or returns the second when the first is absent.</summary>
    internal static TypeMapper? MergeTypeMappers(TypeMapper? m1, TypeMapper? m2) =>
        m1 is not null ? NewMergedTypeMapper(m1, m2) : m2;

    /// <summary>Prepends a single source-to-target mapping ahead of an existing mapper.</summary>
    internal static TypeMapper PrependTypeMapping(Type? source, Type? target, TypeMapper? mapper)
    {
        Type? nonDistributed = source is null ? null : GetNonDistributedTypeParameter(source);
        if (mapper is null)
        {
            return NewSimpleTypeMapper(nonDistributed, target);
        }

        return NewMergedTypeMapper(NewSimpleTypeMapper(nonDistributed, target), mapper);
    }

    /// <summary>Appends a single source-to-target mapping after an existing mapper.</summary>
    internal static TypeMapper AppendTypeMapping(TypeMapper? mapper, Type? source, Type? target)
    {
        Type? nonDistributed = source is null ? null : GetNonDistributedTypeParameter(source);
        if (mapper is null)
        {
            return NewSimpleTypeMapper(nonDistributed, target);
        }

        return NewMergedTypeMapper(mapper, NewSimpleTypeMapper(nonDistributed, target));
    }
}
