// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7), .reference/TypeScript/tsc/internal/core/core.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated generic Go slice and sequence helpers to C# for TypeScriptCS.

using System.Runtime.CompilerServices;
using System.Text;

namespace TypeScriptCS.Core;

/// <summary>Provides faithful C# equivalents of the upstream generic slice helpers.</summary>
public static class Slice
{
    /// <summary>Returns the original slice when all elements are kept, or a new slice containing kept elements.</summary>
    public static T[]? Filter<T>(T[]? slice, Func<T, bool> f)
    {
        int length = slice?.Length ?? 0;
        T[]? source = slice;
        for (int i = 0; i < length; i++)
        {
            T value = source![i];
            if (!f(value))
            {
                int j = i + 1;
                while (j < length && !f(source[j]))
                {
                    j++;
                }

                T[] result = new T[i + length - j];
                Array.Copy(source, 0, result, 0, i);
                int write = i;
                if (j < length)
                {
                    result[write++] = source[j];
                    for (j++; j < length; j++)
                    {
                        value = source[j];
                        if (f(value))
                        {
                            result[write++] = value;
                        }
                    }
                }

                if (write == result.Length)
                {
                    return result;
                }
                T[] exact = new T[write];
                Array.Copy(result, 0, exact, 0, write);
                return exact;
            }
        }
        return slice;
    }

    /// <summary>Lazily yields elements accepted by the predicate in original order.</summary>
    public static IEnumerable<T> FilterSeq<T>(IEnumerable<T>? slice, Func<T, bool> f)
    {
        if (slice is not null)
        {
            foreach (T value in slice)
            {
                if (f(value))
                {
                    yield return value;
                }
            }
        }
    }

    /// <summary>Returns the original slice when all elements are kept, passing index and source array to the predicate.</summary>
    public static T[]? FilterIndex<T>(T[]? slice, Func<T, int, T[], bool> f)
    {
        if (slice is null)
        {
            return null;
        }

        int length = slice.Length;
        for (int i = 0; i < length; i++)
        {
            T value = slice[i];
            if (!f(value, i, slice))
            {
                int j = i + 1;
                while (j < length && !f(slice[j], j, slice))
                {
                    j++;
                }

                T[] result = new T[i + length - j];
                Array.Copy(slice, 0, result, 0, i);
                int write = i;
                if (j < length)
                {
                    result[write++] = slice[j];
                    for (j++; j < length; j++)
                    {
                        value = slice[j];
                        if (f(value, j, slice))
                        {
                            result[write++] = value;
                        }
                    }
                }

                if (write == result.Length)
                {
                    return result;
                }
                T[] exact = new T[write];
                Array.Copy(result, 0, exact, 0, write);
                return exact;
            }
        }
        return slice;
    }

    /// <summary>Maps every element into a new slice, preserving nil input as null.</summary>
    public static U[]? Map<T, U>(T[]? slice, Func<T, U> f)
    {
        if (slice is null)
        {
            return null;
        }

        U[] result = new U[slice.Length];
        for (int i = 0; i < slice.Length; i++)
        {
            result[i] = f(slice[i]);
        }
        return result;
    }

    /// <summary>Maps elements until the first error; empty and null inputs return (null, null).</summary>
    public static (U[]? Result, Exception? Error) TryMap<T, U>(T[]? slice, Func<T, (U Value, Exception? Error)> f)
    {
        if (slice is null || slice.Length == 0)
        {
            return (null, null);
        }

        U[] result = new U[slice.Length];
        for (int i = 0; i < slice.Length; i++)
        {
            (U mapped, Exception? error) = f(slice[i]);
            if (error is not null)
            {
                return (null, error);
            }
            result[i] = mapped;
        }
        return (result, null);
    }

    /// <summary>Maps every element with its index, preserving nil input as null.</summary>
    public static U[]? MapIndex<T, U>(T[]? slice, Func<T, int, U> f)
    {
        if (slice is null)
        {
            return null;
        }

        U[] result = new U[slice.Length];
        for (int i = 0; i < slice.Length; i++)
        {
            result[i] = f(slice[i], i);
        }
        return result;
    }

    /// <summary>Maps elements and omits mapped zero values, returning null when none remain.</summary>
    public static U[]? MapNonNil<T, U>(T[]? slice, Func<T, U> f)
    {
        if (slice is null || slice.Length == 0)
        {
            return null;
        }

        List<U> result = [];
        foreach (T value in slice)
        {
            U mapped = f(value);
            if (!CoreZero.IsZero(mapped))
            {
                result.Add(mapped);
            }
        }
        return result.Count == 0 ? null : result.ToArray();
    }

    /// <summary>Maps elements and keeps only pairs marked ok, returning null when none remain.</summary>
    public static U[]? MapFiltered<T, U>(T[]? slice, Func<T, (U Value, bool Ok)> f)
    {
        if (slice is null || slice.Length == 0)
        {
            return null;
        }

        List<U> result = [];
        foreach (T value in slice)
        {
            (U mapped, bool ok) = f(value);
            if (ok)
            {
                result.Add(mapped);
            }
        }
        return result.Count == 0 ? null : result.ToArray();
    }

    /// <summary>Maps each element to a slice and concatenates non-empty results in order.</summary>
    public static U[]? FlatMap<T, U>(T[]? slice, Func<T, U[]?> f)
    {
        if (slice is null || slice.Length == 0)
        {
            return null;
        }

        List<U> result = [];
        foreach (T value in slice)
        {
            U[]? mapped = f(value);
            if (mapped is not null && mapped.Length != 0)
            {
                result.AddRange(mapped);
            }
        }
        return result.Count == 0 ? null : result.ToArray();
    }

    /// <summary>Returns the original slice when no mapping changes, otherwise returns a new mapped slice.</summary>
    public static T[]? SameMap<T>(T[]? slice, Func<T, T> f)
    {
        if (slice is null)
        {
            return null;
        }

        for (int i = 0; i < slice.Length; i++)
        {
            T value = slice[i];
            T mapped = f(value);
            if (!CoreZero.AreEqual(mapped, value))
            {
                T[] result = new T[slice.Length];
                Array.Copy(slice, 0, result, 0, i);
                result[i] = mapped;
                for (int j = i + 1; j < slice.Length; j++)
                {
                    result[j] = f(slice[j]);
                }
                return result;
            }
        }
        return slice;
    }

    /// <summary>Returns the original slice when no indexed mapping changes, otherwise returns a new mapped slice.</summary>
    public static T[]? SameMapIndex<T>(T[]? slice, Func<T, int, T> f)
    {
        if (slice is null)
        {
            return null;
        }

        for (int i = 0; i < slice.Length; i++)
        {
            T value = slice[i];
            T mapped = f(value, i);
            if (!CoreZero.AreEqual(mapped, value))
            {
                T[] result = new T[slice.Length];
                Array.Copy(slice, 0, result, 0, i);
                result[i] = mapped;
                for (int j = i + 1; j < slice.Length; j++)
                {
                    result[j] = f(slice[j], j);
                }
                return result;
            }
        }
        return slice;
    }

    /// <summary>Returns true when both slices have equal length and either are empty or share the same backing array.</summary>
    public static bool Same<T>(T[]? s1, T[]? s2)
    {
        int length1 = s1?.Length ?? 0;
        int length2 = s2?.Length ?? 0;
        if (length1 == length2)
        {
            return length1 == 0 || ReferenceEquals(s1, s2);
        }
        return false;
    }

    /// <summary>Returns true when any element satisfies the predicate.</summary>
    public static bool Some<T>(T[]? slice, Func<T, bool> f)
    {
        if (slice is not null)
        {
            foreach (T value in slice)
            {
                if (f(value))
                {
                    return true;
                }
            }
        }
        return false;
    }

    /// <summary>Returns true when every element satisfies the predicate; null and empty slices return true.</summary>
    public static bool Every<T>(T[]? slice, Func<T, bool> f)
    {
        if (slice is not null)
        {
            foreach (T value in slice)
            {
                if (!f(value))
                {
                    return false;
                }
            }
        }
        return true;
    }

    /// <summary>Combines predicates with short-circuit left-to-right evaluation.</summary>
    public static Func<T, bool> Or<T>(params Func<T, bool>[]? funcs)
    {
        Func<T, bool>[] captured = funcs ?? Array.Empty<Func<T, bool>>();
        return input =>
        {
            foreach (Func<T, bool> f in captured)
            {
                if (f(input))
                {
                    return true;
                }
            }
            return false;
        };
    }

    /// <summary>Returns the first matching element or the Go zero value when none matches.</summary>
    public static T Find<T>(T[]? slice, Func<T, bool> f)
    {
        if (slice is not null)
        {
            foreach (T value in slice)
            {
                if (f(value))
                {
                    return value;
                }
            }
        }
        return CoreZero.Value<T>();
    }

    /// <summary>Returns the last matching element or the Go zero value when none matches.</summary>
    public static T FindLast<T>(T[]? slice, Func<T, bool> f)
    {
        if (slice is not null)
        {
            for (int i = slice.Length - 1; i >= 0; i--)
            {
                T value = slice[i];
                if (f(value))
                {
                    return value;
                }
            }
        }
        return CoreZero.Value<T>();
    }

    /// <summary>Returns the first matching index or -1.</summary>
    public static int FindIndex<T>(T[]? slice, Func<T, bool> f)
    {
        if (slice is not null)
        {
            for (int i = 0; i < slice.Length; i++)
            {
                if (f(slice[i]))
                {
                    return i;
                }
            }
        }
        return -1;
    }

    /// <summary>Returns the last matching index or -1.</summary>
    public static int FindLastIndex<T>(T[]? slice, Func<T, bool> f)
    {
        if (slice is not null)
        {
            for (int i = slice.Length - 1; i >= 0; i--)
            {
                if (f(slice[i]))
                {
                    return i;
                }
            }
        }
        return -1;
    }

    /// <summary>Returns the first element or the Go zero value for null and empty slices.</summary>
    public static T FirstOrNil<T>(T[]? slice)
    {
        if (slice is not null && slice.Length != 0)
        {
            return slice[0];
        }
        return CoreZero.Value<T>();
    }

    /// <summary>Returns the last element or the Go zero value for null and empty slices.</summary>
    public static T LastOrNil<T>(T[]? slice)
    {
        if (slice is not null && slice.Length != 0)
        {
            return slice[slice.Length - 1];
        }
        return CoreZero.Value<T>();
    }

    /// <summary>Returns the element at index when index is less than the slice length, otherwise the Go zero value.</summary>
    public static T ElementOrNil<T>(T[]? slice, int index)
    {
        int length = slice?.Length ?? 0;
        if (index < length)
        {
            return slice![index];
        }
        return CoreZero.Value<T>();
    }

    /// <summary>Returns the first value of a sequence, or the Go zero value when null or empty.</summary>
    public static T FirstOrNilSeq<T>(IEnumerable<T>? seq)
    {
        if (seq is not null)
        {
            foreach (T value in seq)
            {
                return value;
            }
        }
        return CoreZero.Value<T>();
    }

    /// <summary>Returns the first mapped value that is not the Go zero value.</summary>
    public static U FirstNonNil<T, U>(T[]? slice, Func<T, U> f)
    {
        if (slice is not null)
        {
            foreach (T value in slice)
            {
                U mapped = f(value);
                if (!CoreZero.IsZero(mapped))
                {
                    return mapped;
                }
            }
        }
        return CoreZero.Value<U>();
    }

    /// <summary>Returns the first value that is not the Go zero value.</summary>
    public static T FirstNonZero<T>(params T[]? values)
    {
        if (values is not null)
        {
            foreach (T value in values)
            {
                if (!CoreZero.IsZero(value))
                {
                    return value;
                }
            }
        }
        return CoreZero.Value<T>();
    }

    /// <summary>Concatenates non-empty slices while preserving the identity of a single non-empty operand.</summary>
    public static T[]? Concatenate<T>(T[]? s1, T[]? s2)
    {
        if ((s2?.Length ?? 0) == 0)
        {
            return s1;
        }
        if ((s1?.Length ?? 0) == 0)
        {
            return s2;
        }

        T[] result = new T[checked(s1!.Length + s2!.Length)];
        Array.Copy(s1, 0, result, 0, s1.Length);
        Array.Copy(s2, 0, result, s1.Length, s2.Length);
        return result;
    }

    /// <summary>Removes and inserts elements at clamped indices, returning the original slice for a no-op.</summary>
    public static T[]? Splice<T>(T[]? s1, int start, int deleteCount, params T[]? items)
    {
        int length = s1?.Length ?? 0;
        if (start < 0)
        {
            start = unchecked(length + start);
        }
        if (start < 0)
        {
            start = 0;
        }
        if (start > length)
        {
            start = length;
        }
        if (deleteCount < 0)
        {
            deleteCount = 0;
        }

        int end = (int)Math.Min((long)start + deleteCount, length);
        int itemCount = items?.Length ?? 0;
        if (start == end && itemCount == 0)
        {
            return s1;
        }

        int tail = length - end;
        int newLength = checked(start + itemCount + tail);
        if (newLength == 0)
        {
            return null;
        }

        T[] result = new T[newLength];
        int offset = 0;
        if (start > 0)
        {
            Array.Copy(s1!, 0, result, 0, start);
            offset = start;
        }
        if (itemCount > 0)
        {
            Array.Copy(items!, 0, result, offset, itemCount);
            offset += itemCount;
        }
        if (tail > 0)
        {
            Array.Copy(s1!, end, result, offset, tail);
        }
        return result;
    }

    /// <summary>Counts elements accepted by the predicate.</summary>
    public static int CountWhere<T>(T[]? slice, Func<T, bool> f)
    {
        int count = 0;
        if (slice is not null)
        {
            foreach (T value in slice)
            {
                if (f(value))
                {
                    count++;
                }
            }
        }
        return count;
    }

    /// <summary>Clones the slice and replaces one element.</summary>
    public static T[]? ReplaceElement<T>(T[]? slice, int i, T t)
    {
        T[]? result = slice is null ? null : (T[])slice.Clone();
        result![i] = t;
        return result;
    }

    /// <summary>Inserts an element at the lower bound found with the comparison function.</summary>
    public static T[] InsertSorted<T>(T[]? slice, T element, Func<T, T, int> cmp)
    {
        int n = slice?.Length ?? 0;
        int low = 0;
        int high = n;
        while (low < high)
        {
            int middle = low + ((high - low) >> 1);
            if (cmp(slice![middle], element) < 0)
            {
                low = middle + 1;
            }
            else
            {
                high = middle;
            }
        }

        // slices.BinarySearchFunc performs this final equality comparison when an insertion index is in range.
        if (low < n)
        {
            _ = cmp(slice![low], element);
        }

        T[] result = new T[n + 1];
        if (low > 0)
        {
            Array.Copy(slice!, 0, result, 0, low);
        }
        result[low] = element;
        if (low < n)
        {
            Array.Copy(slice!, low, result, low + 1, n - low);
        }
        return result;
    }

    /// <summary>Returns all elements equal to the minimum according to the comparison function.</summary>
    public static T[]? MinAllFunc<T>(T[]? xs, Func<T, T, int> cmp)
    {
        if (xs is null || xs.Length == 0)
        {
            return null;
        }

        T minimum = xs[0];
        List<T> minima = [minimum];
        for (int i = 1; i < xs.Length; i++)
        {
            T x = xs[i];
            int c = cmp(x, minimum);
            if (c < 0)
            {
                minimum = x;
                minima.Clear();
                minima.Add(x);
            }
            else if (c == 0)
            {
                minima.Add(x);
            }
        }
        return minima.ToArray();
    }

    /// <summary>Returns the original slice when element is present, otherwise returns a new slice with element appended.</summary>
    public static T[] AppendIfUnique<T>(T[]? slice, T element)
    {
        if (slice is not null)
        {
            foreach (T value in slice)
            {
                if (CoreZero.AreEqual(value, element))
                {
                    return slice;
                }
            }
        }

        int length = slice?.Length ?? 0;
        T[] result = new T[length + 1];
        if (length > 0)
        {
            Array.Copy(slice!, 0, result, 0, length);
        }
        result[length] = element;
        return result;
    }

    /// <summary>Returns a caching factory that invokes create at most once.</summary>
    public static Func<T> Memoize<T>(Func<T>? create)
    {
        T value = CoreZero.Value<T>();
        return () =>
        {
            if (create is not null)
            {
                value = create();
                create = null;
            }
            return value;
        };
    }

    /// <summary>Returns the selected branch whose arguments were both evaluated by the caller.</summary>
    public static T IfElse<T>(bool b, T whenTrue, T whenFalse) => b ? whenTrue : whenFalse;

    /// <summary>Returns value when it is not the Go zero value, otherwise defaultValue.</summary>
    public static T OrElse<T>(T? value, T defaultValue) => CoreZero.IsZero(value) ? defaultValue : value!;

    /// <summary>Returns a when non-null, otherwise b, preserving reference identity.</summary>
    public static T? Coalesce<T>(T? a, T? b) where T : class => a is null ? b : a;

    /// <summary>Flattens a jagged slice, returning null when all inputs are null or empty.</summary>
    public static T[]? Flatten<T>(T[]?[]? array)
    {
        List<T>? result = null;
        if (array is not null)
        {
            foreach (T[]? subArray in array)
            {
                if (subArray is not null && subArray.Length != 0)
                {
                    result ??= new List<T>();
                    result.AddRange(subArray);
                }
            }
        }
        return result?.ToArray();
    }

    /// <summary>Throws err when non-null and otherwise returns v.</summary>
    public static T Must<T>(T v, Exception? err)
    {
        if (err is not null)
        {
            throw err;
        }
        return v;
    }

    /// <summary>Extracts the first value of a multi-value result after evaluating all arguments.</summary>
    public static T1 FirstResult<T1>(T1 t1, params object?[]? _) => t1;

    /// <summary>Returns its argument unchanged.</summary>
    public static T Identity<T>(T t) => t;

    /// <summary>Throws when any reference element is null and returns the original slice.</summary>
    public static S?[]? CheckEachDefined<S>(S?[]? s, string msg) where S : class
    {
        if (s is not null)
        {
            foreach (S? value in s)
            {
                if (value is null)
                {
                    throw new InvalidOperationException(msg);
                }
            }
        }
        return s;
    }

    /// <summary>Returns the UTF-8 byte index of pattern at or after startIndex, or -1.</summary>
    public static int IndexAfter(string s, string pattern, int startIndex)
    {
        ArgumentNullException.ThrowIfNull(s);
        ArgumentNullException.ThrowIfNull(pattern);

        byte[] source = Encoding.UTF8.GetBytes(s);
        byte[] needle = Encoding.UTF8.GetBytes(pattern);
        int matched = source.AsSpan(startIndex).IndexOf(needle);
        if (matched == -1)
        {
            return -1;
        }
        return matched + startIndex;
    }

    /// <summary>Returns null for a null element, otherwise a new single-element slice containing the same reference.</summary>
    public static T[]? SingleElementSlice<T>(T? element) where T : class
    {
        if (element is null)
        {
            return null;
        }
        return [element];
    }

    /// <summary>Lazily concatenates non-null sequences in order.</summary>
    public static IEnumerable<T> ConcatenateSeq<T>(params IEnumerable<T>?[]? seqs)
    {
        if (seqs is not null)
        {
            foreach (IEnumerable<T>? seq in seqs)
            {
                if (seq is null)
                {
                    continue;
                }
                foreach (T e in seq)
                {
                    yield return e;
                }
            }
        }
    }

    /// <summary>Lazily pairs each sequence element with its zero-based index.</summary>
    public static IEnumerable<(int Index, T Value)> Enumerate<T>(IEnumerable<T>? seq)
    {
        int i = 0;
        foreach (T value in seq!)
        {
            yield return (i, value);
            i++;
        }
    }

    /// <summary>Returns true when both slices contain the same multiset of elements.</summary>
    public static bool UnorderedEqual<T>(T[]? s1, T[]? s2)
    {
        int length1 = s1?.Length ?? 0;
        int length2 = s2?.Length ?? 0;
        if (length1 != length2)
        {
            return false;
        }

        Dictionary<object, int> counts = new(CoreZero.BoxedComparer<T>());
        int nullCount = 0;
        foreach (T value in s1 ?? Array.Empty<T>())
        {
            if (value is null)
            {
                nullCount++;
            }
            else
            {
                counts[value] = counts.GetValueOrDefault(value) + 1;
            }
        }
        foreach (T value in s2 ?? Array.Empty<T>())
        {
            if (value is null)
            {
                nullCount--;
                if (nullCount < 0)
                {
                    return false;
                }
            }
            else
            {
                int count = counts.GetValueOrDefault(value) - 1;
                counts[value] = count;
                if (count < 0)
                {
                    return false;
                }
            }
        }
        return true;
    }

    /// <summary>Returns the original slice when unique, otherwise returns a new first-occurrence-ordered slice.</summary>
    public static T[]? Deduplicate<T>(T[]? slice)
    {
        if (slice is not null && slice.Length > 1)
        {
            for (int i = 0; i < slice.Length; i++)
            {
                bool duplicate = false;
                for (int k = 0; k < i; k++)
                {
                    if (CoreZero.AreEqual(slice[k], slice[i]))
                    {
                        duplicate = true;
                        break;
                    }
                }

                if (duplicate)
                {
                    T[] result = new T[slice.Length - 1];
                    Array.Copy(slice, 0, result, 0, i);
                    int write = i;
                    for (int j = i + 1; j < slice.Length; j++)
                    {
                        T value = slice[j];
                        bool seen = false;
                        for (int k = 0; k < write; k++)
                        {
                            if (CoreZero.AreEqual(result[k], value))
                            {
                                seen = true;
                                break;
                            }
                        }
                        if (!seen)
                        {
                            result[write++] = value;
                        }
                    }

                    if (write == result.Length)
                    {
                        return result;
                    }
                    T[] exact = new T[write];
                    Array.Copy(result, 0, exact, 0, write);
                    return exact;
                }
            }
        }
        return slice;
    }

    /// <summary>Deduplicates adjacent equal elements in a sorted slice, preserving the original when unique.</summary>
    public static T[]? DeduplicateSorted<T>(T[]? slice, Func<T, T, bool> isEqual)
    {
        if (slice is null || slice.Length == 0)
        {
            return slice;
        }

        bool duplicateFound = false;
        T last = slice[0];
        int write = 1;
        for (int i = 1; i < slice.Length; i++)
        {
            T next = slice[i];
            if (isEqual(last, next))
            {
                duplicateFound = true;
                continue;
            }

            // Appending to the shortened prefix writes into the original backing array, as in Go.
            slice[write] = next;
            write++;
            last = next;
        }
        if (!duplicateFound)
        {
            return slice;
        }
        T[] result = new T[write];
        Array.Copy(slice, 0, result, 0, write);
        return result;
    }

    /// <summary>Orders false before true, returning -1, 0, or 1.</summary>
    public static int CompareBooleans(bool a, bool b)
    {
        if (a && !b)
        {
            return 1;
        }
        if (!a && b)
        {
            return -1;
        }
        return 0;
    }
}

/// <summary>Provides Go-compatible zero-value handling without reflection.</summary>
internal static class CoreZero
{
    internal static bool AreEqual<T>(T? left, T? right)
    {
        if (typeof(T) == typeof(string))
        {
            string? leftString = (object?)left as string;
            string? rightString = (object?)right as string;
            return string.Equals(leftString, rightString, StringComparison.Ordinal);
        }
        if (!typeof(T).IsValueType)
        {
            return ReferenceEquals(left, right);
        }
        return EqualityComparer<T>.Default.Equals(left!, right!);
    }

    internal static T Value<T>()
    {
        if (typeof(T) == typeof(string))
        {
            return (T)(object)string.Empty;
        }
        return default!;
    }

    internal static bool IsZero<T>(T? value)
    {
        if (value is null)
        {
            return true;
        }
        if (typeof(T) == typeof(string))
        {
            return ((string)(object)value).Length == 0;
        }
        if (!typeof(T).IsValueType)
        {
            return false;
        }
        return EqualityComparer<T>.Default.Equals(value, default!);
    }

    internal static IEqualityComparer<object> BoxedComparer<T>() => BoxedComparerImpl<T>.Instance;

    private static int GetHashCode<T>(T value)
    {
        if (value is null)
        {
            return 0;
        }
        if (typeof(T) == typeof(string))
        {
            return StringComparer.Ordinal.GetHashCode((string)(object)value);
        }
        if (!typeof(T).IsValueType)
        {
            return RuntimeHelpers.GetHashCode(value);
        }
        return EqualityComparer<T>.Default.GetHashCode(value);
    }

    private sealed class BoxedComparerImpl<T> : IEqualityComparer<object>
    {
        internal static readonly BoxedComparerImpl<T> Instance = new();

        public new bool Equals(object? x, object? y)
        {
            if (x is null || y is null)
            {
                return x is null && y is null;
            }
            return CoreZero.AreEqual((T)x, (T)y);
        }

        public int GetHashCode(object obj) => CoreZero.GetHashCode((T)obj);
    }
}
