// Apache-2.0 modifications of microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// End-to-end verification of watch events, real VFS graph rebuilds, and
// incremental affected-file collection.

using System.Text;
using TypeScriptCS.Compiler.Graph;
using TypeScriptCS.Incremental;
using TypeScriptCS.TsPath;
using TypeScriptCS.Vfs;
using TypeScriptCS.Vfs.OsVfs;
using TypeScriptCS.Watch;
using TsPathUtil = TypeScriptCS.TsPath.TsPath;

namespace WatchbaseVerifier;

internal static class WatchDriverVerifier
{
    internal static void Run()
    {
        string nativeRoot = Directory.CreateTempSubdirectory("tscs-watchbase-driver-").FullName;
        try
        {
            Directory.CreateDirectory(nativeRoot);
            RootedDirectoryPath root = ToDirectory(nativeRoot);
            RootedFilePath configPath = root.ResolveFile("tsconfig.json");
            RootedFilePath a = root.ResolveFile("src/a.ts");
            RootedFilePath b = root.ResolveFile("src/b.ts");
            RootedFilePath c = root.ResolveFile("src/c.ts");
            RootedFilePath d = root.ResolveFile("src/d.ts");
            RootedFilePath overflowFile = root.ResolveFile("src/overflow.ts");
            RootedFilePath extra = root.ResolveFile("extra/x.ts");
            RootedFilePath global = root.ResolveFile("src/global.ts");
            RootedFilePath notes = root.ResolveFile("notes.txt");
            RootedFilePath ignored = root.ResolveFile("src/.git/config");

            WriteText(configPath, Config(includeExtra: false, isolatedModules: false));
            WriteText(a, "export const a = 1;\n");
            WriteText(b, "import { a } from \"./a\";\nexport const b = a;\n");
            WriteText(c, "import { b } from \"./b\";\nexport const c = b;\n");

            FS fs = OsVfs.FS();
            var options = new ProgramGraphOptions();
            var driver = new ProgramGraphWatchDriver(configPath, fs, options);
            Program.Require(driver.FullBuilds == 1, "watch driver initial full build count mismatch.");
            RequirePaths([driver.Graph.GetNode(a)!.PathKey, driver.Graph.GetNode(b)!.PathKey, driver.Graph.GetNode(c)!.PathKey],
                ExpectedKeys(driver, [a, b, c]), "initial program graph files");
            VerifyFullBuild(driver, fs, options, "initial build");
            Program.Require(driver.Snapshot.AffectedFilesPendingEmit.Size() == 0,
                "watch driver retained initial pending emit files.");

            // Repeated edits across cycles and a batched multi-file edit.
            WriteText(a, "export const a = 2;\n");
            Enqueue(driver, (a, EventKind.Update));
            ProgramWatchCycleResult cycle = Process(driver, "first edit");
            RequireRebuilt(cycle, driver, fs, options, "first edit", [a], [], [a, b, c]);

            WriteText(a, "export const a = 3;\n");
            WriteText(b, "import { a } from \"./a\";\nexport const b = a + 1;\n");
            Enqueue(driver, (a, EventKind.Update), (b, EventKind.Update));
            cycle = Process(driver, "batched edit");
            RequireRebuilt(cycle, driver, fs, options, "batched edit", [a, b], [], [a, b, c]);

            WriteText(b, "import { a } from \"./a\";\nexport const b = a + 2;\n");
            Enqueue(driver, (b, EventKind.Update));
            cycle = Process(driver, "dependent edit");
            RequireRebuilt(cycle, driver, fs, options, "dependent edit", [b], [], [b, c]);

            // Unsupported files and ignored repository metadata do not rebuild.
            int builds = driver.FullBuilds;
            WriteText(notes, "not TypeScript\n");
            Enqueue(driver, (notes, EventKind.Update));
            cycle = Process(driver, "unsupported file event");
            RequireNoChange(cycle, driver, builds, "unsupported file event");

            Enqueue(driver, (ignored, EventKind.Update));
            cycle = Process(driver, "ignored metadata event");
            RequireNoChange(cycle, driver, builds, "ignored metadata event");

            // A new included file is discovered from the real filesystem.
            WriteText(d, "export const d = 4;\n");
            Enqueue(driver, (d, EventKind.Update));
            cycle = Process(driver, "new included file");
            RequireRebuilt(cycle, driver, fs, options, "new included file", [d], [], [d]);
            Program.Require(driver.Graph.GetNode(d) is not null, "new file was not added to the watch graph.");

            // Editing an existing importer connects it to the new file.
            WriteText(b, "import { a } from \"./a\";\nimport { d } from \"./d\";\nexport const b = a + d;\n");
            Enqueue(driver, (b, EventKind.Update));
            cycle = Process(driver, "new import");
            RequireRebuilt(cycle, driver, fs, options, "new import", [b], [], [b, c]);
            Program.Require(EdgeResolvesTo(driver.Graph, b, d), "new import edge did not resolve to the created file.");

            // Deleting an imported file removes it and invalidates its consumer.
            File.Delete(NativePath(d));
            Enqueue(driver, (d, EventKind.Delete));
            cycle = Process(driver, "deleted dependency");
            RequireRebuilt(cycle, driver, fs, options, "deleted dependency", [b], [d], [b, c]);
            Program.Require(driver.Graph.GetNode(d) is null, "deleted file remained in the watch graph.");
            Program.Require(!EdgeResolvesTo(driver.Graph, b, d), "deleted import still resolved after watch rebuild.");

            // Overflow rediscovers a file whose precise event was lost.
            WriteText(overflowFile, "export const overflow = 9;\n");
            driver.OnWatchEvents([], overflow: true);
            cycle = Process(driver, "overflow rebuild");
            RequireRebuilt(cycle, driver, fs, options, "overflow rebuild", [overflowFile], [], [overflowFile]);

            // A configuration include change adds a new root directory.
            WriteText(extra, "export const x = 10;\n");
            WriteText(configPath, Config(includeExtra: true, isolatedModules: false));
            Enqueue(driver, (configPath, EventKind.Update));
            cycle = Process(driver, "include configuration change");
            RequireRebuilt(cycle, driver, fs, options, "include configuration change", [extra], [], [extra], configReloaded: true);
            Program.Require(driver.Graph.GetNode(extra) is not null, "configuration change did not add extra root file.");

            // An emit-affecting option change queues every existing file.
            WriteText(configPath, Config(includeExtra: true, isolatedModules: true));
            Enqueue(driver, (configPath, EventKind.Update));
            cycle = Process(driver, "isolatedModules option change");
            RequireRebuilt(
                cycle,
                driver,
                fs,
                options,
                "isolatedModules option change",
                [],
                [],
                [a, b, c, overflowFile, extra],
                configReloaded: true);

            // Subsequent edits stop traversing dependents under isolatedModules.
            WriteText(a, "export const a = 4;\n");
            Enqueue(driver, (a, EventKind.Update));
            cycle = Process(driver, "isolatedModules edit");
            RequireRebuilt(cycle, driver, fs, options, "isolatedModules edit", [a], [], [a]);

            // Invalid configuration retains the previous program until repaired.
            int buildsBeforeConfigError = driver.FullBuilds;
            WriteText(configPath, "{");
            Enqueue(driver, (configPath, EventKind.Update));
            cycle = Process(driver, "invalid configuration");
            Program.Require(cycle.Status == ProgramWatchCycleStatus.ConfigError,
                "invalid tsconfig did not produce ConfigError.");
            Program.Require(ReferenceEquals(cycle.Program, driver.Program) && cycle.Diagnostics.Length > 0,
                "ConfigError did not retain the previous program or report diagnostics.");
            Program.Require(driver.FullBuilds == buildsBeforeConfigError, "ConfigError unexpectedly counted as a full build.");

            WriteText(configPath, Config(includeExtra: true, isolatedModules: true));
            Enqueue(driver, (configPath, EventKind.Update));
            cycle = Process(driver, "configuration recovery");
            RequireRebuilt(cycle, driver, fs, options, "configuration recovery", [], [], [], configReloaded: true);

            // A newly added global-scope script invalidates every non-library file.
            WriteText(global, "const shared = 1;\n");
            Enqueue(driver, (global, EventKind.Update));
            cycle = Process(driver, "new global scope file");
            RequireRebuilt(
                cycle,
                driver,
                fs,
                options,
                "new global scope file",
                [global],
                [],
                [a, b, c, overflowFile, extra, global]);
        }
        finally
        {
            Directory.Delete(nativeRoot, recursive: true);
        }
    }

    private static string Config(bool includeExtra, bool isolatedModules)
    {
        string includes = includeExtra ? "[\"src/**/*\",\"extra/**/*\"]" : "[\"src/**/*\"]";
        string isolated = isolatedModules ? ",\"isolatedModules\":true" : string.Empty;
        return "{\"compilerOptions\":{\"noLib\":true,\"incremental\":true,\"module\":\"esnext\"," +
            "\"moduleResolution\":\"bundler\"" + isolated + "},\"include\":" + includes + "}";
    }

    private static ProgramWatchCycleResult Process(ProgramGraphWatchDriver driver, string label)
    {
        try
        {
            return driver.ProcessPendingCycle();
        }
        catch (Exception exception)
        {
            throw new InvalidOperationException($"{label}: {exception.Message}", exception);
        }
    }

    private static RootedDirectoryPath ToDirectory(string nativePath)
    {
        (RootedPath rooted, bool ok) = TsPathUtil.TryRootedPathFromAbsolute(nativePath);
        Program.Require(ok, "temporary watch directory did not root through TsPath.");
        return TsPathUtil.RootedDirectoryPathFromPath(rooted);
    }

    private static string NativePath(RootedFilePath path)
        => System.IO.Path.GetFullPath(path.AsString());

    private static void WriteText(RootedFilePath path, string text)
    {
        string native = NativePath(path);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(native)!);
        File.WriteAllText(native, text, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
    }

    private static void Enqueue(ProgramGraphWatchDriver driver, params (RootedFilePath Path, EventKind Kind)[] changes)
    {
        driver.OnWatchEvents(changes.Select(static change =>
            new WatchEvent(new RootedPath(change.Path.AsString()), change.Kind)));
    }

    private static void RequireNoChange(
        ProgramWatchCycleResult result,
        ProgramGraphWatchDriver driver,
        int expectedBuilds,
        string label)
    {
        Program.Require(result.Status == ProgramWatchCycleStatus.NoChange,
            $"{label}: expected NoChange, got {result.Status}.");
        Program.Require(driver.FullBuilds == expectedBuilds && !result.FullRebuild,
            $"{label}: unexpected full rebuild.");
        Program.Require(result.AffectedFiles.Length == 0 && result.ChangedFiles.Length == 0,
            $"{label}: no-change cycle reported affected files.");
    }

    private static void RequireRebuilt(
        ProgramWatchCycleResult result,
        ProgramGraphWatchDriver driver,
        FS fs,
        ProgramGraphOptions options,
        string label,
        RootedFilePath[] changed,
        RootedFilePath[] deleted,
        RootedFilePath[] affected,
        bool configReloaded = false)
    {
        Program.Require(result.Status == ProgramWatchCycleStatus.Rebuilt && result.FullRebuild,
            $"{label}: expected full rebuild, got {result.Status}.");
        Program.Require(ReferenceEquals(result.Program, driver.Program),
            $"{label}: cycle result and driver program differ.");
        Program.Require(result.ConfigReloaded == configReloaded,
            $"{label}: config reload flag mismatch.");
        RequirePaths(result.ChangedFiles, ExpectedKeys(driver, changed), label + " changed");
        RequirePaths(result.DeletedFiles, ExpectedKeys(driver, deleted), label + " deleted");
        RequirePaths(result.AffectedFiles, ExpectedKeys(driver, affected), label + " affected");
        Program.Require(driver.Snapshot.ChangedFilesSet.Size() == 0,
            $"{label}: affected collection did not clear ChangedFilesSet.");
        Program.Require(driver.Snapshot.AffectedFilesPendingEmit.Size() == 0,
            $"{label}: driver did not consume pending affected emits.");
        foreach (PathKey path in result.AffectedFiles)
        {
            Program.Require(driver.Graph.GetNode(path) is not null,
                $"{label}: affected path is absent from the rebuilt graph: {path.Value}");
        }

        VerifyFullBuild(driver, fs, options, label);
    }

    private static string[] ExpectedKeys(ProgramGraphWatchDriver driver, RootedFilePath[] paths)
        => paths.Select(path => driver.Graph.CaseSensitivity.PathKey(new RootedPath(path.AsString())).Value).ToArray();

    private static void VerifyFullBuild(
        ProgramGraphWatchDriver driver,
        FS fs,
        ProgramGraphOptions options,
        string label)
    {
        ProgramGraph full = ProgramGraphLoader.LoadFromConfigFile(driver.ConfigFileName, fs, options);
        CompareGraphs(driver.Graph, full, label);
    }

    private static void CompareGraphs(ProgramGraph actual, ProgramGraph expected, string label)
    {
        Program.Require(actual.Files.Length == expected.Files.Length,
            $"{label}: graph file count differs from full build.");
        for (int i = 0; i < expected.Files.Length; i++)
        {
            ProgramGraphNode actualNode = actual.Files[i];
            ProgramGraphNode expectedNode = expected.Files[i];
            Program.Require(
                actualNode.PathKey == expectedNode.PathKey &&
                actualNode.FileName == expectedNode.FileName &&
                actualNode.IsLibFile == expectedNode.IsLibFile &&
                string.Equals(actualNode.SourceFile.Text, expectedNode.SourceFile.Text, StringComparison.Ordinal),
                $"{label}: graph node mismatch at index {i}.");
            Program.Require(actualNode.Edges.Length == expectedNode.Edges.Length,
                $"{label}: graph edge count mismatch for {expectedNode.FileName.AsString()}.");
            for (int edgeIndex = 0; edgeIndex < expectedNode.Edges.Length; edgeIndex++)
            {
                ProgramGraphEdge actualEdge = actualNode.Edges[edgeIndex];
                ProgramGraphEdge expectedEdge = expectedNode.Edges[edgeIndex];
                Program.Require(
                    actualEdge.Kind == expectedEdge.Kind &&
                    string.Equals(actualEdge.Specifier, expectedEdge.Specifier, StringComparison.Ordinal) &&
                    actualEdge.IsResolved == expectedEdge.IsResolved &&
                    actualEdge.ResolvedPath == expectedEdge.ResolvedPath &&
                    actualEdge.Target?.PathKey == expectedEdge.Target?.PathKey,
                    $"{label}: graph edge mismatch for {expectedNode.FileName.AsString()} edge {edgeIndex}.");
            }
        }

        RequirePaths(
            actual.RootFiles.Select(static node => node.PathKey).ToArray(),
            expected.RootFiles.Select(static node => node.PathKey.Value).ToArray(),
            label + " root files");
        RequirePaths(
            actual.DependencyOrder.Select(static node => node.PathKey).ToArray(),
            expected.DependencyOrder.Select(static node => node.PathKey.Value).ToArray(),
            label + " dependency order");
        Program.Require(
            actual.MissingFiles.OrderBy(static path => path.Value, StringComparer.Ordinal)
                .SequenceEqual(expected.MissingFiles.OrderBy(static path => path.Value, StringComparer.Ordinal)),
            $"{label}: missing file set differs from full build.");
    }

    private static bool EdgeResolvesTo(ProgramGraph graph, RootedFilePath source, RootedFilePath target)
    {
        ProgramGraphNode? sourceNode = graph.GetNode(source);
        ProgramGraphNode? targetNode = graph.GetNode(target);
        return sourceNode is not null &&
            targetNode is not null &&
            sourceNode.Edges.Any(edge => edge.IsResolved && edge.Target?.PathKey == targetNode.PathKey);
    }

    private static void RequirePaths(PathKey[] actual, string[] expected, string label)
        => RequirePaths(actual.Select(static path => path.Value).ToArray(), expected, label);

    private static void RequirePaths(string[] actual, string[] expected, string label)
    {
        string[] sortedActual = actual.OrderBy(static value => value, StringComparer.Ordinal).ToArray();
        string[] sortedExpected = expected.OrderBy(static value => value, StringComparer.Ordinal).ToArray();
        Program.Require(
            sortedActual.SequenceEqual(sortedExpected, StringComparer.Ordinal),
            $"{label}: expected [{string.Join(", ", sortedExpected)}], got [{string.Join(", ", sortedActual)}]");
    }
}
