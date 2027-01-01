using TypeScriptCS.Core;

namespace TypeScriptCS.Verify.Core;

internal static class SliceChecks
{
    private sealed class Box(int value)
    {
        internal int Value { get; } = value;
    }

    private sealed class ValueEqualBox(int value)
    {
        internal int Value { get; } = value;

        public override bool Equals(object? obj) => obj is ValueEqualBox other && other.Value == Value;

        public override int GetHashCode() => Value;
    }

    internal static int Run()
    {
        int checks = 0;

        void Equal<T>(T expected, T actual, string name)
        {
            checks++;
            if (!EqualityComparer<T>.Default.Equals(expected, actual))
            {
                throw new InvalidOperationException($"{name}: expected {expected}, got {actual}");
            }
        }

        void True(bool condition, string name)
        {
            checks++;
            if (!condition)
            {
                throw new InvalidOperationException($"{name}: condition was false");
            }
        }

        void Throws<TException>(Action action, string name) where TException : Exception
        {
            checks++;
            try
            {
                action();
            }
            catch (TException)
            {
                return;
            }
            throw new InvalidOperationException($"{name}: expected exception was not thrown");
        }

        void ThrowsWithMessage<TException>(Action action, string expectedMessage, string name) where TException : Exception
        {
            checks++;
            try
            {
                action();
            }
            catch (TException ex)
            {
                if (ex.Message != expectedMessage)
                {
                    throw new InvalidOperationException($"{name}: expected message '{expectedMessage}', got '{ex.Message}'");
                }
                return;
            }
            throw new InvalidOperationException($"{name}: expected exception was not thrown");
        }

        // Filter, FilterSeq, and FilterIndex.
        List<int> calls = [];
        int[] kept = [2, 4, 6];
        True(ReferenceEquals(kept, Slice.Filter(kept, value => { calls.Add(value); return value % 2 == 0; })), "Filter keeps identity");
        Equal("2,4,6", string.Join(',', calls), "Filter calls each element once");
        calls.Clear();
        int[] filtered = Slice.Filter([1, 2, 3, 4], value => { calls.Add(value); return value % 2 == 0; })!;
        Equal("2,4", string.Join(',', filtered), "Filter keeps matching order");
        Equal("1,2,3,4", string.Join(',', calls), "Filter callback order");
        int[] none = Slice.Filter([1, 3], _ => false)!;
        True(none is not null && none.Length == 0, "Filter rejecting all returns non-null empty");
        True(Slice.Filter<int>(null, _ => throw new InvalidOperationException("must not run")) is null, "Filter null returns null");
        True(ReferenceEquals(kept, Slice.Filter(kept, value => value % 2 == 0)), "Filter all matched returns same reference");

        List<int> seqCalls = [];
        IEnumerable<int> filteredSeq = Slice.FilterSeq([1, 2, 3, 4], value =>
        {
            seqCalls.Add(value);
            return value % 2 == 1;
        });
        Equal("1,3", string.Join(',', filteredSeq.Take(2)), "FilterSeq lazy order");
        Equal("1,2,3", string.Join(',', seqCalls), "FilterSeq stops pulling when consumer stops");
        Equal("1,3", string.Join(',', filteredSeq), "FilterSeq re-enumerates");
        Equal(0, Slice.FilterSeq<int>(null, _ => true).Count(), "FilterSeq null empty");

        int[] indexedSource = [10, 20, 30];
        bool sameSource = true;
        int[] indexed = Slice.FilterIndex(indexedSource, (value, index, source) =>
        {
            sameSource &= ReferenceEquals(source, indexedSource);
            return index == 1;
        })!;
        Equal("20", string.Join(',', indexed), "FilterIndex result");
        True(sameSource, "FilterIndex passes original array");
        True(Slice.FilterIndex<int>(null, (_, _, _) => throw new InvalidOperationException("must not run")) is null, "FilterIndex null");
        True(ReferenceEquals(indexedSource, Slice.FilterIndex(indexedSource, (_, _, _) => true)), "FilterIndex all matched identity");

        // Map variants.
        Box box1 = new(1);
        Box box2 = new(2);
        Box[]? mappedNull = Slice.Map<Box, Box>(null, _ => throw new InvalidOperationException("must not run"));
        True(mappedNull is null, "Map null returns null");
        Box[] mappedBoxes = Slice.Map([box1, box2], value => value)!;
        True(ReferenceEquals(box1, mappedBoxes[0]) && ReferenceEquals(box2, mappedBoxes[1]), "Map preserves object references");
        int[] mappedEmpty = Slice.Map(Array.Empty<int>(), value => value + 1)!;
        True(mappedEmpty is not null && mappedEmpty.Length == 0, "Map empty non-null returns non-null empty");

        (int[]? Result, Exception? Error) emptyTry = Slice.TryMap<int, int>(Array.Empty<int>(), _ => throw new InvalidOperationException("must not run"));
        True(emptyTry.Result is null && emptyTry.Error is null, "TryMap empty returns nil nil");
        List<int> tryCalls = [];
        (int[]? Result, Exception? Error) failedTry = Slice.TryMap([1, 2, 3], value =>
        {
            tryCalls.Add(value);
            return value == 2 ? (0, new FormatException("stop")) : (value * 10, null);
        });
        True(failedTry.Result is null && failedTry.Error is FormatException, "TryMap returns error and discards result");
        Equal("1,2", string.Join(',', tryCalls), "TryMap stops at first error");
        (int[]? Result, Exception? Error) goodTry = Slice.TryMap<int, int>([1, 2], value => (value * 2, null));
        Equal("2,4", string.Join(',', goodTry.Result!), "TryMap success");

        calls.Clear();
        int[] mappedIndex = Slice.MapIndex([10, 20], (value, index) => { calls.Add(index); return value + index; })!;
        Equal("10,21", string.Join(',', mappedIndex), "MapIndex result");
        Equal("0,1", string.Join(',', calls), "MapIndex index order");

        True(Slice.MapNonNil<int, int>(null, _ => 1) is null, "MapNonNil null returns null");
        True(Slice.MapNonNil([0, 0], value => value) is null, "MapNonNil all zero returns null");
        int[] nonZero = Slice.MapNonNil([0, 1, 0, 2], value => value)!;
        Equal("1,2", string.Join(',', nonZero), "MapNonNil filters zero values");
        string[] nonEmptyStrings = Slice.MapNonNil(["", "a", "", "b"], value => value)!;
        Equal("a,b", string.Join(',', nonEmptyStrings), "MapNonNil uses Go string zero value");

        calls.Clear();
        int[] filteredPairs = Slice.MapFiltered([1, 2, 3], value => { calls.Add(value); return (value * 10, value != 2); })!;
        Equal("10,30", string.Join(',', filteredPairs), "MapFiltered pairs");
        Equal("1,2,3", string.Join(',', calls), "MapFiltered visits all elements");
        True(Slice.MapFiltered([1], _ => (0, false)) is null, "MapFiltered none returns null");

        calls.Clear();
        int[] flattenedMap = Slice.FlatMap<int, int>([1, 2, 3], value =>
        {
            calls.Add(value);
            return value == 1 ? null : value == 2 ? [] : [30, 31];
        })!;
        Equal("30,31", string.Join(',', flattenedMap), "FlatMap non-empty chunks");
        Equal("1,2,3", string.Join(',', calls), "FlatMap visits all elements");
        True(Slice.FlatMap<int, int>([1], _ => []) is null, "FlatMap all empty returns null");

        // SameMap, SameMapIndex, and Same identity semantics.
        Box sameBox = new(5);
        Box[] boxSlice = [sameBox];
        True(ReferenceEquals(boxSlice, Slice.SameMap(boxSlice, value => value)), "SameMap unchanged returns same reference");
        Box replacement = new(9);
        Box[] changedMap = Slice.SameMap([box1, box2, sameBox], value => ReferenceEquals(value, box2) ? replacement : value)!;
        True(!ReferenceEquals(changedMap, boxSlice), "SameMap changed returns new reference");
        True(ReferenceEquals(changedMap[0], box1) && ReferenceEquals(changedMap[1], replacement) && ReferenceEquals(changedMap[2], sameBox), "SameMap changed values");
        ValueEqualBox pointerA = new(1);
        ValueEqualBox pointerB = new(1);
        ValueEqualBox[] pointerSlice = [pointerA];
        ValueEqualBox[] pointerMapped = Slice.SameMap(pointerSlice, _ => pointerB)!;
        True(!ReferenceEquals(pointerSlice, pointerMapped) && ReferenceEquals(pointerMapped[0], pointerB), "SameMap compares reference identity");

        calls.Clear();
        int[] sameIndexed = Slice.SameMapIndex([10, 20, 30], (value, index) => { calls.Add(index); return index == 2 ? 99 : value; })!;
        Equal("10,20,99", string.Join(',', sameIndexed), "SameMapIndex result");
        Equal("0,1,2", string.Join(',', calls), "SameMapIndex order");

        int[] alias = [1, 2];
        True(Slice.Same(alias, alias), "Same same array");
        True(Slice.Same([1, 2], [1, 2]) == false, "Same different arrays equal values are not same");
        True(Slice.Same<int>(null, null), "Same null null");
        True(Slice.Same<int>(null, Array.Empty<int>()), "Same nil and empty length zero");
        True(Slice.Same(Array.Empty<int>(), Array.Empty<int>()), "Same distinct empty arrays");
        True(!Slice.Same([1], [1, 2]), "Same different lengths");

        // Some, Every, Or, Find variants, and Go zero values.
        calls.Clear();
        True(Slice.Some([1, 2, 3], value => { calls.Add(value); return value == 2; }), "Some finds value");
        Equal("1,2", string.Join(',', calls), "Some short-circuits");
        True(!Slice.Some<int>(null, _ => true), "Some null false");
        calls.Clear();
        True(!Slice.Every([2, 3, 4], value => { calls.Add(value); return value % 2 == 0; }), "Every stops on false");
        Equal("2,3", string.Join(',', calls), "Every short-circuits");
        True(Slice.Every<int>(null, _ => false), "Every null is true");

        int predicateCalls = 0;
        Func<int, bool> combined = Slice.Or<int>(
            value => { predicateCalls++; return value == 1; },
            value => { predicateCalls++; return true; });
        True(combined(1), "Or first matches");
        Equal(1, predicateCalls, "Or short-circuits second predicate");
        True(combined(2), "Or second matches");
        Equal(3, predicateCalls, "Or calls second predicate after first misses");
        True(!Slice.Or<int>(null)(1), "Or null function list");

        Box foundBox = Slice.Find([box1, box2], value => ReferenceEquals(value, box2));
        True(ReferenceEquals(box2, foundBox), "Find preserves reference");
        Equal("", Slice.Find<string>(["a"], _ => false), "Find missing string returns empty string");
        Equal(0, Slice.Find([1, 2], _ => false), "Find missing int returns zero");
        Box lastBox = Slice.FindLast([box1, box2], _ => true);
        True(ReferenceEquals(box2, lastBox), "FindLast preserves reference");
        Equal(1, Slice.FindIndex([5, 6, 7], value => value == 6), "FindIndex");
        Equal(-1, Slice.FindIndex([5, 6], value => value == 9), "FindIndex missing");
        Equal(2, Slice.FindLastIndex([1, 2, 1], value => value == 1), "FindLastIndex");
        Equal(-1, Slice.FindLastIndex<int>(null, _ => true), "FindLastIndex null");

        True(ReferenceEquals(box1, Slice.FirstOrNil([box1, box2])), "FirstOrNil reference");
        True(ReferenceEquals(box2, Slice.LastOrNil([box1, box2])), "LastOrNil reference");
        Equal("", Slice.FirstOrNil<string>(null), "FirstOrNil string zero");
        Equal("", Slice.LastOrNil(Array.Empty<string>()), "LastOrNil empty string zero");
        True(ReferenceEquals(box2, Slice.ElementOrNil([box1, box2], 1)), "ElementOrNil valid");
        True(Slice.ElementOrNil<Box>([box1], 1) is null, "ElementOrNil out of range returns null reference zero");
        Equal("", Slice.ElementOrNil(Array.Empty<string>(), 0), "ElementOrNil empty string zero");
        Throws<IndexOutOfRangeException>(() => Slice.ElementOrNil([1], -1), "ElementOrNil negative index throws");

        Box firstSeq = Slice.FirstOrNilSeq(new[] { box1, box2 });
        True(ReferenceEquals(box1, firstSeq), "FirstOrNilSeq first");
        Equal("", Slice.FirstOrNilSeq<string>(Array.Empty<string>()), "FirstOrNilSeq empty string zero");
        Equal("", Slice.FirstOrNilSeq<string>(null), "FirstOrNilSeq null string zero");

        calls.Clear();
        string firstNonNil = Slice.FirstNonNil(["", "", "x", "y"], value => { calls.Add(value.Length); return value; });
        Equal("x", firstNonNil, "FirstNonNil skips Go zero string");
        Equal("0,0,1", string.Join(',', calls), "FirstNonNil stops at first non-zero");
        Equal("", Slice.FirstNonNil<string, string>(["", ""], value => value), "FirstNonNil all zero returns string zero");
        Equal(3, Slice.FirstNonZero(0, 0, 3, 4), "FirstNonZero");
        Equal("", Slice.FirstNonZero("", ""), "FirstNonZero string zero");
        Equal("a", Slice.FirstNonZero("", "a"), "FirstNonZero string value");
        Equal(0, Slice.FirstNonZero<int>(null), "FirstNonZero null params");

        // Concatenate, Splice, CountWhere, ReplaceElement, InsertSorted, MinAllFunc, AppendIfUnique.
        int[] concatA = [1, 2];
        int[] concatB = [3, 4];
        True(ReferenceEquals(concatA, Slice.Concatenate(concatA, Array.Empty<int>())), "Concatenate empty second returns first");
        True(Slice.Concatenate<int>(null, Array.Empty<int>()) is null, "Concatenate null first and empty second returns null");
        True(ReferenceEquals(concatA, Slice.Concatenate(Array.Empty<int>(), concatA)), "Concatenate empty first returns second");
        True(ReferenceEquals(concatA, Slice.Concatenate<int>(null, concatA)), "Concatenate null first returns second");
        int[] concatenated = Slice.Concatenate(concatA, concatB)!;
        Equal("1,2,3,4", string.Join(',', concatenated), "Concatenate new array order");
        True(!ReferenceEquals(concatA, concatenated), "Concatenate allocates when both non-empty");

        int[] spliceSource = [1, 2, 3, 4];
        True(ReferenceEquals(spliceSource, Slice.Splice(spliceSource, 1, 0)), "Splice no-op identity");
        True(Slice.Splice<int>(null, 0, 0) is null, "Splice null no-op returns null");
        Equal("1,2,9,4", string.Join(',', Slice.Splice(spliceSource, -2, 1, 9)!), "Splice negative start");
        Equal("9,1,2,3,4", string.Join(',', Slice.Splice(spliceSource, -99, -1, 9)!), "Splice clamps start and deleteCount");
        Equal("1,2,3,4,9", string.Join(',', Slice.Splice(spliceSource, 99, 2, 9)!), "Splice clamps high start");
        True(Slice.Splice(spliceSource, 0, 99) is null, "Splice deleting all returns nil");
        Equal("7", string.Join(',', Slice.Splice<int>(null, 0, 0, 7)!), "Splice null inserts");
        Equal("1,2,3,4", string.Join(',', spliceSource), "Splice does not mutate input");

        Equal(0, Slice.CountWhere<int>(null, _ => true), "CountWhere null");
        Equal(2, Slice.CountWhere([1, 2, 3, 4], value => value % 2 == 0), "CountWhere matches");
        Box[] replaceSource = [box1, box2];
        Box[] replaced = Slice.ReplaceElement(replaceSource, 1, replacement)!;
        True(!ReferenceEquals(replaceSource, replaced), "ReplaceElement clones");
        True(ReferenceEquals(box1, replaceSource[0]) && ReferenceEquals(box2, replaceSource[1]) && ReferenceEquals(replacement, replaced[1]), "ReplaceElement references");
        Throws<IndexOutOfRangeException>(() => Slice.ReplaceElement(Array.Empty<int>(), 0, 1), "ReplaceElement empty throws");

        calls.Clear();
        int[] inserted = Slice.InsertSorted([1, 3, 5], 4, (left, right) =>
        {
            calls.Add(left);
            return left.CompareTo(right);
        });
        Equal("1,3,4,5", string.Join(',', inserted), "InsertSorted result");
        Equal("3,5,5", string.Join(',', calls), "InsertSorted preserves final BinarySearchFunc comparison");
        Equal("1,3,5,9", string.Join(',', Slice.InsertSorted([1, 3, 5], 9, static (left, right) => left.CompareTo(right))), "InsertSorted appends");
        Equal("7", string.Join(',', Slice.InsertSorted<int>(null, 7, static (left, right) => left.CompareTo(right))), "InsertSorted null slice");

        True(Slice.MinAllFunc<int>(null, static (left, right) => left.CompareTo(right)) is null, "MinAllFunc null");
        True(Slice.MinAllFunc(Array.Empty<int>(), static (left, right) => left.CompareTo(right)) is null, "MinAllFunc empty");
        int[] minima = Slice.MinAllFunc([3, 1, 2, 1], static (left, right) => left.CompareTo(right))!;
        Equal("1,1", string.Join(',', minima), "MinAllFunc keeps all minima");
        Box minA = new(2);
        Box minB = new(1);
        Box minC = new(1);
        Box[] minBoxes = Slice.MinAllFunc([minA, minB, minC], static (left, right) => left.Value.CompareTo(right.Value))!;
        True(ReferenceEquals(minB, minBoxes[0]) && ReferenceEquals(minC, minBoxes[1]), "MinAllFunc preserves references");

        int[] uniqueSource = [1, 2, 3];
        True(ReferenceEquals(uniqueSource, Slice.AppendIfUnique(uniqueSource, 2)), "AppendIfUnique existing identity");
        int[] appended = Slice.AppendIfUnique(uniqueSource, 4);
        Equal("1,2,3,4", string.Join(',', appended), "AppendIfUnique appends");
        True(!ReferenceEquals(uniqueSource, appended), "AppendIfUnique copies when adding");
        Equal("5", string.Join(',', Slice.AppendIfUnique<int>(null, 5)), "AppendIfUnique null");
        Equal(2, Slice.AppendIfUnique(pointerSlice, pointerB).Length, "AppendIfUnique compares reference identity");

        // Memoize, IfElse, OrElse, Coalesce, Flatten, Must, FirstResult, Identity, CheckEachDefined.
        int attempts = 0;
        Func<string> memoized = Slice.Memoize<string>(() =>
        {
            attempts++;
            if (attempts == 1)
            {
                throw new FormatException("retry");
            }
            return "cached";
        });
        Throws<FormatException>(() => memoized(), "Memoize retries after failure");
        Equal("cached", memoized(), "Memoize computes value");
        Equal("cached", memoized(), "Memoize reuses value");
        Equal(2, attempts, "Memoize invokes factory once successfully");
        Equal("", Slice.Memoize<string>(null)(), "Memoize null factory returns Go string zero");

        True(ReferenceEquals(box1, Slice.IfElse(true, box1, box2)), "IfElse true branch reference");
        True(ReferenceEquals(box2, Slice.IfElse(false, box1, box2)), "IfElse false branch reference");
        True(ReferenceEquals(box1, Slice.OrElse(box1, box2)), "OrElse non-zero reference");
        True(ReferenceEquals(box2, Slice.OrElse<Box>(null, box2)), "OrElse null fallback");
        Equal("fallback", Slice.OrElse("", "fallback"), "OrElse empty string uses Go zero value");
        Box coalesced = Slice.Coalesce(box1, box2)!;
        True(ReferenceEquals(box1, coalesced), "Coalesce keeps first reference");
        True(ReferenceEquals(box2, Slice.Coalesce<Box>(null, box2)), "Coalesce chooses second reference");
        True(Slice.Coalesce<Box>(null, null) is null, "Coalesce both null");

        True(Slice.Flatten<int>(null) is null, "Flatten null outer");
        True(Slice.Flatten<int>([null, Array.Empty<int>()]) is null, "Flatten only empty inner");
        int[] flattenArray = Slice.Flatten([[1, 2], null, [], [3]])!;
        Equal("1,2,3", string.Join(',', flattenArray), "Flatten order");

        InvalidOperationException thrownError = new("boom");
        True(ReferenceEquals(box1, Slice.Must(box1, null)), "Must returns value");
        checks++;
        try
        {
            Slice.Must(1, thrownError);
            throw new InvalidOperationException("Must did not throw");
        }
        catch (InvalidOperationException ex) when (ReferenceEquals(ex, thrownError))
        {
        }

        int evaluated = 0;
        Equal(7, Slice.FirstResult(7, ++evaluated, ++evaluated), "FirstResult first value");
        Equal(2, evaluated, "FirstResult evaluates extra arguments");
        True(ReferenceEquals(box1, Slice.Identity(box1)), "Identity reference");
        True(Slice.CheckEachDefined<Box>(null, "msg") is null, "CheckEachDefined null");
        Box?[] defined = [box1, box2];
        True(ReferenceEquals(defined, Slice.CheckEachDefined(defined, "msg")), "CheckEachDefined identity");
        ThrowsWithMessage<InvalidOperationException>(
            () => Slice.CheckEachDefined([box1, null], "missing node"),
            "missing node",
            "CheckEachDefined throws message");

        // UTF-8 byte IndexAfter, SingleElementSlice, ConcatenateSeq, Enumerate, UnorderedEqual, Deduplicate.
        Equal(2, Slice.IndexAfter("\u00E9/a", "/", 0), "IndexAfter UTF-8 byte offset");
        Equal(4, Slice.IndexAfter("a/\u00E9/b", "/", 2), "IndexAfter search start byte offset");
        Equal(2, Slice.IndexAfter("a/\u00E9/b", "\u00E9", 0), "IndexAfter non-ASCII pattern");
        Equal(-1, Slice.IndexAfter("\u00E9/a", "/", 3), "IndexAfter not found");
        Equal(0, Slice.IndexAfter("abc", "", 0), "IndexAfter empty pattern at zero");
        Equal(2, Slice.IndexAfter("abc", "", 2), "IndexAfter empty pattern at startIndex");
        Throws<ArgumentOutOfRangeException>(() => Slice.IndexAfter("abc", "a", -1), "IndexAfter negative start");
        Throws<ArgumentOutOfRangeException>(() => Slice.IndexAfter("\u00E9", "a", 3), "IndexAfter byte offset past UTF-8 length");

        True(Slice.SingleElementSlice<Box>(null) is null, "SingleElementSlice null");
        Box[] single = Slice.SingleElementSlice(box1)!;
        True(single.Length == 1 && ReferenceEquals(box1, single[0]), "SingleElementSlice reference");

        int lazyCalls = 0;
        IEnumerable<int> LazyTail()
        {
            lazyCalls++;
            yield return 3;
            yield return 4;
        }
        IEnumerable<int> concatenatedSeq = Slice.ConcatenateSeq([1, 2], null, LazyTail());
        Equal("1,2,3", string.Join(',', concatenatedSeq.Take(3)), "ConcatenateSeq lazily concat");
        Equal(1, lazyCalls, "ConcatenateSeq lazy tail");
        True(Slice.ConcatenateSeq<int>((IEnumerable<int>[]?)null).Count() == 0, "ConcatenateSeq null list");

        string[] enumerated = Slice.Enumerate(["a", "b"]).Select(static pair => $"{pair.Index}:{pair.Value}").ToArray();
        Equal("0:a,1:b", string.Join(',', enumerated), "Enumerate pairs");
        Throws<NullReferenceException>(() => Slice.Enumerate<int>(null).ToArray(), "Enumerate null throws");
        True(Slice.Enumerate(Array.Empty<int>()).Count() == 0, "Enumerate empty");

        True(Slice.UnorderedEqual<int>(null, null), "UnorderedEqual null null");
        True(Slice.UnorderedEqual<int>(null, Array.Empty<int>()), "UnorderedEqual nil and empty");
        True(Slice.UnorderedEqual([1, 2, 2], [2, 1, 2]), "UnorderedEqual same multiset");
        True(!Slice.UnorderedEqual([1, 1], [1, 2]), "UnorderedEqual counts differ");
        True(!Slice.UnorderedEqual([1], [1, 2]), "UnorderedEqual lengths differ");
        True(!Slice.UnorderedEqual([pointerA], [pointerB]), "UnorderedEqual compares reference identity");
        True(Slice.UnorderedEqual([pointerA], [pointerA]), "UnorderedEqual same reference");
        True(Slice.UnorderedEqual<Box?>([null, box1], [box1, null]), "UnorderedEqual null elements");
        True(!Slice.UnorderedEqual<Box?>([null], [box1]), "UnorderedEqual null versus value");

        int[] dedupeSource = [1, 2, 1, 3, 2, 1];
        int[] deduped = Slice.Deduplicate(dedupeSource)!;
        Equal("1,2,3", string.Join(',', deduped), "Deduplicate first occurrence order");
        Equal("1,2,1,3,2,1", string.Join(',', dedupeSource), "Deduplicate does not mutate input");
        int[] distinct = [1, 2, 3];
        True(ReferenceEquals(distinct, Slice.Deduplicate(distinct)), "Deduplicate unique identity");
        True(Slice.Deduplicate<int>(null) is null, "Deduplicate null");
        ValueEqualBox[] pointerDedupe = [pointerA, pointerB];
        True(ReferenceEquals(pointerDedupe, Slice.Deduplicate(pointerDedupe)), "Deduplicate compares reference identity");

        List<string> compared = [];
        int[] sortedDedupeSource = [1, 1, 2, 2, 2, 3];
        int[] sortedDeduped = Slice.DeduplicateSorted(sortedDedupeSource, (left, right) =>
        {
            compared.Add($"{left}:{right}");
            return left == right;
        })!;
        Equal("1,2,3", string.Join(',', sortedDeduped), "DeduplicateSorted result");
        Equal("1:1,1:2,2:2,2:2,2:3", string.Join(',', compared), "DeduplicateSorted comparisons");
        Equal("1,2,3,2,2,3", string.Join(',', sortedDedupeSource), "DeduplicateSorted compacts shared backing array");
        int[] sortedUnique = [1, 2, 3];
        True(ReferenceEquals(sortedUnique, Slice.DeduplicateSorted(sortedUnique, static (left, right) => left == right)), "DeduplicateSorted unique identity");
        True(Slice.DeduplicateSorted<int>(null, static (left, right) => left == right) is null, "DeduplicateSorted null");

        Equal(-1, Slice.CompareBooleans(false, true), "CompareBooleans less");
        Equal(0, Slice.CompareBooleans(false, false), "CompareBooleans equal false");
        Equal(0, Slice.CompareBooleans(true, true), "CompareBooleans equal true");
        Equal(1, Slice.CompareBooleans(true, false), "CompareBooleans greater");

        // Map helpers.
        Dictionary<string, int> leftMap = new()
        {
            ["same"] = 1,
            ["removed"] = 2,
            ["changed"] = 3,
        };
        Dictionary<string, int> rightMap = new()
        {
            ["same"] = 1,
            ["added"] = 4,
            ["changed"] = 5,
        };
        List<string> diffEvents = [];
        Maps.DiffMaps(
            leftMap,
            rightMap,
            (key, value) => diffEvents.Add($"add:{key}={value}"),
            (key, value) => diffEvents.Add($"remove:{key}={value}"),
            (key, oldValue, newValue) => diffEvents.Add($"change:{key}:{oldValue}>{newValue}"));
        Equal(3, diffEvents.Count, "DiffMaps event count");
        Equal("add:added=4", diffEvents[0], "DiffMaps added phase first");
        True(diffEvents.Contains("remove:removed=2") && diffEvents.Contains("change:changed:3>5"), "DiffMaps removed and changed");
        True(!diffEvents.Any(static value => value.Contains("same")), "DiffMaps ignores equal entries");

        List<string> addedOnly = [];
        Maps.DiffMaps(leftMap, rightMap, (key, value) => addedOnly.Add(key), null, null);
        Equal("added", string.Join(',', addedOnly), "DiffMaps only added callback");
        List<string> removedFromNullMap = [];
        Maps.DiffMaps(leftMap, null, null, (key, value) => removedFromNullMap.Add($"{key}={value}"), null);
        Equal(3, removedFromNullMap.Count, "DiffMaps null second map removes all");
        Maps.DiffMaps<string, int>(null, null, null, null, null);
        checks++;
        Throws<NullReferenceException>(
            () => Maps.DiffMaps<int, int>(new Dictionary<int, int> { [1] = 1 }, new Dictionary<int, int>(), null, null, (_, _, _) => { }),
            "DiffMaps preserves upstream nil onRemoved call");

        List<string> customChanges = [];
        Maps.DiffMapsFunc(
            new Dictionary<string, string> { ["a"] = "ALPHA" },
            new Dictionary<string, string> { ["a"] = "alpha" },
            static (left, right) => string.Equals(left, right, StringComparison.OrdinalIgnoreCase),
            null,
            null,
            (key, left, right) => customChanges.Add(key));
        Equal(0, customChanges.Count, "DiffMapsFunc custom equality");
        Maps.DiffMapsFunc(
            new Dictionary<string, string> { ["a"] = "ALPHA" },
            new Dictionary<string, string> { ["a"] = "beta" },
            static (left, right) => string.Equals(left, right, StringComparison.OrdinalIgnoreCase),
            null,
            null,
            (key, left, right) => customChanges.Add($"{key}:{left}>{right}"));
        Equal("a:ALPHA>beta", string.Join(',', customChanges), "DiffMapsFunc reports changed");

        True(Maps.CopyMapInto<string, int>(null, null) is null, "CopyMapInto null null");
        Dictionary<string, int> clonedMap = Maps.CopyMapInto<string, int>(null, new Dictionary<string, int>())!;
        True(clonedMap is not null && clonedMap.Count == 0, "CopyMapInto clones empty non-null");
        Dictionary<string, int> copiedSource = new() { ["a"] = 1, ["b"] = 2 };
        Dictionary<string, int> clonedValues = Maps.CopyMapInto<string, int>(null, copiedSource)!;
        True(!ReferenceEquals(copiedSource, clonedValues) && clonedValues["b"] == 2, "CopyMapInto clones values");
        Dictionary<string, int> destination = new() { ["a"] = 9, ["c"] = 3 };
        Dictionary<string, int> returnedDestination = Maps.CopyMapInto(destination, copiedSource)!;
        True(ReferenceEquals(destination, returnedDestination), "CopyMapInto returns destination identity");
        Equal(1, destination["a"], "CopyMapInto overwrites keys");
        Equal(2, destination["b"], "CopyMapInto adds keys");
        Equal(3, destination["c"], "CopyMapInto preserves unrelated keys");
        True(ReferenceEquals(destination, Maps.CopyMapInto<string, int>(destination, null)!), "CopyMapInto null source keeps destination");

        // Stack<T> behavior, Go zero-value copying, and popped-slot clearing.
        TypeScriptCS.Core.Stack<int> stack = new();
        Equal(0, stack.Len(), "Stack initial length");
        ThrowsWithMessage<InvalidOperationException>(() => stack.Pop(), "stack is empty", "Stack empty Pop");
        ThrowsWithMessage<InvalidOperationException>(() => stack.Peek(), "stack is empty", "Stack empty Peek");
        stack.Push(1);
        stack.Push(2);
        Equal(2, stack.Len(), "Stack push length");
        Equal(2, stack.Peek(), "Stack peek");
        Equal(2, stack.Pop(), "Stack pop");
        Equal(1, stack.Peek(), "Stack peek after pop");
        stack.Push(3);
        Equal(3, stack.Pop(), "Stack push reuses cleared storage");
        Equal(1, stack.Pop(), "Stack pop last");
        Equal(0, stack.Len(), "Stack empty after pops");

        TypeScriptCS.Core.Stack<string> copiedStack = new();
        copiedStack.Push("value");
        TypeScriptCS.Core.Stack<string> stackSnapshot = copiedStack;
        Equal("value", copiedStack.Pop(), "Stack copied pop");
        Equal(1, stackSnapshot.Len(), "Stack copy retains length");
        Equal("", stackSnapshot.Peek(), "Stack pop clears shared slot to Go zero string");

        TypeScriptCS.Core.Stack<int> growing = new();
        growing.Push(1);
        TypeScriptCS.Core.Stack<int> grownCopy = growing;
        grownCopy.Push(2);
        Equal(1, growing.Len(), "Stack growth in copy leaves original length");
        Equal(2, grownCopy.Len(), "Stack copy grows independently");
        Equal(1, growing.Peek(), "Stack original data preserved after copy growth");

        return checks;
    }
}
