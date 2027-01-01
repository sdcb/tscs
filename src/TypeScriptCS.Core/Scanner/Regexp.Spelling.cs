// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7), .reference/TypeScript/tsc/internal/core/core.go.
// Apache-2.0 modifications: translated the spelling-suggestion helpers used by regular-expression validation into Scanner-local helpers.

using System.Globalization;
using System.Text;

namespace TypeScriptCS.Scanner;

internal static partial class Regexp
{
    private const double SubstitutionCaseInsensitiveCost = 0.1;
    private const double SubstitutionCost = 2.0;

    /// <summary>Returns the closest candidate string within the upstream distance limits, or the empty string when none qualifies.</summary>
    internal static string GetSpellingSuggestionForStrings(string name, IEnumerable<string> candidates)
    {
        int[] nameRunes = ToRunes(name);
        int maximumLengthDifference = Math.Max(2, (int)(nameRunes.Length * 0.34));
        double bestDistance = Math.Floor(nameRunes.Length * 0.4) + 0.9;
        string bestCandidate = string.Empty;
        var hasBest = false;

        foreach (string candidate in candidates)
        {
            int candidateByteLength = Encoding.UTF8.GetByteCount(candidate);
            int maxLength = Math.Max(candidateByteLength, nameRunes.Length);
            int minLength = Math.Min(candidateByteLength, nameRunes.Length);
            if (candidate.Length == 0 || maxLength - minLength > maximumLengthDifference)
            {
                continue;
            }

            if (string.Equals(candidate, name, StringComparison.Ordinal))
            {
                continue;
            }

            if (candidateByteLength < 3 && !string.Equals(candidate, name, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            int[] candidateRunes = ToRunes(candidate);
            double distance = LevenshteinWithMax(nameRunes, candidateRunes, bestDistance);
            if (distance < 0)
            {
                continue;
            }

            if (distance < bestDistance)
            {
                bestDistance = distance;
                bestCandidate = candidate;
                hasBest = true;
            }
            else if (!hasBest || CompareUTF8(candidate, bestCandidate) < 0)
            {
                bestCandidate = candidate;
                hasBest = true;
            }
        }

        return bestCandidate;
    }

    private static int CompareUTF8(string left, string right)
    {
        byte[] leftBytes = Encoding.UTF8.GetBytes(left);
        byte[] rightBytes = Encoding.UTF8.GetBytes(right);
        return Math.Sign(leftBytes.AsSpan().SequenceCompareTo(rightBytes));
    }

    private static int[] ToRunes(string value)
    {
        var runes = new List<int>(value.Length);
        foreach (Rune rune in value.EnumerateRunes())
        {
            runes.Add(rune.Value);
        }

        return [.. runes];
    }

    private static double LevenshteinWithMax(int[] left, int[] right, double maxValue)
    {
        int bufferSize = right.Length + 1;
        var previous = new double[bufferSize];
        var current = new double[bufferSize];
        double big = maxValue + 0.01;
        for (var index = 0; index < previous.Length; index++)
        {
            previous[index] = index;
        }

        for (var i = 1; i <= left.Length; i++)
        {
            int c1 = left[i - 1];
            int minJ = Math.Max((int)Math.Ceiling(i - maxValue), 1);
            int maxJ = Math.Min((int)Math.Floor(maxValue + i), right.Length);
            double columnMin = i;
            current[0] = columnMin;
            for (var j = 1; j < minJ; j++)
            {
                current[j] = big;
            }

            for (var j = minJ; j <= maxJ; j++)
            {
                double substitutionDistance = ToLowerRune(left[i - 1]) == ToLowerRune(right[j - 1])
                    ? previous[j - 1] + SubstitutionCaseInsensitiveCost
                    : previous[j - 1] + SubstitutionCost;
                double distance = c1 == right[j - 1]
                    ? previous[j - 1]
                    : Math.Min(previous[j] + 1, Math.Min(current[j - 1] + 1, substitutionDistance));
                current[j] = distance;
                columnMin = Math.Min(columnMin, distance);
            }

            for (var j = maxJ + 1; j <= right.Length; j++)
            {
                current[j] = big;
            }

            if (columnMin > maxValue)
            {
                return -1;
            }

            (previous, current) = (current, previous);
        }

        double result = previous[right.Length];
        return result > maxValue ? -1 : result;
    }

    private static int ToLowerRune(int value)
    {
        if (!Rune.IsValid(value))
        {
            return value;
        }

        return Rune.ToLowerInvariant(new Rune(value)).Value;
    }
}
