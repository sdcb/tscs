// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream paths: .reference/TypeScript/tsc/internal/ast/ast.go and
// .reference/TypeScript/tsc/internal/ast/ast_generated.go.
// Apache-2.0 modifications: verifies lazy CompositeBase Facts allocation,
// object identity, atomic operations, clone/update isolation, and corpus allocations.

using System.Globalization;
using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.Parser;

namespace AtomicPerfVerifier;

internal static class Program
{
    private const string Usage =
        "Usage: AtomicPerfVerifier [--upstream <tsc/internal>] [--oracle <go test source>] "
        + "[--vue-root <dir> --hono-root <dir>] [--benchmark --warmup <n> --batches <n> --iterations <n>]";

    public static int Main(string[] args)
    {
        try
        {
            Options options = Options.Parse(args);
            if (options.Help)
            {
                Console.WriteLine(Usage);
                return 0;
            }

            string? vueRoot = options.VueRoot ?? Environment.GetEnvironmentVariable("TSCS_PARSE_CORPUS_VUE_ROOT");
            string? honoRoot = options.HonoRoot ?? Environment.GetEnvironmentVariable("TSCS_PARSE_CORPUS_HONO_ROOT");
            vueRoot = string.IsNullOrWhiteSpace(vueRoot) ? null : vueRoot;
            honoRoot = string.IsNullOrWhiteSpace(honoRoot) ? null : honoRoot;
            if (options.Benchmark)
            {
                if (vueRoot is null || honoRoot is null)
                {
                    throw new ArgumentException("Both --vue-root and --hono-root are required for corpus benchmarking.");
                }

                CorpusBenchmark.PreparedInput[] inputs = CorpusBenchmark.Load(vueRoot, honoRoot, options.ManifestDirectory);
                CorpusBenchmark.RunBenchmark(inputs, options.Warmup, options.Batches, options.Iterations);
                return 0;
            }

            int directChecks = VerifyContract();
            int oracleRecords = 0;
            if (!options.SkipOracle)
            {
                string upstream = options.Upstream ?? Path.Combine(
                    Directory.GetCurrentDirectory(), ".reference", "TypeScript", "tsc", "internal");
                string oracle = options.Oracle ?? Path.Combine(
                    Directory.GetCurrentDirectory(), "eng", "verify", "atomicperf", "oracle", "atomicperf_oracle_test.go");
                oracleRecords = GoOracle.Verify(upstream, oracle);
            }

            int corpusComposites = -1;
            if (vueRoot is not null || honoRoot is not null)
            {
                if (vueRoot is null || honoRoot is null)
                {
                    throw new ArgumentException("Both corpus roots are required when either root is provided.");
                }

                CorpusBenchmark.PreparedInput[] inputs = CorpusBenchmark.Load(vueRoot, honoRoot, options.ManifestDirectory);
                corpusComposites = CorpusBenchmark.ValidateLazyFacts(inputs);
            }

            string oracleSummary = options.SkipOracle
                ? "oracle skipped"
                : string.Create(CultureInfo.InvariantCulture, $"{oracleRecords} Go oracle records");
            string corpusSummary = corpusComposites < 0
                ? "corpus not run"
                : string.Create(CultureInfo.InvariantCulture, $"{corpusComposites} corpus composites");
            Console.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"PASS atomicperf: {directChecks} direct checks, {oracleSummary}, {corpusSummary}"));
            return 0;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine("AtomicPerfVerifier: " + exception.Message);
            return 2;
        }
    }

    private static int VerifyContract()
    {
        int checks = 0;

        void Check(bool condition, string name)
        {
            checks++;
            if (!condition)
            {
                throw new InvalidOperationException(name + ": condition was false.");
            }
        }

        void SameReference(object? expected, object? actual, string name)
        {
            checks++;
            if (!ReferenceEquals(expected, actual))
            {
                throw new InvalidOperationException(name + ": reference identity differs.");
            }
        }

        var standalone = new AtomicUInt32();
        Check(standalone.Load() == 0, "standalone initial zero");
        standalone.Store(0xfffffff0u);
        Check(standalone.Load() == 0xfffffff0u, "standalone store/load");
        Check(standalone.Add(0x20u) == 0x10u, "standalone uint32 wrap add return");
        Check(standalone.Load() == 0x10u, "standalone uint32 wrap add stored");
        Check(standalone.Swap(0x12345678u) == 0x10u, "standalone swap returns old value");
        Check(standalone.Load() == 0x12345678u, "standalone swap stores new value");
        Check(!standalone.CompareAndSwap(0u, 1u), "standalone failed CAS");
        Check(standalone.Load() == 0x12345678u, "standalone failed CAS preserves value");
        Check(standalone.CompareAndSwap(0x12345678u, 0x89abcdefu), "standalone successful CAS");
        Check(standalone.Load() == 0x89abcdefu, "standalone successful CAS stores value");

        var factory = new NodeFactory();
        Node a = factory.NewIdentifier("a");
        Node b = factory.NewIdentifier("b");
        Node c = factory.NewIdentifier("c");

        Node warmup = factory.NewQualifiedName(a, b);
        _ = ((ICompositeBase)warmup).Facts;
        ((ICompositeBase)warmup).Facts.Add(1u);
        var lazyNode = (QualifiedName)factory.NewQualifiedName(a, b);
        long beforeFirst = GC.GetAllocatedBytesForCurrentThread();
        AtomicUInt32 firstAccess = lazyNode.Facts;
        long afterFirst = GC.GetAllocatedBytesForCurrentThread();
        AtomicUInt32 secondAccess = lazyNode.Facts;
        long afterSecond = GC.GetAllocatedBytesForCurrentThread();
        Check(afterFirst > beforeFirst, "first Facts access allocates the deferred cell");
        Check(afterSecond == afterFirst, "repeated Facts access performs no allocation");
        SameReference(firstAccess, secondAccess, "Facts identity is stable after publication");
        Check(firstAccess.Load() == 0, "deferred Facts starts at zero");

        var independent = (QualifiedName)factory.NewQualifiedName(a, b);
        AtomicUInt32 independentFacts = independent.Facts;
        Check(!ReferenceEquals(firstAccess, independentFacts), "distinct nodes own distinct Facts cells");
        independentFacts.Store(77u);
        Check(firstAccess.Load() == 0, "mutating one node Facts does not affect another node");

        const string parsedSource =
            "export interface Box<T> { readonly value: T; }\n"
            + "const item: Box<number> = { value: 1 };\n"
            + "function sum(left: number, right = 2) { return left + right; }\n"
            + "const total = sum(item.value, 3);\n";
        SourceFile parsed = Parser.ParseSourceFile(default, parsedSource, ScriptKind.TS);
        var seen = new HashSet<AtomicUInt32>(ReferenceEqualityComparer.Instance);
        int parsedCompositeCount = 0;
        var stack = new System.Collections.Generic.Stack<Node>();
        stack.Push(parsed);
        Visitor visit = child =>
        {
            stack.Push(child);
            return false;
        };
        while (stack.Count > 0)
        {
            Node current = stack.Pop();
            if (current is ICompositeBase composite)
            {
                AtomicUInt32 facts = composite.Facts;
                SameReference(facts, composite.Facts, "parsed composite Facts identity");
                Check(facts.Load() == 0, "parsed composite Facts initial zero");
                Check(seen.Add(facts), "parsed composite Facts instances are unique");
                parsedCompositeCount++;
            }

            current.ForEachChild(visit);
        }

        Check(
            parsedCompositeCount >= 10,
            "parsed fixture contains composite nodes, found " + parsedCompositeCount.ToString(CultureInfo.InvariantCulture));
        Check(!(factory.NewIdentifier("leaf") is ICompositeBase), "leaf nodes have no composite Facts cell");

        var original = (QualifiedName)factory.NewQualifiedName(a, b);
        original.Flags = NodeFlags.Let;
        original.Loc = new TextRange(3, 8);
        AtomicUInt32 originalFacts = original.Facts;
        originalFacts.Store(0x11223344u);
        var unchanged = (QualifiedName)factory.UpdateQualifiedName(original, a, b);
        SameReference(original, unchanged, "unchanged update preserves node identity");
        SameReference(originalFacts, unchanged.Facts, "unchanged update preserves Facts identity");
        Check(unchanged.Facts.Load() == 0x11223344u, "unchanged update preserves Facts value");
        var changed = (QualifiedName)factory.UpdateQualifiedName(original, c, b);
        Check(!ReferenceEquals(changed, original), "changed update creates a new node");
        Check(changed.Flags == original.Flags && changed.Loc == original.Loc, "changed update copies Flags and Loc");
        Check(!ReferenceEquals(changed.Facts, originalFacts), "changed update creates independent Facts");
        Check(changed.Facts.Load() == 0, "changed update starts Facts at zero");
        changed.Facts.Store(0x55667788u);
        Check(originalFacts.Load() == 0x11223344u, "changed update Facts mutation is isolated");

        bool cloneHookCalled = false;
        AtomicUInt32? cloneHookFacts = null;
        var hookedFactory = new NodeFactory(new NodeFactoryHooks
        {
            OnClone = (updated, prior) =>
            {
                cloneHookCalled = true;
                cloneHookFacts = ((ICompositeBase)updated).Facts;
                if (!ReferenceEquals(prior, original))
                {
                    throw new InvalidOperationException("clone hook original identity differs");
                }
            },
        });
        var clone = (QualifiedName)original.Clone(hookedFactory)!;
        Check(cloneHookCalled, "clone hook runs");
        Check(!ReferenceEquals(clone, original), "clone creates a new node");
        SameReference(original.Left, clone.Left, "clone preserves child identity");
        SameReference(original.Right, clone.Right, "clone preserves right child identity");
        Check(clone.Flags == original.Flags && clone.Loc == original.Loc, "clone copies Flags and Loc");
        Check(!ReferenceEquals(clone.Facts, originalFacts), "clone starts with independent Facts");
        SameReference(clone.Facts, cloneHookFacts, "clone hook observes the published cloned cell");
        Check(clone.Facts.Load() == 0, "clone Facts starts at zero");
        clone.Facts.Store(0xaabbccddu);
        Check(originalFacts.Load() == 0x11223344u, "clone Facts mutation is isolated");

        var statements = factory.NewNodeList(new Node[] { factory.NewExpressionStatement(a) });
        var block = (Block)factory.NewBlock(statements, multiLine: true);
        AtomicUInt32 blockFacts = block.Facts;
        blockFacts.Store(9u);
        var sameBlock = (Block)factory.UpdateBlock(block, statements, multiLine: true);
        SameReference(block, sameBlock, "unchanged Block update identity");
        SameReference(blockFacts, sameBlock.Facts, "unchanged Block update Facts identity");
        var nextStatements = factory.NewNodeList(new Node[] { factory.NewExpressionStatement(b) });
        var changedBlock = (Block)factory.UpdateBlock(block, nextStatements, multiLine: false);
        Check(!ReferenceEquals(changedBlock, block), "changed Block update creates new node");
        Check(changedBlock.Facts.Load() == 0 && !ReferenceEquals(changedBlock.Facts, blockFacts), "changed Block Facts reset");
        var clonedBlock = (Block)block.Clone(factory)!;
        SameReference(statements, clonedBlock.Statements, "Block clone shares statement list");
        Check(clonedBlock.MultiLine && !ReferenceEquals(clonedBlock.Facts, blockFacts) && clonedBlock.Facts.Load() == 0, "Block clone Facts isolation");
        Check(blockFacts.Load() == 9u, "Block original Facts preserved after clone");

        Node endOfFile = factory.NewToken(Kind.EndOfFile);
        var sourceStatements = factory.NewNodeList(new Node[] { factory.NewExpressionStatement(a) });
        SourceFile source = factory.NewSourceFile(default, "a;", sourceStatements, endOfFile).AsSourceFile();
        source.Flags = NodeFlags.JavaScriptFile;
        source.Loc = new TextRange(0, 2);
        AtomicUInt32 sourceFacts = source.Facts;
        sourceFacts.Store(0xcafebabeu);
        SourceFile sameSource = factory.UpdateSourceFile(source, sourceStatements, endOfFile).AsSourceFile();
        SameReference(source, sameSource, "unchanged SourceFile update identity");
        SameReference(sourceFacts, sameSource.Facts, "unchanged SourceFile update Facts identity");
        var replacementStatements = factory.NewNodeList(new Node[] { factory.NewExpressionStatement(b) });
        SourceFile changedSource = factory.UpdateSourceFile(source, replacementStatements, endOfFile).AsSourceFile();
        Check(!ReferenceEquals(changedSource, source), "changed SourceFile update creates new node");
        Check(changedSource.Facts.Load() == 0 && !ReferenceEquals(changedSource.Facts, sourceFacts), "changed SourceFile Facts reset");
        Check(sourceFacts.Load() == 0xcafebabeu, "changed SourceFile update preserves original Facts");
        SourceFile clonedSource = source.Clone(factory)!.AsSourceFile();
        Check(!ReferenceEquals(clonedSource, source), "SourceFile clone creates new node");
        SameReference(sourceStatements, clonedSource.Statements, "SourceFile clone shares statements");
        SameReference(endOfFile, clonedSource.EndOfFileToken, "SourceFile clone shares EOF token");
        Check(clonedSource.Text == source.Text && clonedSource.Flags == source.Flags && clonedSource.Loc == source.Loc, "SourceFile clone copies core fields");
        Check(!ReferenceEquals(clonedSource.Facts, sourceFacts) && clonedSource.Facts.Load() == 0, "SourceFile clone Facts isolation");
        clonedSource.Facts.Store(0x01020304u);
        Check(sourceFacts.Load() == 0xcafebabeu, "SourceFile clone mutation is isolated");

        const int publicationThreads = 8;
        const int publicationRounds = 128;
        for (int round = 0; round < publicationRounds; round++)
        {
            var candidate = (QualifiedName)factory.NewQualifiedName(a, b);
            using var barrier = new Barrier(publicationThreads);
            var observed = new AtomicUInt32[publicationThreads];
            var failures = new string?[publicationThreads];
            var tasks = new Task[publicationThreads];
            for (int index = 0; index < publicationThreads; index++)
            {
                int slot = index;
                tasks[slot] = Task.Run(() =>
                {
                    try
                    {
                        barrier.SignalAndWait();
                        observed[slot] = candidate.Facts;
                    }
                    catch (Exception exception)
                    {
                        failures[slot] = exception.Message;
                    }
                });
            }

            Task.WaitAll(tasks);
            foreach (string? failure in failures)
            {
                Check(failure is null, "concurrent first access completed without exception");
            }

            AtomicUInt32 winner = observed[0];
            for (int index = 1; index < observed.Length; index++)
            {
                SameReference(winner, observed[index], "concurrent first access publishes one Facts instance");
            }

            Check(winner.Load() == 0, "concurrently published Facts starts at zero");
            uint value = unchecked((uint)(round + 1));
            winner.Store(value);
            for (int index = 0; index < observed.Length; index++)
            {
                Check(observed[index].Load() == value, "concurrent readers observe published atomic value");
            }
        }

        const int addThreads = 8;
        const int addsPerThread = 10_000;
        var counter = new AtomicUInt32();
        var addResults = new uint[addThreads][];
        var addTasks = new Task[addThreads];
        for (int index = 0; index < addThreads; index++)
        {
            int slot = index;
            addTasks[slot] = Task.Run(() =>
            {
                var values = new uint[addsPerThread];
                for (int operation = 0; operation < addsPerThread; operation++)
                {
                    values[operation] = counter.Add(1u);
                }

                addResults[slot] = values;
            });
        }

        Task.WaitAll(addTasks);
        Check(counter.Load() == addThreads * addsPerThread, "concurrent Add loses no updates");
        var mergedAddResults = new uint[addThreads * addsPerThread];
        int offset = 0;
        foreach (uint[] values in addResults)
        {
            Array.Copy(values, 0, mergedAddResults, offset, values.Length);
            offset += values.Length;
        }

        Array.Sort(mergedAddResults);
        bool exactReturns = true;
        for (int index = 0; index < mergedAddResults.Length; index++)
        {
            if (mergedAddResults[index] != (uint)(index + 1))
            {
                exactReturns = false;
                break;
            }
        }

        Check(exactReturns, "concurrent Add returns each new value exactly once");
        return checks;
    }

    private sealed class Options
    {
        public bool Help { get; private set; }

        public bool Benchmark { get; private set; }

        public bool SkipOracle { get; private set; }

        public string? Upstream { get; private set; }

        public string? Oracle { get; private set; }

        public string? VueRoot { get; private set; }

        public string? HonoRoot { get; private set; }

        public string? ManifestDirectory { get; private set; }

        public int Warmup { get; private set; } = 2;

        public int Batches { get; private set; } = 5;

        public int Iterations { get; private set; } = 1;

        public static Options Parse(string[] args)
        {
            var options = new Options();
            for (int index = 0; index < args.Length; index++)
            {
                string argument = args[index];
                switch (argument)
                {
                    case "--help" or "-h":
                        options.Help = true;
                        break;
                    case "--benchmark":
                        options.Benchmark = true;
                        break;
                    case "--skip-oracle":
                        options.SkipOracle = true;
                        break;
                    case "--upstream":
                        options.Upstream = ReadValue(args, ref index);
                        break;
                    case "--oracle":
                        options.Oracle = ReadValue(args, ref index);
                        break;
                    case "--vue-root":
                        options.VueRoot = ReadValue(args, ref index);
                        break;
                    case "--hono-root":
                        options.HonoRoot = ReadValue(args, ref index);
                        break;
                    case "--manifest-dir":
                        options.ManifestDirectory = ReadValue(args, ref index);
                        break;
                    case "--warmup":
                        options.Warmup = ReadInt(args, ref index, argument, minimum: 0);
                        break;
                    case "--batches":
                        options.Batches = ReadInt(args, ref index, argument, minimum: 1);
                        break;
                    case "--iterations":
                        options.Iterations = ReadInt(args, ref index, argument, minimum: 1);
                        break;
                    default:
                        throw new ArgumentException($"Unknown argument '{argument}'. {Usage}");
                }
            }

            return options;
        }

        private static string ReadValue(string[] args, ref int index)
        {
            if (index + 1 >= args.Length)
            {
                throw new ArgumentException($"Missing value for '{args[index]}'.");
            }

            return args[++index];
        }

        private static int ReadInt(string[] args, ref int index, string name, int minimum)
        {
            string text = ReadValue(args, ref index);
            if (!int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int value) || value < minimum)
            {
                throw new ArgumentException($"Option '{name}' must be an integer at least {minimum}.");
            }

            return value;
        }
    }
}
