// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/packagejson/jsonvalue.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated to an AOT-safe C# value model that preserves
// Go's JSON kinds, float64 number storage, insertion-ordered objects, and zero value.

using System.Globalization;
using TypeScriptCS.Collections;

namespace TypeScriptCS.PackageJson;

/// <summary>Identifies the JSON kind stored in a parsed package.json value.</summary>
internal enum JSONValueType : sbyte
{
    /// <summary>The field was absent from the JSON object.</summary>
    NotPresent = 0,

    /// <summary>The value was JSON null.</summary>
    Null = 1,

    /// <summary>The value was a JSON string.</summary>
    String = 2,

    /// <summary>The value was a JSON number stored as a double.</summary>
    Number = 3,

    /// <summary>The value was a JSON boolean.</summary>
    Boolean = 4,

    /// <summary>The value was a JSON array.</summary>
    Array = 5,

    /// <summary>The value was a JSON object.</summary>
    Object = 6,
}

/// <summary>Formats <see cref="JSONValueType"/> using the upstream Go String method.</summary>
internal static class JSONValueTypeStringer
{
    /// <summary>Returns the lowercase JSON kind name or the upstream unknown representation.</summary>
    internal static string String(this JSONValueType value)
    {
        return value switch
        {
            JSONValueType.Null => "null",
            JSONValueType.String => "string",
            JSONValueType.Number => "number",
            JSONValueType.Boolean => "boolean",
            JSONValueType.Array => "array",
            JSONValueType.Object => "object",
            _ => "unknown(" + ((int)value).ToString(CultureInfo.InvariantCulture) + ")",
        };
    }
}

/// <summary>Stores one decoded package.json value while retaining its JSON kind.</summary>
internal struct JSONValue
{
    /// <summary>Gets or sets the decoded JSON kind.</summary>
    internal JSONValueType Type;

    /// <summary>
    /// Gets or sets the native payload: string, double, bool, JSON value array,
    /// or insertion-ordered map. Null and absent values carry a null payload.
    /// </summary>
    internal object? Value;

    /// <summary>Returns whether a JSON value was actually present.</summary>
    internal readonly bool IsPresent() => Type != JSONValueType.NotPresent;

    /// <summary>Returns the Go truthiness classification used by package.json resolution.</summary>
    internal readonly bool IsFalsy()
    {
        return Type switch
        {
            JSONValueType.NotPresent or JSONValueType.Null => true,
            JSONValueType.String => Value is string text && text.Length == 0,
            JSONValueType.Number => Value is double number && number == 0d,
            JSONValueType.Boolean => !(bool)Value!,
            _ => false,
        };
    }

    /// <summary>Returns the ordered object payload or throws when the value is not an object.</summary>
    internal readonly OrderedMap<string, JSONValue> AsObject()
    {
        if (Type != JSONValueType.Object)
        {
            throw new InvalidOperationException("expected object, got " + Type.String());
        }

        return (OrderedMap<string, JSONValue>)Value!;
    }

    /// <summary>Returns the array payload or throws when the value is not an array.</summary>
    internal readonly JSONValue[] AsArray()
    {
        if (Type != JSONValueType.Array)
        {
            throw new InvalidOperationException("expected array, got " + Type.String());
        }

        return (JSONValue[])Value!;
    }

    /// <summary>Returns the string payload or throws when the value is not a string.</summary>
    internal readonly string AsString()
    {
        if (Type != JSONValueType.String)
        {
            throw new InvalidOperationException("expected string, got " + Type.String());
        }

        return (string)Value!;
    }
}
