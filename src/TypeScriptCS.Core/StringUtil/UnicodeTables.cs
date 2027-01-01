// Derived from microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// internal/stringutil/identifier_parts_generated.go and Go's unicode.Is lookup.
// Modifications for TypeScriptCS: nested C# range types with the same widths.
// Licensed under the Apache License, Version 2.0.

namespace TypeScriptCS.StringUtil;

internal static partial class StringUtil
{
    private const int MaxLatin1 = 0xFF;
    private const int LinearMax = 18;

    private readonly struct UnicodeRange16
    {
        public readonly ushort Lo;
        public readonly ushort Hi;
        public readonly ushort Stride;

        public UnicodeRange16(ushort lo, ushort hi, ushort stride)
        {
            Lo = lo;
            Hi = hi;
            Stride = stride;
        }
    }

    private readonly struct UnicodeRange32
    {
        public readonly uint Lo;
        public readonly uint Hi;
        public readonly uint Stride;

        public UnicodeRange32(uint lo, uint hi, uint stride)
        {
            Lo = lo;
            Hi = hi;
            Stride = stride;
        }
    }

    private sealed class UnicodeRangeTable
    {
        public readonly UnicodeRange16[] R16;
        public readonly UnicodeRange32[] R32;
        public readonly int LatinOffset;

        public UnicodeRangeTable(UnicodeRange16[] r16, UnicodeRange32[] r32, int latinOffset)
        {
            R16 = r16;
            R32 = r32;
            LatinOffset = latinOffset;
        }
    }

    private static bool IsInUnicodeRangeTable(UnicodeRangeTable table, int rune)
    {
        UnicodeRange16[] r16 = table.R16;
        // Compare as uint to handle negative runes the same way as Go's unicode.Is.
        if (r16.Length > 0 && (uint)rune <= r16[r16.Length - 1].Hi)
        {
            return IsInUnicodeRange16(r16, (ushort)rune);
        }

        UnicodeRange32[] r32 = table.R32;
        if (r32.Length > 0 && rune >= (int)r32[0].Lo)
        {
            return IsInUnicodeRange32(r32, (uint)rune);
        }

        return false;
    }

    private static bool IsInUnicodeRange16(UnicodeRange16[] ranges, ushort rune)
    {
        if (ranges.Length <= LinearMax || rune <= MaxLatin1)
        {
            for (int i = 0; i < ranges.Length; i++)
            {
                UnicodeRange16 range = ranges[i];
                if (rune < range.Lo)
                {
                    return false;
                }
                if (rune <= range.Hi)
                {
                    return range.Stride == 1 || (rune - range.Lo) % range.Stride == 0;
                }
            }
            return false;
        }

        int lo = 0;
        int hi = ranges.Length;
        while (lo < hi)
        {
            int mid = (int)((uint)(lo + hi) >> 1);
            UnicodeRange16 range = ranges[mid];
            if (range.Lo <= rune && rune <= range.Hi)
            {
                return range.Stride == 1 || (rune - range.Lo) % range.Stride == 0;
            }
            if (rune < range.Lo)
            {
                hi = mid;
            }
            else
            {
                lo = mid + 1;
            }
        }
        return false;
    }

    private static bool IsInUnicodeRange32(UnicodeRange32[] ranges, uint rune)
    {
        if (ranges.Length <= LinearMax)
        {
            for (int i = 0; i < ranges.Length; i++)
            {
                UnicodeRange32 range = ranges[i];
                if (rune < range.Lo)
                {
                    return false;
                }
                if (rune <= range.Hi)
                {
                    return range.Stride == 1 || (rune - range.Lo) % range.Stride == 0;
                }
            }
            return false;
        }

        int lo = 0;
        int hi = ranges.Length;
        while (lo < hi)
        {
            int mid = (int)((uint)(lo + hi) >> 1);
            UnicodeRange32 range = ranges[mid];
            if (range.Lo <= rune && rune <= range.Hi)
            {
                return range.Stride == 1 || (rune - range.Lo) % range.Stride == 0;
            }
            if (rune < range.Lo)
            {
                hi = mid;
            }
            else
            {
                lo = mid + 1;
            }
        }
        return false;
    }
}
