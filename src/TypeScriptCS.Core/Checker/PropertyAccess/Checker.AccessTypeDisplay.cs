// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/printer.go and nodebuilderimpl.go
// (typeToString for named class/interface and union diagnostic arguments).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: preserves diagnostic type names for named interfaces while
// the shared TypeDisplay slice still rejects class/interface structural serialization.
// Primitive, literal, and anonymous display delegates to the shared TypeToString; unions
// containing named types are rendered recursively in upstream display order.

using System;
using System.Collections.Generic;
using TypeScriptCS.Ast;

namespace TypeScriptCS.Checker;

internal partial class Checker
{
    private string TypeToStringForAccess(Type type)
    {
        try
        {
            return TypeToString(type);
        }
        catch (NotSupportedException)
        {
            TypeFlags flags = type.Flags();
            if ((flags & (TypeFlags.Union | TypeFlags.Intersection)) != 0)
            {
                Type[] types = (flags & TypeFlags.Union) != 0
                    ? FormatUnionTypesForDisplay(type.AsUnionType().TypesData, expandingEnum: false)
                    : type.AsIntersectionType().TypesData ?? [];
                if (types.Length == 1)
                {
                    return TypeToStringForAccess(types[0]);
                }

                var names = new List<string>(types.Length);
                for (int index = 0; index < types.Length; index++)
                {
                    names.Add(TypeToStringForAccess(types[index]));
                }

                return string.Join((flags & TypeFlags.Union) != 0 ? " | " : " & ", names);
            }

            if ((flags & TypeFlags.Object) != 0)
            {
                if (type.AliasValue?.Symbol() is { } aliasSymbol)
                {
                    return aliasSymbol.Name();
                }

                Symbol? symbol = type.SymbolValue;
                if (symbol is not null &&
                    (type.ObjectFlags() & (ObjectFlags.ClassOrInterface | ObjectFlags.Reference)) != 0)
                {
                    return symbol.Name();
                }
            }

            throw;
        }
    }
}
