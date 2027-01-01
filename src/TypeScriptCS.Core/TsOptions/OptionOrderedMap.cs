// Apache-2.0 modifications of microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Upstream source: internal/collections/ordered_map.go
// English documentation is part of the TypeScriptCS port.

using System.Diagnostics.CodeAnalysis;

namespace TypeScriptCS.TsOptions;

/// <summary>
/// Minimal insertion-ordered map used by option metadata. Replacing an existing key keeps its
/// original position and replaces only the value, matching upstream OrderedMap.Set.
/// </summary>
internal sealed class OptionOrderedMap<TKey, TValue>
    where TKey : notnull
{
    private readonly List<TKey> _keys = [];
    private readonly Dictionary<TKey, TValue> _values;

    internal OptionOrderedMap()
    {
        _values = new Dictionary<TKey, TValue>();
    }

    internal OptionOrderedMap(IEnumerable<(TKey Key, TValue Value)> entries)
        : this()
    {
        foreach (var (key, value) in entries)
        {
            Set(key, value);
        }
    }

    internal int Count => _keys.Count;

    internal IEnumerable<TKey> Keys
    {
        get
        {
            for (var index = 0; index < _keys.Count; index++)
            {
                yield return _keys[index];
            }
        }
    }

    internal IEnumerable<TValue> Values
    {
        get
        {
            for (var index = 0; index < _keys.Count; index++)
            {
                yield return _values[_keys[index]];
            }
        }
    }

    internal IEnumerable<KeyValuePair<TKey, TValue>> Entries
    {
        get
        {
            for (var index = 0; index < _keys.Count; index++)
            {
                var key = _keys[index];
                yield return new KeyValuePair<TKey, TValue>(key, _values[key]);
            }
        }
    }

    internal void Set(TKey key, TValue value)
    {
        if (!_values.ContainsKey(key))
        {
            _keys.Add(key);
        }

        _values[key] = value;
    }

    internal bool TryGetValue(TKey key, [MaybeNullWhen(false)] out TValue value) =>
        _values.TryGetValue(key, out value);

    internal TValue? GetOrZero(TKey key) =>
        _values.TryGetValue(key, out var value) ? value : default;

    internal void Clear()
    {
        _keys.Clear();
        _values.Clear();
    }
}
