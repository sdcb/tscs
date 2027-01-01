using System.Collections.Concurrent;
using TypeScriptCS.Core;

namespace TypeScriptCS.Verify.Core;

internal static class BreadthFirstSearchChecks
{
    private sealed class Node(int id)
    {
        internal int Id { get; } = id;
    }

    internal static int Run()
    {
        int checks = 0;

        void Equal<T>(T expected, T actual, string name)
        {
            checks++;
            if (!EqualityComparer<T>.Default.Equals(expected, actual))
            {
                throw new InvalidOperationException($"{name}: expected {expected}, got {actual}");
            }
        }

        void True(bool condition, string name)
        {
            checks++;
            if (!condition)
            {
                throw new InvalidOperationException($"{name}: condition was false");
            }
        }

        static string[] ChildrenOf(Dictionary<string, string[]> graph, string node)
        {
            return graph.TryGetValue(node, out string[]? children) ? children : [];
        }

        // Basic DAG result, path order, and deduplication of shared children by parent position.
        Dictionary<string, string[]> graph = new()
        {
            ["A"] = ["B", "C"],
            ["B"] = ["D"],
            ["C"] = ["D"],
            ["D"] = [],
        };
        BreadthFirstSearchResult<string> basic = BreadthFirstSearch.BreadthFirstSearchParallel(
            "A",
            node => ChildrenOf(graph, node),
            node => (node == "D", true));
        True(basic.Stopped, "BFS basic stopped");
        Equal("D,B,A", string.Join(',', basic.Path!), "BFS basic path order");

        ConcurrentDictionary<string, byte> allVisited = new();
        BreadthFirstSearchResult<string> exhausted = BreadthFirstSearch.BreadthFirstSearchParallelEx(
            "A",
            node => ChildrenOf(graph, node),
            _ => (false, false),
            new BreadthFirstSearchOptions<string, string> { Visited = allVisited },
            Slice.Identity);
        True(!exhausted.Stopped, "BFS exhausted not stopped");
        True(exhausted.Path is null, "BFS exhausted path null");
        Equal("A,B,C,D", string.Join(',', allVisited.Keys.Order()), "BFS visits every node once");

        // Early termination stops before exploring descendants of the goal level.
        Dictionary<string, string[]> earlyGraph = new()
        {
            ["Root"] = ["L1A", "L1B"],
            ["L1A"] = ["L2A", "L2B"],
            ["L1B"] = ["L2C"],
            ["L2A"] = ["L3A"],
            ["L2B"] = [],
            ["L2C"] = [],
            ["L3A"] = [],
        };
        ConcurrentDictionary<string, byte> earlyVisited = new();
        BreadthFirstSearchResult<string> early = BreadthFirstSearch.BreadthFirstSearchParallelEx(
            "Root",
            node => ChildrenOf(earlyGraph, node),
            node => (node == "L2B", true),
            new BreadthFirstSearchOptions<string, string> { Visited = earlyVisited },
            Slice.Identity);
        True(early.Stopped, "BFS early stopped");
        Equal("L2B,L1A,Root", string.Join(',', early.Path!), "BFS early path");
        True(earlyVisited.ContainsKey("Root") && earlyVisited.ContainsKey("L1A") && earlyVisited.ContainsKey("L1B"), "BFS early visited upper levels");
        True(earlyVisited.ContainsKey("L2A") && earlyVisited.ContainsKey("L2B"), "BFS early visited goal level");
        True(!earlyVisited.ContainsKey("L3A"), "BFS early never visits deeper level");

        // Non-stopping result becomes the retained fallback.
        ConcurrentDictionary<string, byte> fallbackVisited = new();
        BreadthFirstSearchResult<string> fallback = BreadthFirstSearch.BreadthFirstSearchParallelEx(
            "A",
            node => ChildrenOf(graph, node),
            node => (node == "A", false),
            new BreadthFirstSearchOptions<string, string> { Visited = fallbackVisited },
            Slice.Identity);
        True(!fallback.Stopped, "BFS fallback not stopped");
        Equal("A", string.Join(',', fallback.Path!), "BFS fallback path");
        True(fallbackVisited.ContainsKey("B") && fallbackVisited.ContainsKey("C") && fallbackVisited.ContainsKey("D"), "BFS fallback explores whole graph");

        // A stopping result wins over an earlier fallback.
        BreadthFirstSearchResult<string> preferred = BreadthFirstSearch.BreadthFirstSearchParallel(
            "A",
            node => ChildrenOf(graph, node),
            node => node == "A" ? (true, false) : node == "D" ? (true, true) : (false, false));
        True(preferred.Stopped, "BFS stop preferred over fallback");
        Equal("D,B,A", string.Join(',', preferred.Path!), "BFS stop preferred path");

        // Preseeded visited skips the start node entirely.
        ConcurrentDictionary<string, byte> seeded = new();
        seeded.TryAdd("A", 0);
        bool seededVisitCalled = false;
        BreadthFirstSearchResult<string> seededResult = BreadthFirstSearch.BreadthFirstSearchParallelEx(
            "A",
            node => ChildrenOf(graph, node),
            _ =>
            {
                seededVisitCalled = true;
                return (true, true);
            },
            new BreadthFirstSearchOptions<string, string> { Visited = seeded },
            Slice.Identity);
        True(!seededVisitCalled, "BFS preseeded visited skips visit");
        True(!seededResult.Stopped && seededResult.Path is null, "BFS preseeded empty result");

        // PreprocessLevel can inspect and delete trailing jobs while preserving earlier ordering.
        List<string> remainingAfterPrune = [];
        Dictionary<string, string[]> pruneGraph = new()
        {
            ["root"] = ["earlier", "cached", "later", "last"],
        };
        BreadthFirstSearch.BreadthFirstSearchParallelEx(
            "root",
            node => ChildrenOf(pruneGraph, node),
            _ => (false, false),
            new BreadthFirstSearchOptions<string, string>
            {
                PreprocessLevel = level =>
                {
                    if (level.Has("root"))
                    {
                        return;
                    }
                    bool foundMatch = false;
                    List<string> trailing = [];
                    level.Range((key, _) =>
                    {
                        if (foundMatch)
                        {
                            trailing.Add(key);
                        }
                        else
                        {
                            foundMatch = key == "cached";
                        }
                        return true;
                    });
                    for (int i = trailing.Count - 1; i >= 0; i--)
                    {
                        level.Delete(trailing[i]);
                    }
                    level.Range((key, _) =>
                    {
                        remainingAfterPrune.Add(key);
                        return true;
                    });
                },
            },
            Slice.Identity);
        Equal("earlier,cached", string.Join(',', remainingAfterPrune), "BFS preprocess prunes trailing jobs");

        // Removing redundant job keys keeps only unmatched find and create entries in insertion order.
        Dictionary<string, string[]> redundantGraph = new()
        {
            ["root"] = ["first:find", "second:find", "findOnly:find", "first:create", "second:create"],
        };
        List<string> remainingKeys = [];
        BreadthFirstSearch.BreadthFirstSearchParallelEx(
            "root",
            node => ChildrenOf(redundantGraph, node),
            _ => (false, false),
            new BreadthFirstSearchOptions<string, string>
            {
                PreprocessLevel = level =>
                {
                    if (level.Has("root"))
                    {
                        return;
                    }
                    List<string> redundant = [];
                    level.Range((key, _) =>
                    {
                        if (key.EndsWith(":find", StringComparison.Ordinal))
                        {
                            string createKey = key[..^":find".Length] + ":create";
                            if (level.Has(createKey))
                            {
                                redundant.Add(key);
                            }
                        }
                        return true;
                    });
                    foreach (string key in redundant)
                    {
                        level.Delete(key);
                    }
                    level.Range((key, _) =>
                    {
                        remainingKeys.Add(key);
                        return true;
                    });
                },
            },
            Slice.Identity);
        Equal("findOnly:find,first:create,second:create", string.Join(',', remainingKeys), "BFS removes redundant find jobs");

        // Preprocessing deletion changes level indices and job count.
        Dictionary<string, string[]> deleteGraph = new()
        {
            ["root"] = ["drop", "keep"],
            ["keep"] = [],
            ["drop"] = [],
        };
        BreadthFirstSearchResult<string> deleteResult = BreadthFirstSearch.BreadthFirstSearchParallelEx(
            "root",
            node => ChildrenOf(deleteGraph, node),
            node => (node == "keep", true),
            new BreadthFirstSearchOptions<string, string>
            {
                PreprocessLevel = level =>
                {
                    if (!level.Has("root"))
                    {
                        level.Delete("drop");
                    }
                },
            },
            Slice.Identity);
        True(deleteResult.Stopped, "BFS preprocess delete stopped");
        Equal("keep,root", string.Join(',', deleteResult.Path!), "BFS preprocess delete path");

        // Custom key type, duplicate children, and cycles.
        Dictionary<string, string[]> keyedGraph = new()
        {
            ["1"] = ["2", "2", "3"],
            ["2"] = ["1"],
            ["3"] = [],
        };
        ConcurrentDictionary<int, byte> keyedVisited = new();
        BreadthFirstSearchResult<string> keyedResult = BreadthFirstSearch.BreadthFirstSearchParallelEx(
            "1",
            node => ChildrenOf(keyedGraph, node),
            node => (node == "3", true),
            new BreadthFirstSearchOptions<int, string> { Visited = keyedVisited },
            static node => int.Parse(node, System.Globalization.CultureInfo.InvariantCulture));
        True(keyedResult.Stopped, "BFS custom key stopped");
        Equal("3,1", string.Join(',', keyedResult.Path!), "BFS custom key path");
        Equal("1,2,3", string.Join(',', keyedVisited.Keys.Order()), "BFS custom key visited set");

        // Lowest job index wins even when a later parallel job finishes first.
        Dictionary<string, string[]> raceGraph = new()
        {
            ["root"] = ["slow", "fast"],
        };
        BreadthFirstSearchResult<string> raceResult = BreadthFirstSearch.BreadthFirstSearchParallel(
            "root",
            node => ChildrenOf(raceGraph, node),
            node =>
            {
                if (node == "slow")
                {
                    Thread.Sleep(40);
                    return (true, true);
                }
                return (node == "fast", true);
            });
        True(raceResult.Stopped, "BFS parallel race stopped");
        Equal("slow,root", string.Join(',', raceResult.Path!), "BFS parallel chooses lowest result index");

        // Null neighbors terminate normally; node references are preserved in the path.
        BreadthFirstSearchResult<Node> referenceResult = BreadthFirstSearch.BreadthFirstSearchParallel(
            new Node(1),
            _ => null,
            _ => (false, false));
        True(!referenceResult.Stopped && referenceResult.Path is null, "BFS null neighbors");
        Node rootNode = new(1);
        Node childNode = new(2);
        Dictionary<Node, Node[]> referenceGraph = new()
        {
            [rootNode] = [childNode],
        };
        BreadthFirstSearchResult<Node> foundReference = BreadthFirstSearch.BreadthFirstSearchParallel(
            rootNode,
            node => referenceGraph.TryGetValue(node, out Node[]? children) ? children : null,
            node => (ReferenceEquals(node, childNode), true));
        Node[] referencePath = foundReference.Path!;
        True(foundReference.Stopped && referencePath.Length == 2, "BFS object path length");
        True(ReferenceEquals(childNode, referencePath[0]) && ReferenceEquals(rootNode, referencePath[1]), "BFS preserves node references");

        return checks;
    }
}
