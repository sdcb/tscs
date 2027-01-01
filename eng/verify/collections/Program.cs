// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/collections.
// Apache-2.0 modifications: repository verification for the C# collections port and AOT-safe JSON paths.

using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using TypeScriptCS.Collections;

namespace CollectionsVerifier;

internal static class Program
{
    private static int s_passed;

    private static int Main()
    {
        try
        {
            Run("OrderedMap order, deletion, reinsertion, and defaults", VerifyOrderedMapOrder);
            Run("OrderedMap clone, identity, iteration, and equality", VerifyOrderedMapIdentity);
            Run("OrderedMap diff callbacks", VerifyOrderedMapDiff);
            Run("OrderedMap JSON order, key conversion, and explicit adapters", VerifyOrderedMapJson);
            Run("OrderedSet order, deletion, reinsertion, default key, and clone", VerifyOrderedSet);
            Run("Set nil, allocation, union, equality, and default key", VerifySet);
            Run("MultiMap values, removal, identity, and grouping", VerifyMultiMap);
            Run("CopyOnWrite nested scopes and reference identity", VerifyCopyOnWrite);
            Run("SyncMap null/default distinction, clone, and concurrency", VerifySyncMap);
            Run("SyncSet membership, snapshot, and concurrency", VerifySyncSet);

            Console.WriteLine($"ALL PASSED ({s_passed} groups)");
            return 0;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine(exception);
            return 1;
        }
    }

    private static void Run(string name, Action verify)
    {
        verify();
        s_passed++;
        Console.WriteLine($"PASS {name}");
    }

    private static void Expect(bool condition, string name)
    {
        if (!condition)
        {
            throw new InvalidDataException($"Assertion failed: {name}");
        }
    }

    private static void ExpectEqual<T>(T actual, T expected, string name)
    {
        if (!EqualityComparer<T>.Default.Equals(actual, expected))
        {
            throw new InvalidDataException($"Assertion failed: {name}; expected={expected}; actual={actual}");
        }
    }

    private static void ExpectSeq<T>(IEnumerable<T> actual, T[] expected, string name)
    {
        T[] actualArray = actual.ToArray();
        if (!actualArray.SequenceEqual(expected))
        {
            throw new InvalidDataException(
                $"Assertion failed: {name}; expected=[{string.Join(",", expected)}]; actual=[{string.Join(",", actualArray)}]");
        }
    }

    private static void ExpectThrows<TException>(Action action, string messagePart, string name)
        where TException : Exception
    {
        try
        {
            action();
        }
        catch (TException exception) when (exception.Message.Contains(messagePart, StringComparison.Ordinal))
        {
            return;
        }

        throw new InvalidDataException(
            $"Assertion failed: {name}; expected {typeof(TException).Name} containing '{messagePart}'");
    }

    private static void VerifyOrderedMapOrder()
    {
        var map = new OrderedMap<int, string>();
        Expect(!map.Has(0), "missing default key");
        var missing = map.Get(1);
        Expect(!missing.Found && missing.Value is null, "missing value is default");
        Expect(map.GetOrZero(1) is null, "GetOrZero missing reference is null");

        map.Set(1, "one");
        map.Set(2, "two");
        map.Set(3, "three");
        map.Set(4, "four");
        map.Set(2, "TWO");
        ExpectSeq(map.Keys(), [1, 2, 3, 4], "overwrite keeps position");
        ExpectSeq(map.Values(), ["one", "TWO", "three", "four"], "values match key order");

        var deletedLast = map.Delete(4);
        Expect(deletedLast.Deleted && deletedLast.Value == "four", "delete last value");
        map.Set(4, "new-four");
        ExpectSeq(map.Keys(), [1, 2, 3, 4], "reinsert after suffix delete appends");

        var deletedMiddle = map.Delete(2);
        Expect(deletedMiddle.Deleted && deletedMiddle.Value == "TWO", "delete middle value");
        var missingDeleted = map.Delete(2);
        Expect(!missingDeleted.Deleted && missingDeleted.Value is null, "second delete returns default");
        map.Set(2, "new-two");
        ExpectSeq(map.Keys(), [1, 3, 4, 2], "reinsert middle key moves to end");

        Expect(map.Delete(1).Deleted, "delete first");
        map.Set(1, "new-one");
        ExpectSeq(map.Keys(), [3, 4, 2, 1], "reinsert first key moves to end");

        ExpectSeq(map.Values(), ["three", "new-four", "new-two", "new-one"], "values after moves");
        ExpectSeq(
            map.Entries().Select(entry => $"{entry.Key}:{entry.Value}"),
            ["3:three", "4:new-four", "2:new-two", "1:new-one"],
            "entries");

        var at = map.EntryAt(1);
        Expect(at.Found && at.Key == 4 && at.Value == "new-four", "EntryAt valid");
        var below = map.EntryAt(-1);
        Expect(!below.Found && below.Key == 0 && below.Value is null, "EntryAt low default");
        var above = map.EntryAt(99);
        Expect(!above.Found && above.Key == 0 && above.Value is null, "EntryAt high default");

        var zeroValue = new OrderedMap<int, int>();
        zeroValue.Set(0, 0);
        var storedZero = zeroValue.Get(0);
        Expect(storedZero.Found && storedZero.Value == 0, "default key and default value are storable");
        var absentZero = zeroValue.Get(1);
        Expect(!absentZero.Found && absentZero.Value == 0, "missing value is default zero");
        Expect(zeroValue.Delete(0).Deleted, "delete default key");
        Expect(!zeroValue.Has(0) && zeroValue.Size() == 0, "default key removed");

        var nullValue = new OrderedMap<string, string?>();
        nullValue.Set("null", null);
        var storedNull = nullValue.Get("null");
        Expect(storedNull.Found && storedNull.Value is null, "stored null differs from missing by Found");
        Expect(nullValue.GetOrZero("missing") is null, "default null value");
    }

    private static void VerifyOrderedMapIdentity()
    {
        var key1 = new object();
        var key2 = new object();
        var value1 = new object();
        var value2 = new object();
        var map = new OrderedMap<object, object>();
        map.Set(key1, value1);
        map.Set(key2, value2);

        var clone = map.Clone();
        Expect(!ReferenceEquals(map, clone), "clone has distinct identity");
        Expect(ReferenceEquals(map.Get(key1).Value, value1), "Get preserves value identity");
        Expect(ReferenceEquals(clone.Get(key1).Value, value1), "clone is shallow for values");
        Expect(ReferenceEquals(clone.Keys().First(), key1), "clone preserves key identity");
        map.Delete(key1);
        ExpectSeq(clone.Keys(), [key1, key2], "clone independent of delete");
        Expect(clone.Size() == 2 && map.Size() == 1, "sizes diverge after delete");

        map.Clear();
        Expect(map.Size() == 0 && !map.Has(key2), "Clear empties map");
        var clearedClone = clone.Clone();
        clearedClone.Clear();
        Expect(clearedClone.Size() == 0 && clone.Size() == 2, "clear clone independent");

        var iterated = new OrderedMap<int, string>();
        iterated.Set(1, "one");
        iterated.Set(2, "two");
        var seen = new List<int>();
        foreach (var key in iterated.Keys())
        {
            seen.Add(key);
            if (key == 1)
            {
                iterated.Set(3, "three");
            }
        }

        ExpectSeq(seen, [1, 2, 3], "iterator observes append");

        OrderedMap<int, string>? nil = null;
        var zero = new OrderedMap<int, string>();
        var allocated = OrderedMap.NewOrderedMapWithSizeHint<int, string>(0);
        var ordered = OrderedMap.NewOrderedMapFromList(
        [
            new MapEntry<int, string> { Key = 1, Value = "a" },
            new MapEntry<int, string> { Key = 2, Value = "b" },
        ]);
        var reversed = OrderedMap.NewOrderedMapFromList(
        [
            new MapEntry<int, string> { Key = 2, Value = "b" },
            new MapEntry<int, string> { Key = 1, Value = "a" },
        ]);
        var uppercase = OrderedMap.NewOrderedMapFromList(
        [
            new MapEntry<int, string> { Key = 1, Value = "A" },
            new MapEntry<int, string> { Key = 2, Value = "B" },
        ]);
        var changed = ordered.Clone();
        changed.Set(2, "c");
        var cleared = ordered.Clone();
        cleared.Clear();
        Func<string, string, bool> caseInsensitive = (a, b) => StringComparer.OrdinalIgnoreCase.Equals(a, b);

        Expect(nil.EqualFunc(nil, caseInsensitive), "nil equals nil");
        Expect(!nil.EqualFunc(zero, caseInsensitive), "nil differs from empty object");
        Expect(zero.EqualFunc(allocated, caseInsensitive), "zero equals allocated empty");
        Expect(zero.EqualFunc(cleared, caseInsensitive), "zero equals cleared");
        Expect(ordered.EqualFunc(ordered, caseInsensitive), "same reference equal");
        Expect(ordered.EqualFunc(ordered.Clone(), caseInsensitive), "clone equal");
        Expect(!ordered.EqualFunc(reversed, caseInsensitive), "order matters");
        Expect(!ordered.EqualFunc(changed, caseInsensitive), "values matter");
        Expect(ordered.EqualFunc(uppercase, caseInsensitive), "custom equality");
        Expect(!zero.EqualFunc(ordered, caseInsensitive), "length matters");
        Expect(
            nil.Size() == 0 && !nil.Keys().Any() && !nil.Values().Any() && !nil.Entries().Any(),
            "nil iterators empty");
        Expect(nil.Clone() is null, "nil clone is nil");

        var duplicateList = OrderedMap.NewOrderedMapFromList(
        [
            new MapEntry<int, string> { Key = 1, Value = "first" },
            new MapEntry<int, string> { Key = 2, Value = "second" },
            new MapEntry<int, string> { Key = 1, Value = "last" },
        ]);
        ExpectSeq(duplicateList.Keys(), [1, 2], "duplicate list keeps first slot");
        ExpectSeq(duplicateList.Values(), ["last", "second"], "duplicate list keeps last value");
    }

    private static void VerifyOrderedMapDiff()
    {
        var m1 = OrderedMap.NewOrderedMapFromList(
        [
            new MapEntry<string, int> { Key = "a", Value = 1 },
            new MapEntry<string, int> { Key = "b", Value = 2 },
            new MapEntry<string, int> { Key = "c", Value = 3 },
            new MapEntry<string, int> { Key = "d", Value = 4 },
        ]);
        var m2 = OrderedMap.NewOrderedMapFromList(
        [
            new MapEntry<string, int> { Key = "b", Value = 20 },
            new MapEntry<string, int> { Key = "e", Value = 5 },
            new MapEntry<string, int> { Key = "a", Value = 1 },
        ]);
        var events = new List<string>();
        OrderedMap.DiffOrderedMaps(
            m1,
            m2,
            (key, value) => events.Add($"add:{key}={value}"),
            (key, value) => events.Add($"remove:{key}={value}"),
            (key, oldValue, newValue) => events.Add($"modify:{key}:{oldValue}->{newValue}"));
        ExpectSeq(
            events,
            ["add:e=5", "modify:b:2->20", "remove:c=3", "remove:d=4"],
            "diff order");

        var custom = new List<string>();
        OrderedMap.DiffOrderedMapsFunc(
            OrderedMap.NewOrderedMapFromList([new MapEntry<string, string> { Key = "x", Value = "A" }]),
            OrderedMap.NewOrderedMapFromList([new MapEntry<string, string> { Key = "x", Value = "a" }]),
            StringComparer.OrdinalIgnoreCase.Equals,
            (key, value) => custom.Add($"add:{key}"),
            (key, value) => custom.Add($"remove:{key}"),
            (key, oldValue, newValue) => custom.Add($"modify:{key}"));
        Expect(custom.Count == 0, "custom value equality suppresses modification");
    }

    private static void VerifyOrderedMapJson()
    {
        var map = new OrderedMap<string, object?>();
        map.Set("a", 1);
        map.Set("b", "two");
        map.Set("c", JsonDocument.Parse("{\"d\":4}").RootElement.Clone());
        ExpectEqual(
            MarshalJson(map),
            "{\"a\":1,\"b\":\"two\",\"c\":{\"d\":4}}",
            "ordered JSON");

        var inner = new OrderedMap<string, int>();
        inner.Set("x", 1);
        inner.Set("y", 2);
        var outer = new OrderedMap<string, object?>();
        outer.Set("first", inner);
        outer.Set("z", 3);
        ExpectEqual(
            MarshalJson(outer),
            "{\"first\":{\"x\":1,\"y\":2},\"z\":3}",
            "nested ordered map JSON");

        var numeric = new OrderedMap<int, string>();
        numeric.Set(2, "two");
        numeric.Set(-1, "minus");
        ExpectEqual(MarshalJson(numeric), "{\"2\":\"two\",\"-1\":\"minus\"}", "numeric keys");

        var unsigned = new OrderedMap<ulong, string>();
        unsigned.Set(ulong.MaxValue, "max");
        unsigned.Set(0, "zero");
        ExpectEqual(
            MarshalJson(unsigned),
            "{\"18446744073709551615\":\"max\",\"0\":\"zero\"}",
            "unsigned key width");
        var unsignedRoundTrip = new OrderedMap<ulong, string>();
        ReadJson(MarshalJson(unsigned), unsignedRoundTrip);
        Expect(unsignedRoundTrip.Get(ulong.MaxValue) == ("max", true), "unsigned key round trip");

        var signed64 = new OrderedMap<long, int>();
        signed64.Set(long.MinValue, 1);
        signed64.Set(long.MaxValue, 2);
        ExpectEqual(
            MarshalJson(signed64),
            "{\"-9223372036854775808\":1,\"9223372036854775807\":2}",
            "signed 64-bit key width");

        var int128 = new OrderedMap<Int128, int>();
        int128.Set(Int128.MinValue, 1);
        int128.Set(Int128.MaxValue, 2);
        var int128Json = MarshalJson(int128);
        ExpectEqual(
            int128Json,
            "{\"-170141183460469231731687303715884105728\":1,\"170141183460469231731687303715884105727\":2}",
            "128-bit key width");
        var int128RoundTrip = new OrderedMap<Int128, int>();
        ReadJson(int128Json, int128RoundTrip);
        Expect(
            int128RoundTrip.Get(Int128.MinValue) == (1, true)
            && int128RoundTrip.Get(Int128.MaxValue) == (2, true),
            "128-bit key round trip");

        var int128Values = new OrderedMap<string, Int128>();
        int128Values.Set("min", Int128.MinValue);
        int128Values.Set("max", Int128.MaxValue);
        var int128ValuesJson = MarshalJson(int128Values);
        var int128ValuesRoundTrip = new OrderedMap<string, Int128>();
        ReadJson(int128ValuesJson, int128ValuesRoundTrip);
        Expect(
            int128ValuesRoundTrip.Get("min") == (Int128.MinValue, true)
            && int128ValuesRoundTrip.Get("max") == (Int128.MaxValue, true),
            "128-bit value round trip");

        var enumMap = new OrderedMap<SampleEnum, int>();
        enumMap.Set(SampleEnum.Negative, 1);
        enumMap.Set(SampleEnum.Large, 2);
        ExpectEqual(MarshalJson(enumMap), "{\"-1\":1,\"5000000000\":2}", "enum numeric keys");

        var ulongEnumMap = new OrderedMap<SampleULongEnum, int>();
        ulongEnumMap.Set(SampleULongEnum.Max, 1);
        var ulongEnumJson = MarshalJson(ulongEnumMap);
        ExpectEqual(
            ulongEnumJson,
            "{\"18446744073709551615\":1}",
            "unsigned 64-bit enum key width");
        var ulongEnumRoundTrip = new OrderedMap<SampleULongEnum, int>();
        ReadJson(ulongEnumJson, ulongEnumRoundTrip);
        Expect(ulongEnumRoundTrip.Get(SampleULongEnum.Max) == (1, true), "unsigned 64-bit enum key round trip");

        var guid = Guid.Parse("00112233-4455-6677-8899-aabbccddeeff");
        var guidMap = new OrderedMap<Guid, int>();
        guidMap.Set(guid, 7);
        ExpectEqual(
            MarshalJson(guidMap),
            "{\"00112233-4455-6677-8899-aabbccddeeff\":7}",
            "Guid key formatting");

        var parsed = new OrderedMap<string, int>();
        ReadJson("{\"a\":1,\"b\":2,\"a\":3}", parsed);
        ExpectSeq(parsed.Keys(), ["a", "b"], "unmarshal keeps first key order");
        ExpectSeq(parsed.Values(), [3, 2], "unmarshal overwrites duplicate value");

        ReadJson("null", parsed);
        Expect(parsed.Size() == 2, "null JSON is a no-op");

        var intKeys = new OrderedMap<int, string>();
        ReadJson("{\"10\":\"ten\",\"-3\":\"minus-three\"}", intKeys);
        ExpectSeq(intKeys.Keys(), [10, -3], "numeric keys unmarshal");
        ExpectSeq(intKeys.Values(), ["ten", "minus-three"], "numeric key values");

        var enumKeys = new OrderedMap<SampleEnum, int>();
        ReadJson("{\"-1\":1,\"5000000000\":2}", enumKeys);
        ExpectSeq(enumKeys.Keys(), [SampleEnum.Negative, SampleEnum.Large], "enum keys unmarshal");

        var guidKeys = new OrderedMap<Guid, int>();
        ReadJson("{\"00112233-4455-6677-8899-aabbccddeeff\":7}", guidKeys);
        Expect(guidKeys.Get(guid) == (7, true), "Guid key deserializer");

        var nested = new OrderedMap<string, JsonElement>();
        ReadJson("{\"a\":{\"x\":[1,2]},\"b\":3}", nested);
        Expect(nested.Get("a").Value.GetProperty("x")[1].GetInt32() == 2, "nested JSON object value");
        Expect(nested.Get("b").Value.GetInt32() == 3, "JSON value advances to next property");

        var nullScalar = new OrderedMap<string, int>();
        ReadJson("{\"a\":null,\"b\":2}", nullScalar);
        Expect(
            nullScalar.Get("a") == (0, true) && nullScalar.Get("b") == (2, true),
            "null scalar leaves default value");

        var escapedKey = new OrderedMap<string, int>();
        ReadJson("{\"a\\\"b\":1}", escapedKey);
        Expect(escapedKey.Get("a\"b") == (1, true), "escaped property name decodes");
        ExpectEqual(MarshalJson(escapedKey), "{\"a\\\"b\":1}", "escaped property name round trip");

        var payloadMap = new OrderedMap<string, Payload>();
        payloadMap.Set("payload", new Payload { Count = 3 });
        var payloadJson = MarshalJson(payloadMap, CollectionsJsonContext.Default.Payload);
        ExpectEqual(payloadJson, "{\"payload\":{\"Count\":3}}", "explicit value JsonTypeInfo serialize");
        var payloadRoundTrip = new OrderedMap<string, Payload>();
        ReadJson(payloadJson, payloadRoundTrip, CollectionsJsonContext.Default.Payload);
        Expect(payloadRoundTrip.Get("payload").Value?.Count == 3, "explicit value JsonTypeInfo deserialize");

        var typedKeys = new OrderedMap<SampleKey, int>();
        ReadJson(
            "{\"alpha\":7,\"beta\":8}",
            typedKeys,
            CollectionsJsonContext.Default.Int32,
            CollectionsJsonContext.Default.SampleKey);
        Expect(
            typedKeys.Get(new SampleKey("alpha")) == (7, true)
            && typedKeys.Get(new SampleKey("beta")) == (8, true),
            "explicit key JsonTypeInfo deserialize");
        ExpectEqual(
            MarshalJson(typedKeys, CollectionsJsonContext.Default.Int32),
            "{\"alpha\":7,\"beta\":8}",
            "explicit key formatter through IFormattable");

        payloadMap.Set("delegate", new Payload { Count = 4 });
        var delegateJson = MarshalJson(
            payloadMap,
            static (writer, value) =>
            {
                writer.WriteStartObject();
                writer.WriteNumber("Count", value.Count);
                writer.WriteEndObject();
            });
        ExpectEqual(
            delegateJson,
            "{\"payload\":{\"Count\":3},\"delegate\":{\"Count\":4}}",
            "explicit value delegate serialize");
        var delegateRoundTrip = new OrderedMap<string, Payload>();
        ReadJson(
            delegateJson,
            delegateRoundTrip,
            static (ref Utf8JsonReader reader) =>
            {
                using var document = JsonDocument.ParseValue(ref reader);
                return new Payload { Count = document.RootElement.GetProperty("Count").GetInt32() };
            });
        Expect(
            delegateRoundTrip.Get("payload").Value?.Count == 3
            && delegateRoundTrip.Get("delegate").Value?.Count == 4,
            "explicit value delegate deserialize");

        var delegatedKeys = new OrderedMap<SampleKey, int>();
        ReadJson(
            "{\"gamma\":9}",
            delegatedKeys,
            static (ref Utf8JsonReader reader) => reader.GetInt32(),
            static name => new SampleKey(name));
        Expect(delegatedKeys.Get(new SampleKey("gamma")) == (9, true), "explicit key delegate deserialize");
        ExpectEqual(
            MarshalJson(
                delegatedKeys,
                static (writer, value) => writer.WriteNumberValue(value),
                static key => key.Value),
            "{\"gamma\":9}",
            "explicit key delegate serialize");

        ExpectThrows<InvalidOperationException>(
            () => ReadJson("\"foo\"", parsed),
            "cannot unmarshal non-object JSON value into Map",
            "non-object JSON rejected");
        ExpectThrows<JsonException>(
            () => ReadJson("{\"a\":1}", new OrderedMap<int, object?>()),
            "unmarshal",
            "invalid numeric key rejected");
        var unsupportedKey = new OrderedMap<object, int>();
        unsupportedKey.Set(new object(), 1);
        ExpectThrows<InvalidOperationException>(
            () => MarshalJson(unsupportedKey),
            "unexpected map key type",
            "unsupported JSON key rejected");
        ExpectThrows<JsonException>(() => ReadJson("{\"a\":}", parsed), "", "invalid JSON value rejected");
    }

    private static void VerifyOrderedSet()
    {
        var set = OrderedSet.NewOrderedSetWithSizeHint<int>(4);
        set.Add(0);
        set.Add(2);
        set.Add(1);
        set.Add(0);
        ExpectSeq(set.Values(), [0, 2, 1], "insertion order and duplicate");
        Expect(set.Has(0) && !set.Has(3), "default key membership");
        Expect(set.Delete(2), "delete existing");
        Expect(!set.Delete(2), "delete missing");
        ExpectSeq(set.Values(), [0, 1], "delete keeps order");
        set.Add(2);
        ExpectSeq(set.Values(), [0, 1, 2], "reinsert appends");

        var clone = set.Clone();
        Expect(!ReferenceEquals(set, clone), "ordered set clone identity");
        clone.Delete(0);
        Expect(set.Size() == 3 && clone.Size() == 2, "ordered set clone independent");
        set.Clear();
        Expect(set.Size() == 0 && !set.Has(2), "ordered set clear");
    }

    private static void VerifySet()
    {
        Set<int>? nil = null;
        var zero = new Set<int>();
        var allocated = Set.NewSetWithSizeHint<int>(0);
        Expect(zero.M is null && allocated.M is not null, "zero versus allocated backing map");
        Expect(!nil.Has(0) && nil.Len() == 0 && nil.Keys() is null, "nil set reads");
        nil.Clear();
        Expect(nil.Clone() is null, "nil clone");
        Expect(Set<int>.Equals(null, null), "both nil sets equal");
        Expect(!zero.Equals((Set<int>?)null), "non-nil differs from nil");
        Expect(zero.Equals(allocated), "unallocated map equals allocated empty");

        Expect(zero.AddIfAbsent(0), "add default key");
        Expect(!zero.AddIfAbsent(0), "duplicate AddIfAbsent");
        Expect(zero.Has(0) && zero.Len() == 1, "default key present");
        zero.Add(3);
        zero.Add(2);
        Expect(ReferenceEquals(zero.Keys(), zero.M), "Keys exposes backing identity");
        var clone = zero.Clone();
        Expect(!ReferenceEquals(zero, clone) && !ReferenceEquals(zero.M, clone.M), "clone backing identity");
        clone.Delete(2);
        Expect(zero.Has(2) && !clone.Has(2), "clone independent");

        var a = Set.NewSetFromItems("a", "b");
        var b = Set.NewSetFromItems("b", "c");
        var clonedA = a.Clone();
        clonedA.Union(b);
        ExpectSeq(clonedA.Keys()!.OrderBy(key => key), ["a", "b", "c"], "Union contents");
        Expect(a.Len() == 2 && b.Len() == 2, "Union does not mutate operand");
        clonedA.Union(clonedA);
        Expect(clonedA.Len() == 3, "Union with self is stable");

        var emptyZero = new Set<string>();
        emptyZero.Union(Set.NewSetFromItems("x"));
        Expect(
            emptyZero.Has("x") && !ReferenceEquals(emptyZero.M, b.M),
            "Union clones when destination unallocated");
        var emptySet = new Set<string>();
        emptySet.Union(null);
        Expect(emptySet.Len() == 0 && emptySet.M is null, "empty Union nil is a no-op");
        ExpectThrows<NullReferenceException>(
            () => emptyZero.Union(null),
            "",
            "non-empty Union null dereferences other map");
        ExpectThrows<InvalidOperationException>(
            () => nil.Union(Set.NewSetFromItems(1)),
            "cannot modify nil Set",
            "nil Union nonempty throws");
        nil.Union(new Set<int>());

        Set<int>? neither = null;
        Expect(neither.UnionedWith(null) is null, "nil UnionedWith nil");
        var fromNil = neither.UnionedWith(Set.NewSetFromItems(1, 2));
        Expect(fromNil is not null && fromNil.Len() == 2 && fromNil.Has(1), "nil UnionedWith set");
        var preserved = a.UnionedWith(null);
        Expect(
            preserved is not null && preserved.Equals(a) && !ReferenceEquals(preserved, a),
            "set UnionedWith nil clones");
        var zeroWithZero = new Set<int>().UnionedWith(new Set<int>());
        Expect(zeroWithZero?.M is not null, "UnionedWith non-nil other allocates empty backing");

        Expect(a.IsSubsetOf(Set.NewSetFromItems("a", "b", "c")), "subset true");
        Expect(!a.IsSubsetOf(Set.NewSetFromItems("a")), "subset false");
        Expect(nil.IsSubsetOf(null), "nil set subset of nil");
        Expect(!zero.IsSubsetOf(null), "nonempty set not subset of nil");
        Expect(new Set<int>().IsSubsetOf(null), "empty set subset of nil");
        Expect(a.Intersects(Set.NewSetFromItems("b")), "intersects true");
        Expect(!a.Intersects(Set.NewSetFromItems("c")), "intersects false");
        Expect(!a.Intersects(null), "intersects nil false");
        Expect(!Set.NewSetFromItems<string>().Intersects(a), "empty intersects false");

        var fromNilItems = Set.NewSetFromItems<int>(null);
        Expect(fromNilItems.Len() == 0 && fromNilItems.M is null, "nil params acts like nil slice");
        var fromDuplicates = Set.NewSetFromItems(1, 1, 2);
        Expect(fromDuplicates.Len() == 2, "factory deduplicates");

        var refA = new object();
        var refB = new object();
        var refSet = Set.NewSetFromItems(refA, refB);
        Expect(
            refSet.Keys()!.Contains(refA) && !refSet.Keys()!.Contains(new object()),
            "reference identity keys");
    }

    private static void VerifyMultiMap()
    {
        var map = MultiMap.NewMultiMapWithSizeHint<string, object>(0);
        var value1 = new object();
        var value2 = new object();
        Expect(map.M is not null && !map.Has("none") && map.Get("none") is null, "empty multimap");
        map.Add("g", value1);
        map.Add("g", value2);
        map.Add("g", value1);
        map.Add("h", value1);
        Expect(map.Len() == 2, "distinct key count");
        ExpectSeq(map.Get("g")!, [value1, value2, value1], "append order");
        Expect(ReferenceEquals(map.Get("g")!, map.Get("g")!), "Get returns same list identity");
        map.Remove("g", value1);
        ExpectSeq(map.Get("g")!, [value2, value1], "Remove removes first equal value");
        map.Remove("g", new object());
        ExpectSeq(map.Get("g")!, [value2, value1], "Remove missing value is no-op");
        map.Remove("g", value2);
        map.Remove("g", value1);
        Expect(!map.Has("g") && map.Len() == 1, "removing last value removes key");
        map.Add("g", value2);
        map.Add("g", new object());
        Expect(map.Has("g") && ReferenceEquals(map.Get("g")![0], value2), "readd key starts a new value list");

        var grouped = MultiMap.GroupBy(new[] { 1, 2, 3, 4, 5 }, number => number % 2 == 0 ? "even" : "odd");
        ExpectSeq(grouped.Get("odd")!, [1, 3, 5], "group odd values");
        ExpectSeq(grouped.Get("even")!, [2, 4], "group even values");
        ExpectSeq(grouped.Keys(), ["odd", "even"], "group keys in first-seen order");
        Expect(MultiMap.GroupBy<int, int>(null, number => number).Len() == 0, "nil items group empty");

        var zero = new MultiMap<int, int>();
        Expect(zero.M is null && zero.Get(0) is null && !zero.Has(0), "zero multimap reads");
        zero.M = new Dictionary<int, List<int>> { [9] = null! };
        Expect(zero.Get(9) is null, "externally assigned nil value list reads as null");
        zero.Remove(9, 1);
        zero.Add(9, 2);
        ExpectSeq(zero.Get(9)!, [2], "Add replaces externally assigned nil list");
        zero.RemoveAll(9);
        Expect(zero.Len() == 0, "RemoveAll after nil list");
        zero.Add(0, 0);
        ExpectSeq(zero.Get(0)!, [0], "default key-value");
        zero.RemoveAll(0);
        Expect(zero.Len() == 0, "RemoveAll");
        zero.Add(1, 10);
        var backing = zero.M;
        zero.Clear();
        Expect(zero.Len() == 0 && ReferenceEquals(zero.M, backing), "Clear retains map instance");
    }

    private static void VerifyCopyOnWrite()
    {
        var value1 = new object();
        var value2 = new object();
        var value3 = new object();
        var map = new CopyOnWriteMap<string, object>();
        Expect(!map.Has("a") && !map.Get("a").Found, "zero copy-on-write empty");
        map.Set("a", value1);

        var restoreOuter = map.EnterScope();
        Expect(ReferenceEquals(map.Get("a").Value, value1), "scope reads parent value");
        map.Set("b", value2);
        map.Set("a", value3);
        Expect(map.Has("b") && ReferenceEquals(map.Get("a").Value, value3), "scope mutation visible in child");

        var restoreInner = map.EnterScope();
        map.Set("c", value1);
        Expect(map.Has("c") && map.Has("b"), "inner scope combines inherited entries");
        restoreInner();
        Expect(!map.Has("c") && map.Has("b"), "inner restore removes inner mutation");
        Expect(ReferenceEquals(map.Get("a").Value, value3), "inner restore keeps outer mutation");

        restoreOuter();
        Expect(map.Has("a") && !map.Has("b") && !map.Has("c"), "outer restore removes outer mutation");
        Expect(ReferenceEquals(map.Get("a").Value, value1), "outer restore restores parent value identity");

        map.Set("post", value2);
        Expect(map.Has("post"), "map remains usable after restore");

        var set = new CopyOnWriteSet<int>();
        set.Add(1);
        var restoreSet = set.EnterScope();
        set.Add(2);
        Expect(set.Has(1) && set.Has(2), "copy-on-write set child");
        restoreSet();
        Expect(set.Has(1) && !set.Has(2), "copy-on-write set restore");
    }

    private static void VerifySyncMap()
    {
        var map = new SyncMap<string, object?>();
        var missing = map.Load("foo");
        Expect(!missing.Ok && missing.Value is null, "sync map missing");
        map.Store("foo", null);
        var storedNull = map.Load("foo");
        Expect(storedNull.Ok && storedNull.Value is null, "sync map stores null");
        var added = map.LoadOrStore("too", null);
        Expect(!added.Loaded && added.Value is null, "LoadOrStore inserts null");
        var loaded = map.LoadOrStore("too", new object());
        Expect(loaded.Loaded && loaded.Value is null, "LoadOrStore reports existing null");

        var ranged = 0;
        map.Range((key, value) =>
        {
            ranged++;
            Expect(key is "foo" or "too" && value is null, "Range returns keys and null");
            return true;
        });
        Expect(ranged == 2 && map.Size() == 2, "range and approximate size");

        var snapshot = map.ToMap();
        Expect(snapshot.Count == 2 && snapshot.ContainsKey("foo") && snapshot["foo"] is null, "ToMap preserves null entries");
        ExpectSeq(map.Keys().OrderBy(key => key), ["foo", "too"], "sync keys");

        var stored = new object();
        map.Store("ref", stored);
        var clone = map.Clone();
        Expect(
            !ReferenceEquals(map, clone) && ReferenceEquals(clone.Load("ref").Value, stored),
            "sync clone shallow and independent");
        map.Delete("ref");
        Expect(!map.Load("ref").Ok && clone.Load("ref").Ok, "sync delete independent of clone");
        clone.Clear();
        Expect(clone.Size() == 0 && map.Size() == 2, "sync clear independent");

        var zeroValue = new SyncMap<int, int>();
        zeroValue.Store(0, 0);
        var storedZero = zeroValue.Load(0);
        Expect(storedZero.Ok && storedZero.Value == 0, "sync stores default key/value");
        var missingZero = zeroValue.Load(1);
        Expect(!missingZero.Ok && missingZero.Value == 0, "sync missing default value");

        var concurrent = new SyncMap<int, int>();
        Parallel.For(0, 2000, index => concurrent.Store(index, index * 2));
        Expect(concurrent.Size() == 2000 && concurrent.Load(1999) == (3998, true), "sync concurrent stores");

        var raceWins = 0;
        var raceMap = new SyncMap<int, int>();
        Parallel.For(0, 400, index =>
        {
            var result = raceMap.LoadOrStore(index % 8, 42);
            Expect(result.Value == 42, "race LoadOrStore value");
            if (!result.Loaded)
            {
                Interlocked.Increment(ref raceWins);
            }
        });
        Expect(raceWins == 8 && raceMap.Size() == 8, "LoadOrStore atomic winners");
    }

    private static void VerifySyncSet()
    {
        var set = new SyncSet<int>();
        Expect(set.IsEmpty() && set.Size() == 0, "empty sync set");
        Expect(set.AddIfAbsent(0), "add default key");
        Expect(!set.AddIfAbsent(0), "duplicate AddIfAbsent");
        set.Add(2);
        set.Add(2);
        Expect(set.Has(0) && set.Has(2) && !set.Has(3) && set.Size() == 2 && !set.IsEmpty(), "sync set membership");
        set.Delete(2);
        Expect(!set.Has(2) && set.Size() == 1, "sync set delete");

        var slice = set.ToSlice();
        ExpectSeq(slice, [0], "ToSlice snapshot");
        slice.Add(99);
        Expect(!set.Has(99), "ToSlice independent");
        ExpectSeq(set.Keys(), [0], "sync set keys");
        var ranged = 0;
        set.Range(key =>
        {
            ranged++;
            return false;
        });
        Expect(ranged == 1, "Range stops on false");

        var winners = 0;
        var concurrent = new SyncSet<int>();
        Parallel.For(0, 800, index =>
        {
            if (concurrent.AddIfAbsent(index % 8))
            {
                Interlocked.Increment(ref winners);
            }
        });
        Expect(winners == 8 && concurrent.Size() == 8, "sync set atomic AddIfAbsent");
    }

    private static string MarshalJson<TKey, TValue>(OrderedMap<TKey, TValue> map)
        where TKey : notnull
    {
        return MarshalJsonCore(writer => map.MarshalJSONTo(writer));
    }

    private static string MarshalJson<TKey, TValue>(OrderedMap<TKey, TValue> map, JsonTypeInfo<TValue> valueTypeInfo)
        where TKey : notnull
    {
        return MarshalJsonCore(writer => map.MarshalJSONTo(writer, valueTypeInfo));
    }

    private static string MarshalJson<TKey, TValue>(
        OrderedMap<TKey, TValue> map,
        OrderedMapJSONValueWriter<TValue> writeValue,
        OrderedMapJSONKeyWriter<TKey>? writeKey = null)
        where TKey : notnull
    {
        return MarshalJsonCore(writer => map.MarshalJSONTo(writer, writeValue, writeKey));
    }

    private static string MarshalJsonCore(Action<Utf8JsonWriter> marshal)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(
            stream,
            new JsonWriterOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
        {
            marshal(writer);
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }

    private static void ReadJson<TKey, TValue>(string json, OrderedMap<TKey, TValue> map)
        where TKey : notnull
    {
        var reader = new Utf8JsonReader(Encoding.UTF8.GetBytes(json));
        map.UnmarshalJSONFrom(ref reader);
    }

    private static void ReadJson<TKey, TValue>(
        string json,
        OrderedMap<TKey, TValue> map,
        JsonTypeInfo<TValue> valueTypeInfo,
        JsonTypeInfo<TKey>? keyTypeInfo = null)
        where TKey : notnull
    {
        var reader = new Utf8JsonReader(Encoding.UTF8.GetBytes(json));
        map.UnmarshalJSONFrom(ref reader, valueTypeInfo, keyTypeInfo);
    }

    private static void ReadJson<TKey, TValue>(
        string json,
        OrderedMap<TKey, TValue> map,
        OrderedMapJSONValueReader<TValue> readValue,
        OrderedMapJSONKeyReader<TKey>? readKey = null)
        where TKey : notnull
    {
        var reader = new Utf8JsonReader(Encoding.UTF8.GetBytes(json));
        map.UnmarshalJSONFrom(ref reader, readValue, readKey);
    }
}

internal enum SampleEnum : long
{
    Negative = -1,
    Large = 5_000_000_000,
}

internal enum SampleULongEnum : ulong
{
    Max = ulong.MaxValue,
}

[JsonConverter(typeof(SampleKeyJsonConverter))]
internal readonly record struct SampleKey(string Value) : IFormattable
{
    public string ToString(string? format, IFormatProvider? formatProvider)
    {
        return Value;
    }
}

internal sealed class SampleKeyJsonConverter : JsonConverter<SampleKey>
{
    public override SampleKey Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        return new SampleKey(reader.GetString()!);
    }

    public override void Write(Utf8JsonWriter writer, SampleKey value, JsonSerializerOptions options)
    {
        writer.WriteStringValue(value.Value);
    }
}

internal sealed class Payload
{
    public int Count { get; set; }
}

[JsonSerializable(typeof(int))]
[JsonSerializable(typeof(Payload))]
[JsonSerializable(typeof(SampleKey))]
internal partial class CollectionsJsonContext : JsonSerializerContext
{
}
