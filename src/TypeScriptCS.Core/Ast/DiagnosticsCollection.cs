// Apache-2.0 modifications
// Ported from microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// internal/ast/diagnostic.go.

using TypeScriptCS.Core;
using TypeScriptCS.Collections;
using TypeScriptCS.TsPath;

namespace TypeScriptCS.Ast;

/// <summary>
/// Stores diagnostics with file/path/location/code indexing, exact deduplication, and deterministic sorting.
/// </summary>
internal sealed class DiagnosticsCollection
{
    private readonly object _mu = new();
    private int _count;
    private Dictionary<PathKey, Diagnostic[]>? _fileDiagnostics;
    private readonly Set<PathKey> _fileDiagnosticsSorted = new();
    private Diagnostic[]? _nonFileDiagnostics;
    private bool _nonFileDiagnosticsSorted;
    private Dictionary<DiagnosticLocationKey, Diagnostic>? _diagnosticIndex;
    private Dictionary<DiagnosticLocationKey, List<Diagnostic>>? _diagnosticCollisions;

    /// <summary>Adds a diagnostic, returning the existing canonical instance when an equal diagnostic is present.</summary>
    public Diagnostic Add(Diagnostic diagnostic)
    {
        lock (_mu)
        {
            DiagnosticLocationKey key = GetDiagnosticLocationKey(diagnostic);
            if (_diagnosticIndex is not null && _diagnosticIndex.TryGetValue(key, out Diagnostic? existing))
            {
                if (Ast.EqualDiagnostics(existing, diagnostic))
                {
                    return existing;
                }

                if (_diagnosticCollisions is not null &&
                    _diagnosticCollisions.TryGetValue(key, out List<Diagnostic>? collisions))
                {
                    foreach (Diagnostic collision in collisions)
                    {
                        if (Ast.EqualDiagnostics(collision, diagnostic))
                        {
                            return collision;
                        }
                    }
                }
            }

            _diagnosticIndex ??= new Dictionary<DiagnosticLocationKey, Diagnostic>();
            if (!_diagnosticIndex.TryGetValue(key, out existing))
            {
                _diagnosticIndex[key] = diagnostic;
            }
            else
            {
                _diagnosticCollisions ??= new Dictionary<DiagnosticLocationKey, List<Diagnostic>>();
                if (!_diagnosticCollisions.TryGetValue(key, out List<Diagnostic>? collisions))
                {
                    collisions = new List<Diagnostic>();
                    _diagnosticCollisions[key] = collisions;
                }

                collisions.Add(diagnostic);
            }

            _count++;

            if (diagnostic.File() is not null)
            {
                PathKey path = diagnostic.File()!.PathKey;
                _fileDiagnostics ??= new Dictionary<PathKey, Diagnostic[]>();
                Diagnostic[]? diagnostics = _fileDiagnostics.TryGetValue(path, out Diagnostic[]? current)
                    ? current
                    : null;
                _fileDiagnostics[path] = Append(diagnostics, diagnostic);
                _fileDiagnosticsSorted.Delete(path);
            }
            else
            {
                _nonFileDiagnostics = Append(_nonFileDiagnostics, diagnostic);
                _nonFileDiagnosticsSorted = false;
            }

            return diagnostic;
        }
    }

    /// <summary>Finds an equal diagnostic in the sorted collection, or returns <see langword="null"/>.</summary>
    public Diagnostic? Lookup(Diagnostic diagnostic)
    {
        lock (_mu)
        {
            Diagnostic[]? diagnostics = diagnostic.File() is not null
                ? GetDiagnosticsForFileLocked(diagnostic.File()!)
                : GetGlobalDiagnosticsLocked();
            if (diagnostics is null)
            {
                return null;
            }

            (int index, bool found) = BinarySearch(diagnostics, diagnostic);
            return found ? diagnostics[index] : null;
        }
    }

    /// <summary>Returns a sorted snapshot of global diagnostics, or <see langword="null"/> when none were added.</summary>
    public Diagnostic[]? GetGlobalDiagnostics()
    {
        lock (_mu)
        {
            return GetGlobalDiagnosticsLocked();
        }
    }

    /// <summary>Returns a sorted snapshot of diagnostics for the supplied file's canonical path key.</summary>
    public Diagnostic[]? GetDiagnosticsForFile(SourceFile file)
    {
        lock (_mu)
        {
            return GetDiagnosticsForFileLocked(file);
        }
    }

    /// <summary>Returns all diagnostics sorted with the unstable comparator used by upstream GetDiagnostics.</summary>
    public Diagnostic[] GetDiagnostics()
    {
        lock (_mu)
        {
            var diagnostics = new Diagnostic[_count];
            int index = 0;
            if (_nonFileDiagnostics is not null)
            {
                Array.Copy(_nonFileDiagnostics, diagnostics, _nonFileDiagnostics.Length);
                index += _nonFileDiagnostics.Length;
            }

            if (_fileDiagnostics is not null)
            {
                foreach (Diagnostic[] fileDiagnostics in _fileDiagnostics.Values)
                {
                    Array.Copy(fileDiagnostics, 0, diagnostics, index, fileDiagnostics.Length);
                    index += fileDiagnostics.Length;
                }
            }

            Array.Sort(diagnostics, Ast.CompareDiagnostics);
            return diagnostics;
        }
    }

    private Diagnostic[]? GetGlobalDiagnosticsLocked()
    {
        if (!_nonFileDiagnosticsSorted)
        {
            if (_nonFileDiagnostics is not null)
            {
                StableSort(_nonFileDiagnostics, Ast.CompareDiagnostics);
            }

            _nonFileDiagnosticsSorted = true;
        }

        return _nonFileDiagnostics is null ? null : (Diagnostic[])_nonFileDiagnostics.Clone();
    }

    private Diagnostic[]? GetDiagnosticsForFileLocked(SourceFile file)
    {
        PathKey path = file.PathKey;
        if (!_fileDiagnosticsSorted.Has(path))
        {
            if (_fileDiagnostics is not null && _fileDiagnostics.TryGetValue(path, out Diagnostic[]? diagnostics))
            {
                StableSort(diagnostics, Ast.CompareDiagnostics);
            }

            _fileDiagnosticsSorted.Add(path);
        }

        if (_fileDiagnostics is not null && _fileDiagnostics.TryGetValue(path, out Diagnostic[]? result))
        {
            return (Diagnostic[])result.Clone();
        }

        return null;
    }

    private static DiagnosticLocationKey GetDiagnosticLocationKey(Diagnostic diagnostic)
    {
        PathKey path = default;
        if (diagnostic.File() is not null)
        {
            path = diagnostic.File()!.PathKey;
        }

        return new DiagnosticLocationKey(path, diagnostic.Loc(), diagnostic.Code());
    }

    private static (int Index, bool Found) BinarySearch(Diagnostic[] diagnostics, Diagnostic target)
    {
        int low = 0;
        int high = diagnostics.Length;
        while (low < high)
        {
            int middle = low + ((high - low) >> 1);
            if (Ast.CompareDiagnostics(diagnostics[middle], target) < 0)
            {
                low = middle + 1;
            }
            else
            {
                high = middle;
            }
        }

        if (low < diagnostics.Length && Ast.CompareDiagnostics(diagnostics[low], target) == 0)
        {
            return (low, true);
        }

        return (low, false);
    }

    private static T[] Append<T>(T[]? values, T value)
    {
        if (values is null)
        {
            return [value];
        }

        var result = new T[values.Length + 1];
        Array.Copy(values, result, values.Length);
        result[^1] = value;
        return result;
    }

    // Matches slices.SortStableFunc: equal elements retain their insertion order.
    private static void StableSort<T>(T[] values, Comparison<T> comparison)
    {
        int length = values.Length;
        if (length < 2)
        {
            return;
        }

        var buffer = new T[length];
        T[] source = values;
        T[] destination = buffer;
        for (int width = 1; width < length; width = width > length / 2 ? length : width * 2)
        {
            for (int left = 0; left < length; left += width * 2)
            {
                int middle = Math.Min(left + width, length);
                int right = Math.Min(left + (width * 2), length);
                int i = left;
                int j = middle;
                int output = left;
                while (i < middle && j < right)
                {
                    if (comparison(source[i], source[j]) <= 0)
                    {
                        destination[output++] = source[i++];
                    }
                    else
                    {
                        destination[output++] = source[j++];
                    }
                }

                while (i < middle)
                {
                    destination[output++] = source[i++];
                }

                while (j < right)
                {
                    destination[output++] = source[j++];
                }
            }

            (source, destination) = (destination, source);
        }

        if (!ReferenceEquals(source, values))
        {
            Array.Copy(source, values, length);
        }
    }

    private readonly struct DiagnosticLocationKey : IEquatable<DiagnosticLocationKey>
    {
        private readonly PathKey _path;
        private readonly TextRange _loc;
        private readonly int _code;

        public DiagnosticLocationKey(PathKey path, TextRange loc, int code)
        {
            _path = path;
            _loc = loc;
            _code = code;
        }

        public bool Equals(DiagnosticLocationKey other) =>
            _path == other._path && _loc == other._loc && _code == other._code;

        public override bool Equals(object? obj) => obj is DiagnosticLocationKey other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(_path, _loc, _code);
    }
}
