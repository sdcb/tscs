// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/packagejson/*.go and internal/json/json.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: explicit AOT-safe UTF-8 JSON readers preserve the
// upstream decoder's exact field matching, duplicate-name rules, ordered maps,
// float64 numbers, null handling, depth limits, and invalid UTF-8 rejection.

using System.Text;
using System.Text.Json;
using TypeScriptCS.Collections;

namespace TypeScriptCS.PackageJson;

/// <summary>Explicitly decodes package.json JSON into the upstream value and field models.</summary>
internal static class PackageJsonReader
{
    private const int MaximumDepth = 10000;
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private static readonly JsonReaderOptions ReaderOptions = new()
    {
        AllowTrailingCommas = false,
        CommentHandling = JsonCommentHandling.Disallow,
        MaxDepth = MaximumDepth,
    };

    /// <summary>Parses a complete UTF-8 JSON document into package.json fields.</summary>
    internal static Fields ParseFields(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        ValidateUtf8(data);
        Utf8JsonReader reader = new(data, ReaderOptions);
        RequireRead(ref reader);
        if (reader.TokenType == JsonTokenType.Null)
        {
            EnsureEnd(ref reader);
            return new Fields();
        }

        if (reader.TokenType != JsonTokenType.StartObject)
        {
            throw new JsonException("cannot unmarshal non-object JSON value into package.json fields");
        }

        Fields fields = ReadFields(ref reader);
        EnsureEnd(ref reader);
        return fields;
    }

    /// <summary>Parses one complete JSON document into a raw package.json value.</summary>
    internal static JSONValue ParseJSONValue(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        ValidateUtf8(data);
        Utf8JsonReader reader = new(data, ReaderOptions);
        RequireRead(ref reader);
        JSONValue value = ReadJSONValue(ref reader);
        EnsureEnd(ref reader);
        return value;
    }

    /// <summary>Parses one complete JSON document into an exports-or-imports value.</summary>
    internal static ExportsOrImports ParseExportsOrImports(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        ValidateUtf8(data);
        Utf8JsonReader reader = new(data, ReaderOptions);
        RequireRead(ref reader);
        ExportsOrImports value = ReadExportsOrImports(ref reader);
        EnsureEnd(ref reader);
        return value;
    }

    private static Fields ReadFields(ref Utf8JsonReader reader)
    {
        Fields fields = new();
        Expected<TypeScriptFields> typeScript = default;
        while (reader.Read())
        {
            if (reader.TokenType == JsonTokenType.EndObject)
            {
                fields.ContentMapper = typeScript.Value.ContentMapper;
                return fields;
            }

            string propertyName = ReadPropertyName(ref reader);
            RequireRead(ref reader);
            switch (propertyName)
            {
                case "name":
                    fields.Name = ReadExpectedString(ref reader, fields.Name);
                    break;
                case "version":
                    fields.Version = ReadExpectedString(ref reader, fields.Version);
                    break;
                case "type":
                    fields.Type = ReadExpectedString(ref reader, fields.Type);
                    break;
                case "tsconfig":
                    fields.TSConfig = ReadExpectedString(ref reader, fields.TSConfig);
                    break;
                case "main":
                    fields.Main = ReadExpectedString(ref reader, fields.Main);
                    break;
                case "types":
                    fields.Types = ReadExpectedString(ref reader, fields.Types);
                    break;
                case "typings":
                    fields.Typings = ReadExpectedString(ref reader, fields.Typings);
                    break;
                case "typesVersions":
                    fields.TypesVersions = ReadJSONValue(ref reader);
                    break;
                case "imports":
                    fields.Imports = ReadExportsOrImports(ref reader);
                    break;
                case "exports":
                    fields.Exports = ReadExportsOrImports(ref reader);
                    break;
                case "dependencies":
                    fields.Dependencies = ReadExpectedStringMap(ref reader, fields.Dependencies);
                    break;
                case "devDependencies":
                    fields.DevDependencies = ReadExpectedStringMap(ref reader, fields.DevDependencies);
                    break;
                case "peerDependencies":
                    fields.PeerDependencies = ReadExpectedStringMap(ref reader, fields.PeerDependencies);
                    break;
                case "optionalDependencies":
                    fields.OptionalDependencies = ReadExpectedStringMap(ref reader, fields.OptionalDependencies);
                    break;
                case "typescript":
                    typeScript = ReadExpectedTypeScriptFields(ref reader, typeScript);
                    break;
                default:
                    SkipValue(ref reader);
                    break;
            }
        }

        throw UnexpectedEnd();
    }

    private static JSONValue ReadJSONValue(ref Utf8JsonReader reader)
    {
        List<JSONValueFrame> frames = [];
        while (true)
        {
            JSONValue value;
            if (reader.TokenType == JsonTokenType.StartArray)
            {
                JSONValueFrame frame = new() { Array = [] };
                frames.Add(frame);
                RequireRead(ref reader);
                if (reader.TokenType == JsonTokenType.EndArray)
                {
                    frames.RemoveAt(frames.Count - 1);
                    value = new JSONValue { Type = JSONValueType.Array, Value = frame.Array.ToArray() };
                }
                else
                {
                    continue;
                }
            }
            else if (reader.TokenType == JsonTokenType.StartObject)
            {
                JSONValueFrame frame = new() { Object = new OrderedMap<string, JSONValue>() };
                frames.Add(frame);
                RequireRead(ref reader);
                if (reader.TokenType == JsonTokenType.EndObject)
                {
                    frames.RemoveAt(frames.Count - 1);
                    value = new JSONValue { Type = JSONValueType.Object, Value = frame.Object };
                }
                else
                {
                    frame.PropertyName = ReadPropertyName(ref reader);
                    RequireRead(ref reader);
                    continue;
                }
            }
            else
            {
                value = ReadJSONScalar(ref reader);
            }

            while (true)
            {
                if (frames.Count == 0)
                {
                    return value;
                }

                JSONValueFrame parent = frames[^1];
                if (parent.Object is not null)
                {
                    parent.Object.Set(parent.PropertyName!, value);
                }
                else
                {
                    parent.Array!.Add(value);
                }

                RequireRead(ref reader);
                if (parent.Object is not null)
                {
                    if (reader.TokenType == JsonTokenType.EndObject)
                    {
                        frames.RemoveAt(frames.Count - 1);
                        value = new JSONValue { Type = JSONValueType.Object, Value = parent.Object };
                        continue;
                    }

                    parent.PropertyName = ReadPropertyName(ref reader);
                    RequireRead(ref reader);
                    break;
                }

                if (reader.TokenType == JsonTokenType.EndArray)
                {
                    frames.RemoveAt(frames.Count - 1);
                    value = new JSONValue { Type = JSONValueType.Array, Value = parent.Array!.ToArray() };
                    continue;
                }

                break;
            }
        }
    }

    private static ExportsOrImports ReadExportsOrImports(ref Utf8JsonReader reader)
    {
        List<ExportsOrImportsFrame> frames = [];
        while (true)
        {
            ExportsOrImports value;
            if (reader.TokenType == JsonTokenType.StartArray)
            {
                ExportsOrImportsFrame frame = new() { Array = [] };
                frames.Add(frame);
                RequireRead(ref reader);
                if (reader.TokenType == JsonTokenType.EndArray)
                {
                    frames.RemoveAt(frames.Count - 1);
                    value = MakeExportsOrImports(JSONValueType.Array, frame.Array.ToArray());
                }
                else
                {
                    continue;
                }
            }
            else if (reader.TokenType == JsonTokenType.StartObject)
            {
                ExportsOrImportsFrame frame = new() { Object = new OrderedMap<string, ExportsOrImports>() };
                frames.Add(frame);
                RequireRead(ref reader);
                if (reader.TokenType == JsonTokenType.EndObject)
                {
                    frames.RemoveAt(frames.Count - 1);
                    value = MakeExportsOrImports(JSONValueType.Object, frame.Object);
                }
                else
                {
                    frame.PropertyName = ReadPropertyName(ref reader);
                    RequireRead(ref reader);
                    continue;
                }
            }
            else
            {
                value = ReadExportsOrImportsScalar(ref reader);
            }

            while (true)
            {
                if (frames.Count == 0)
                {
                    return value;
                }

                ExportsOrImportsFrame parent = frames[^1];
                if (parent.Object is not null)
                {
                    parent.Object.Set(parent.PropertyName!, value);
                }
                else
                {
                    parent.Array!.Add(value);
                }

                RequireRead(ref reader);
                if (parent.Object is not null)
                {
                    if (reader.TokenType == JsonTokenType.EndObject)
                    {
                        frames.RemoveAt(frames.Count - 1);
                        value = MakeExportsOrImports(JSONValueType.Object, parent.Object);
                        continue;
                    }

                    parent.PropertyName = ReadPropertyName(ref reader);
                    RequireRead(ref reader);
                    break;
                }

                if (reader.TokenType == JsonTokenType.EndArray)
                {
                    frames.RemoveAt(frames.Count - 1);
                    value = MakeExportsOrImports(JSONValueType.Array, parent.Array!.ToArray());
                    continue;
                }

                break;
            }
        }
    }

    private static JSONValue ReadJSONScalar(ref Utf8JsonReader reader)
    {
        return reader.TokenType switch
        {
            JsonTokenType.Null => new JSONValue { Type = JSONValueType.Null, Value = null },
            JsonTokenType.String => new JSONValue { Type = JSONValueType.String, Value = reader.GetString()! },
            JsonTokenType.Number => new JSONValue { Type = JSONValueType.Number, Value = ReadDouble(ref reader) },
            JsonTokenType.True or JsonTokenType.False => new JSONValue { Type = JSONValueType.Boolean, Value = reader.GetBoolean() },
            _ => throw new JsonException("unexpected JSON token while reading package.json value"),
        };
    }

    private static ExportsOrImports ReadExportsOrImportsScalar(ref Utf8JsonReader reader)
    {
        return reader.TokenType switch
        {
            JsonTokenType.Null => MakeExportsOrImports(JSONValueType.Null, null),
            JsonTokenType.String => MakeExportsOrImports(JSONValueType.String, reader.GetString()!),
            JsonTokenType.Number => MakeExportsOrImports(JSONValueType.Number, ReadDouble(ref reader)),
            JsonTokenType.True or JsonTokenType.False => MakeExportsOrImports(JSONValueType.Boolean, reader.GetBoolean()),
            _ => throw new JsonException("unexpected JSON token while reading exports or imports"),
        };
    }

    private static ExportsOrImports MakeExportsOrImports(JSONValueType type, object? value)
    {
        return new ExportsOrImports
        {
            JSONValue = new JSONValue { Type = type, Value = value },
        };
    }

    private static Expected<string> ReadExpectedString(ref Utf8JsonReader reader, Expected<string> existing)
    {
        if (reader.TokenType == JsonTokenType.Null)
        {
            return Expected<string>.FromNull();
        }

        string actualJSONType = ActualJSONType(reader.TokenType);
        Expected<string> result = existing.WithActualJSONType(actualJSONType);
        if (reader.TokenType == JsonTokenType.String)
        {
            return result.WithDecodedValue(reader.GetString()!);
        }

        SkipValue(ref reader);
        return result;
    }

    private static Expected<bool> ReadExpectedBool(ref Utf8JsonReader reader, Expected<bool> existing)
    {
        if (reader.TokenType == JsonTokenType.Null)
        {
            return Expected<bool>.FromNull();
        }

        string actualJSONType = ActualJSONType(reader.TokenType);
        Expected<bool> result = existing.WithActualJSONType(actualJSONType);
        if (reader.TokenType is JsonTokenType.True or JsonTokenType.False)
        {
            return result.WithDecodedValue(reader.GetBoolean());
        }

        SkipValue(ref reader);
        return result;
    }

    private static Expected<string[]> ReadExpectedStringArray(ref Utf8JsonReader reader, Expected<string[]> existing)
    {
        if (reader.TokenType == JsonTokenType.Null)
        {
            return Expected<string[]>.FromNull();
        }

        string actualJSONType = ActualJSONType(reader.TokenType);
        Expected<string[]> result = existing.WithActualJSONType(actualJSONType);
        if (reader.TokenType != JsonTokenType.StartArray)
        {
            SkipValue(ref reader);
            return result;
        }

        List<string> elements = [];
        bool decodeSucceeded = true;
        bool abortedAfterError = false;
        while (reader.Read())
        {
            if (reader.TokenType == JsonTokenType.EndArray)
            {
                string[] value = elements.ToArray();
                return decodeSucceeded
                    ? result.WithDecodedValue(value)
                    : result.WithDecodedFailureValue(value);
            }

            if (abortedAfterError)
            {
                SkipValue(ref reader);
                continue;
            }

            switch (reader.TokenType)
            {
                case JsonTokenType.String:
                    elements.Add(reader.GetString()!);
                    break;
                case JsonTokenType.Null:
                    elements.Add(string.Empty);
                    break;
                default:
                    elements.Add(string.Empty);
                    decodeSucceeded = false;
                    abortedAfterError = true;
                    SkipValue(ref reader);
                    break;
            }
        }

        throw UnexpectedEnd();
    }

    private static Expected<Dictionary<string, string>> ReadExpectedStringMap(
        ref Utf8JsonReader reader,
        Expected<Dictionary<string, string>> existing)
    {
        if (reader.TokenType == JsonTokenType.Null)
        {
            return Expected<Dictionary<string, string>>.FromNull();
        }

        string actualJSONType = ActualJSONType(reader.TokenType);
        Expected<Dictionary<string, string>> result = existing.WithActualJSONType(actualJSONType);
        if (reader.TokenType != JsonTokenType.StartObject)
        {
            SkipValue(ref reader);
            return result;
        }

        Dictionary<string, string> value = existing.Value ?? new Dictionary<string, string>(StringComparer.Ordinal);
        HashSet<string> seen = new(StringComparer.Ordinal);
        bool decodeSucceeded = true;
        bool abortedAfterError = false;
        while (reader.Read())
        {
            if (reader.TokenType == JsonTokenType.EndObject)
            {
                return decodeSucceeded
                    ? result.WithDecodedValue(value)
                    : result.WithDecodedFailureValue(value);
            }

            string propertyName = ReadPropertyName(ref reader);
            RequireRead(ref reader);
            if (abortedAfterError)
            {
                SkipValue(ref reader);
                continue;
            }

            if (!seen.Add(propertyName))
            {
                decodeSucceeded = false;
                abortedAfterError = true;
                SkipValue(ref reader);
                continue;
            }

            switch (reader.TokenType)
            {
                case JsonTokenType.String:
                    value[propertyName] = reader.GetString()!;
                    break;
                case JsonTokenType.Null:
                    value[propertyName] = string.Empty;
                    break;
                default:
                    value[propertyName] = string.Empty;
                    decodeSucceeded = false;
                    abortedAfterError = true;
                    SkipValue(ref reader);
                    break;
            }
        }

        throw UnexpectedEnd();
    }

    private static (Expected<ContentMapperFields> Value, bool RawValid) ReadExpectedContentMapperFields(
        ref Utf8JsonReader reader,
        Expected<ContentMapperFields> existing)
    {
        if (reader.TokenType == JsonTokenType.Null)
        {
            return (Expected<ContentMapperFields>.FromNull(), true);
        }

        string actualJSONType = ActualJSONType(reader.TokenType);
        Expected<ContentMapperFields> result = existing.WithActualJSONType(actualJSONType);
        if (reader.TokenType != JsonTokenType.StartObject)
        {
            SkipValue(ref reader);
            return (result, true);
        }

        ContentMapperFields value = existing.Value;
        HashSet<string> seen = new(StringComparer.Ordinal);
        bool rawValid = true;
        bool abortedForDuplicate = false;
        while (reader.Read())
        {
            if (reader.TokenType == JsonTokenType.EndObject)
            {
                Expected<ContentMapperFields> updated = rawValid
                    ? result.WithDecodedValue(value)
                    : result.WithDecodedFailureValue(value);
                return (updated, rawValid);
            }

            string propertyName = ReadPropertyName(ref reader);
            RequireRead(ref reader);
            if (abortedForDuplicate)
            {
                SkipValue(ref reader);
                continue;
            }

            if (!seen.Add(propertyName))
            {
                rawValid = false;
                abortedForDuplicate = true;
                SkipValue(ref reader);
                continue;
            }

            switch (propertyName)
            {
                case "extensions":
                    value.Extensions = ReadExpectedStringArray(ref reader, value.Extensions);
                    break;
                case "exec":
                    value.Exec = ReadExpectedStringArray(ref reader, value.Exec);
                    break;
                case "compilerOptions":
                    value.CompilerOptions = ReadExpectedStringArray(ref reader, value.CompilerOptions);
                    break;
                case "dynamicConfig":
                    value.DynamicConfig = ReadExpectedBool(ref reader, value.DynamicConfig);
                    break;
                case "outputExtensions":
                    value.OutputExtensions = ReadExpectedStringMap(ref reader, value.OutputExtensions);
                    break;
                default:
                    SkipValue(ref reader);
                    break;
            }
        }

        throw UnexpectedEnd();
    }

    private static Expected<TypeScriptFields> ReadExpectedTypeScriptFields(
        ref Utf8JsonReader reader,
        Expected<TypeScriptFields> existing)
    {
        if (reader.TokenType == JsonTokenType.Null)
        {
            return Expected<TypeScriptFields>.FromNull();
        }

        string actualJSONType = ActualJSONType(reader.TokenType);
        Expected<TypeScriptFields> result = existing.WithActualJSONType(actualJSONType);
        if (reader.TokenType != JsonTokenType.StartObject)
        {
            SkipValue(ref reader);
            return result;
        }

        TypeScriptFields value = existing.Value;
        HashSet<string> seen = new(StringComparer.Ordinal);
        bool decodeSucceeded = true;
        bool abortedForDuplicate = false;
        while (reader.Read())
        {
            if (reader.TokenType == JsonTokenType.EndObject)
            {
                return decodeSucceeded
                    ? result.WithDecodedValue(value)
                    : result.WithDecodedFailureValue(value);
            }

            string propertyName = ReadPropertyName(ref reader);
            RequireRead(ref reader);
            if (abortedForDuplicate)
            {
                SkipValue(ref reader);
                continue;
            }

            if (!seen.Add(propertyName))
            {
                decodeSucceeded = false;
                abortedForDuplicate = true;
                SkipValue(ref reader);
                continue;
            }

            // The nested json.Unmarshal performed by Expected.UnmarshalJSON uses
            // default duplicate-name rejection while scanning each typed value.
            if (HasDuplicateNames(reader))
            {
                decodeSucceeded = false;
                abortedForDuplicate = true;
                SkipValue(ref reader);
                continue;
            }

            if (propertyName == "contentMapper")
            {
                (Expected<ContentMapperFields> contentMapper, bool rawValid) =
                    ReadExpectedContentMapperFields(ref reader, value.ContentMapper);
                if (!rawValid)
                {
                    decodeSucceeded = false;
                    abortedForDuplicate = true;
                    continue;
                }

                value.ContentMapper = contentMapper;
            }
            else
            {
                SkipValue(ref reader);
            }
        }

        throw UnexpectedEnd();
    }

    private static double ReadDouble(ref Utf8JsonReader reader)
    {
        double value;
        try
        {
            value = reader.GetDouble();
        }
        catch (Exception exception) when (exception is FormatException or OverflowException)
        {
            throw new JsonException("cannot unmarshal JSON number into float64", exception);
        }

        if (!double.IsFinite(value))
        {
            throw new JsonException("cannot unmarshal JSON number into float64");
        }

        return value;
    }

    private static void SkipValue(ref Utf8JsonReader reader)
    {
        if (reader.TokenType is not (JsonTokenType.StartArray or JsonTokenType.StartObject))
        {
            return;
        }

        int depth = 0;
        while (true)
        {
            if (reader.TokenType is JsonTokenType.StartArray or JsonTokenType.StartObject)
            {
                depth++;
            }
            else if (reader.TokenType is JsonTokenType.EndArray or JsonTokenType.EndObject)
            {
                depth--;
                if (depth == 0)
                {
                    return;
                }
            }

            RequireRead(ref reader);
        }
    }

    private static bool HasDuplicateNames(Utf8JsonReader reader)
    {
        if (reader.TokenType is not (JsonTokenType.StartArray or JsonTokenType.StartObject))
        {
            return false;
        }

        List<HashSet<string>?> containers =
        [
            reader.TokenType == JsonTokenType.StartObject ? new HashSet<string>(StringComparer.Ordinal) : null,
        ];
        bool duplicate = false;
        while (containers.Count > 0)
        {
            RequireRead(ref reader);
            switch (reader.TokenType)
            {
                case JsonTokenType.PropertyName:
                    if (!containers[^1]!.Add(reader.GetString()!))
                    {
                        duplicate = true;
                    }

                    break;
                case JsonTokenType.StartObject:
                    containers.Add(new HashSet<string>(StringComparer.Ordinal));
                    break;
                case JsonTokenType.StartArray:
                    containers.Add(null);
                    break;
                case JsonTokenType.EndObject:
                case JsonTokenType.EndArray:
                    containers.RemoveAt(containers.Count - 1);
                    break;
            }
        }

        return duplicate;
    }

    private static string ReadPropertyName(ref Utf8JsonReader reader)
    {
        if (reader.TokenType != JsonTokenType.PropertyName)
        {
            throw new JsonException("expected a JSON property name");
        }

        return reader.GetString()!;
    }

    private static string ActualJSONType(JsonTokenType tokenType)
    {
        return tokenType switch
        {
            JsonTokenType.Null => "null",
            JsonTokenType.String => "string",
            JsonTokenType.Number => "number",
            JsonTokenType.True or JsonTokenType.False => "boolean",
            JsonTokenType.StartArray => "array",
            JsonTokenType.StartObject => "object",
            _ => "unknown",
        };
    }

    private static void RequireRead(ref Utf8JsonReader reader)
    {
        if (!reader.Read())
        {
            throw UnexpectedEnd();
        }
    }

    private static void EnsureEnd(ref Utf8JsonReader reader)
    {
        if (reader.Read())
        {
            throw new JsonException("invalid character after top-level package.json value");
        }
    }

    private static void ValidateUtf8(byte[] data)
    {
        try
        {
            _ = StrictUtf8.GetCharCount(data);
        }
        catch (DecoderFallbackException exception)
        {
            throw new JsonException("invalid UTF-8 in package.json text", exception);
        }
    }

    private sealed class JSONValueFrame
    {
        internal OrderedMap<string, JSONValue>? Object { get; init; }

        internal List<JSONValue>? Array { get; init; }

        internal string? PropertyName { get; set; }
    }

    private sealed class ExportsOrImportsFrame
    {
        internal OrderedMap<string, ExportsOrImports>? Object { get; init; }

        internal List<ExportsOrImports>? Array { get; init; }

        internal string? PropertyName { get; set; }
    }

    private static JsonException UnexpectedEnd()
    {
        return new JsonException("unexpected end of JSON input");
    }
}
