// Apache-2.0 modifications
// Ported from microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// internal/ast/diagnostic.go.

using TypeScriptCS.TsPath;

namespace TypeScriptCS.Ast;

internal static partial class Ast
{
    /// <summary>Tests two diagnostics for full equality, including related information.</summary>
    internal static bool EqualDiagnostics(Diagnostic d1, Diagnostic d2)
    {
        if (ReferenceEquals(d1, d2))
        {
            return true;
        }

        return EqualDiagnosticsNoRelatedInfo(d1, d2) &&
            SequenceEqual(d1.RelatedInformation(), d2.RelatedInformation(), EqualDiagnostics);
    }

    /// <summary>Tests two diagnostics for equality while ignoring related information.</summary>
    internal static bool EqualDiagnosticsNoRelatedInfo(Diagnostic d1, Diagnostic d2)
    {
        if (ReferenceEquals(d1, d2))
        {
            return true;
        }

        return string.Equals(GetDiagnosticPath(d1), GetDiagnosticPath(d2), StringComparison.Ordinal) &&
            d1.Loc() == d2.Loc() &&
            d1.Code() == d2.Code() &&
            d1.Category() == d2.Category() &&
            string.Equals(d1.Source(), d2.Source(), StringComparison.Ordinal) &&
            string.Equals(GetDiagnosticMessageIdentity(d1), GetDiagnosticMessageIdentity(d2), StringComparison.Ordinal) &&
            SequenceEqual(d1.MessageArgs(), d2.MessageArgs(), static (left, right) => string.Equals(left, right, StringComparison.Ordinal)) &&
            SequenceEqual(d1.MessageChain(), d2.MessageChain(), EqualMessageChain);
    }

    /// <summary>Orders diagnostics exactly as upstream CompareDiagnostics, with C# int differences saturated while preserving sign.</summary>
    internal static int CompareDiagnostics(Diagnostic d1, Diagnostic d2)
    {
        if (ReferenceEquals(d1, d2))
        {
            return 0;
        }

        int c = PathText.CompareOrdinal(GetDiagnosticPath(d1), GetDiagnosticPath(d2));
        if (c != 0)
        {
            return c;
        }

        c = CompareIntDifference(d1.Loc().Pos, d2.Loc().Pos);
        if (c != 0)
        {
            return c;
        }

        c = CompareIntDifference(d1.Loc().End, d2.Loc().End);
        if (c != 0)
        {
            return c;
        }

        c = CompareIntDifference(d1.Code(), d2.Code());
        if (c != 0)
        {
            return c;
        }

        c = CompareIntDifference((int)d1.Category(), (int)d2.Category());
        if (c != 0)
        {
            return c;
        }

        c = PathText.CompareOrdinal(d1.Source(), d2.Source());
        if (c != 0)
        {
            return c;
        }

        c = PathText.CompareOrdinal(GetDiagnosticMessageIdentity(d1), GetDiagnosticMessageIdentity(d2));
        if (c != 0)
        {
            return c;
        }

        c = CompareStringSlices(d1.MessageArgs(), d2.MessageArgs());
        if (c != 0)
        {
            return c;
        }

        c = CompareMessageChainSize(d1.MessageChain(), d2.MessageChain());
        if (c != 0)
        {
            return c;
        }

        c = CompareMessageChainContent(d1.MessageChain(), d2.MessageChain());
        if (c != 0)
        {
            return c;
        }

        return CompareRelatedInfo(d1.RelatedInformation(), d2.RelatedInformation());
    }

    private static string GetDiagnosticPath(Diagnostic diagnostic)
    {
        // Every diagnostic reachable in this slice has a nil Go file and therefore an empty path.
        // The SourceFile-bound slice will return FileName().AsString() here.
        return string.Empty;
    }

    private static string GetDiagnosticMessageIdentity(Diagnostic diagnostic)
    {
        if (diagnostic.MessageText().Length != 0)
        {
            return diagnostic.MessageText();
        }

        if (diagnostic._message is not null && diagnostic.Code() == -1)
        {
            return diagnostic._message.ToString();
        }

        return diagnostic.MessageKey().Value;
    }

    private static bool EqualMessageChain(Diagnostic c1, Diagnostic c2)
    {
        if (ReferenceEquals(c1, c2))
        {
            return true;
        }

        return c1.Code() == c2.Code() &&
            SequenceEqual(c1.MessageArgs(), c2.MessageArgs(), static (left, right) => string.Equals(left, right, StringComparison.Ordinal)) &&
            SequenceEqual(c1.MessageChain(), c2.MessageChain(), EqualMessageChain);
    }

    private static int CompareMessageChainSize(Diagnostic[]? c1, Diagnostic[]? c2)
    {
        int c = (c2?.Length ?? 0) - (c1?.Length ?? 0);
        if (c != 0)
        {
            return c;
        }

        if (c1 is null)
        {
            return 0;
        }

        for (int i = 0; i < c1.Length; i++)
        {
            c = CompareMessageChainSize(c1[i].MessageChain(), c2![i].MessageChain());
            if (c != 0)
            {
                return c;
            }
        }

        return 0;
    }

    private static int CompareMessageChainContent(Diagnostic[]? c1, Diagnostic[]? c2)
    {
        if (c1 is null)
        {
            return 0;
        }

        for (int i = 0; i < c1.Length; i++)
        {
            int c = CompareStringSlices(c1[i].MessageArgs(), c2![i].MessageArgs());
            if (c != 0)
            {
                return c;
            }

            if (c1[i].MessageChain() is not null)
            {
                c = CompareMessageChainContent(c1[i].MessageChain(), c2[i].MessageChain());
                if (c != 0)
                {
                    return c;
                }
            }
        }

        return 0;
    }

    private static int CompareRelatedInfo(Diagnostic[]? r1, Diagnostic[]? r2)
    {
        int c = (r2?.Length ?? 0) - (r1?.Length ?? 0);
        if (c != 0)
        {
            return c;
        }

        if (r1 is null)
        {
            return 0;
        }

        for (int i = 0; i < r1.Length; i++)
        {
            c = CompareDiagnostics(r1[i], r2![i]);
            if (c != 0)
            {
                return c;
            }
        }

        return 0;
    }

    private static int CompareStringSlices(string[]? left, string[]? right)
    {
        int leftLength = left?.Length ?? 0;
        int rightLength = right?.Length ?? 0;
        int sharedLength = Math.Min(leftLength, rightLength);
        for (int i = 0; i < sharedLength; i++)
        {
            int c = PathText.CompareOrdinal(left![i], right![i]);
            if (c != 0)
            {
                return c;
            }
        }

        return leftLength.CompareTo(rightLength);
    }

    private static bool SequenceEqual<T>(T[]? left, T[]? right, Func<T, T, bool> comparer)
    {
        int leftLength = left?.Length ?? 0;
        if (leftLength != (right?.Length ?? 0))
        {
            return false;
        }

        for (int i = 0; i < leftLength; i++)
        {
            if (!comparer(left![i], right![i]))
            {
                return false;
            }
        }

        return true;
    }

    private static int CompareIntDifference(int left, int right)
    {
        long difference = (long)left - right;
        if (difference > int.MaxValue)
        {
            return int.MaxValue;
        }

        if (difference < int.MinValue)
        {
            return int.MinValue;
        }

        return (int)difference;
    }
}
