// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/packagejson/exportsorimports.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated the recursive JSON value, ordered-map entry
// classification, and Go panic conditions to explicit C# types and exceptions.

using TypeScriptCS.Collections;

namespace TypeScriptCS.PackageJson;

internal enum ObjectKind : sbyte
{
    Unknown = 0,
    Subpaths = 1,
    Conditions = 2,
    Imports = 3,
    Invalid = 4,
}

/// <summary>Represents a package.json exports or imports value and its key classification.</summary>
internal struct ExportsOrImports
{
    internal JSONValue JSONValue;

    /// <summary>Gets or sets the decoded JSON kind.</summary>
    internal JSONValueType Type
    {
        readonly get => JSONValue.Type;
        set => JSONValue.Type = value;
    }

    /// <summary>Gets or sets the decoded payload.</summary>
    internal object? Value
    {
        readonly get => JSONValue.Value;
        set => JSONValue.Value = value;
    }

    /// <summary>Returns whether a JSON value was present.</summary>
    internal readonly bool IsPresent() => JSONValue.IsPresent();

    /// <summary>Returns whether the JSON value is falsy under package.json resolution rules.</summary>
    internal readonly bool IsFalsy() => JSONValue.IsFalsy();

    /// <summary>Returns the string payload or throws when the value is not a string.</summary>
    internal readonly string AsString() => JSONValue.AsString();

    /// <summary>Returns the ordered map payload or throws when the value is not an object.</summary>
    internal readonly OrderedMap<string, ExportsOrImports> AsObject()
    {
        if (Type != JSONValueType.Object)
        {
            throw new InvalidOperationException("expected object");
        }

        return (OrderedMap<string, ExportsOrImports>)Value!;
    }

    /// <summary>Returns the array payload or throws when the value is not an array.</summary>
    internal readonly ExportsOrImports[] AsArray()
    {
        if (Type != JSONValueType.Array)
        {
            throw new InvalidOperationException("expected array");
        }

        return (ExportsOrImports[])Value!;
    }

    /// <summary>Returns whether this value is a subpath exports map.</summary>
    internal readonly bool IsSubpaths() => GetObjectKind() == ObjectKind.Subpaths;

    /// <summary>Returns whether this value is a hash-prefixed imports map.</summary>
    internal readonly bool IsImports() => GetObjectKind() == ObjectKind.Imports;

    /// <summary>Returns whether this value is a conditions object.</summary>
    internal readonly bool IsConditions() => GetObjectKind() == ObjectKind.Conditions;

    private readonly ObjectKind GetObjectKind()
    {
        if (Type != JSONValueType.Object)
        {
            return ObjectKind.Unknown;
        }

        OrderedMap<string, ExportsOrImports> obj = AsObject();
        if (obj.Size() > 0)
        {
            bool seenDot = false;
            bool seenHash = false;
            bool seenOther = false;
            foreach (string key in obj.Keys())
            {
                if (key.Length > 0)
                {
                    seenDot = seenDot || key[0] == '.';
                    seenHash = seenHash || key[0] == '#';
                    seenOther = seenOther || (key[0] != '.' && key[0] != '#');
                    if (seenOther && (seenDot || seenHash))
                    {
                        return ObjectKind.Invalid;
                    }
                }
            }

            if (seenDot)
            {
                return ObjectKind.Subpaths;
            }

            if (seenHash)
            {
                return ObjectKind.Imports;
            }
        }

        return ObjectKind.Conditions;
    }
}
