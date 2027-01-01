// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7), .reference/TypeScript/tsc/internal/core/bfs.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated from Go to C# for TypeScriptCS using standard .NET concurrent collections and tasks.

using System.Collections.Concurrent;

namespace TypeScriptCS.Core;

/// <summary>Contains the result of a breadth-first search.</summary>
public readonly struct BreadthFirstSearchResult<TNode>
{
    internal BreadthFirstSearchResult(bool stopped, TNode[]? path)
    {
        Stopped = stopped;
        Path = path;
    }

    /// <summary>Gets whether the search stopped on a definitive result.</summary>
    public bool Stopped { get; }

    /// <summary>Gets the path from the selected node back to the start, or null when no node was selected.</summary>
    public TNode[]? Path { get; }
}

/// <summary>Represents the jobs at one breadth-first search level and supports preprocessing.</summary>
public sealed class BreadthFirstSearchLevel<TKey, TNode>
    where TKey : notnull
{
    private readonly OrderedDictionary<TKey, BreadthFirstSearchJob<TNode>> _jobs;

    internal BreadthFirstSearchLevel(OrderedDictionary<TKey, BreadthFirstSearchJob<TNode>> jobs)
    {
        _jobs = jobs;
    }

    /// <summary>Returns true when the level contains the supplied key.</summary>
    public bool Has(TKey key) => _jobs.ContainsKey(key);

    /// <summary>Deletes the job with the supplied key from this level.</summary>
    public void Delete(TKey key)
    {
        _jobs.Remove(key);
    }

    /// <summary>Visits current jobs in insertion order until callback returns false.</summary>
    public void Range(Func<TKey, TNode, bool> f)
    {
        foreach (KeyValuePair<TKey, BreadthFirstSearchJob<TNode>> entry in _jobs)
        {
            if (!f(entry.Key, entry.Value.Node))
            {
                return;
            }
        }
    }
}

/// <summary>Configures breadth-first search visited state and level preprocessing.</summary>
public struct BreadthFirstSearchOptions<TKey, TNode>
    where TKey : notnull
{
    /// <summary>Gets or sets a shared visited set; entries store zero bytes and absence indicates unvisited.</summary>
    public ConcurrentDictionary<TKey, byte>? Visited { get; set; }

    /// <summary>Gets or sets a callback invoked before each level is processed.</summary>
    public Action<BreadthFirstSearchLevel<TKey, TNode>>? PreprocessLevel { get; set; }
}

internal sealed class BreadthFirstSearchJob<TNode>
{
    internal BreadthFirstSearchJob(TNode node, BreadthFirstSearchJob<TNode>? parent)
    {
        Node = node;
        Parent = parent;
    }

    internal TNode Node { get; }

    internal BreadthFirstSearchJob<TNode>? Parent { get; }
}

/// <summary>Provides parallel breadth-first search over graph nodes.</summary>
public static class BreadthFirstSearch
{
    /// <summary>Searches from start and returns the path to the first satisfying node.</summary>
    public static BreadthFirstSearchResult<TNode> BreadthFirstSearchParallel<TNode>(
        TNode start,
        Func<TNode, TNode[]?> neighbors,
        Func<TNode, (bool IsResult, bool Stop)> visit)
        where TNode : notnull
    {
        return BreadthFirstSearchParallelEx(
            start,
            neighbors,
            visit,
            new BreadthFirstSearchOptions<TNode, TNode>(),
            Slice.Identity);
    }

    /// <summary>Searches with a shared visited set and level preprocessing while preserving level order.</summary>
    public static BreadthFirstSearchResult<TNode> BreadthFirstSearchParallelEx<TKey, TNode>(
        TNode start,
        Func<TNode, TNode[]?> neighbors,
        Func<TNode, (bool IsResult, bool Stop)> visit,
        BreadthFirstSearchOptions<TKey, TNode> options,
        Func<TNode, TKey> getKey)
        where TKey : notnull
    {
        ConcurrentDictionary<TKey, byte> visited = options.Visited ?? new ConcurrentDictionary<TKey, byte>();
        BreadthFirstSearchJob<TNode>? fallback = null;

        (bool Stop, BreadthFirstSearchJob<TNode>? Job, OrderedDictionary<TKey, BreadthFirstSearchJob<TNode>>? Next) ProcessLevel(
            int levelIndex,
            OrderedDictionary<TKey, BreadthFirstSearchJob<TNode>> jobs)
        {
            long[] lowestFallback = [long.MaxValue];
            long[] lowestGoal = [long.MaxValue];
            long[] nextJobCount = [0];

            options.PreprocessLevel?.Invoke(new BreadthFirstSearchLevel<TKey, TNode>(jobs));

            int jobCount = jobs.Count;
            BreadthFirstSearchJob<TNode>[] currentJobs = new BreadthFirstSearchJob<TNode>[jobCount];
            for (int i = 0; i < jobCount; i++)
            {
                currentJobs[i] = jobs.GetAt(i).Value;
            }

            BreadthFirstSearchJob<TNode>[]?[] next = new BreadthFirstSearchJob<TNode>[]?[jobCount];
            Task[] tasks = new Task[jobCount];
            for (int i = 0; i < jobCount; i++)
            {
                int jobIndex = i;
                BreadthFirstSearchJob<TNode> job = currentJobs[i];
                tasks[i] = Task.Run(() =>
                {
                    if (jobIndex >= Volatile.Read(ref lowestGoal[0]))
                    {
                        return;
                    }

                    if (!visited.TryAdd(getKey(job.Node), 0))
                    {
                        return;
                    }

                    (bool isResult, bool stop) = visit(job.Node);
                    if (isResult)
                    {
                        if (stop)
                        {
                            UpdateMin(lowestGoal, jobIndex);
                            return;
                        }
                        if (fallback is null)
                        {
                            UpdateMin(lowestFallback, jobIndex);
                        }
                    }

                    if (jobIndex >= Volatile.Read(ref lowestGoal[0]))
                    {
                        return;
                    }

                    TNode[]? neighborNodes = neighbors(job.Node);
                    if (neighborNodes is not null && neighborNodes.Length > 0)
                    {
                        Interlocked.Add(ref nextJobCount[0], neighborNodes.Length);
                        next[jobIndex] = Slice.Map(
                            neighborNodes,
                            child => new BreadthFirstSearchJob<TNode>(child, job));
                    }
                });
            }

            Task.WaitAll(tasks);
            long lowestGoalIndex = Volatile.Read(ref lowestGoal[0]);
            if (lowestGoalIndex != long.MaxValue)
            {
                BreadthFirstSearchJob<TNode> job = jobs.GetAt((int)lowestGoalIndex).Value;
                return (true, job, null);
            }

            if (fallback is null)
            {
                long lowestFallbackIndex = Volatile.Read(ref lowestFallback[0]);
                if (lowestFallbackIndex != long.MaxValue)
                {
                    fallback = jobs.GetAt((int)lowestFallbackIndex).Value;
                }
            }

            OrderedDictionary<TKey, BreadthFirstSearchJob<TNode>> nextJobs =
                new((int)Volatile.Read(ref nextJobCount[0]));
            foreach (BreadthFirstSearchJob<TNode>[]? jobsFromParent in next)
            {
                if (jobsFromParent is null)
                {
                    continue;
                }
                foreach (BreadthFirstSearchJob<TNode> nextJob in jobsFromParent)
                {
                    if (!nextJobs.ContainsKey(getKey(nextJob.Node)))
                    {
                        nextJobs.Add(getKey(nextJob.Node), nextJob);
                    }
                }
            }

            return (false, null, nextJobs);
        }

        int levelIndex = 0;
        OrderedDictionary<TKey, BreadthFirstSearchJob<TNode>> level = new(1)
        {
            [getKey(start)] = new BreadthFirstSearchJob<TNode>(start, null),
        };
        while (level.Count > 0)
        {
            (bool stop, BreadthFirstSearchJob<TNode>? job, OrderedDictionary<TKey, BreadthFirstSearchJob<TNode>>? next) =
                ProcessLevel(levelIndex, level);
            if (stop)
            {
                return new BreadthFirstSearchResult<TNode>(true, CreatePath(job));
            }
            if (job is not null && fallback is null)
            {
                fallback = job;
            }
            level = next!;
            levelIndex++;
        }

        return new BreadthFirstSearchResult<TNode>(false, CreatePath(fallback));
    }

    private static void UpdateMin(long[] a, long candidate)
    {
        while (true)
        {
            long current = Volatile.Read(ref a[0]);
            if (current < candidate)
            {
                return;
            }
            if (Interlocked.CompareExchange(ref a[0], candidate, current) == current)
            {
                return;
            }
        }
    }

    private static TNode[]? CreatePath<TNode>(BreadthFirstSearchJob<TNode>? job)
    {
        if (job is null)
        {
            return null;
        }

        List<TNode> path = [];
        while (job is not null)
        {
            path.Add(job.Node);
            job = job.Parent;
        }
        return path.ToArray();
    }
}
