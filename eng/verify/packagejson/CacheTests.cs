// Derived from microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7), internal/packagejson/cache_test.go
// and packagejson_test.go, plus direct typesVersions condition/trace coverage.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated cache and ancestry tests and added
// diagnostics ordering, once-cache, path projection, and concurrency checks.

using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Text;
using TypeScriptCS.Collections;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.TsPath;
using PackageJsonApi = TypeScriptCS.PackageJson.PackageJson;
using PackageJsonFields = TypeScriptCS.PackageJson.Fields;
using PackageJsonValue = TypeScriptCS.PackageJson.JSONValue;
using PackageJsonValueType = TypeScriptCS.PackageJson.JSONValueType;
using PackageJsonInfo = TypeScriptCS.PackageJson.PackageJson;
using PackageJsonCache = TypeScriptCS.PackageJson.InfoCache;
using PackageJsonInfoCacheEntry = TypeScriptCS.PackageJson.InfoCacheEntry;
using PackageJsonDirectory = TypeScriptCS.PackageJson.PackageDirectory;
using PackageJsonVersionPaths = TypeScriptCS.PackageJson.VersionPaths;
using TsPathApi = TypeScriptCS.TsPath.TsPath;

namespace TypeScriptCS.Verify.PackageJson;

internal static class CacheTests
{
    internal static void RunAll(TestContext t)
    {
        TestPackageDirectory(t);
        TestPackageDirectoryCacheIdentityPreservesPresentation(t);
        TestForEachAncestorDirectoryStoppingAtGlobalCache(t);
        TestInfoCacheCloneIsolation(t);
        TestInfoCacheFirstWriterWins(t);
        TestInfoCacheRangeStopsEarly(t);
        TestInfoCacheConcurrentUse(t);
        TestVersionPaths(t);
    }

    private static PackageJsonDirectory Directory(string name)
    {
        return PackageJsonDirectory.NewPackageDirectory(
            TsPathApi.RootedDirectoryPathFromAbsolute("/" + name),
            CaseSensitivity.CaseSensitive);
    }

    private static PackageJsonInfoCacheEntry Entry(string name, bool exists)
    {
        return new PackageJsonInfoCacheEntry
        {
            PackageDirectory = Directory(name),
            DirectoryExists = exists,
            Contents = exists ? new PackageJsonInfo() : null,
        };
    }

    private static PackageJsonFields Parse(string text)
    {
        return PackageJsonApi.Parse(Encoding.UTF8.GetBytes(text));
    }

    private static Dictionary<string, PackageJsonInfoCacheEntry?> CacheKeys(PackageJsonCache cache)
    {
        Dictionary<string, PackageJsonInfoCacheEntry?> result = new(StringComparer.Ordinal);
        cache.Range((PathKey key, PackageJsonInfoCacheEntry? value) =>
        {
            result[key.AsString()] = value;
            return true;
        });
        return result;
    }

    private static void TestPackageDirectory(TestContext t)
    {
        PackageJsonDirectory directory = PackageJsonDirectory.NewPackageDirectory(
            TsPathApi.RootedDirectoryPathFromAbsolute("/package/"),
            CaseSensitivity.CaseSensitive);

        t.Equal("/package", directory.ToString(), "PackageDirectory string");
        t.Equal("/package", directory.AsDirectoryPath().AsString(), "PackageDirectory rooted path");
        t.Equal("/package", directory.PathKey().AsString(), "PackageDirectory path key");
        t.Equal("/", directory.Parent().ToString(), "PackageDirectory parent");
        t.Equal("/", directory.Parent().PathKey().AsString(), "PackageDirectory parent key");
        t.Equal("/package/index.js", directory.ResolveFile("index.js").AsString(), "PackageDirectory ResolveFile");

        PackageJsonDirectory root = directory.Parent();
        t.Equal(root, root.Parent(), "PackageDirectory root parent is stable");
        t.True(directory != directory.Parent(), "PackageDirectory child differs from parent");
    }

    private static void TestPackageDirectoryCacheIdentityPreservesPresentation(TestContext t)
    {
        PackageJsonCache cache = PackageJsonCache.NewInfoCache(CaseSensitivity.CaseInsensitive);
        PackageJsonDirectory upper = cache.PackageDirectory(TsPathApi.RootedDirectoryPathFromAbsolute("/Repo/Package"));
        PackageJsonDirectory lower = cache.PackageDirectory(TsPathApi.RootedDirectoryPathFromAbsolute("/repo/package"));
        t.Equal(upper.PathKey(), lower.PathKey(), "Case-insensitive package keys agree");
        t.True(upper != lower, "PackageDirectory retains presentation identity");

        PackageJsonInfoCacheEntry entry = new()
        {
            PackageDirectory = upper,
            DirectoryExists = true,
            Contents = new PackageJsonInfo(),
        };
        t.Same(entry, cache.Set(upper, entry), "Cache Set returns first entry");
        t.Same(entry, cache.Get(lower), "Cache lookup returns first writer");

        PackageJsonInfoCacheEntry corrected = entry.WithPackageDirectory(lower);
        t.NotSame(entry, corrected, "Corrected cache entry is a shallow copy");
        t.Equal(lower.AsDirectoryPath(), corrected.PackageDirectory.AsDirectoryPath(), "Corrected presentation");
        t.Equal(upper.PathKey(), corrected.PackageDirectory.PathKey(), "Corrected canonical key");
        t.Equal(entry.DirectoryExists, corrected.DirectoryExists, "Corrected directory flag");
        t.Same(entry.Contents, corrected.Contents, "Corrected contents identity");
        t.Equal(upper.AsDirectoryPath(), entry.PackageDirectory.AsDirectoryPath(), "Original presentation unchanged");
        t.Same(entry, entry.WithPackageDirectory(upper), "Matching presentation keeps same entry");
        t.Equal(CaseSensitivity.CaseInsensitive, cache.CaseSensitivity(), "Cache preserves case policy");
    }

    private static void TestForEachAncestorDirectoryStoppingAtGlobalCache(TestContext t)
    {
        PackageJsonCache cache = PackageJsonCache.NewInfoCache(CaseSensitivity.CaseInsensitive);
        PackageJsonDirectory start = cache.PackageDirectory(TsPathApi.RootedDirectoryPathFromAbsolute("/Repo/Project/src"));
        RootedDirectoryPath globalCache = TsPathApi.RootedDirectoryPathFromAbsolute("/Repo");
        List<string> names = [];
        List<string> keys = [];
        PackageJsonInfo.ForEachAncestorDirectoryStoppingAtGlobalCache(
            globalCache,
            start,
            (PackageJsonDirectory directory) =>
            {
                names.Add(directory.ToString());
                keys.Add(directory.PathKey().AsString());
                return (0, false);
            });
        t.SequenceEqual(new[] { "/Repo/Project/src", "/Repo/Project", "/Repo" }, names.ToArray(), "Ancestor names");
        t.SequenceEqual(new[] { "/repo/project/src", "/repo/project", "/repo" }, keys.ToArray(), "Ancestor keys");

        string? stopped = PackageJsonInfo.ForEachAncestorDirectoryStoppingAtGlobalCache<string?>(
            globalCache,
            start,
            directory => (directory.ToString(), directory.ToString() == "/Repo/Project"));
        t.Equal("/Repo/Project", stopped, "Ancestor callback stop result");

        string? notReached = PackageJsonInfo.ForEachAncestorDirectoryStoppingAtGlobalCache<string?>(
            TsPathApi.RootedDirectoryPathFromAbsolute("/Other"),
            start,
            directory => (directory.ToString(), false));
        t.Equal<string?>(null, notReached, "Ancestor callback zero result when global cache unreachable");
    }

    private static void TestInfoCacheCloneIsolation(TestContext t)
    {
        PackageJsonInfoCacheEntry a = Entry("a", true);
        PackageJsonInfoCacheEntry missing = Entry("missing", false);
        PackageJsonInfoCacheEntry b = Entry("b", true);
        PackageJsonInfoCacheEntry c = Entry("c", true);

        PackageJsonCache gen1 = PackageJsonCache.NewInfoCache(CaseSensitivity.CaseSensitive);
        t.Same(a, gen1.Set(a.PackageDirectory, a), "gen1 set a");
        t.Same(missing, gen1.Set(missing.PackageDirectory, missing), "gen1 set missing");

        PackageJsonCache gen2 = gen1.Clone();
        t.Same(b, gen2.Set(b.PackageDirectory, b), "gen2 set b");
        PackageJsonCache gen3 = gen2.Clone();
        t.Same(c, gen1.Set(c.PackageDirectory, c), "gen1 set c");

        Dictionary<string, PackageJsonInfoCacheEntry?> gen1Keys = CacheKeys(gen1);
        Dictionary<string, PackageJsonInfoCacheEntry?> gen2Keys = CacheKeys(gen2);
        Dictionary<string, PackageJsonInfoCacheEntry?> gen3Keys = CacheKeys(gen3);
        t.Equal(3, gen1Keys.Count, "gen1 key count");
        t.Equal(3, gen2Keys.Count, "gen2 key count");
        t.Equal(3, gen3Keys.Count, "gen3 key count");
        t.Same(a, gen1Keys["/a"], "gen1 a");
        t.Same(missing, gen1Keys["/missing"], "gen1 missing");
        t.Same(c, gen1Keys["/c"], "gen1 c");
        t.Same(a, gen2Keys["/a"], "gen2 a");
        t.Same(missing, gen2Keys["/missing"], "gen2 missing");
        t.Same(b, gen2Keys["/b"], "gen2 b");
        t.Same(b, gen3Keys["/b"], "gen3 b");
        t.False(gen1Keys.ContainsKey("/b"), "gen1 isolated from gen2");
        t.False(gen2Keys.ContainsKey("/c"), "gen2 isolated from gen1");
        t.False(gen3Keys.ContainsKey("/c"), "gen3 isolated from gen1");

        t.Equal<PackageJsonInfoCacheEntry?>(null, gen2.Get(c.PackageDirectory), "gen2 missing c");
        t.Equal<PackageJsonInfoCacheEntry?>(null, gen1.Get(b.PackageDirectory), "gen1 missing b");

        PackageJsonInfoCacheEntry? negative = gen3.Get(missing.PackageDirectory);
        t.Same(missing, negative, "Negative entry cached");
        t.False(negative!.Exists(), "Negative entry Exists false");
        t.Equal<PackageJsonInfo?>(null, negative.GetContents(), "Negative entry contents null");
    }

    private static void TestInfoCacheFirstWriterWins(TestContext t)
    {
        PackageJsonInfoCacheEntry first = Entry("a", true);
        PackageJsonInfoCacheEntry second = Entry("a", false);

        PackageJsonCache cache = PackageJsonCache.NewInfoCache(CaseSensitivity.CaseSensitive);
        t.Same(first, cache.Set(first.PackageDirectory, first), "First overlay write wins");
        t.Same(first, cache.Set(second.PackageDirectory, second), "Overlay entry wins later write");

        PackageJsonCache clone = cache.Clone();
        t.Same(first, clone.Set(second.PackageDirectory, second), "Base entry wins later write");
        t.Same(first, clone.Get(second.PackageDirectory), "Cloned base lookup");
    }

    private static void TestInfoCacheRangeStopsEarly(TestContext t)
    {
        PackageJsonCache cache = PackageJsonCache.NewInfoCache(CaseSensitivity.CaseSensitive);
        foreach (string name in new[] { "a", "b" })
        {
            PackageJsonInfoCacheEntry entry = Entry(name, true);
            _ = cache.Set(entry.PackageDirectory, entry);
        }

        cache = cache.Clone();
        foreach (string name in new[] { "c", "d" })
        {
            PackageJsonInfoCacheEntry entry = Entry(name, true);
            _ = cache.Set(entry.PackageDirectory, entry);
        }

        for (int stopAfter = 1; stopAfter <= 4; stopAfter++)
        {
            int visited = 0;
            cache.Range((_, _) =>
            {
                visited++;
                return visited < stopAfter;
            });
            t.Equal(stopAfter, visited, "Range stopAfter " + stopAfter);
        }
    }

    private static void TestInfoCacheConcurrentUse(TestContext t)
    {
        const int writers = 8;
        const int keys = 200;

        PackageJsonCache baseCache = PackageJsonCache.NewInfoCache(CaseSensitivity.CaseSensitive);
        for (int i = 0; i < keys / 2; i++)
        {
            PackageJsonInfoCacheEntry entry = Entry("k" + i, true);
            _ = baseCache.Set(entry.PackageDirectory, entry);
        }

        PackageJsonCache cache = baseCache.Clone();
        PackageJsonInfoCacheEntry?[][] winners = new PackageJsonInfoCacheEntry?[writers][];
        ConcurrentQueue<PackageJsonCache> clones = new();
        Task[] tasks = new Task[writers];
        for (int w = 0; w < writers; w++)
        {
            int writer = w;
            tasks[w] = Task.Run(() =>
            {
                PackageJsonInfoCacheEntry?[] row = new PackageJsonInfoCacheEntry?[keys];
                winners[writer] = row;
                for (int i = 0; i < keys; i++)
                {
                    PackageJsonInfoCacheEntry entry = Entry("k" + i, writer % 2 == 0);
                    PackageJsonInfoCacheEntry? winner = cache.Set(entry.PackageDirectory, entry);
                    row[i] = winner;
                    if (!ReferenceEquals(cache.Get(entry.PackageDirectory), winner))
                    {
                        throw new InvalidOperationException($"Concurrent cache lookup mismatch for k{i}, writer {writer}.");
                    }

                    if (i % 50 == 0)
                    {
                        clones.Enqueue(cache.Clone());
                    }
                }
            });
        }

        Task.WaitAll(tasks);

        PackageJsonCache final = cache.Clone();
        for (int i = 0; i < keys; i++)
        {
            PackageJsonDirectory directory = Directory("k" + i);
            PackageJsonInfoCacheEntry? winner = final.Get(directory);
            t.True(winner is not null, "Concurrent winner exists k" + i);
            for (int w = 0; w < writers; w++)
            {
                t.Same(winners[w][i], winner, $"Concurrent winner k{i} writer {w}");
            }

            if (i < keys / 2)
            {
                t.Same(baseCache.Get(directory), winner, "Concurrent base winner k" + i);
            }
        }

        while (clones.TryDequeue(out PackageJsonCache? snapshot))
        {
            snapshot.Range((PathKey _, PackageJsonInfoCacheEntry? entry) =>
            {
                if (!ReferenceEquals(final.Get(entry!.PackageDirectory), entry))
                {
                    throw new InvalidOperationException("Concurrent clone contains a non-final winner.");
                }

                return true;
            });
        }
    }

    private static List<(Message Message, object?[] Args)> Traces(PackageJsonInfo package, out PackageJsonVersionPaths paths)
    {
        List<(Message Message, object?[] Args)> traces = [];
        paths = package.GetVersionPaths((message, args) => traces.Add((message, args)));
        return traces;
    }

    private static string[] StringArgs(object?[] args) => args.Select(static arg => (string)arg!).ToArray();

    private static void TestVersionPaths(TestContext t)
    {
        PackageJsonInfo absent = new();
        List<(Message Message, object?[] Args)> traces = Traces(absent, out PackageJsonVersionPaths paths);
        t.False(paths.Exists(), "VersionPaths absent Exists");
        t.Equal<OrderedMap<string, string[]>?>(null, paths.GetPaths(), "VersionPaths absent GetPaths");
        t.SequenceEqual(new[] { 6100 }, traces.Select(static trace => trace.Message.Code).ToArray(), "VersionPaths absent diagnostics");
        t.SequenceEqual(new[] { "typesVersions" }, StringArgs(traces[0].Args), "VersionPaths absent args");
        t.Equal("'package.json' does not have a 'typesVersions' field.", traces[0].Message.Format(traces[0].Args), "VersionPaths absent formatted diagnostic");

        PackageJsonInfo stringField = new() { Fields = Parse("{\"typesVersions\":\"bad\"}") };
        traces = Traces(stringField, out paths);
        t.False(paths.Exists(), "VersionPaths string Exists");
        t.SequenceEqual(new[] { 6105 }, traces.Select(static trace => trace.Message.Code).ToArray(), "VersionPaths string diagnostics");
        t.SequenceEqual(new[] { "typesVersions", "object", "string" }, StringArgs(traces[0].Args), "VersionPaths string args");

        PackageJsonInfo nullField = new() { Fields = Parse("{\"typesVersions\":null}") };
        traces = Traces(nullField, out paths);
        t.False(paths.Exists(), "VersionPaths null Exists");
        t.SequenceEqual(new[] { 6105 }, traces.Select(static trace => trace.Message.Code).ToArray(), "VersionPaths null diagnostics");
        t.SequenceEqual(new[] { "typesVersions", "object", "null" }, StringArgs(traces[0].Args), "VersionPaths null args");

        PackageJsonInfo ordered = new()
        {
            Fields = Parse("""
                {
                  "typesVersions": {
                    "not a range": { "*": ["bad"] },
                    ">=9.0.0": { "*": ["no"] },
                    ">=7.0.0": { "*": ["win/*"], "./sub": ["other/*"] },
                    "*": { "*": ["later/*"] },
                    "also bad": {}
                  }
                }
                """),
        };
        traces = Traces(ordered, out paths);
        t.True(paths.Exists(), "VersionPaths ordered Exists");
        t.Equal(">=7.0.0", paths.Version, "VersionPaths ordered selected range");
        t.SequenceEqual(new[] { 6206, 6209 }, traces.Select(static trace => trace.Message.Code).ToArray(), "VersionPaths ordered traces");
        t.SequenceEqual(new[] { "not a range" }, StringArgs(traces[1].Args), "VersionPaths invalid range args");
        OrderedMap<string, string[]>? orderedPaths = paths.GetPaths();
        t.True(orderedPaths is not null, "VersionPaths ordered paths allocated");
        t.SequenceEqual(new[] { "*", "./sub" }, orderedPaths!.Keys().ToArray(), "VersionPaths selected map order");
        t.SequenceEqual(new[] { "win/*" }, orderedPaths!.GetOrZero("*"), "VersionPaths selected root pattern");
        t.SequenceEqual(new[] { "other/*" }, orderedPaths.GetOrZero("./sub"), "VersionPaths selected subpath pattern");
        t.Same(orderedPaths, paths.GetPaths(), "VersionPaths local projection is cached");

        PackageJsonInfo starFirst = new()
        {
            Fields = Parse("{\"typesVersions\":{\"*\":{\"*\":[\"star/*\"]},\">=7.0.0\":{\"*\":[\"seven/*\"]}}}"),
        };
        traces = Traces(starFirst, out paths);
        t.Equal("*", paths.Version, "VersionPaths first matching range wins");
        t.SequenceEqual(new[] { 6206 }, traces.Select(static trace => trace.Message.Code).ToArray(), "VersionPaths first match trace");
        t.SequenceEqual(new[] { "star/*" }, paths.GetPaths()!.GetOrZero("*"), "VersionPaths first match paths");

        PackageJsonInfo wrongTarget = new()
        {
            Fields = Parse("{\"typesVersions\":{\"not a range\":12,\"*\":\"bad\"}}"),
        };
        traces = Traces(wrongTarget, out paths);
        t.False(paths.Exists(), "VersionPaths wrong matching target Exists");
        t.SequenceEqual(new[] { 6206, 6209, 6105 }, traces.Select(static trace => trace.Message.Code).ToArray(), "VersionPaths wrong target traces");
        t.SequenceEqual(new[] { "typesVersions['*']", "object", "string" }, StringArgs(traces[2].Args), "VersionPaths wrong target args");

        PackageJsonInfo noMatch = new()
        {
            Fields = Parse("{\"typesVersions\":{\"not a range\":[],\">=99.0.0\":{}}}"),
        };
        traces = Traces(noMatch, out paths);
        t.False(paths.Exists(), "VersionPaths no match Exists");
        t.SequenceEqual(new[] { 6206, 6209, 6207 }, traces.Select(static trace => trace.Message.Code).ToArray(), "VersionPaths no match traces");
        t.SequenceEqual(new[] { "7.1" }, StringArgs(traces[2].Args), "VersionPaths no match version args");

        PackageJsonInfo emptyObject = new() { Fields = Parse("{\"typesVersions\":{}}") };
        traces = Traces(emptyObject, out paths);
        t.False(paths.Exists(), "VersionPaths empty object Exists");
        t.SequenceEqual(new[] { 6206, 6207 }, traces.Select(static trace => trace.Message.Code).ToArray(), "VersionPaths empty object traces");

        PackageJsonInfo projection = new()
        {
            Fields = Parse("""
                {
                  "typesVersions": {
                    "*": {
                      "a": ["x", 2, null, true, "y"],
                      "b": "skip",
                      "c": []
                    }
                  }
                }
                """),
        };
        traces = Traces(projection, out paths);
        OrderedMap<string, string[]>? projected = paths.GetPaths();
        t.True(projected is not null, "VersionPaths projection exists");
        t.SequenceEqual(new[] { "a", "c" }, projected!.Keys().ToArray(), "VersionPaths projection keys and order");
        t.SequenceEqual(new[] { "x", string.Empty, string.Empty, string.Empty, "y" }, projected!.GetOrZero("a"), "VersionPaths projection invalid slots empty");
        t.Equal(0, projected.GetOrZero("c").Length, "VersionPaths projection empty array");
        t.SequenceEqual(new[] { 6206 }, traces.Select(static trace => trace.Message.Code).ToArray(), "VersionPaths projection trace");

        PackageJsonInfo cached = new()
        {
            Fields = Parse("{\"typesVersions\":{\"*\":{\"a\":[\"one\"]}}}"),
        };
        List<(Message Message, object?[] Args)> firstTrace = Traces(cached, out PackageJsonVersionPaths firstPaths);
        cached.Fields.TypesVersions = new PackageJsonValue { Type = PackageJsonValueType.String, Value = "changed" };
        List<(Message Message, object?[] Args)> secondTrace = Traces(cached, out PackageJsonVersionPaths secondPaths);
        t.Equal("*", secondPaths.Version, "VersionPaths once keeps selected range");
        t.SequenceEqual(new[] { "one" }, secondPaths.GetPaths()!.GetOrZero("a"), "VersionPaths once keeps paths");
        t.SequenceEqual(new[] { 6206 }, firstTrace.Select(static trace => trace.Message.Code).ToArray(), "VersionPaths first trace cached");
        t.SequenceEqual(new[] { 6206 }, secondTrace.Select(static trace => trace.Message.Code).ToArray(), "VersionPaths second trace replayed");

        PackageJsonInfo concurrent = new()
        {
            Fields = Parse("{\"typesVersions\":{\"*\":{\"*\":[\"types/*\"]}}}"),
        };
        string?[] versions = new string?[16];
        int[] traceCounts = new int[16];
        Parallel.For(0, 16, index =>
        {
            List<(Message Message, object?[] Args)> local = [];
            PackageJsonVersionPaths localPaths = concurrent.GetVersionPaths((message, args) => local.Add((message, args)));
            versions[index] = localPaths.Version;
            traceCounts[index] = local.Count;
        });
        t.True(versions.All(static version => version == "*"), "VersionPaths concurrent selection");
        t.True(traceCounts.All(static count => count == 1), "VersionPaths concurrent traces replayed once per caller");

        PackageJsonInfo duplicate = new()
        {
            Fields = Parse("{\"typesVersions\":{\"*\":{\"a\":[\"one\"]},\"*\":{\"b\":[\"two\"]}}}"),
        };
        traces = Traces(duplicate, out paths);
        t.Equal("*", paths.Version, "VersionPaths duplicate range last wins");
        t.SequenceEqual(new[] { "b" }, paths.GetPaths()!.Keys().ToArray(), "VersionPaths duplicate projection last value");
    }
}
