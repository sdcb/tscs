// Derived from microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7), internal/module.
// Apache-2.0 modifications: canonical result and trace summary comparison with
// the read-only upstream through an offline Go 1.27.4 oracle process.

using System.Diagnostics;
using System.Text;
using System.Text.Json;
using TypeScriptCS.Collections;
using TypeScriptCS.Core;
using TypeScriptCS.Module;
using TypeScriptCS.PackageJson;
using TypeScriptCS.TsPath;
using TsPathApi = TypeScriptCS.TsPath.TsPath;

namespace TypeScriptCS.Verify.PackageResolution;

internal static class GoOracleDifferential
{
    private const string RequiredGoVersion = "go1.27.4";

    internal static int Verify(
        string repositoryRoot,
        string upstreamRoot,
        List<ResolutionCase> cases)
    {
        ValidateUpstream(upstreamRoot);
        string runDirectory = PrepareOracleModule(repositoryRoot, upstreamRoot);
        using Process process = StartOracle(runDirectory);
        try
        {
            Task<string> errorTask = process.StandardError.ReadToEndAsync();
            string? header = process.StandardOutput.ReadLine();
            if (header is null)
            {
                process.WaitForExit(5000);
                string earlyError = errorTask.IsCompleted ? errorTask.GetAwaiter().GetResult() : string.Empty;
                throw new InvalidDataException("Go package-resolution oracle produced no header: " + earlyError.Trim());
            }

            string expectedHeader = "PR1\t" + RequiredGoVersion;
            if (!string.Equals(header, expectedHeader, StringComparison.Ordinal))
            {
                throw new InvalidDataException(
                    $"Go package-resolution oracle header mismatch: expected '{expectedHeader}', got '{header}'.");
            }

            for (int index = 0; index < cases.Count; index++)
            {
                ResolutionCase testCase = cases[index];
                byte[] request = BuildRequest(testCase);
                process.StandardInput.WriteLine(Convert.ToBase64String(request));
                process.StandardInput.Flush();
                string? response = process.StandardOutput.ReadLine();
                if (response is null)
                {
                    throw new InvalidOperationException(
                        $"Go package-resolution oracle exited before record {index} ({testCase.Name}).");
                }

                string oracleSummary = Encoding.UTF8.GetString(Convert.FromBase64String(response));
                string coreSummary = CanonicalOperationSummary(testCase);
                if (!string.Equals(oracleSummary, coreSummary, StringComparison.Ordinal))
                {
                    throw new InvalidOperationException(
                        $"package-resolution differential mismatch for '{testCase.Name}'.\n" +
                        $"Go: {oracleSummary}\n" +
                        $"C#: {coreSummary}");
                }
            }

            process.StandardInput.Close();
            if (!process.WaitForExit(10000))
            {
                process.Kill(entireProcessTree: true);
                throw new TimeoutException("Go package-resolution oracle did not exit after its input was closed.");
            }

            string standardError = errorTask.GetAwaiter().GetResult();
            if (process.ExitCode != 0)
            {
                throw new InvalidOperationException(
                    $"Go package-resolution oracle exited with code {process.ExitCode}: {standardError.Trim()}");
            }

            return cases.Count;
        }
        finally
        {
            if (!process.HasExited)
            {
                try
                {
                    process.Kill(entireProcessTree: true);
                }
                catch (InvalidOperationException)
                {
                }
            }
        }
    }

    private static void ValidateUpstream(string upstreamRoot)
    {
        string root = Path.GetFullPath(upstreamRoot);
        string moduleDirectory = Path.Combine(root, "internal", "module");
        string[] requiredFiles =
        [
            Path.Combine(root, "go.mod"),
            Path.Combine(moduleDirectory, "resolver.go"),
            Path.Combine(moduleDirectory, "types.go"),
            Path.Combine(moduleDirectory, "util.go"),
        ];
        if (requiredFiles.Any(path => !File.Exists(path)))
        {
            throw new DirectoryNotFoundException(
                "Upstream Go root must contain go.mod and internal/module sources: " + root);
        }
    }

    private static string PrepareOracleModule(string repositoryRoot, string upstreamRoot)
    {
        string source = Path.Combine(
            repositoryRoot,
            "eng",
            "verify",
            "packageresolution",
            "upstream-oracle",
            "main.go");
        if (!File.Exists(source))
        {
            throw new FileNotFoundException("Package-resolution Go oracle source was not found.", source);
        }

        string runDirectory = Path.Combine(
            repositoryRoot,
            "eng",
            "verify",
            "packageresolution",
            "obj",
            "oracle-run");
        Directory.CreateDirectory(runDirectory);
        File.Copy(source, Path.Combine(runDirectory, "main.go"), overwrite: true);
        string replacePath = Path.GetFullPath(upstreamRoot).Replace('\\', '/').Replace("\"", "\\\"");
        string upstreamGoMod = File.ReadAllText(Path.Combine(Path.GetFullPath(upstreamRoot), "go.mod"));
        int firstNewLine = upstreamGoMod.IndexOf('\n');
        if (firstNewLine < 0 || !upstreamGoMod.StartsWith("module ", StringComparison.Ordinal))
        {
            throw new InvalidDataException("Upstream go.mod does not start with a module directive.");
        }

        string goMod =
            "module github.com/microsoft/TypeScript/tsc/verify/packageresolution/oracle" +
            upstreamGoMod[firstNewLine..] +
            "\nrequire github.com/microsoft/TypeScript/tsc v0.0.0\n" +
            $"replace github.com/microsoft/TypeScript/tsc => \"{replacePath}\"\n";
        File.WriteAllText(Path.Combine(runDirectory, "go.mod"), goMod, new UTF8Encoding(false));
        string upstreamGoSum = Path.Combine(Path.GetFullPath(upstreamRoot), "go.sum");
        if (File.Exists(upstreamGoSum))
        {
            File.Copy(upstreamGoSum, Path.Combine(runDirectory, "go.sum"), overwrite: true);
        }

        return runDirectory;
    }

    private static Process StartOracle(string workingDirectory)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = "go",
            WorkingDirectory = workingDirectory,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardInputEncoding = new UTF8Encoding(false),
            StandardOutputEncoding = new UTF8Encoding(false),
            StandardErrorEncoding = new UTF8Encoding(false),
        };
        startInfo.ArgumentList.Add("run");
        startInfo.ArgumentList.Add(".");
        startInfo.Environment["GOTOOLCHAIN"] = RequiredGoVersion;
        startInfo.Environment["GOWORK"] = "off";
        startInfo.Environment["GOPROXY"] = "off";
        startInfo.Environment["GOFLAGS"] = string.Empty;
        return Process.Start(startInfo)
            ?? throw new InvalidOperationException("Failed to start the Go package-resolution oracle process.");
    }

    private static byte[] BuildRequest(ResolutionCase testCase)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            writer.WriteString("operation", testCase.Operation);
            writer.WriteString("moduleName", testCase.ModuleName);
            writer.WriteString("containingFile", testCase.ContainingFile);
            writer.WriteString("resolutionMode", testCase.ResolutionMode);
            writer.WriteString("moduleResolution", testCase.ModuleResolution);
            writer.WriteBoolean("trace", testCase.Trace);
            writer.WriteString("configFilePath", testCase.ConfigFilePath ?? string.Empty);
            writer.WriteString("pathsBasePath", testCase.PathsBasePath ?? string.Empty);
            writer.WriteString("typingsLocation", testCase.TypingsLocation ?? string.Empty);
            writer.WriteString("projectName", testCase.ProjectName ?? string.Empty);
            writer.WriteString("baseDirectory", testCase.BaseDirectory ?? string.Empty);
            writer.WriteString("targetDirectory", testCase.TargetDirectory ?? string.Empty);
            writer.WriteBoolean("enableDirectorySearch", testCase.EnableDirectorySearch);

            writer.WriteStartObject("files");
            foreach ((string path, string contents) in testCase.Files)
            {
                writer.WriteString(path, contents);
            }

            writer.WriteEndObject();
            WriteStringArray(writer, "directories", testCase.Directories);
            WriteStringArray(writer, "typeRoots", testCase.TypeRoots);
            WriteStringArray(writer, "rootDirs", testCase.RootDirs);
            WriteStringArray(writer, "autoTypes", testCase.Types);

            if (testCase.RealPaths is not null)
            {
                writer.WriteStartObject("realPaths");
                foreach ((string path, string realPath) in testCase.RealPaths)
                {
                    writer.WriteString(path, realPath);
                }

                writer.WriteEndObject();
            }

            if (testCase.Paths is not null)
            {
                writer.WriteStartArray("paths");
                foreach (PathMapping mapping in testCase.Paths)
                {
                    writer.WriteStartObject();
                    writer.WriteString("key", mapping.Key);
                    writer.WriteStartArray("values");
                    foreach (string value in mapping.Values)
                    {
                        writer.WriteStringValue(value);
                    }

                    writer.WriteEndArray();
                    writer.WriteEndObject();
                }

                writer.WriteEndArray();
            }

            writer.WriteEndObject();
        }

        return stream.ToArray();
    }

    private static string CanonicalOperationSummary(ResolutionCase testCase)
    {
        DefaultResolver resolver = Program.CreateResolver(testCase, out MemoryFileSystem fs);
        RootedFilePath containingFile = TsPathApi.RootedFilePathFromAbsolute(testCase.ContainingFile);
        ModuleKind resolutionMode = Program.ParseResolutionMode(testCase.ResolutionMode);
        switch (testCase.Operation)
        {
            case "module":
            {
                (ResolvedModule? result, DiagAndArgs[]? diagnostics, Exception? error) =
                    resolver.ResolveModuleName(
                        testCase.ModuleName,
                        containingFile,
                        resolutionMode,
                        redirectedReference: null);
                if (error is not null)
                {
                    throw new InvalidOperationException(
                        $"{testCase.Name}: C# resolver returned an error: {error}");
                }

                return CanonicalSummary(result, diagnostics);
            }
            case "typeReference":
            {
                (ResolvedTypeReferenceDirective? directive, DiagAndArgs[]? diagnostics) =
                    resolver.ResolveTypeReferenceDirective(
                        testCase.ModuleName,
                        containingFile,
                        resolutionMode,
                        redirectedReference: null);
                return CanonicalTypeReferenceSummary(directive, diagnostics);
            }
            case "packageDirectory":
                return CanonicalSummary(
                    resolver.ResolvePackageDirectory(
                        testCase.ModuleName,
                        containingFile,
                        resolutionMode,
                        redirectedReference: null),
                    diagnostics: null);
            case "resolveConfig":
                return CanonicalSummary(
                    DefaultResolver.ResolveConfig(testCase.ModuleName, containingFile, fs),
                    diagnostics: null);
            case "automaticTypeDirectives":
            {
                string baseDirectoryText = testCase.BaseDirectory ?? containingFile.Directory().AsString();
                string[] names = DefaultResolver.GetAutomaticTypeDirectiveNames(
                    resolver.GetResolutionData().CompilerOptions,
                    TsPathApi.RootedDirectoryPathFromAbsolute(baseDirectoryText),
                    fs);
                return CanonicalNamesSummary(names);
            }
            case "packageScope":
            {
                InfoCacheEntry? scope = resolver.GetPackageScopeForPath(
                    TsPathApi.RootedDirectoryPathFromAbsolute(testCase.TargetDirectory!));
                return CanonicalScopeSummary(scope);
            }
            case "entrypoints":
            {
                InfoCacheEntry? scope = resolver.GetPackageScopeForPath(
                    TsPathApi.RootedDirectoryPathFromAbsolute(testCase.TargetDirectory!));
                if (scope is null)
                {
                    throw new InvalidOperationException(
                        testCase.Name + ": package scope missing for entrypoints");
                }

                ResolvedEntrypoint[]? entrypoints = resolver.GetEntrypointsFromPackageJsonInfo(
                    scope,
                    testCase.ModuleName,
                    testCase.EnableDirectorySearch);
                return CanonicalEntrypointsSummary(entrypoints);
            }
            default:
                throw new InvalidOperationException(
                    testCase.Name + ": unknown operation " + testCase.Operation);
        }
    }

    private static void WriteStringArray(Utf8JsonWriter writer, string name, string[]? values)
    {
        if (values is null)
        {
            return;
        }

        writer.WriteStartArray(name);
        foreach (string value in values)
        {
            writer.WriteStringValue(value);
        }

        writer.WriteEndArray();
    }

    private static string CanonicalSummary(
        ResolvedModule? result,
        DiagAndArgs[]? diagnostics)
    {
        var builder = new StringBuilder();
        if (result is null || result.ResolvedFileName.Value.Length == 0)
        {
            builder.Append('U');
        }
        else
        {
            builder.Append("R|");
            AppendBase64(builder, result.ResolvedFileName.AsString());
            builder.Append('|');
            AppendBase64(builder, result.OriginalPath.AsString());
            builder.Append('|');
            AppendBase64(builder, result.ResolvedPath.Value);
            builder.Append('|');
            AppendBase64(builder, result.Extension);
            builder.Append('|');
            builder.Append(result.ResolvedUsingTsExtension ? '1' : '0');
            builder.Append(result.ResolvedUsingExtraExtensions ? '1' : '0');
            builder.Append(result.IsExternalLibraryImport ? '1' : '0');
            builder.Append('|');
            AppendBase64(builder, result.PackageId.Name);
            builder.Append('|');
            AppendBase64(builder, result.PackageId.SubModuleName);
            builder.Append('|');
            AppendBase64(builder, result.PackageId.Version);
            builder.Append('|');
            AppendBase64(builder, result.PackageId.PeerDependencies);
            builder.Append('|');
            AppendBase64(builder, result.AlternateResult.AsString());
        }

        builder.Append("|T|");
        DiagAndArgs[] traces = diagnostics ?? Array.Empty<DiagAndArgs>();
        builder.Append(traces.Length);
        builder.Append(':');
        foreach (DiagAndArgs trace in traces)
        {
            builder.Append(trace.Message?.Code ?? 0);
            builder.Append(':');
            builder.Append(trace.Args?.Length ?? 0);
            builder.Append(';');
        }

        return builder.ToString();
    }

    private static string CanonicalTypeReferenceSummary(
        ResolvedTypeReferenceDirective? directive,
        DiagAndArgs[]? diagnostics)
    {
        var builder = new StringBuilder();
        if (directive is null || directive.ResolvedFileName.Value.Length == 0)
        {
            builder.Append("T|0");
        }
        else
        {
            builder.Append("T|1|");
            AppendBase64(builder, directive.ResolvedFileName.AsString());
            builder.Append('|');
            AppendBase64(builder, directive.OriginalPath.AsString());
            builder.Append('|');
            AppendBase64(builder, directive.ResolvedPath.Value);
            builder.Append('|');
            builder.Append(directive.Primary ? '1' : '0');
            builder.Append(directive.IsExternalLibraryImport ? '1' : '0');
            builder.Append('|');
            AppendBase64(builder, directive.PackageId.Name);
            builder.Append('|');
            AppendBase64(builder, directive.PackageId.SubModuleName);
            builder.Append('|');
            AppendBase64(builder, directive.PackageId.Version);
            builder.Append('|');
            AppendBase64(builder, directive.PackageId.PeerDependencies);
        }

        AppendTraceSummary(builder, diagnostics);
        return builder.ToString();
    }

    private static string CanonicalNamesSummary(string[] names)
    {
        var builder = new StringBuilder("A|");
        builder.Append(names.Length);
        foreach (string name in names)
        {
            builder.Append('|');
            AppendBase64(builder, name);
        }

        return builder.ToString();
    }

    private static string CanonicalScopeSummary(InfoCacheEntry? scope)
    {
        if (scope is null)
        {
            return "S|0";
        }

        var builder = new StringBuilder("S|1|");
        AppendBase64(builder, scope.PackageDirectory.String());
        builder.Append('|');
        builder.Append(scope.DirectoryExists ? '1' : '0');
        builder.Append('|');
        builder.Append(scope.Contents?.Parseable == true ? '1' : '0');
        builder.Append('|');
        AppendBase64(builder, scope.Contents?.Name.Value ?? string.Empty);
        builder.Append('|');
        AppendBase64(builder, scope.Contents?.Types.Value ?? string.Empty);
        builder.Append('|');
        AppendBase64(builder, scope.Contents?.Main.Value ?? string.Empty);
        return builder.ToString();
    }

    private static string CanonicalEntrypointsSummary(ResolvedEntrypoint[]? entrypoints)
    {
        if (entrypoints is null || entrypoints.Length == 0)
        {
            return "E|0";
        }

        var builder = new StringBuilder("E|1|");
        builder.Append(entrypoints.Length);
        foreach (ResolvedEntrypoint entrypoint in entrypoints)
        {
            builder.Append('|');
            AppendBase64(builder, entrypoint.OriginalFileName.AsString());
            builder.Append('|');
            AppendBase64(builder, entrypoint.ResolvedFileName.AsString());
            builder.Append('|');
            AppendBase64(builder, entrypoint.ResolvedPath.Value);
            builder.Append('|');
            AppendBase64(builder, entrypoint.ModuleSpecifier.AsString());
            builder.Append('|');
            builder.Append((int)entrypoint.Ending);
            builder.Append('|');
            AppendConditionSet(builder, entrypoint.IncludeConditions);
            builder.Append('|');
            AppendConditionSet(builder, entrypoint.ExcludeConditions);
        }

        return builder.ToString();
    }

    private static void AppendConditionSet(StringBuilder builder, Set<string>? set)
    {
        if (set is null)
        {
            builder.Append('N');
            return;
        }

        string[] keys = set.M?.ToArray() ?? Array.Empty<string>();
        Array.Sort(keys, static (left, right) => CompareUtf8(left, right));
        builder.Append('S');
        builder.Append(keys.Length);
        builder.Append(':');
        foreach (string key in keys)
        {
            AppendBase64(builder, key);
            builder.Append(',');
        }
    }

    private static void AppendTraceSummary(StringBuilder builder, DiagAndArgs[]? diagnostics)
    {
        builder.Append("|T|");
        DiagAndArgs[] traces = diagnostics ?? Array.Empty<DiagAndArgs>();
        builder.Append(traces.Length);
        builder.Append(':');
        foreach (DiagAndArgs trace in traces)
        {
            builder.Append(trace.Message?.Code ?? 0);
            builder.Append(':');
            builder.Append(trace.Args?.Length ?? 0);
            builder.Append(';');
        }
    }

    private static void AppendBase64(StringBuilder builder, string value)
        => builder.Append(Convert.ToBase64String(Encoding.UTF8.GetBytes(value)));

    private static int CompareUtf8(string left, string right)
        => Encoding.UTF8.GetBytes(left).AsSpan().SequenceCompareTo(
            Encoding.UTF8.GetBytes(right));
}
