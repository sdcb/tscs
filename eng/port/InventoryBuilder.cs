// Licensed under the Apache License, Version 2.0.
// Original migration tooling; this file does not port an upstream function.

using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace TypeScriptCS.Eng.Port;

internal sealed record RevisionInfo(string Commit, string Tag);

internal sealed record BuildResult(
    InventoryManifest Manifest,
    LockDocument Lock,
    byte[] ManifestBytes,
    byte[] LockBytes);

internal static class InventoryBuilder
{
    public const int SchemaVersion = 1;
    public const string DefaultStatus = "unverified";
    public const string ToolPath = "eng/port/UpstreamInventory.csproj";

    private static readonly UTF8Encoding StrictUtf8 = new(
        encoderShouldEmitUTF8Identifier: false,
        throwOnInvalidBytes: true);

    public static JsonSerializerOptions SerializerOptions { get; } = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        NewLine = "\n",
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
    };

    public static BuildResult Build(
        string upstreamRoot,
        string outputPath,
        RevisionInfo revision,
        LockDocument? previousLock,
        InventoryManifest? previousManifest,
        string workingDirectory)
    {
        var upstreamFullPath = Path.GetFullPath(upstreamRoot);
        var tscPath = Path.Combine(upstreamFullPath, "tsc");
        var internalPath = Path.Combine(tscPath, "internal");
        var goModPath = Path.Combine(tscPath, "go.mod");

        if (!Directory.Exists(internalPath))
        {
            throw new InvalidDataException(
                $"Upstream internal source directory was not found: {internalPath}");
        }

        if (!File.Exists(goModPath))
        {
            throw new InvalidDataException($"Upstream Go module file was not found: {goModPath}");
        }

        var goModule = ReadGoModule(goModPath);
        var files = ReadFiles(internalPath, goModule.ModulePath);
        if (files.Count == 0)
        {
            throw new InvalidDataException($"No Go source files were found under: {internalPath}");
        }

        var previousPackageStatuses = IndexPackageStatuses(previousLock);
        var previousFiles = IndexPreviousFiles(previousManifest);
        var packages = BuildPackages(files, previousPackageStatuses, previousFiles);
        var totals = BuildTotals(packages);
        var statusCounts = BuildStatusCounts(packages);
        var sourceHash = ComputeAggregateHash(files.Select(file => (file.RelativePath, file.Sha256)));

        var upstreamSummary = new LockUpstream
        {
            Repository = ParseRepository(goModule.ModulePath),
            Tag = revision.Tag,
            Commit = revision.Commit,
            Module = goModule.ModulePath,
            GoVersion = goModule.GoVersion,
            SourceRoot = "tsc/internal",
            SourceHash = sourceHash,
            Stats = totals,
        };

        var manifest = new InventoryManifest
        {
            SchemaVersion = SchemaVersion,
            Tool = ToolPath,
            Upstream = upstreamSummary,
            Coverage = new ManifestCoverage
            {
                DefaultStatus = DefaultStatus,
                Counts = statusCounts,
            },
            Packages = packages,
        };

        var manifestBytes = SerializeJson(manifest);
        var artifactPath = DisplayPath(outputPath, workingDirectory);
        var artifactSummary = new ArtifactSummary
        {
            Path = artifactPath,
            Sha256 = HashHex(manifestBytes),
            Bytes = manifestBytes.LongLength,
        };

        var lockDocument = new LockDocument
        {
            SchemaVersion = SchemaVersion,
            Tool = ToolPath,
            Upstream = upstreamSummary,
            Coverage = new LockCoverage
            {
                DefaultStatus = DefaultStatus,
                Counts = statusCounts,
                Packages = packages.Select(ToLockPackage).ToList(),
            },
            Artifact = artifactSummary,
        };

        return new BuildResult(manifest, lockDocument, manifestBytes, SerializeJson(lockDocument));
    }

    public static LockDocument ReadLock(string path)
    {
        var document = Deserialize<LockDocument>(path, "upstream lock");
        if (document.SchemaVersion != SchemaVersion)
        {
            throw new InvalidDataException(
                $"Unsupported upstream lock schema version {document.SchemaVersion} in {path}.");
        }

        return document;
    }

    public static InventoryManifest ReadManifest(string path)
    {
        var document = Deserialize<InventoryManifest>(path, "inventory manifest");
        if (document.SchemaVersion != SchemaVersion)
        {
            throw new InvalidDataException(
                $"Unsupported inventory manifest schema version {document.SchemaVersion} in {path}.");
        }

        return document;
    }

    public static void WriteIfChanged(string path, byte[] bytes)
    {
        if (File.Exists(path) && File.ReadAllBytes(path).AsSpan().SequenceEqual(bytes))
        {
            return;
        }

        var fullPath = Path.GetFullPath(path);
        var directory = Path.GetDirectoryName(fullPath)
            ?? throw new InvalidDataException($"Output path has no parent directory: {path}");
        Directory.CreateDirectory(directory);
        var temporaryPath = Path.Combine(
            directory,
            $".{Path.GetFileName(fullPath)}.{Environment.ProcessId}.{Guid.NewGuid():N}.tmp");
        try
        {
            File.WriteAllBytes(temporaryPath, bytes);
            File.Move(temporaryPath, fullPath, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporaryPath))
            {
                File.Delete(temporaryPath);
            }
        }
    }

    private static T Deserialize<T>(string path, string description) where T : class
    {
        try
        {
            var bytes = File.ReadAllBytes(path);
            return JsonSerializer.Deserialize<T>(bytes, SerializerOptions)
                ?? throw new InvalidDataException($"The {description} is empty: {path}");
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException(
                $"Cannot parse the existing {description} at {path}: {exception.Message}",
                exception);
        }
    }

    private static GoModuleInfo ReadGoModule(string path)
    {
        string? modulePath = null;
        string? goVersion = null;
        foreach (var rawLine in File.ReadLines(path))
        {
            var line = StripGoModComment(rawLine).Trim();
            if (line.Length == 0)
            {
                continue;
            }

            var fields = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (fields.Length < 2)
            {
                continue;
            }

            if (fields[0] == "module" && modulePath is null)
            {
                modulePath = UnquoteGoModToken(fields[1]);
            }
            else if (fields[0] == "go" && goVersion is null)
            {
                goVersion = fields[1];
            }
        }

        if (string.IsNullOrWhiteSpace(modulePath))
        {
            throw new InvalidDataException($"Go module directive is missing in {path}.");
        }

        if (string.IsNullOrWhiteSpace(goVersion))
        {
            throw new InvalidDataException($"Go version directive is missing in {path}.");
        }

        return new GoModuleInfo(modulePath, goVersion);
    }

    private static string StripGoModComment(string line)
    {
        var quote = '\0';
        for (var index = 0; index < line.Length; index++)
        {
            var current = line[index];
            if (quote != '\0')
            {
                if (current == '\\' && quote == '"' && index + 1 < line.Length)
                {
                    index++;
                }
                else if (current == quote)
                {
                    quote = '\0';
                }

                continue;
            }

            if (current is '"' or '`')
            {
                quote = current;
            }
            else if (current == '/' && index + 1 < line.Length && line[index + 1] == '/')
            {
                return line[..index];
            }
        }

        return line;
    }

    private static string UnquoteGoModToken(string token)
    {
        if (token.Length >= 2 && token[0] == '"' && token[^1] == '"')
        {
            return JsonSerializer.Deserialize<string>(token)
                ?? throw new InvalidDataException("Cannot decode quoted Go module path.");
        }

        if (token.Length >= 2 && token[0] == '`' && token[^1] == '`')
        {
            return token[1..^1];
        }

        return token;
    }

    private static List<SourceFile> ReadFiles(string internalPath, string modulePath)
    {
        var paths = new List<string>();
        EnumerateGoFiles(internalPath, paths);
        paths.Sort(StringComparer.Ordinal);

        var files = new List<SourceFile>(paths.Count);
        foreach (var filePath in paths)
        {
            var relativePath = Path.GetRelativePath(internalPath, filePath).Replace('\\', '/');
            byte[] bytes;
            using (var stream = new FileStream(
                filePath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete))
            {
                bytes = new byte[stream.Length];
                stream.ReadExactly(bytes);
            }

            string source;
            try
            {
                source = StrictUtf8.GetString(bytes);
            }
            catch (DecoderFallbackException exception)
            {
                throw new InvalidDataException($"Go source is not valid UTF-8: {relativePath}", exception);
            }

            ParsedGoFile parsed;
            try
            {
                parsed = GoSourceParser.Parse(source);
            }
            catch (FormatException exception)
            {
                throw new InvalidDataException(
                    $"Cannot parse Go source {relativePath}: {exception.Message}",
                    exception);
            }

            var directory = relativePath.Contains('/')
                ? relativePath[..relativePath.LastIndexOf('/')]
                : ".";
            var fileName = relativePath.Contains('/')
                ? relativePath[(relativePath.LastIndexOf('/') + 1)..]
                : relativePath;
            files.Add(new SourceFile(
                relativePath,
                directory,
                fileName,
                HashHex(bytes),
                bytes.LongLength,
                CountLines(bytes),
                fileName.EndsWith("_test.go", StringComparison.Ordinal),
                parsed,
                CategorizeImports(parsed.Imports, modulePath)));
        }

        return files;
    }

    private static void EnumerateGoFiles(string directory, List<string> output)
    {
        var childDirectories = Directory.GetDirectories(directory);
        Array.Sort(childDirectories, StringComparer.Ordinal);
        foreach (var childDirectory in childDirectories)
        {
            var attributes = File.GetAttributes(childDirectory);
            if ((attributes & FileAttributes.ReparsePoint) == 0)
            {
                EnumerateGoFiles(childDirectory, output);
            }
        }

        foreach (var file in Directory.GetFiles(directory))
        {
            if (file.EndsWith(".go", StringComparison.Ordinal))
            {
                output.Add(file);
            }
        }
    }

    private static long CountLines(byte[] bytes)
    {
        if (bytes.Length == 0)
        {
            return 0;
        }

        long newlineCount = 0;
        foreach (var value in bytes)
        {
            if (value == (byte)'\n')
            {
                newlineCount++;
            }
        }

        return newlineCount + (bytes[^1] == (byte)'\n' ? 0 : 1);
    }

    private static ImportCategories CategorizeImports(List<string> imports, string modulePath)
    {
        var result = new ImportCategories();
        var internalPrefix = modulePath.TrimEnd('/') + "/internal/";
        var modulePrefix = modulePath.TrimEnd('/') + "/";
        foreach (var importPath in imports)
        {
            if (importPath.StartsWith(internalPrefix, StringComparison.Ordinal))
            {
                var packageId = importPath[internalPrefix.Length..];
                if (packageId.Length > 0)
                {
                    result.Internal.Add(packageId);
                }
            }
            else if (importPath == modulePath || importPath.StartsWith(modulePrefix, StringComparison.Ordinal))
            {
                result.Module.Add(importPath);
            }
            else if (importPath == "C" || !FirstSegmentContainsDot(importPath))
            {
                result.StandardLibrary.Add(importPath);
            }
            else
            {
                result.External.Add(importPath);
            }
        }

        return result;
    }

    private static bool FirstSegmentContainsDot(string importPath)
    {
        var slash = importPath.IndexOf('/');
        var firstSegment = slash >= 0 ? importPath.AsSpan(0, slash) : importPath.AsSpan();
        return firstSegment.Contains('.');
    }

    private static Dictionary<string, (string Hash, string Status)> IndexPackageStatuses(
        LockDocument? lockDocument)
    {
        var result = new Dictionary<string, (string Hash, string Status)>(StringComparer.Ordinal);
        if (lockDocument?.Coverage?.Packages is null)
        {
            return result;
        }

        foreach (var package in lockDocument.Coverage.Packages)
        {
            if (!string.IsNullOrEmpty(package.Id) && !string.IsNullOrEmpty(package.SourceHash))
            {
                result[package.Id] = (package.SourceHash, NormalizeStatus(package.Status));
            }
        }

        return result;
    }

    private static Dictionary<string, PreviousFile> IndexPreviousFiles(InventoryManifest? manifest)
    {
        var result = new Dictionary<string, PreviousFile>(StringComparer.Ordinal);
        if (manifest?.Packages is null)
        {
            return result;
        }

        foreach (var package in manifest.Packages)
        {
            foreach (var file in package.Files)
            {
                if (string.IsNullOrEmpty(file.Path) || string.IsNullOrEmpty(file.Sha256))
                {
                    continue;
                }

                var functionStatuses = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (var function in file.Functions)
                {
                    functionStatuses[FunctionKey(function)] = NormalizeStatus(function.Status);
                }

                result[file.Path] = new PreviousFile(file.Sha256, NormalizeStatus(file.Status), functionStatuses);
            }
        }

        return result;
    }

    private static List<PackageInventory> BuildPackages(
        List<SourceFile> files,
        Dictionary<string, (string Hash, string Status)> previousPackageStatuses,
        Dictionary<string, PreviousFile> previousFiles)
    {
        var packages = new List<PackageInventory>();
        foreach (var group in files.GroupBy(file => file.PackageId, StringComparer.Ordinal)
            .OrderBy(group => group.Key, StringComparer.Ordinal))
        {
            var packageFiles = group.OrderBy(file => file.RelativePath, StringComparer.Ordinal).ToList();
            var packageHash = ComputeAggregateHash(
                packageFiles.Select(file => (file.RelativePath, file.Sha256)));
            var status = previousPackageStatuses.TryGetValue(group.Key, out var previousPackage)
                && string.Equals(previousPackage.Hash, packageHash, StringComparison.Ordinal)
                ? previousPackage.Status
                : DefaultStatus;

            var internalDependencies = new HashSet<string>(StringComparer.Ordinal);
            var moduleDependencies = new HashSet<string>(StringComparer.Ordinal);
            var externalDependencies = new HashSet<string>(StringComparer.Ordinal);
            var standardDependencies = new HashSet<string>(StringComparer.Ordinal);
            var names = new HashSet<string>(StringComparer.Ordinal);
            var inventoryFiles = new List<FileInventory>(packageFiles.Count);

            foreach (var sourceFile in packageFiles)
            {
                names.Add(sourceFile.Parsed.PackageName);
                foreach (var dependency in sourceFile.Imports.Internal)
                {
                    if (!string.Equals(dependency, group.Key, StringComparison.Ordinal))
                    {
                        internalDependencies.Add(dependency);
                    }
                }

                moduleDependencies.UnionWith(sourceFile.Imports.Module);
                externalDependencies.UnionWith(sourceFile.Imports.External);
                standardDependencies.UnionWith(sourceFile.Imports.StandardLibrary);

                previousFiles.TryGetValue(sourceFile.RelativePath, out var previousFile);
                var fileHashMatches = previousFile is not null
                    && string.Equals(previousFile.Hash, sourceFile.Sha256, StringComparison.Ordinal);
                var fileStatus = fileHashMatches ? previousFile!.Status : DefaultStatus;
                var functions = new List<FunctionInventory>(sourceFile.Parsed.Functions.Count);
                foreach (var function in sourceFile.Parsed.Functions)
                {
                    var functionInventory = new FunctionInventory
                    {
                        Name = function.Name,
                        Receiver = function.Receiver,
                        Kind = function.Kind,
                        Line = function.Line,
                        Exported = function.Exported,
                        Status = DefaultStatus,
                    };
                    if (fileHashMatches
                        && previousFile!.FunctionStatuses.TryGetValue(FunctionKey(functionInventory), out var previousStatus))
                    {
                        functionInventory.Status = previousStatus;
                    }

                    functions.Add(functionInventory);
                }

                inventoryFiles.Add(new FileInventory
                {
                    Path = sourceFile.RelativePath,
                    Package = sourceFile.Parsed.PackageName,
                    Sha256 = sourceFile.Sha256,
                    Bytes = sourceFile.Bytes,
                    Lines = sourceFile.Lines,
                    Status = fileStatus,
                    Test = sourceFile.Test,
                    Generated = sourceFile.Parsed.Generated,
                    BuildIgnored = sourceFile.Parsed.BuildIgnored,
                    BuildConstraint = sourceFile.Parsed.BuildConstraint,
                    Imports = sourceFile.Parsed.Imports.ToList(),
                    Functions = functions,
                });
            }

            var dependencies = new PackageDependencies
            {
                Internal = SortSet(internalDependencies),
                Module = SortSet(moduleDependencies),
                External = SortSet(externalDependencies),
                StandardLibrary = SortSet(standardDependencies),
            };

            packages.Add(new PackageInventory
            {
                Id = group.Key,
                Names = SortSet(names),
                SourceHash = packageHash,
                Status = status,
                Stats = BuildPackageStats(inventoryFiles),
                Dependencies = dependencies,
                Files = inventoryFiles,
            });
        }

        return packages;
    }

    private static PackageStats BuildPackageStats(List<FileInventory> files)
    {
        var stats = new PackageStats();
        foreach (var file in files)
        {
            stats.Files++;
            if (file.Test)
            {
                stats.TestFiles++;
            }

            if (!file.Test && !file.BuildIgnored)
            {
                stats.ProductionFiles++;
            }

            if (file.Generated)
            {
                stats.GeneratedFiles++;
            }

            if (file.BuildIgnored)
            {
                stats.BuildIgnoredFiles++;
            }

            stats.Bytes += file.Bytes;
            stats.Lines += file.Lines;
            stats.Functions += file.Functions.Count;
            stats.FunctionDeclarations += file.Functions.Count(function => function.Kind == "function");
            stats.Methods += file.Functions.Count(function => function.Kind == "method");
            stats.ExportedFunctions += file.Functions.Count(function => function.Exported);
            if (file.Test)
            {
                stats.TestFileFunctions += file.Functions.Count;
            }

            if (!file.Test && !file.Generated && !file.BuildIgnored)
            {
                stats.ProductionCodeFiles++;
                stats.ProductionLines += file.Lines;
                stats.ProductionFunctions += file.Functions.Count;
                stats.ProductionFunctionDeclarations += file.Functions.Count(function => function.Kind == "function");
                stats.ProductionMethods += file.Functions.Count(function => function.Kind == "method");
                stats.ProductionExportedFunctions += file.Functions.Count(function => function.Exported);
            }
        }

        return stats;
    }

    private static InventoryStats BuildTotals(List<PackageInventory> packages)
    {
        var totals = new InventoryStats { Packages = packages.Count };
        foreach (var package in packages)
        {
            var stats = package.Stats;
            totals.Files += stats.Files;
            totals.ProductionFiles += stats.ProductionFiles;
            totals.ProductionCodeFiles += stats.ProductionCodeFiles;
            totals.TestFiles += stats.TestFiles;
            totals.GeneratedFiles += stats.GeneratedFiles;
            totals.BuildIgnoredFiles += stats.BuildIgnoredFiles;
            totals.Bytes += stats.Bytes;
            totals.Lines += stats.Lines;
            totals.ProductionLines += stats.ProductionLines;
            totals.Functions += stats.Functions;
            totals.FunctionDeclarations += stats.FunctionDeclarations;
            totals.Methods += stats.Methods;
            totals.ProductionFunctions += stats.ProductionFunctions;
            totals.ProductionFunctionDeclarations += stats.ProductionFunctionDeclarations;
            totals.ProductionMethods += stats.ProductionMethods;
            totals.ExportedFunctions += stats.ExportedFunctions;
            totals.ProductionExportedFunctions += stats.ProductionExportedFunctions;
            totals.TestFileFunctions += stats.TestFileFunctions;
            totals.InternalDependencyEdges += package.Dependencies.Internal.Count;
        }

        return totals;
    }

    private static List<StatusCount> BuildStatusCounts(List<PackageInventory> packages)
    {
        return packages
            .GroupBy(package => NormalizeStatus(package.Status), StringComparer.Ordinal)
            .OrderBy(group => group.Key, StringComparer.Ordinal)
            .Select(group => new StatusCount { Status = group.Key, Packages = group.Count() })
            .ToList();
    }

    private static LockPackage ToLockPackage(PackageInventory package) => new()
    {
        Id = package.Id,
        SourceHash = package.SourceHash,
        Status = package.Status,
        Files = package.Stats.Files,
        Functions = package.Stats.Functions,
        Methods = package.Stats.Methods,
        InternalDependencyCount = package.Dependencies.Internal.Count,
        ProductionCodeFiles = package.Stats.ProductionCodeFiles,
        ProductionLines = package.Stats.ProductionLines,
        ProductionFunctions = package.Stats.ProductionFunctions,
        ProductionFunctionDeclarations = package.Stats.ProductionFunctionDeclarations,
        ProductionMethods = package.Stats.ProductionMethods,
    };

    private static string FunctionKey(FunctionInventory function) =>
        string.Join(
            '\0',
            function.Kind,
            function.Receiver ?? "",
            function.Name,
            function.Line.ToString(CultureInfo.InvariantCulture));

    private static string FunctionKey(ParsedFunction function) =>
        string.Join(
            '\0',
            function.Kind,
            function.Receiver ?? "",
            function.Name,
            function.Line.ToString(CultureInfo.InvariantCulture));

    private static string NormalizeStatus(string? status)
    {
        var normalized = status?.Trim();
        return string.IsNullOrEmpty(normalized) ? DefaultStatus : normalized;
    }

    private static List<string> SortSet(HashSet<string> values)
    {
        var sorted = values.ToList();
        sorted.Sort(StringComparer.Ordinal);
        return sorted;
    }

    private static string ComputeAggregateHash(IEnumerable<(string Path, string FileHash)> files)
    {
        var entries = files.ToList();
        entries.Sort((left, right) => StringComparer.Ordinal.Compare(left.Path, right.Path));
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var entry in entries)
        {
            hash.AppendData(Encoding.UTF8.GetBytes(entry.Path));
            hash.AppendData([0]);
            hash.AppendData(Encoding.ASCII.GetBytes(entry.FileHash));
            hash.AppendData([(byte)'\n']);
        }

        return Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
    }

    private static string HashHex(byte[] bytes) =>
        Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

    private static byte[] SerializeJson<T>(T value)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(value, SerializerOptions);
        var output = new byte[bytes.Length + 1];
        Buffer.BlockCopy(bytes, 0, output, 0, bytes.Length);
        output[^1] = (byte)'\n';
        return output;
    }

    private static string ParseRepository(string modulePath)
    {
        const string githubPrefix = "github.com/";
        if (!modulePath.StartsWith(githubPrefix, StringComparison.Ordinal))
        {
            return modulePath;
        }

        var segments = modulePath[githubPrefix.Length..].Split('/');
        return segments.Length >= 2 ? $"{segments[0]}/{segments[1]}" : modulePath;
    }

    private static string DisplayPath(string path, string workingDirectory)
    {
        var fullPath = Path.GetFullPath(path);
        var relative = Path.GetRelativePath(workingDirectory, fullPath).Replace('\\', '/');
        if (relative == ".." || relative.StartsWith("../", StringComparison.Ordinal))
        {
            return Path.GetFileName(fullPath);
        }

        return relative;
    }

    private sealed record GoModuleInfo(string ModulePath, string GoVersion);

    private sealed class ImportCategories
    {
        public List<string> Internal { get; } = [];
        public List<string> Module { get; } = [];
        public List<string> External { get; } = [];
        public List<string> StandardLibrary { get; } = [];
    }

    private sealed record SourceFile(
        string RelativePath,
        string PackageId,
        string FileName,
        string Sha256,
        long Bytes,
        long Lines,
        bool Test,
        ParsedGoFile Parsed,
        ImportCategories Imports);

    private sealed record PreviousFile(
        string Hash,
        string Status,
        Dictionary<string, string> FunctionStatuses);
}
