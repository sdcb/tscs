// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7), tsc/internal/core/tristate.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated from Go to C# for TypeScriptCS, including exact JSON byte handling.

using System.Text.Json;
using System.Text.Json.Serialization;

namespace TypeScriptCS.Core;

/// <summary>Represents an explicit true, false, or unknown option value.</summary>
[JsonConverter(typeof(TristateJsonConverter))]
public enum Tristate : byte
{
    TSUnknown = 0,
    TSFalse = 1,
    TSTrue = 2,
}

/// <summary>Provides the instance-style and helper operations from the upstream Tristate type.</summary>
public static class TristateExtensions
{
    /// <summary>Returns true only when the value is explicitly true.</summary>
    public static bool IsTrue(this Tristate t) => t == Tristate.TSTrue;

    /// <summary>Returns true when the value is true or unknown.</summary>
    public static bool IsTrueOrUnknown(this Tristate t) => t == Tristate.TSTrue || t == Tristate.TSUnknown;

    /// <summary>Returns true only when the value is explicitly false.</summary>
    public static bool IsFalse(this Tristate t) => t == Tristate.TSFalse;

    /// <summary>Returns true when the value is false or unknown.</summary>
    public static bool IsFalseOrUnknown(this Tristate t) => t == Tristate.TSFalse || t == Tristate.TSUnknown;

    /// <summary>Returns true only when the value is unknown.</summary>
    public static bool IsUnknown(this Tristate t) => t == Tristate.TSUnknown;

    /// <summary>Returns the supplied fallback value when this value is unknown.</summary>
    public static Tristate DefaultIfUnknown(this Tristate t, Tristate value)
    {
        if (t == Tristate.TSUnknown)
        {
            return value;
        }
        return t;
    }

    /// <summary>Updates the value from exact upstream JSON bytes: true, false, or otherwise unknown.</summary>
    public static void UnmarshalJSON(this ref Tristate t, ReadOnlySpan<byte> data)
    {
        if (data.SequenceEqual("true"u8))
        {
            t = Tristate.TSTrue;
        }
        else if (data.SequenceEqual("false"u8))
        {
            t = Tristate.TSFalse;
        }
        else
        {
            t = Tristate.TSUnknown;
        }
    }

    /// <summary>Marshals the value to fresh upstream JSON bytes: true, false, or null.</summary>
    public static byte[] MarshalJSON(this Tristate t)
    {
        return t switch
        {
            Tristate.TSTrue => "true"u8.ToArray(),
            Tristate.TSFalse => "false"u8.ToArray(),
            _ => "null"u8.ToArray(),
        };
    }

    /// <summary>Converts a boolean to the corresponding true or false tristate.</summary>
    public static Tristate BoolToTristate(bool b)
    {
        if (b)
        {
            return Tristate.TSTrue;
        }
        return Tristate.TSFalse;
    }
}

/// <summary>Serializes Tristate values with the upstream JSON true, false, and null representation.</summary>
public sealed class TristateJsonConverter : JsonConverter<Tristate>
{
    /// <summary>Allows JSON null to deserialize as an unknown tristate value.</summary>
    public override bool HandleNull => true;

    /// <summary>Reads true and false tokens and maps every other JSON value to unknown.</summary>
    public override Tristate Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        switch (reader.TokenType)
        {
            case JsonTokenType.True:
                return Tristate.TSTrue;
            case JsonTokenType.False:
                return Tristate.TSFalse;
            default:
                reader.Skip();
                return Tristate.TSUnknown;
        }
    }

    /// <summary>Writes true, false, or null for all other tristate values.</summary>
    public override void Write(Utf8JsonWriter writer, Tristate value, JsonSerializerOptions options)
    {
        switch (value)
        {
            case Tristate.TSTrue:
                writer.WriteBooleanValue(true);
                break;
            case Tristate.TSFalse:
                writer.WriteBooleanValue(false);
                break;
            default:
                writer.WriteNullValue();
                break;
        }
    }
}
