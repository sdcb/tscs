// Ported from microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// internal/tspath/extensionrewrite.go.
// Copyright (c) Microsoft Corporation.
// Licensed under the Apache License, Version 2.0.
// Modified for TypeScriptCS: C# value type with longest-suffix precedence and
// byte-length comparisons.

namespace TypeScriptCS.TsPath;

public readonly struct ExtensionRewrite : IEquatable<ExtensionRewrite>
{
    private readonly string? source;
    private readonly string? target;

    public ExtensionRewrite(string source, string target, bool runtime = false)
    {
        this.source = source ?? string.Empty;
        this.target = target ?? string.Empty;
        Runtime = runtime;
    }

    public string Source
    {
        get => source ?? string.Empty;
        init => source = value ?? string.Empty;
    }

    public string Target
    {
        get => target ?? string.Empty;
        init => target = value ?? string.Empty;
    }

    public bool Runtime { get; init; }

    public bool Equals(ExtensionRewrite other)
        => string.Equals(Source, other.Source, StringComparison.Ordinal) &&
            string.Equals(Target, other.Target, StringComparison.Ordinal) &&
            Runtime == other.Runtime;

    public override bool Equals(object? obj) => obj is ExtensionRewrite other && Equals(other);

    public override int GetHashCode() => HashCode.Combine(
        StringComparer.Ordinal.GetHashCode(Source),
        StringComparer.Ordinal.GetHashCode(Target),
        Runtime);

    public static bool operator ==(ExtensionRewrite left, ExtensionRewrite right) => left.Equals(right);

    public static bool operator !=(ExtensionRewrite left, ExtensionRewrite right) => !left.Equals(right);
}

public readonly partial struct RootedFilePath
{
    public (ExtensionRewrite Rewrite, bool Ok) GetExtensionRewrite(
        IReadOnlyList<ExtensionRewrite> rewrites,
        CaseSensitivity caseSensitivity)
        => TsPath.GetExtensionRewrite(Value, rewrites, caseSensitivity);

    public (RootedFilePath Path, bool Changed) RewriteExtension(
        IReadOnlyList<ExtensionRewrite> rewrites,
        CaseSensitivity caseSensitivity)
    {
        var (rewrite, ok) = GetExtensionRewrite(rewrites, caseSensitivity);
        if (!ok || TsPath.IsExtensionRewriteIdentity(rewrite, caseSensitivity))
        {
            return (this, false);
        }

        var suffix = PathText.SliceUtf8(
            Value,
            PathText.ByteLength(Value) - PathText.ByteLength(rewrite.Source),
            PathText.ByteLength(Value));
        return (RemoveExtension(suffix).AppendSuffix(rewrite.Target), true);
    }
}

public readonly partial struct ModuleSpecifier
{
    public (ModuleSpecifier Specifier, bool Changed) RewriteExtension(
        IReadOnlyList<ExtensionRewrite> rewrites,
        CaseSensitivity caseSensitivity)
    {
        var (rewrite, ok) = TsPath.GetExtensionRewrite(Value, rewrites, caseSensitivity);
        if (!ok || TsPath.IsExtensionRewriteIdentity(rewrite, caseSensitivity))
        {
            return (this, false);
        }

        var byteLength = PathText.ByteLength(Value);
        var prefix = PathText.SliceUtf8(Value, 0, byteLength - PathText.ByteLength(rewrite.Source));
        return (TsPath.ToModuleSpecifier(prefix + rewrite.Target), true);
    }

    public bool ShouldRewriteExtension(
        IReadOnlyList<ExtensionRewrite> rewrites,
        CaseSensitivity caseSensitivity)
    {
        if (!IsRelative() || TsPath.IsDeclarationFileName(Value))
        {
            return false;
        }

        var (rewrite, ok) = TsPath.GetExtensionRewrite(Value, rewrites, caseSensitivity);
        if (ok)
        {
            return !TsPath.IsExtensionRewriteIdentity(rewrite, caseSensitivity);
        }

        return TsPath.HasTSFileExtension(Value);
    }
}

public static partial class TsPath
{
    public static bool HasRuntimeExtensionRewrites(IReadOnlyList<ExtensionRewrite>? rewrites)
    {
        if (rewrites is null)
        {
            return false;
        }

        foreach (var rewrite in rewrites)
        {
            if (rewrite.Runtime && !string.Equals(rewrite.Source, rewrite.Target, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    internal static (ExtensionRewrite Rewrite, bool Ok) GetExtensionRewrite(
        string path,
        IReadOnlyList<ExtensionRewrite> rewrites,
        CaseSensitivity caseSensitivity)
    {
        var best = new ExtensionRewrite(string.Empty, string.Empty, runtime: false);
        var equal = caseSensitivity.GetEqualityComparer();
        var pathLength = PathText.ByteLength(path);
        foreach (var rewrite in rewrites)
        {
            var rewriteSourceLength = PathText.ByteLength(rewrite.Source);
            if (rewriteSourceLength <= PathText.ByteLength(best.Source) || pathLength <= rewriteSourceLength)
            {
                continue;
            }

            var suffix = PathText.SliceUtf8(path, pathLength - rewriteSourceLength, pathLength);
            if (equal(suffix, rewrite.Source))
            {
                best = rewrite;
            }
        }

        return (best, best.Source.Length != 0);
    }

    internal static bool IsExtensionRewriteIdentity(ExtensionRewrite rewrite, CaseSensitivity caseSensitivity)
        => caseSensitivity.GetEqualityComparer()(rewrite.Source, rewrite.Target);
}
