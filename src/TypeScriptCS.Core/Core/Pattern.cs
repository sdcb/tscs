// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7), .reference/TypeScript/tsc/internal/core/pattern.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated from Go to C# for TypeScriptCS; StarIndex remains a UTF-8 byte offset.

using System.Text;

namespace TypeScriptCS.Core;

/// <summary>Represents an exact or single-wildcard string pattern using UTF-8 byte offsets.</summary>
public struct Pattern : IEquatable<Pattern>
{
    private string? _text;

    /// <summary>Gets or sets the original pattern text; the zero value has empty text.</summary>
    public string Text
    {
        get => _text ?? string.Empty;
        set => _text = value ?? string.Empty;
    }

    /// <summary>Gets or sets the UTF-8 byte offset of the wildcard, or -1 for an exact match.</summary>
    public int StarIndex { get; set; }

    /// <summary>Parses a pattern with zero or one wildcard, returning an invalid zero pattern for multiple wildcards.</summary>
    public static Pattern TryParsePattern(string pattern)
    {
        ArgumentNullException.ThrowIfNull(pattern);

        byte[] bytes = Encoding.UTF8.GetBytes(pattern);
        int starIndex = Array.IndexOf(bytes, (byte)'*');
        if (starIndex == -1 || Array.IndexOf(bytes, (byte)'*', starIndex + 1) == -1)
        {
            return new Pattern { Text = pattern, StarIndex = starIndex };
        }
        return new Pattern();
    }

    /// <summary>Returns true for exact patterns or when the wildcard offset is before the end of the text.</summary>
    public bool IsValid()
    {
        return StarIndex == -1 || StarIndex < Encoding.UTF8.GetByteCount(Text);
    }

    /// <summary>Returns true when candidate is an exact match or has the required prefix and suffix.</summary>
    public bool Matches(string candidate)
    {
        ArgumentNullException.ThrowIfNull(candidate);

        if (StarIndex == -1)
        {
            return string.Equals(Text, candidate, StringComparison.Ordinal);
        }

        byte[] patternBytes = Encoding.UTF8.GetBytes(Text);
        byte[] candidateBytes = Encoding.UTF8.GetBytes(candidate);
        return candidateBytes.Length >= patternBytes.Length - 1
            && candidateBytes.AsSpan().StartsWith(patternBytes.AsSpan(0, StarIndex))
            && candidateBytes.AsSpan().EndsWith(patternBytes.AsSpan(StarIndex + 1));
    }

    /// <summary>Returns the wildcard-captured substring, or empty string for an exact match.</summary>
    public string MatchedText(string candidate)
    {
        ArgumentNullException.ThrowIfNull(candidate);

        if (!Matches(candidate))
        {
            throw new InvalidOperationException("candidate does not match pattern");
        }
        if (StarIndex == -1)
        {
            return string.Empty;
        }

        byte[] candidateBytes = Encoding.UTF8.GetBytes(candidate);
        int patternLength = Encoding.UTF8.GetByteCount(Text);
        int start = StarIndex;
        int end = candidateBytes.Length - patternLength + StarIndex + 1;
        return Encoding.UTF8.GetString(candidateBytes, start, end - start);
    }

    /// <summary>Returns the matching pattern value with the longest wildcard prefix, or the Go zero value.</summary>
    public static T FindBestPatternMatch<T>(T[]? values, Func<T, Pattern> getPattern, string candidate)
    {
        T bestPattern = CoreZero.Value<T>();
        int longestMatchPrefixLength = -1;
        if (values is not null)
        {
            foreach (T value in values)
            {
                Pattern pattern = getPattern(value);
                if ((pattern.StarIndex == -1 || pattern.StarIndex > longestMatchPrefixLength) && pattern.Matches(candidate))
                {
                    bestPattern = value;
                    longestMatchPrefixLength = pattern.StarIndex;
                }
            }
        }
        return bestPattern;
    }

    public bool Equals(Pattern other) =>
        StarIndex == other.StarIndex && string.Equals(Text, other.Text, StringComparison.Ordinal);

    public override bool Equals(object? obj) => obj is Pattern other && Equals(other);

    public override int GetHashCode() => HashCode.Combine(Text, StarIndex);

    public static bool operator ==(Pattern left, Pattern right) => left.Equals(right);

    public static bool operator !=(Pattern left, Pattern right) => !left.Equals(right);
}
