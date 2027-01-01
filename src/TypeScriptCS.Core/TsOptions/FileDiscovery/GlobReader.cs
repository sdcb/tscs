// Apache-2.0 modifications of microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Upstream source: .reference/TypeScript/tsc/internal/vfs/vfsmatch/vfsmatch.go.
// English documentation is part of the TypeScriptCS port.

using System.Buffers;
using System.Text;
using TypeScriptCS.Collections;
using TypeScriptCS.TsPath;
using TypeScriptCS.Vfs;
using PathText = TypeScriptCS.TsPath.PathText;
using StringUtilApi = TypeScriptCS.StringUtil.StringUtil;
using TsPathUtil = TypeScriptCS.TsPath.TsPath;

namespace TypeScriptCS.TsOptions.FileDiscovery;

/// <summary>Selects the glob matching policy used by upstream vfsmatch.</summary>
internal enum PatternUsage
{
    Files = 0,
    Directories = 1,
    Exclude = 2,
    ContentMapperInclude = 3,
}

/// <summary>Ports upstream glob compilation, spec matching, and directory traversal.</summary>
internal static class GlobReader
{
    /// <summary>Indicates that directory traversal has no depth limit.</summary>
    internal const int UnlimitedDepth = int.MaxValue;

    /// <summary>Returns whether a trailing path component is implicitly a recursive glob.</summary>
    internal static bool IsImplicitGlob(string lastPathComponent)
        => lastPathComponent.IndexOfAny(['.', '*', '?']) < 0;

    /// <summary>Enumerates matching files below a directory in upstream bucket and entry order.</summary>
    internal static RootedFilePath[] ReadDirectory(
        FS host,
        RootedDirectoryPath path,
        IReadOnlyList<string> extensions,
        IReadOnlyList<PathPattern> excludes,
        IReadOnlyList<PathPattern> includes,
        int depth)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(extensions);
        ArgumentNullException.ThrowIfNull(excludes);
        ArgumentNullException.ThrowIfNull(includes);

        CaseSensitivity caseSensitivity = host.CaseSensitivity();
        var fileMatcher = new GlobMatcher(includes, excludes, path, caseSensitivity, PatternUsage.Files);
        var directoryMatcher = new GlobMatcher(includes, excludes, path, caseSensitivity, PatternUsage.Directories);
        int bucketCount = Math.Max(fileMatcher.IncludesCount, 1);
        var results = new List<RootedFilePath>[bucketCount];
        for (int index = 0; index < results.Length; index++)
        {
            results[index] = new List<RootedFilePath>();
        }

        var visitor = new GlobVisitor(host, fileMatcher, directoryMatcher, extensions, caseSensitivity, results);
        foreach (RootedDirectoryPath basePath in GetBasePaths(path, includes, caseSensitivity))
        {
            visitor.Visit(basePath, depth, default);
        }

        if (results.Length == 1)
        {
            return [.. results[0]];
        }

        var flattened = new List<RootedFilePath>();
        foreach (List<RootedFilePath> bucket in results)
        {
            flattened.AddRange(bucket);
        }

        return [.. flattened];
    }

    private static string GetIncludeBasePath(string absolute)
    {
        int wildcardOffset = absolute.IndexOfAny(['*', '?']);
        if (wildcardOffset < 0)
        {
            return TsPathUtil.HasExtension(absolute)
                ? TsPathUtil.RemoveTrailingDirectorySeparator(TsPathUtil.GetDirectoryPath(absolute))
                : absolute;
        }

        int lastSeparator = wildcardOffset > 0
            ? absolute.LastIndexOf('/', wildcardOffset - 1)
            : -1;
        int rootLength = TsPathUtil.GetRootLength(absolute);
        int rootCharLength = rootLength == 0
            ? 0
            : PathText.CharIndexFromUtf8ByteOffset(absolute, rootLength);
        return absolute[..Math.Max(lastSeparator, rootCharLength)];
    }

    private static RootedDirectoryPath[] GetBasePaths(
        RootedDirectoryPath path,
        IReadOnlyList<PathPattern> includes,
        CaseSensitivity caseSensitivity)
    {
        var basePaths = new List<RootedDirectoryPath> { path };
        if (includes.Count == 0)
        {
            return [.. basePaths];
        }

        var includeBasePaths = new List<RootedDirectoryPath>(includes.Count);
        foreach (PathPattern include in includes)
        {
            string text = include.AsString();
            string absolute = TsPathUtil.IsRootedDiskPath(text)
                ? TsPathUtil.NormalizePath(text)
                : TsPathUtil.NormalizePath(TsPathUtil.CombinePaths(path.AsString(), text));
            string baseText = GetIncludeBasePath(absolute);
            includeBasePaths.Add(TsPathUtil.ToRootedDirectoryPath(baseText, path));
        }

        includeBasePaths = [.. includeBasePaths
            .Select((value, index) => (value, index))
            .OrderBy(static item => item.value, Comparer<RootedDirectoryPath>.Create(
                (left, right) => caseSensitivity.ComparePaths(new RootedPath(left.Value), new RootedPath(right.Value))))
            .ThenBy(static item => item.index)
            .Select(static item => item.value)];

        foreach (RootedDirectoryPath includeBasePath in includeBasePaths)
        {
            bool contained = false;
            foreach (RootedDirectoryPath existing in basePaths)
            {
                if (caseSensitivity.ContainsPath(existing, includeBasePath.AsPath()))
                {
                    contained = true;
                    break;
                }
            }

            if (!contained)
            {
                basePaths.Add(includeBasePath);
            }
        }

        return [.. basePaths];
    }

    private enum ComponentKind
    {
        Literal = 0,
        Wildcard = 1,
        DoubleAsterisk = 2,
    }

    private enum SegmentKind
    {
        Literal = 0,
        Star = 1,
        Question = 2,
    }

    private readonly record struct Segment(SegmentKind Kind, string Literal);

    private readonly record struct Component(
        ComponentKind Kind,
        string Literal,
        Segment[] Segments,
        bool SkipPackageFolders);

    private sealed class GlobPattern
    {
        private readonly bool _isExclude;
        private readonly CaseSensitivity _caseSensitivity;
        private readonly bool _excludeMinJs;
        private readonly bool _matchAllNames;
        private readonly Component[] _components;

        private GlobPattern(
            bool isExclude,
            CaseSensitivity caseSensitivity,
            bool excludeMinJs,
            bool matchAllNames,
            Component[] components)
        {
            _isExclude = isExclude;
            _caseSensitivity = caseSensitivity;
            _excludeMinJs = excludeMinJs;
            _matchAllNames = matchAllNames;
            _components = components;
        }

        internal static GlobPattern? Compile(
            string spec,
            RootedDirectoryPath basePath,
            PatternUsage usage,
            CaseSensitivity caseSensitivity)
        {
            string[] parts = TsPathUtil.GetNormalizedPathComponents(spec, basePath.AsString());
            if (TsPathUtil.IsEncodedDynamicFileName(parts[0]))
            {
                caseSensitivity = CaseSensitivity.CaseSensitive;
            }

            if (usage != PatternUsage.Exclude && parts[^1] == "**")
            {
                return null;
            }

            parts[0] = TsPathUtil.RemoveTrailingDirectorySeparator(parts[0]);
            if (TsPathUtil.IsEncodedDynamicFileName(parts[0]))
            {
                string[] rootParts = parts[0].Split('/');
                parts = [.. rootParts, .. parts[1..]];
            }

            if (IsImplicitGlob(parts[^1]))
            {
                parts = [.. parts, "**", "*"];
            }

            var components = new Component[parts.Length];
            bool skipPackageFolders = usage != PatternUsage.Exclude && usage != PatternUsage.ContentMapperInclude;
            for (int index = 0; index < parts.Length; index++)
            {
                components[index] = ParseComponent(parts[index], skipPackageFolders);
            }

            return new GlobPattern(
                isExclude: usage == PatternUsage.Exclude,
                caseSensitivity: caseSensitivity,
                excludeMinJs: usage == PatternUsage.Files,
                matchAllNames: usage == PatternUsage.ContentMapperInclude,
                components: components);
        }

        internal bool Matches(string path) => MatchPathParts(path, 0, 0, prefixOnly: false);

        internal bool MatchesParts(string prefix, string suffix)
            => MatchPathParts(prefix + suffix, 0, 0, prefixOnly: false);

        internal bool MatchesPrefixParts(string prefix, string suffix)
            => MatchPathParts(prefix + suffix, 0, 0, prefixOnly: true);

        private bool MatchPathParts(string path, int pathOffset, int compIndex, bool prefixOnly)
        {
            while (true)
            {
                (string pathPart, int nextOffset, bool ok) = NextPathPart(path, pathOffset);
                if (!ok)
                {
                    return prefixOnly || PatternSatisfied(compIndex);
                }

                if (compIndex >= _components.Length)
                {
                    return _isExclude && !prefixOnly;
                }

                Component component = _components[compIndex];
                switch (component.Kind)
                {
                    case ComponentKind.DoubleAsterisk:
                        if (MatchPathParts(path, pathOffset, compIndex + 1, prefixOnly))
                        {
                            return true;
                        }

                        if (!_isExclude && !_matchAllNames &&
                            (IsHiddenPath(pathPart) || IsPackageFolder(pathPart)))
                        {
                            return false;
                        }

                        pathOffset = nextOffset;
                        continue;
                    case ComponentKind.Literal:
                        if (!StringsEqual(component.Literal, pathPart))
                        {
                            return false;
                        }

                        break;
                    case ComponentKind.Wildcard:
                        if (component.SkipPackageFolders && IsPackageFolder(pathPart))
                        {
                            return false;
                        }

                        if (!MatchWildcard(component.Segments, pathPart))
                        {
                            return false;
                        }

                        break;
                }

                pathOffset = nextOffset;
                compIndex++;
            }
        }

        private bool PatternSatisfied(int compIndex)
        {
            for (int index = compIndex; index < _components.Length; index++)
            {
                if (_components[index].Kind != ComponentKind.DoubleAsterisk)
                {
                    return false;
                }
            }

            return true;
        }

        private bool MatchWildcard(Segment[] segments, string value)
        {
            if (!_isExclude && !_matchAllNames && segments.Length > 0 && IsHiddenPath(value) &&
                segments[0].Kind is SegmentKind.Star or SegmentKind.Question)
            {
                return false;
            }

            if (segments.Length == 2 && segments[0].Kind == SegmentKind.Star && segments[1].Kind == SegmentKind.Literal)
            {
                string suffix = segments[1].Literal;
                if (!StringUtilApi.HasSuffix(value, suffix, _caseSensitivity.IsCaseSensitive()))
                {
                    return false;
                }

                return ShouldIncludeMinJs(value, segments);
            }

            return MatchSegments(segments, value) && ShouldIncludeMinJs(value, segments);
        }

        private bool MatchSegments(Segment[] segments, string value)
        {
            byte[] valueBytes = Encoding.UTF8.GetBytes(value);
            int segmentIndex = 0;
            int valueIndex = 0;
            int starSegmentIndex = -1;
            int starValueIndex = 0;

            while (valueIndex < valueBytes.Length)
            {
                if (segmentIndex < segments.Length)
                {
                    Segment segment = segments[segmentIndex];
                    switch (segment.Kind)
                    {
                        case SegmentKind.Literal:
                        {
                            byte[] literalBytes = Encoding.UTF8.GetBytes(segment.Literal);
                            int end = valueIndex + literalBytes.Length;
                            if (end <= valueBytes.Length &&
                                BytesEqual(literalBytes, valueBytes.AsSpan(valueIndex, literalBytes.Length)))
                            {
                                valueIndex = end;
                                segmentIndex++;
                                continue;
                            }

                            break;
                        }
                        case SegmentKind.Question:
                            if (valueBytes[valueIndex] != '/')
                            {
                                valueIndex += Utf8RuneLength(valueBytes, valueIndex);
                                segmentIndex++;
                                continue;
                            }

                            break;
                        case SegmentKind.Star:
                            starSegmentIndex = segmentIndex;
                            starValueIndex = valueIndex;
                            segmentIndex++;
                            continue;
                    }
                }

                if (starSegmentIndex >= 0 && starValueIndex < valueBytes.Length && valueBytes[starValueIndex] != '/')
                {
                    starValueIndex += Utf8RuneLength(valueBytes, starValueIndex);
                    valueIndex = starValueIndex;
                    segmentIndex = starSegmentIndex + 1;
                    continue;
                }

                return false;
            }

            while (segmentIndex < segments.Length && segments[segmentIndex].Kind == SegmentKind.Star)
            {
                segmentIndex++;
            }

            return segmentIndex >= segments.Length;
        }

        private bool BytesEqual(ReadOnlySpan<byte> left, ReadOnlySpan<byte> right)
        {
            if (_caseSensitivity.IsCaseSensitive())
            {
                return left.SequenceEqual(right);
            }

            int leftIndex = 0;
            int rightIndex = 0;
            while (leftIndex < left.Length && rightIndex < right.Length)
            {
                Rune leftRune = DecodeRune(left, ref leftIndex);
                Rune rightRune = DecodeRune(right, ref rightIndex);
                if (leftRune.Value != rightRune.Value &&
                    !StringUtilApi.GoRunesEqualFold(leftRune, rightRune))
                {
                    return false;
                }
            }

            return leftIndex == left.Length && rightIndex == right.Length;
        }

        private static int Utf8RuneLength(ReadOnlySpan<byte> bytes, int index)
        {
            OperationStatus status = Rune.DecodeFromUtf8(bytes[index..], out _, out int consumed);
            return status is OperationStatus.Done or OperationStatus.InvalidData && consumed > 0 ? consumed : 1;
        }

        private static Rune DecodeRune(ReadOnlySpan<byte> bytes, ref int index)
        {
            OperationStatus status = Rune.DecodeFromUtf8(bytes[index..], out Rune rune, out int consumed);
            if (status == OperationStatus.Done && consumed > 0)
            {
                index += consumed;
                return rune;
            }

            index += Math.Max(1, consumed);
            return new Rune(0xFFFD);
        }

        private bool ShouldIncludeMinJs(string filename, Segment[] segments)
        {
            if (!_excludeMinJs || !HasMinJsSuffix(filename))
            {
                return true;
            }

            return PatternMentionsMinSuffix(segments);
        }

        private bool HasMinJsSuffix(string filename)
        {
            const string MinJs = ".min.js";
            if (_caseSensitivity.IsCaseSensitive())
            {
                return filename.EndsWith(MinJs, StringComparison.Ordinal);
            }

            return StringUtilApi.HasSuffix(filename, MinJs, caseSensitive: false);
        }

        private bool PatternMentionsMinSuffix(Segment[] segments)
        {
            foreach (Segment segment in segments)
            {
                if (segment.Kind != SegmentKind.Literal)
                {
                    continue;
                }

                string literal = _caseSensitivity.IsCaseInsensitive()
                    ? ToLowerGo(segment.Literal)
                    : segment.Literal;
                if (literal.Contains(".min.js", StringComparison.Ordinal) ||
                    literal.Contains(".min.", StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }

        private static string ToLowerGo(string value)
        {
            StringBuilder? builder = null;
            int index = 0;
            foreach (Rune rune in value.EnumerateRunes())
            {
                int lower = StringUtilApi.GoToLowerRune(rune.Value);
                if (builder is not null)
                {
                    builder.Append(new Rune(lower).ToString());
                }
                else if (lower != rune.Value)
                {
                    builder = new StringBuilder(value.Length);
                    builder.Append(value, 0, index);
                    builder.Append(new Rune(lower).ToString());
                }

                index += rune.Utf16SequenceLength;
            }

            return builder?.ToString() ?? value;
        }

        private bool StringsEqual(string left, string right)
            => _caseSensitivity.IsCaseSensitive()
                ? string.Equals(left, right, StringComparison.Ordinal)
                : PathText.EqualsCaseInsensitive(left, right);
    }

    private static Component ParseComponent(string value, bool isInclude)
    {
        if (value == "**")
        {
            return new Component(ComponentKind.DoubleAsterisk, string.Empty, [], false);
        }

        if (value.IndexOfAny(['*', '?']) < 0)
        {
            return new Component(ComponentKind.Literal, value, [], false);
        }

        return new Component(ComponentKind.Wildcard, string.Empty, ParseSegments(value), isInclude);
    }

    private static Segment[] ParseSegments(string value)
    {
        var result = new List<Segment>();
        int start = 0;
        for (int index = 0; index < value.Length; index++)
        {
            if (value[index] is not ('*' or '?'))
            {
                continue;
            }

            if (index > start)
            {
                result.Add(new Segment(SegmentKind.Literal, value[start..index]));
            }

            result.Add(new Segment(value[index] == '*' ? SegmentKind.Star : SegmentKind.Question, string.Empty));
            start = index + 1;
        }

        if (start < value.Length)
        {
            result.Add(new Segment(SegmentKind.Literal, value[start..]));
        }

        return [.. result];
    }

    private static (string Part, int NextOffset, bool Ok) NextPathPart(string path, int offset)
    {
        if (offset >= path.Length)
        {
            return (string.Empty, offset, false);
        }

        if (offset == 0 && path[0] == '/')
        {
            return (string.Empty, 1, true);
        }

        while (offset < path.Length && path[offset] == '/')
        {
            offset++;
        }

        if (offset >= path.Length)
        {
            return (string.Empty, offset, false);
        }

        int separator = path.IndexOf('/', offset);
        return separator >= 0
            ? (path[offset..separator], separator, true)
            : (path[offset..], path.Length, true);
    }

    private static bool IsHiddenPath(string name) => name.Length > 0 && name[0] == '.';

    private static bool IsPackageFolder(string name)
    {
        return name.Length switch
        {
            12 => PathText.EqualsCaseInsensitive(name, "node_modules"),
            13 => PathText.EqualsCaseInsensitive(name, "jspm_packages"),
            16 => PathText.EqualsCaseInsensitive(name, "bower_components"),
            _ => false,
        };
    }

    private sealed class GlobMatcher
    {
        private readonly List<GlobPattern> _includes;
        private readonly List<GlobPattern> _excludes;
        private readonly bool _hadIncludes;

        internal GlobMatcher(
            IReadOnlyList<PathPattern> includeSpecs,
            IReadOnlyList<PathPattern> excludeSpecs,
            RootedDirectoryPath basePath,
            CaseSensitivity caseSensitivity,
            PatternUsage usage)
        {
            _hadIncludes = includeSpecs.Count > 0;
            _includes = new List<GlobPattern>(includeSpecs.Count);
            _excludes = new List<GlobPattern>(excludeSpecs.Count);
            foreach (PathPattern spec in includeSpecs)
            {
                GlobPattern? pattern = GlobPattern.Compile(spec.AsString(), basePath, usage, caseSensitivity);
                if (pattern is not null)
                {
                    _includes.Add(pattern);
                }
            }

            foreach (PathPattern spec in excludeSpecs)
            {
                GlobPattern? pattern = GlobPattern.Compile(
                    spec.AsString(),
                    basePath,
                    PatternUsage.Exclude,
                    caseSensitivity);
                if (pattern is not null)
                {
                    _excludes.Add(pattern);
                }
            }
        }

        internal int IncludesCount => _includes.Count;

        internal (int Index, bool Matched) MatchesFileParts(string prefix, string suffix)
        {
            foreach (GlobPattern pattern in _excludes)
            {
                if (pattern.MatchesParts(prefix, suffix))
                {
                    return (0, false);
                }
            }

            if (_includes.Count == 0)
            {
                return _hadIncludes ? (0, false) : (0, true);
            }

            for (int index = 0; index < _includes.Count; index++)
            {
                if (_includes[index].MatchesParts(prefix, suffix))
                {
                    return (index, true);
                }
            }

            return (0, false);
        }

        internal bool MatchesDirectoryParts(string prefix, string suffix)
        {
            foreach (GlobPattern pattern in _excludes)
            {
                if (pattern.MatchesParts(prefix, suffix))
                {
                    return false;
                }
            }

            if (_includes.Count == 0)
            {
                return !_hadIncludes;
            }

            foreach (GlobPattern pattern in _includes)
            {
                if (pattern.MatchesPrefixParts(prefix, suffix))
                {
                    return true;
                }
            }

            return false;
        }
    }

    private sealed class GlobVisitor
    {
        private readonly FS _host;
        private readonly GlobMatcher _fileMatcher;
        private readonly GlobMatcher _directoryMatcher;
        private readonly IReadOnlyList<string> _extensions;
        private readonly CaseSensitivity _caseSensitivity;
        private readonly List<RootedFilePath>[] _results;
        private readonly HashSet<PathKey> _visited = [];

        internal GlobVisitor(
            FS host,
            GlobMatcher fileMatcher,
            GlobMatcher directoryMatcher,
            IReadOnlyList<string> extensions,
            CaseSensitivity caseSensitivity,
            List<RootedFilePath>[] results)
        {
            _host = host;
            _fileMatcher = fileMatcher;
            _directoryMatcher = directoryMatcher;
            _extensions = extensions;
            _caseSensitivity = caseSensitivity;
            _results = results;
        }

        internal void Visit(RootedDirectoryPath absolutePath, int depth, RootedDirectoryPath resolvedRealPath)
        {
            RootedDirectoryPath realPath = resolvedRealPath.AsString().Length != 0
                ? resolvedRealPath
                : TsPathUtil.RootedDirectoryPathFromPath(_host.Realpath(absolutePath.AsPath()));
            PathKey canonicalPath = _caseSensitivity.PathKey(realPath.AsPath());
            if (!_visited.Add(canonicalPath))
            {
                return;
            }

            Entries entries = _host.GetAccessibleEntries(absolutePath);
            string prefix = TsPathUtil.EnsureTrailingDirectorySeparator(absolutePath.AsString());

            foreach (string file in entries.Files ?? [])
            {
                if (_extensions.Count > 0 && !TsPathUtil.FileExtensionIsOneOf(file, _extensions))
                {
                    continue;
                }

                (int index, bool matched) = _fileMatcher.MatchesFileParts(prefix, file);
                if (matched)
                {
                    _results[index].Add(absolutePath.ResolveFile(file));
                }
            }

            if (depth != UnlimitedDepth)
            {
                depth--;
                if (depth == 0)
                {
                    return;
                }
            }

            foreach (string directory in entries.Directories ?? [])
            {
                if (!_directoryMatcher.MatchesDirectoryParts(prefix, directory))
                {
                    continue;
                }

                RootedDirectoryPath absoluteDirectory = absolutePath.ResolveDirectory(directory);
                RootedDirectoryPath childRealPath = default;
                if (entries.Symlinks is not null && !entries.Symlinks.Contains(directory))
                {
                    childRealPath = realPath.ResolveDirectory(directory);
                }

                Visit(absoluteDirectory, depth, childRealPath);
            }
        }
    }

    /// <summary>Wraps compiled specs for fast path matching in include classification.</summary>
    internal sealed class SpecMatcher
    {
        private readonly GlobPattern[] _patterns;

        private SpecMatcher(GlobPattern[] patterns)
        {
            _patterns = patterns;
        }

        internal static SpecMatcher? Create(
            IReadOnlyList<PathPattern> specs,
            RootedDirectoryPath basePath,
            PatternUsage usage,
            CaseSensitivity caseSensitivity)
        {
            if (specs.Count == 0)
            {
                return null;
            }

            var patterns = new List<GlobPattern>(specs.Count);
            foreach (PathPattern spec in specs)
            {
                GlobPattern? pattern = GlobPattern.Compile(spec.AsString(), basePath, usage, caseSensitivity);
                if (pattern is not null)
                {
                    patterns.Add(pattern);
                }
            }

            return patterns.Count == 0 ? null : new SpecMatcher([.. patterns]);
        }

        internal bool MatchString(string path)
        {
            foreach (GlobPattern pattern in _patterns)
            {
                if (pattern.Matches(path))
                {
                    return true;
                }
            }

            return false;
        }

        internal bool MatchFileName(RootedFilePath path) => MatchString(path.AsString());

        internal int MatchFileNameIndex(RootedFilePath path)
        {
            for (int index = 0; index < _patterns.Length; index++)
            {
                if (_patterns[index].Matches(path.AsString()))
                {
                    return index;
                }
            }

            return -1;
        }
    }
}
