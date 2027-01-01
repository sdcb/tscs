// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the Apache License, Version 2.0.
// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/collections/ordered_map.go.
// Modifications: C# port for TypeScriptCS; AOT-safe explicit JSON adapters; Apache-2.0.

using System.Collections;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace TypeScriptCS.Collections;

/// <summary>Writes one ordered map value to a UTF-8 JSON encoder.</summary>
internal delegate void OrderedMapJSONValueWriter<TValue>(Utf8JsonWriter encoder, TValue value);

/// <summary>Reads one ordered map value from a UTF-8 JSON decoder.</summary>
internal delegate TValue OrderedMapJSONValueReader<TValue>(ref Utf8JsonReader decoder);

/// <summary>Resolves one ordered map key to a JSON property name.</summary>
internal delegate string OrderedMapJSONKeyWriter<TKey>(TKey key);

/// <summary>Parses one JSON property name into an ordered map key.</summary>
internal delegate TKey OrderedMapJSONKeyReader<TKey>(string keyName);

/// <summary>An insertion ordered map.</summary>
internal sealed class OrderedMap<TKey, TValue> : IOrderedMapJSONMarshaler
    where TKey : notnull
{
    private readonly List<TKey> _keys;
    private Dictionary<TKey, TValue>? _map;

    /// <summary>Creates an empty map.</summary>
    internal OrderedMap()
    {
        _keys = new List<TKey>();
    }

    /// <summary>Creates an empty map with storage reserved for a size hint.</summary>
    internal OrderedMap(int sizeHint)
    {
        _keys = new List<TKey>(sizeHint);
        _map = new Dictionary<TKey, TValue>(sizeHint);
    }

    /// <summary>Creates a map from entries in their given order.</summary>
    internal OrderedMap(IReadOnlyList<MapEntry<TKey, TValue>>? items)
        : this(items?.Count ?? 0)
    {
        if (items is null)
        {
            return;
        }

        foreach (var item in items)
        {
            Set(item.Key, item.Value);
        }
    }

    private OrderedMap(OrderedMap<TKey, TValue> source)
    {
        _keys = new List<TKey>(source._keys);
        _map = source._map is null ? null : new Dictionary<TKey, TValue>(source._map);
    }

    /// <summary>Creates an empty map with storage reserved for a size hint.</summary>
    internal static OrderedMap<TKey, TValue> CreateWithSizeHint(int hint)
    {
        return new OrderedMap<TKey, TValue>(hint);
    }

    /// <summary>Sets a key-value pair in the map.</summary>
    internal void Set(TKey key, TValue value)
    {
        _map ??= new Dictionary<TKey, TValue>();

        if (!_map.ContainsKey(key))
        {
            _keys.Add(key);
        }

        _map[key] = value;
    }

    /// <summary>Retrieves a value from the map and reports whether the key was present.</summary>
    internal (TValue Value, bool Found) Get(TKey key)
    {
        if (_map is not null && _map.TryGetValue(key, out var value))
        {
            return (value, true);
        }

        return (default!, false);
    }

    /// <summary>Retrieves a value or the zero value of <typeparamref name="TValue"/> when absent.</summary>
    internal TValue GetOrZero(TKey key)
    {
        if (_map is not null && _map.TryGetValue(key, out var value))
        {
            return value;
        }

        return default!;
    }

    /// <summary>Retrieves the key-value pair at the specified index.</summary>
    internal (TKey Key, TValue Value, bool Found) EntryAt(int index)
    {
        if (index < 0 || index >= _keys.Count)
        {
            return (default!, default!, false);
        }

        var key = _keys[index];
        if (_map is not null && _map.TryGetValue(key, out var value))
        {
            return (key, value, true);
        }

        return (key, default!, true);
    }

    /// <summary>Returns true if the map contains the key.</summary>
    internal bool Has(TKey key)
    {
        return _map is not null && _map.ContainsKey(key);
    }

    /// <summary>Deletes a key-value pair from the map.</summary>
    internal (TValue Value, bool Deleted) Delete(TKey key)
    {
        if (_map is null || !_map.TryGetValue(key, out var value))
        {
            return (default!, false);
        }

        _map.Remove(key);

        // Avoid scanning the keys when removing entries from the end.
        var last = _keys.Count - 1;
        if (EqualityComparer<TKey>.Default.Equals(_keys[last], key))
        {
            _keys[last] = default!;
            _keys.RemoveAt(last);
            return (value, true);
        }

        var index = _keys.IndexOf(key);
        if (index == 0)
        {
            _keys[0] = default!;
            _keys.RemoveAt(0);
        }
        else
        {
            _keys.RemoveAt(index);
        }

        return (value, true);
    }

    /// <summary>Enumerates keys in insertion order, or yields nothing for a nil map.</summary>
    internal static IEnumerable<TKey> EnumerateKeys(OrderedMap<TKey, TValue>? map)
    {
        if (map is null)
        {
            yield break;
        }

        // Use the current count so that items appended during iteration are visited.
        for (var i = 0; i < map._keys.Count; i++)
        {
            yield return map._keys[i];
        }
    }

    /// <summary>Enumerates values in key insertion order, or yields nothing for a nil map.</summary>
    internal static IEnumerable<TValue> EnumerateValues(OrderedMap<TKey, TValue>? map)
    {
        if (map is null)
        {
            yield break;
        }

        // Use the current count so that items appended during iteration are visited.
        for (var i = 0; i < map._keys.Count; i++)
        {
            var key = map._keys[i];
            yield return map._map is not null && map._map.TryGetValue(key, out var value)
                ? value
                : default!;
        }
    }

    /// <summary>Enumerates entries in insertion order, or yields nothing for a nil map.</summary>
    internal static IEnumerable<MapEntry<TKey, TValue>> EnumerateEntries(OrderedMap<TKey, TValue>? map)
    {
        if (map is null)
        {
            yield break;
        }

        // Use the current count so that items appended during iteration are visited.
        for (var i = 0; i < map._keys.Count; i++)
        {
            var key = map._keys[i];
            var value = map._map is not null && map._map.TryGetValue(key, out var found)
                ? found
                : default!;
            yield return new MapEntry<TKey, TValue> { Key = key, Value = value };
        }
    }

    /// <summary>Removes all key-value pairs and retains allocated storage.</summary>
    internal void Clear()
    {
        _keys.Clear();
        _map?.Clear();
    }

    /// <summary>Returns a shallow clone, or null for a nil map.</summary>
    internal static OrderedMap<TKey, TValue>? CloneCore(OrderedMap<TKey, TValue>? map)
    {
        return map is null ? null : new OrderedMap<TKey, TValue>(map);
    }

    /// <summary>Returns the entry count, or zero for a nil map.</summary>
    internal static int SizeCore(OrderedMap<TKey, TValue>? map)
    {
        return map?._keys.Count ?? 0;
    }

    /// <summary>Compares key order and values using the supplied value equality.</summary>
    internal static bool EqualFuncCore(
        OrderedMap<TKey, TValue>? map,
        OrderedMap<TKey, TValue>? other,
        Func<TValue, TValue, bool> equal)
    {
        if (ReferenceEquals(map, other))
        {
            return true;
        }

        if (map is null || other is null)
        {
            return false;
        }

        if (!map._keys.SequenceEqual(other._keys))
        {
            return false;
        }

        var mapCount = map._map?.Count ?? 0;
        var otherCount = other._map?.Count ?? 0;
        if (mapCount != otherCount)
        {
            return false;
        }

        if (map._map is null)
        {
            return true;
        }

        foreach (var entry in map._map)
        {
            if (other._map is null
                || !other._map.TryGetValue(entry.Key, out var otherValue)
                || !equal(entry.Value, otherValue))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Writes this map as a JSON object in insertion order.</summary>
    /// <remarks>
    /// The default path handles built-in scalar, enum, JSON DOM, dictionary, sequence, and
    /// nested ordered-map values without reflection. Use a <see cref="JsonTypeInfo{T}"/> or
    /// delegate overload for other value types.
    /// </remarks>
    internal void MarshalJSONTo(Utf8JsonWriter encoder)
    {
        MarshalJSONToCore(encoder, WriteDefaultJSONValue, writeKey: null);
    }

    /// <summary>Writes this map using explicit trim- and AOT-safe value metadata.</summary>
    internal void MarshalJSONTo(Utf8JsonWriter encoder, JsonTypeInfo<TValue> valueTypeInfo)
    {
        ArgumentNullException.ThrowIfNull(valueTypeInfo);
        MarshalJSONToCore(
            encoder,
            (writer, value) =>
            {
                if (value is IOrderedMapJSONMarshaler marshaler)
                {
                    marshaler.MarshalJSONTo(writer);
                }
                else
                {
                    JsonSerializer.Serialize(writer, value, valueTypeInfo);
                }
            },
            writeKey: null);
    }

    /// <summary>Writes this map using explicit value and optional key delegates.</summary>
    internal void MarshalJSONTo(
        Utf8JsonWriter encoder,
        OrderedMapJSONValueWriter<TValue> writeValue,
        OrderedMapJSONKeyWriter<TKey>? writeKey = null)
    {
        ArgumentNullException.ThrowIfNull(writeValue);
        MarshalJSONToCore(encoder, writeValue, writeKey);
    }

    private void MarshalJSONToCore(
        Utf8JsonWriter encoder,
        OrderedMapJSONValueWriter<TValue> writeValue,
        OrderedMapJSONKeyWriter<TKey>? writeKey)
    {
        encoder.WriteStartObject();

        var count = _keys.Count;
        for (var i = 0; i < count; i++)
        {
            var key = _keys[i];
            var keyName = writeKey is null ? ResolveKeyName(key) : writeKey(key);
            encoder.WritePropertyName(keyName);
            writeValue(encoder, _map![key]);
        }

        encoder.WriteEndObject();
    }

    void IOrderedMapJSONMarshaler.MarshalJSONTo(Utf8JsonWriter encoder)
    {
        MarshalJSONTo(encoder);
    }

    private static string ResolveKeyName(TKey key)
    {
        return ResolveKeyNameObject(key);
    }

    private static string ResolveKeyNameObject(object? value)
    {
        if (value is null)
        {
            throw new InvalidOperationException("unexpected map key type");
        }

        if (value is string stringKey)
        {
            return stringKey;
        }

        if (value is nint nativeInt)
        {
            return nativeInt.ToString(CultureInfo.InvariantCulture);
        }

        if (value is nuint nativeUInt)
        {
            return nativeUInt.ToString(CultureInfo.InvariantCulture);
        }

        var type = value.GetType();
        var code = type.IsEnum ? Type.GetTypeCode(Enum.GetUnderlyingType(type)) : Type.GetTypeCode(type);
        return code switch
        {
            TypeCode.SByte => Convert.ToSByte(value, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture),
            TypeCode.Byte => Convert.ToByte(value, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture),
            TypeCode.Int16 => Convert.ToInt16(value, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture),
            TypeCode.UInt16 => Convert.ToUInt16(value, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture),
            TypeCode.Int32 => Convert.ToInt32(value, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture),
            TypeCode.UInt32 => Convert.ToUInt32(value, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture),
            TypeCode.Int64 => Convert.ToInt64(value, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture),
            TypeCode.UInt64 => Convert.ToUInt64(value, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture),
            TypeCode.Char => ((char)value).ToString(),
            TypeCode.Decimal => ((decimal)value).ToString(CultureInfo.InvariantCulture),
            _ => value is IFormattable formattable
                ? formattable.ToString(null, CultureInfo.InvariantCulture) ?? string.Empty
                : throw new InvalidOperationException("unexpected map key type"),
        };
    }

    /// <summary>
    /// Reads the next JSON value as an object into this map in source order.
    /// The reader must be positioned before the value's first token.
    /// The default path handles built-in scalar, enum, JSON DOM, and nested ordered-map values
    /// without reflection. Use a <see cref="JsonTypeInfo{T}"/> or delegate overload for other
    /// value types and custom keys.
    /// </summary>
    internal void UnmarshalJSONFrom(ref Utf8JsonReader decoder)
    {
        UnmarshalJSONFromCore(ref decoder, ReadDefaultJSONValue, readKey: null);
    }

    /// <summary>
    /// Reads the next JSON value as an object using explicit trim- and AOT-safe metadata.
    /// The reader must be positioned before the value's first token.
    /// </summary>
    internal void UnmarshalJSONFrom(
        ref Utf8JsonReader decoder,
        JsonTypeInfo<TValue> valueTypeInfo,
        JsonTypeInfo<TKey>? keyTypeInfo = null)
    {
        ArgumentNullException.ThrowIfNull(valueTypeInfo);
        UnmarshalJSONFromCore(
            ref decoder,
            (ref Utf8JsonReader reader) => JsonSerializer.Deserialize<TValue>(ref reader, valueTypeInfo)!,
            keyTypeInfo is null ? null : name => ParseKeyNameWithJSONTypeInfo(name, keyTypeInfo));
    }

    /// <summary>
    /// Reads the next JSON value as an object using explicit value and optional key delegates.
    /// The reader must be positioned before the value's first token.
    /// </summary>
    internal void UnmarshalJSONFrom(
        ref Utf8JsonReader decoder,
        OrderedMapJSONValueReader<TValue> readValue,
        OrderedMapJSONKeyReader<TKey>? readKey = null)
    {
        ArgumentNullException.ThrowIfNull(readValue);
        UnmarshalJSONFromCore(ref decoder, readValue, readKey);
    }

    private void UnmarshalJSONFromCore(
        ref Utf8JsonReader decoder,
        OrderedMapJSONValueReader<TValue> readValue,
        OrderedMapJSONKeyReader<TKey>? readKey)
    {
        if (!decoder.Read())
        {
            throw new JsonException("Unexpected end of JSON input.");
        }

        if (decoder.TokenType == JsonTokenType.Null)
        {
            return;
        }

        if (decoder.TokenType != JsonTokenType.StartObject)
        {
            throw new InvalidOperationException("cannot unmarshal non-object JSON value into Map");
        }

        while (decoder.Read())
        {
            if (decoder.TokenType == JsonTokenType.EndObject)
            {
                return;
            }

            if (decoder.TokenType != JsonTokenType.PropertyName)
            {
                throw new JsonException("Expected a property name.");
            }

            var keyName = decoder.GetString() ?? string.Empty;
            TKey key;
            try
            {
                key = readKey is null ? ParseKeyName(keyName) : readKey(keyName);
            }
            catch (Exception ex) when (ex is FormatException or OverflowException or InvalidOperationException)
            {
                throw new JsonException(
                    $"Cannot unmarshal JSON object property name '{keyName}' into {typeof(TKey).Name}.",
                    ex);
            }

            if (!decoder.Read())
            {
                throw new JsonException("Unexpected end of JSON input.");
            }

            var value = decoder.TokenType == JsonTokenType.Null
                ? default!
                : readValue(ref decoder);
            Set(key, value);
        }

        throw new JsonException("Unexpected end of JSON input.");
    }

    private static TKey ParseKeyName(string name)
    {
        var keyType = typeof(TKey);
        if (keyType == typeof(string))
        {
            return (TKey)(object)name;
        }

        if (keyType == typeof(char))
        {
            if (name.Length != 1)
            {
                throw new FormatException("A JSON map key for Char must contain one character.");
            }

            return (TKey)(object)name[0];
        }

        var parseType = keyType.IsEnum ? Enum.GetUnderlyingType(keyType) : keyType;
        object parsed;

        if (parseType == typeof(nint))
        {
            parsed = checked((nint)long.Parse(name, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture));
        }
        else if (parseType == typeof(nuint))
        {
            parsed = checked((nuint)ulong.Parse(name, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture));
        }
        else if (parseType == typeof(Int128))
        {
            parsed = Int128.Parse(name, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
        }
        else if (parseType == typeof(UInt128))
        {
            parsed = UInt128.Parse(name, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
        }
        else if (parseType == typeof(Guid))
        {
            parsed = Guid.Parse(name);
        }
        else if (parseType == typeof(DateOnly))
        {
            parsed = DateOnly.Parse(name, CultureInfo.InvariantCulture);
        }
        else if (parseType == typeof(TimeOnly))
        {
            parsed = TimeOnly.Parse(name, CultureInfo.InvariantCulture);
        }
        else if (parseType == typeof(DateTime))
        {
            parsed = DateTime.Parse(name, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
        }
        else if (parseType == typeof(DateTimeOffset))
        {
            parsed = DateTimeOffset.Parse(name, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
        }
        else if (parseType == typeof(TimeSpan))
        {
            parsed = TimeSpan.Parse(name, CultureInfo.InvariantCulture);
        }
        else
        {
            parsed = Type.GetTypeCode(parseType) switch
            {
                TypeCode.SByte => (object)sbyte.Parse(name, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture),
                TypeCode.Byte => (object)byte.Parse(name, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture),
                TypeCode.Int16 => (object)short.Parse(name, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture),
                TypeCode.UInt16 => (object)ushort.Parse(name, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture),
                TypeCode.Int32 => (object)int.Parse(name, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture),
                TypeCode.UInt32 => (object)uint.Parse(name, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture),
                TypeCode.Int64 => (object)long.Parse(name, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture),
                TypeCode.UInt64 => (object)ulong.Parse(name, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture),
                TypeCode.Decimal => (object)decimal.Parse(
                    name,
                    NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
                    CultureInfo.InvariantCulture),
                _ => throw new NotSupportedException("unexpected map key type"),
            };
        }

        if (keyType.IsEnum)
        {
            return (TKey)Enum.ToObject(keyType, parsed);
        }

        return (TKey)parsed;
    }

    private static TKey ParseKeyNameWithJSONTypeInfo(string name, JsonTypeInfo<TKey> keyTypeInfo)
    {
        var json = "\"" + JsonEncodedText.Encode(name).Value + "\"";
        var value = JsonSerializer.Deserialize<TKey>(json, keyTypeInfo);
        return value is null
            ? throw new JsonException($"Cannot unmarshal JSON object property name '{name}' into {typeof(TKey).Name}.")
            : value;
    }

    private static void WriteDefaultJSONValue(Utf8JsonWriter encoder, TValue value)
    {
        WriteJSONValue(encoder, value);
    }

    private static void WriteJSONValue(Utf8JsonWriter encoder, object? value)
    {
        switch (value)
        {
            case null:
                encoder.WriteNullValue();
                return;
            case IOrderedMapJSONMarshaler marshaler:
                marshaler.MarshalJSONTo(encoder);
                return;
            case JsonDocument document:
                document.RootElement.WriteTo(encoder);
                return;
            case JsonElement element:
                element.WriteTo(encoder);
                return;
            case string text:
                encoder.WriteStringValue(text);
                return;
            case char character:
                encoder.WriteStringValue(character.ToString());
                return;
            case bool boolean:
                encoder.WriteBooleanValue(boolean);
                return;
            case sbyte number:
                encoder.WriteNumberValue(number);
                return;
            case byte number:
                encoder.WriteNumberValue(number);
                return;
            case short number:
                encoder.WriteNumberValue(number);
                return;
            case ushort number:
                encoder.WriteNumberValue(number);
                return;
            case int number:
                encoder.WriteNumberValue(number);
                return;
            case uint number:
                encoder.WriteNumberValue(number);
                return;
            case long number:
                encoder.WriteNumberValue(number);
                return;
            case ulong number:
                encoder.WriteNumberValue(number);
                return;
            case float number:
                encoder.WriteNumberValue(number);
                return;
            case double number:
                encoder.WriteNumberValue(number);
                return;
            case decimal number:
                encoder.WriteNumberValue(number);
                return;
            case nint number:
                encoder.WriteNumberValue((long)number);
                return;
            case nuint number:
                encoder.WriteNumberValue((ulong)number);
                return;
            case Int128 number:
                encoder.WriteRawValue(number.ToString(null, CultureInfo.InvariantCulture), skipInputValidation: false);
                return;
            case UInt128 number:
                encoder.WriteRawValue(number.ToString(null, CultureInfo.InvariantCulture), skipInputValidation: false);
                return;
            case Enum enumValue:
                encoder.WriteRawValue(ResolveKeyNameObject(enumValue), skipInputValidation: false);
                return;
            case Guid guid:
                encoder.WriteStringValue(guid);
                return;
            case DateTime dateTime:
                encoder.WriteStringValue(dateTime);
                return;
            case DateTimeOffset dateTimeOffset:
                encoder.WriteStringValue(dateTimeOffset);
                return;
            case DateOnly date:
                encoder.WriteStringValue(date.ToString("O", CultureInfo.InvariantCulture));
                return;
            case TimeOnly time:
                encoder.WriteStringValue(time.ToString("O", CultureInfo.InvariantCulture));
                return;
            case TimeSpan duration:
                encoder.WriteStringValue(duration.ToString("c", CultureInfo.InvariantCulture));
                return;
            case Uri uri:
                encoder.WriteStringValue(uri.OriginalString);
                return;
            case byte[] bytes:
                encoder.WriteBase64StringValue(bytes);
                return;
            case JsonEncodedText encodedText:
                encoder.WriteStringValue(encodedText);
                return;
            case IDictionary dictionary:
                encoder.WriteStartObject();
                foreach (DictionaryEntry entry in dictionary)
                {
                    encoder.WritePropertyName(ResolveKeyNameObject(entry.Key));
                    WriteJSONValue(encoder, entry.Value);
                }

                encoder.WriteEndObject();
                return;
            case IEnumerable enumerable:
                encoder.WriteStartArray();
                foreach (var item in enumerable)
                {
                    WriteJSONValue(encoder, item);
                }

                encoder.WriteEndArray();
                return;
            default:
                throw new NotSupportedException(
                    "Cannot serialize the JSON value without an explicit JSON adapter.");
        }
    }

    private static TValue ReadDefaultJSONValue(ref Utf8JsonReader decoder)
    {
        try
        {
            var declaredType = typeof(TValue);
            var targetType = Nullable.GetUnderlyingType(declaredType) ?? declaredType;

            if (targetType == typeof(JsonElement))
            {
                return (TValue)(object)ReadJSONElement(ref decoder);
            }

            if (targetType == typeof(JsonDocument))
            {
                return (TValue)(object)JsonDocument.ParseValue(ref decoder);
            }

            if (targetType == typeof(object))
            {
                return (TValue)(object)ReadJSONElement(ref decoder);
            }

            if (targetType == typeof(string))
            {
                return (TValue)(object)decoder.GetString()!;
            }

            if (targetType == typeof(char))
            {
                var text = decoder.GetString()!;
                if (text.Length != 1)
                {
                    throw new FormatException("A JSON value for Char must contain one character.");
                }

                return (TValue)(object)text[0];
            }

            if (targetType == typeof(bool))
            {
                return (TValue)(object)decoder.GetBoolean();
            }

            if (targetType == typeof(sbyte))
            {
                return (TValue)(object)checked((sbyte)decoder.GetInt32());
            }

            if (targetType == typeof(byte))
            {
                return (TValue)(object)decoder.GetByte();
            }

            if (targetType == typeof(short))
            {
                return (TValue)(object)checked((short)decoder.GetInt32());
            }

            if (targetType == typeof(ushort))
            {
                return (TValue)(object)checked((ushort)decoder.GetUInt32());
            }

            if (targetType == typeof(int))
            {
                return (TValue)(object)decoder.GetInt32();
            }

            if (targetType == typeof(uint))
            {
                return (TValue)(object)decoder.GetUInt32();
            }

            if (targetType == typeof(long))
            {
                return (TValue)(object)decoder.GetInt64();
            }

            if (targetType == typeof(ulong))
            {
                return (TValue)(object)decoder.GetUInt64();
            }

            if (targetType == typeof(float))
            {
                return (TValue)(object)decoder.GetSingle();
            }

            if (targetType == typeof(double))
            {
                return (TValue)(object)decoder.GetDouble();
            }

            if (targetType == typeof(decimal))
            {
                return (TValue)(object)decoder.GetDecimal();
            }

            if (targetType == typeof(nint))
            {
                return (TValue)(object)checked((nint)decoder.GetInt64());
            }

            if (targetType == typeof(nuint))
            {
                return (TValue)(object)checked((nuint)decoder.GetUInt64());
            }

            if (targetType == typeof(Int128))
            {
                var text = Encoding.UTF8.GetString(decoder.ValueSpan);
                return (TValue)(object)Int128.Parse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
            }

            if (targetType == typeof(UInt128))
            {
                var text = Encoding.UTF8.GetString(decoder.ValueSpan);
                return (TValue)(object)UInt128.Parse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
            }

            if (targetType.IsEnum)
            {
                var numeric = ReadIntegralJSONValue(ref decoder, Enum.GetUnderlyingType(targetType));
                return (TValue)Enum.ToObject(targetType, numeric);
            }

            if (targetType == typeof(Guid))
            {
                return (TValue)(object)decoder.GetGuid();
            }

            if (targetType == typeof(DateTime))
            {
                return (TValue)(object)decoder.GetDateTime();
            }

            if (targetType == typeof(DateTimeOffset))
            {
                return (TValue)(object)decoder.GetDateTimeOffset();
            }

            if (targetType == typeof(DateOnly))
            {
                return (TValue)(object)DateOnly.Parse(decoder.GetString()!, CultureInfo.InvariantCulture);
            }

            if (targetType == typeof(TimeOnly))
            {
                return (TValue)(object)TimeOnly.Parse(decoder.GetString()!, CultureInfo.InvariantCulture);
            }

            if (targetType == typeof(TimeSpan))
            {
                return (TValue)(object)TimeSpan.Parse(decoder.GetString()!, CultureInfo.InvariantCulture);
            }

            if (targetType == typeof(Uri))
            {
                return (TValue)(object)new Uri(decoder.GetString()!, UriKind.RelativeOrAbsolute);
            }

            if (targetType == typeof(byte[]))
            {
                return (TValue)(object)decoder.GetBytesFromBase64();
            }

            if (targetType == typeof(JsonEncodedText))
            {
                return (TValue)(object)JsonEncodedText.Encode(decoder.GetString()!);
            }

            throw new NotSupportedException(
                "Cannot deserialize the JSON value without an explicit JSON adapter.");
        }
        catch (Exception exception) when (exception is InvalidOperationException or FormatException or OverflowException)
        {
            throw new JsonException($"Cannot unmarshal JSON into {typeof(TValue).Name}.", exception);
        }
    }

    private static JsonElement ReadJSONElement(ref Utf8JsonReader decoder)
    {
        using var document = JsonDocument.ParseValue(ref decoder);
        return document.RootElement.Clone();
    }

    private static object ReadIntegralJSONValue(ref Utf8JsonReader decoder, Type targetType)
    {
        return Type.GetTypeCode(targetType) switch
        {
            TypeCode.SByte => (object)checked((sbyte)decoder.GetInt32()),
            TypeCode.Byte => (object)decoder.GetByte(),
            TypeCode.Int16 => (object)checked((short)decoder.GetInt32()),
            TypeCode.UInt16 => (object)checked((ushort)decoder.GetUInt32()),
            TypeCode.Int32 => (object)decoder.GetInt32(),
            TypeCode.UInt32 => (object)decoder.GetUInt32(),
            TypeCode.Int64 => (object)decoder.GetInt64(),
            TypeCode.UInt64 => (object)decoder.GetUInt64(),
            _ => throw new NotSupportedException("Unexpected enum underlying type."),
        };
    }
}

/// <summary>Describes one key-value entry used to construct an ordered map.</summary>
internal struct MapEntry<TKey, TValue>
{
    /// <summary>Gets or sets the entry key.</summary>
    public TKey Key { get; set; }

    /// <summary>Gets or sets the entry value.</summary>
    public TValue Value { get; set; }
}

/// <summary>Allows an ordered map nested as a value to retain its custom JSON encoding.</summary>
internal interface IOrderedMapJSONMarshaler
{
    /// <summary>Writes this value as JSON to <paramref name="encoder"/>.</summary>
    void MarshalJSONTo(Utf8JsonWriter encoder);
}

/// <summary>Provides the Go-style factory functions for ordered maps.</summary>
internal static class OrderedMap
{
    /// <summary>Creates an empty ordered map with a size hint.</summary>
    internal static OrderedMap<TKey, TValue> NewOrderedMapWithSizeHint<TKey, TValue>(int hint)
        where TKey : notnull
    {
        return OrderedMap<TKey, TValue>.CreateWithSizeHint(hint);
    }

    /// <summary>Creates an ordered map from a list, keeping the first position of duplicate keys.</summary>
    internal static OrderedMap<TKey, TValue> NewOrderedMapFromList<TKey, TValue>(
        IReadOnlyList<MapEntry<TKey, TValue>>? items)
        where TKey : notnull
    {
        return new OrderedMap<TKey, TValue>(items);
    }

    /// <summary>Reports added, removed, and modified entries using default value equality.</summary>
    internal static void DiffOrderedMaps<TKey, TValue>(
        OrderedMap<TKey, TValue>? m1,
        OrderedMap<TKey, TValue>? m2,
        Action<TKey, TValue> onAdded,
        Action<TKey, TValue> onRemoved,
        Action<TKey, TValue, TValue> onModified)
        where TKey : notnull
    {
        var comparer = EqualityComparer<TValue>.Default;
        DiffOrderedMapsFunc(
            m1,
            m2,
            (a, b) => comparer.Equals(a, b),
            onAdded,
            onRemoved,
            onModified);
    }

    /// <summary>Reports added, removed, and modified entries using the supplied value equality.</summary>
    internal static void DiffOrderedMapsFunc<TKey, TValue>(
        OrderedMap<TKey, TValue>? m1,
        OrderedMap<TKey, TValue>? m2,
        Func<TValue, TValue, bool> equalValues,
        Action<TKey, TValue> onAdded,
        Action<TKey, TValue> onRemoved,
        Action<TKey, TValue, TValue> onModified)
        where TKey : notnull
    {
        foreach (var entry in OrderedMap<TKey, TValue>.EnumerateEntries(m2))
        {
            if (m1 is null)
            {
                throw new NullReferenceException();
            }

            if (!m1.Has(entry.Key))
            {
                onAdded(entry.Key, entry.Value);
            }
        }

        foreach (var entry in OrderedMap<TKey, TValue>.EnumerateEntries(m1))
        {
            if (m2 is null)
            {
                throw new NullReferenceException();
            }

            var (newValue, found) = m2.Get(entry.Key);
            if (found)
            {
                if (!equalValues(entry.Value, newValue))
                {
                    onModified(entry.Key, entry.Value, newValue);
                }
            }
            else
            {
                onRemoved(entry.Key, entry.Value);
            }
        }
    }
}

/// <summary>Provides null-receiver-compatible operations for ordered maps.</summary>
internal static class OrderedMapExtensions
{
    /// <summary>Returns an iterator over keys in insertion order.</summary>
    internal static IEnumerable<TKey> Keys<TKey, TValue>(this OrderedMap<TKey, TValue>? map)
        where TKey : notnull
    {
        return OrderedMap<TKey, TValue>.EnumerateKeys(map);
    }

    /// <summary>Returns an iterator over values in key insertion order.</summary>
    internal static IEnumerable<TValue> Values<TKey, TValue>(this OrderedMap<TKey, TValue>? map)
        where TKey : notnull
    {
        return OrderedMap<TKey, TValue>.EnumerateValues(map);
    }

    /// <summary>Returns an iterator over key-value entries in insertion order.</summary>
    internal static IEnumerable<MapEntry<TKey, TValue>> Entries<TKey, TValue>(this OrderedMap<TKey, TValue>? map)
        where TKey : notnull
    {
        return OrderedMap<TKey, TValue>.EnumerateEntries(map);
    }

    /// <summary>Returns the number of entries, or zero for a nil map.</summary>
    internal static int Size<TKey, TValue>(this OrderedMap<TKey, TValue>? map)
        where TKey : notnull
    {
        return OrderedMap<TKey, TValue>.SizeCore(map);
    }

    /// <summary>Returns a shallow clone, or null for a nil map.</summary>
    [return: NotNullIfNotNull(nameof(map))]
    internal static OrderedMap<TKey, TValue>? Clone<TKey, TValue>(this OrderedMap<TKey, TValue>? map)
        where TKey : notnull
    {
        return OrderedMap<TKey, TValue>.CloneCore(map);
    }

    /// <summary>Compares insertion order for keys and uses <paramref name="equal"/> for values.</summary>
    internal static bool EqualFunc<TKey, TValue>(
        this OrderedMap<TKey, TValue>? map,
        OrderedMap<TKey, TValue>? other,
        Func<TValue, TValue, bool> equal)
        where TKey : notnull
    {
        return OrderedMap<TKey, TValue>.EqualFuncCore(map, other, equal);
    }
}
