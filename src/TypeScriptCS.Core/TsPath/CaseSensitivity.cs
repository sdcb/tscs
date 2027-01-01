// Ported from microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// internal/tspath/path.go, rooted_path.go, and relative_path.go.
// Copyright (c) Microsoft Corporation.
// Licensed under the Apache License, Version 2.0.
// Modified for TypeScriptCS: C# value type retaining the Go uint8 width and
// culture-independent Unicode behavior.

using System.Text;

namespace TypeScriptCS.TsPath;

/// <summary>
/// Controls canonical path identity and comparison. The zero value is
/// <see cref="CaseInsensitive"/>.
/// </summary>
public readonly partial struct CaseSensitivity : IEquatable<CaseSensitivity>
{
    private readonly byte value;

    public CaseSensitivity(byte value)
    {
        this.value = value;
    }

    public static readonly CaseSensitivity CaseInsensitive = new(0);
    public static readonly CaseSensitivity CaseSensitive = new(1);

    public byte Value => value;

    public bool IsCaseSensitive() => value == CaseSensitive.value;

    public bool IsCaseInsensitive() => value == CaseInsensitive.value;

    /// <summary>Applies this case policy to text used for comparison or keys.</summary>
    public string Canonicalize(string text) => IsCaseSensitive() ? text : TsPath.ToFileNameLowerCase(text);

    /// <summary>
    /// Removes a matching prefix according to this policy. Case folding may
    /// change UTF-8 byte length, so the original text is sliced by rune count.
    /// </summary>
    public (string Remainder, bool Ok) TrimPrefix(string text, string prefix)
    {
        if (IsCaseSensitive())
        {
            return text.StartsWith(prefix, StringComparison.Ordinal)
                ? (text[prefix.Length..], true)
                : (text, false);
        }

        var canonicalPrefix = Canonicalize(prefix);
        if (!Canonicalize(text).StartsWith(canonicalPrefix, StringComparison.Ordinal))
        {
            return (text, false);
        }

        return (PathText.TrimRuneCount(text, PathText.RuneCount(canonicalPrefix)), true);
    }

    public override string ToString() => value switch
    {
        0 => "false",
        1 => "true",
        _ => "unknown",
    };

    public Func<string, string, int> GetComparer()
        => IsCaseSensitive() ? PathText.CompareOrdinal : PathText.CompareCaseInsensitive;

    internal Func<string, string, bool> GetEqualityComparer()
        => IsCaseSensitive() ? PathText.EqualsNormalized : PathText.EqualsCaseInsensitive;

    /// <summary>Returns the canonical key for an already rooted normalized path.</summary>
    public PathKey PathKey(RootedPath path)
        => new(TsPath.IsEncodedDynamicFileName(path.AsString())
            ? TsPath.CanonicalDynamicURIPath(path.AsString())
            : Canonicalize(path.AsString()));

    public RelativePath CanonicalRelativePath(RelativePath path) => new(Canonicalize(path.AsString()));

    public bool Equals(CaseSensitivity other) => value == other.value;

    public override bool Equals(object? obj) => obj is CaseSensitivity other && Equals(other);

    public override int GetHashCode() => value;

    public static bool operator ==(CaseSensitivity left, CaseSensitivity right) => left.value == right.value;

    public static bool operator !=(CaseSensitivity left, CaseSensitivity right) => left.value != right.value;
}
