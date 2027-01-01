// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7), tsc/internal/core/binarysearch.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated from Go to C# for TypeScriptCS.

namespace TypeScriptCS.Core;

/// <summary>Provides binary search helpers for uniquely matched sorted collections.</summary>
public static class BinarySearch
{
    /// <summary>Finds a uniquely matchable element without extra comparison calls.</summary>
    /// <remarks>The comparison receives the current index and element and returns a negative value, zero, or a positive value.</remarks>
    public static (int Index, bool Found) BinarySearchUniqueFunc<T>(IReadOnlyList<T>? x, Func<int, T, int> cmp)
    {
        int n = x?.Count ?? 0;
        if (n == 0)
        {
            return (0, false);
        }

        int low = 0;
        int high = n - 1;
        while (low <= high)
        {
            int middle = low + ((high - low) >> 1);
            int value = cmp(middle, x![middle]);
            if (value < 0)
            {
                low = middle + 1;
            }
            else if (value > 0)
            {
                high = middle - 1;
            }
            else
            {
                return (middle, true);
            }
        }
        return (low, false);
    }
}
