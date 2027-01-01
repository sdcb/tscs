// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/packagejson/expected.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: replaces reflective JSON decoding with explicit,
// AOT-safe readers while retaining presence, validity, null, and JSON type metadata.

namespace TypeScriptCS.PackageJson;

/// <summary>Holds a typed package.json field, its validity, and observed JSON type.</summary>
internal struct Expected<T> : TypeValidatedField
{
    private string? _actualJSONType;
    private T _value;

    /// <summary>Gets or sets whether the JSON value was null.</summary>
    internal bool Null { get; set; }

    /// <summary>Gets or sets whether the JSON value matched <typeparamref name="T"/>.</summary>
    internal bool Valid { get; set; }

    /// <summary>Gets or sets the decoded value; a missing string value is the empty string.</summary>
    internal T Value
    {
        readonly get
        {
            if (_value is null && typeof(T) == typeof(string))
            {
                return (T)(object)string.Empty;
            }

            return _value;
        }
        set => _value = value;
    }

    /// <summary>Returns whether the field appeared in the source object.</summary>
    internal readonly bool IsPresent() => !string.IsNullOrEmpty(_actualJSONType);

    /// <summary>Returns the decoded value and whether decoding succeeded.</summary>
    internal readonly (T Value, bool Ok) GetValue() => (Value, Valid);

    /// <summary>Returns whether decoding matched the expected JSON type.</summary>
    internal readonly bool IsValid() => Valid;

    /// <summary>Returns the JSON type expected for <typeparamref name="T"/>.</summary>
    internal static string ExpectedJSONTypeForT()
    {
        Type type = typeof(T);
        if (type == typeof(string))
        {
            return "string";
        }

        if (type == typeof(bool))
        {
            return "boolean";
        }

        if (type == typeof(string[]) || type == typeof(JSONValue[]) || type == typeof(ExportsOrImports[]) ||
            type == typeof(byte[]) || type == typeof(sbyte[]) || type == typeof(short[]) || type == typeof(ushort[]) ||
            type == typeof(int[]) || type == typeof(uint[]) || type == typeof(long[]) || type == typeof(ulong[]) ||
            type == typeof(object?[]))
        {
            return "array";
        }

        if (type == typeof(Dictionary<string, string>))
        {
            return "object";
        }

        if (type == typeof(byte) || type == typeof(sbyte) || type == typeof(short) || type == typeof(ushort) ||
            type == typeof(int) || type == typeof(uint) || type == typeof(long) || type == typeof(ulong))
        {
            return "number";
        }

        return "unknown";
    }

    /// <summary>Returns the JSON type expected for this field.</summary>
    internal readonly string ExpectedJSONType() => ExpectedJSONTypeForT();

    /// <summary>Returns the observed JSON type, or the empty string when absent.</summary>
    internal readonly string ActualJSONType() => _actualJSONType ?? string.Empty;

    bool TypeValidatedField.IsPresent() => IsPresent();

    bool TypeValidatedField.IsValid() => IsValid();

    string TypeValidatedField.ExpectedJSONType() => ExpectedJSONType();

    string TypeValidatedField.ActualJSONType() => ActualJSONType();

    internal static Expected<T> FromNull()
    {
        return new Expected<T> { Null = true, _actualJSONType = "null" };
    }

    internal static Expected<T> FromInvalid(string actualJSONType)
    {
        return new Expected<T> { _actualJSONType = actualJSONType };
    }

    internal static Expected<T> FromInvalidValue(T value, string actualJSONType)
    {
        return new Expected<T> { Value = value, _actualJSONType = actualJSONType };
    }

    internal Expected<T> WithActualJSONType(string actualJSONType)
    {
        Expected<T> copy = this;
        copy._actualJSONType = actualJSONType;
        return copy;
    }

    internal Expected<T> WithDecodedValue(T value)
    {
        Expected<T> copy = this;
        copy.Value = value;
        copy.Valid = true;
        return copy;
    }

    internal Expected<T> WithDecodedFailureValue(T value)
    {
        Expected<T> copy = this;
        copy.Value = value;
        return copy;
    }

    internal static Expected<T> FromValue(T value, string? actualJSONType = null)
    {
        return new Expected<T>
        {
            Valid = true,
            Value = value,
            _actualJSONType = actualJSONType ?? ExpectedJSONTypeForT(),
        };
    }
}

/// <summary>Creates <see cref="Expected{T}"/> values matching the upstream ExpectedOf helper.</summary>
internal static class Expected
{
    /// <summary>Creates a present, valid expected field containing <paramref name="value"/>.</summary>
    internal static Expected<T> Of<T>(T value) => Expected<T>.FromValue(value);

    /// <summary>Creates a present, valid expected field using the upstream helper name.</summary>
    internal static Expected<T> ExpectedOf<T>(T value) => Expected<T>.FromValue(value);
}
