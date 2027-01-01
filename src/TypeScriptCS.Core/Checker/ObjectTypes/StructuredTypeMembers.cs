// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/types.go
// (StructuredType member storage and lazy property access) and
// .reference/TypeScript/tsc/internal/checker/checker.go (setStructuredTypeMembers).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated lazy layout materialization and ordered
// symbol-table construction to the existing C# type and checker models.

using System;
using TypeScriptCS.Ast;
using ObjectFlagsEnum = TypeScriptCS.Checker.ObjectFlags;

namespace TypeScriptCS.Checker;

internal partial class StructuredType
{
    /// <summary>Returns the resolved or lazily instantiated member with the supplied name.</summary>
    internal Symbol? GetMember(string name)
    {
        if (Members is not null)
        {
            return Members.Get(name);
        }

        LazyState? lazy = GetLazyState();
        if (lazy is null)
        {
            return null;
        }

        MemberLayout layout = RequireLayout(lazy);
        int index = layout.Members.Find(name);
        return index < 0 ? null : GetPropertyAt(index);
    }

    /// <summary>Returns a member table materialized from ordered properties when needed.</summary>
    internal SymbolTable? GetMembers()
    {
        if (Members is null)
        {
            Symbol[]? properties = GetProperties();
            if (properties is { Length: > 0 })
            {
                Members = SymbolTable.NewSymbolTableWithCapacity(properties.Length);
                for (int index = 0; index < properties.Length; index++)
                {
                    Symbol? member = properties[index];
                    if (member is null)
                    {
                        throw new InvalidOperationException("Resolved property entry is null.");
                    }

                    Members.Set(member.Name(), member);
                }
            }
        }

        return Members;
    }

    /// <summary>Returns the property at an ordered layout index, materializing it on demand.</summary>
    internal Symbol? GetPropertyAt(int index)
    {
        LazyState? lazy = GetLazyState();
        if (lazy is null)
        {
            return PropertiesData![index];
        }

        MemberLayout layout = RequireLayout(lazy);
        int memberCount = layout.Members.Len();
        if (PropertiesData is null)
        {
            PropertiesData = new Symbol[memberCount];
        }

        Symbol? member = PropertiesData[index];
        if (member is null)
        {
            Symbol? symbol = layout.Members.SymbolAt(index)
                ?? throw new InvalidOperationException("Member layout contains a null symbol.");
            int baseIndex = layout.BaseIndices![index];
            Checker owner = AsType().Owner()
                ?? throw new InvalidOperationException("Lazy type reference has no owning checker.");
            if (baseIndex < 0)
            {
                member = owner.InstantiateSymbol(symbol, lazy.Mapper);
            }
            else
            {
                Type[] baseTypes = lazy.BaseTypes
                    ?? throw new InvalidOperationException("Lazy type reference has no base types.");
                member = owner.GetPropertyOfType(baseTypes[baseIndex], symbol.Name());
            }

            PropertiesData[index] = member!;
        }

        return member;
    }

    /// <summary>Returns all properties in layout order, materializing lazy references once.</summary>
    internal Symbol[]? GetProperties()
    {
        LazyState? lazy = GetLazyState();
        if (lazy is not null && !lazy.PropertiesResolved)
        {
            MemberLayout layout = RequireLayout(lazy);
            int memberCount = layout.Members.Len();
            for (int index = 0; index < memberCount; index++)
            {
                _ = GetPropertyAt(index);
            }

            lazy.PropertiesResolved = true;
        }

        return PropertiesData;
    }

    /// <summary>Returns whether the type has any stored or lazily laid-out properties.</summary>
    internal bool HasProperties()
    {
        if (PropertiesData is { Length: > 0 })
        {
            return true;
        }

        LazyState? lazy = GetLazyState();
        return lazy is not null && RequireLayout(lazy).Members.Len() != 0;
    }

    /// <summary>Returns lazy member state only for classes, interfaces, and references.</summary>
    internal LazyState? GetLazyState()
    {
        if ((AsType().ObjectFlags() &
             (ObjectFlagsEnum.ClassOrInterface | ObjectFlagsEnum.Reference)) != 0)
        {
            return AsType().AsTypeReference()!.Lazy;
        }

        return null;
    }

    private static MemberLayout RequireLayout(LazyState lazy) =>
        lazy.Layout ?? throw new InvalidOperationException("Lazy type reference has no member layout.");
}
