// Apache-2.0 modifications of microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Sources: .reference/TypeScript/tsc/internal/execute/incremental/incremental.go
// and internal/outputpaths/outputpaths.go (GetBuildInfoFileName).
// English documentation is part of the TypeScriptCS port.

using TypeScriptCS.Compiler.Graph;
using TypeScriptCS.Core;
using TypeScriptCS.TsOptions.Projects;
using TypeScriptCS.TsPath;
using TsPathApi = TypeScriptCS.TsPath.TsPath;

namespace TypeScriptCS.Incremental;

/// <summary>Resolves and reads persisted incremental build-info state.</summary>
internal static class BuildInfoPersistence
{
    /// <summary>Returns the upstream build-info file path for the supplied options and case policy.</summary>
    internal static RootedFilePath GetBuildInfoFileName(
        CompilerOptions options,
        CaseSensitivity caseSensitivity)
    {
        if (!options.IsIncremental() && !options.Build.IsTrue())
        {
            return default;
        }

        if (options.TsBuildInfoFile.AsString().Length != 0)
        {
            return options.TsBuildInfoFile;
        }

        RootedFilePath configFileName = options.ConfigFilePath;
        if (configFileName.AsString().Length == 0)
        {
            return default;
        }

        RootedFilePath buildInfoFileName;
        if (options.OutDir.AsString().Length != 0)
        {
            if (options.RootDir.AsString().Length != 0)
            {
                var (relativePath, ok) = caseSensitivity.RelativePathFromDirectory(
                    options.RootDir,
                    configFileName);
                buildInfoFileName = ok
                    ? options.OutDir.ResolveRelativeFile(relativePath)
                    : configFileName;
            }
            else
            {
                buildInfoFileName = options.OutDir.ResolveFile(configFileName.BaseName());
            }
        }
        else
        {
            buildInfoFileName = configFileName;
        }

        return buildInfoFileName.RemoveFileExtension().AppendSuffix(TsPathApi.ExtensionTsBuildInfo);
    }

    /// <summary>Returns the current build-info filename for a project command line.</summary>
    internal static RootedFilePath GetBuildInfoFileName(ParsedProjectCommandLine config) =>
        GetBuildInfoFileName(config.CompilerOptions(), config.CaseSensitivity);
}

/// <summary>Reads a serialized build-info record for one parsed project command line.</summary>
internal interface IBuildInfoReader
{
    /// <summary>Reads and decodes build info, or returns null when no valid file is present.</summary>
    BuildInfo? ReadBuildInfo(ParsedProjectCommandLine config);
}

/// <summary>Filesystem-backed implementation of the upstream build info reader.</summary>
internal sealed class BuildInfoReader : IBuildInfoReader
{
    private readonly Vfs.FS _fileSystem;

    internal BuildInfoReader(Vfs.FS fileSystem)
    {
        _fileSystem = fileSystem;
    }

    public BuildInfo? ReadBuildInfo(ParsedProjectCommandLine config)
    {
        RootedFilePath buildInfoFileName = BuildInfoPersistence.GetBuildInfoFileName(config);
        if (buildInfoFileName.AsString().Length == 0)
        {
            return null;
        }

        if (!_fileSystem.ReadFile(buildInfoFileName, out string data))
        {
            return null;
        }

        try
        {
            return BuildInfoJson.Unmarshal(System.Text.Encoding.UTF8.GetBytes(data));
        }
        catch (System.Text.Json.JsonException)
        {
            return null;
        }
    }
}

/// <summary>Creates the filesystem-backed build-info reader used by incremental graph rebuilds.</summary>
internal static class BuildInfoReaderFactory
{
    internal static IBuildInfoReader NewBuildInfoReader(Vfs.FS fileSystem) => new BuildInfoReader(fileSystem);
}

/// <summary>Restores an incremental graph-state wrapper from persisted build info.</summary>
internal sealed class IncrementalRestoredProgram
{
    internal IncrementalRestoredProgram(Snapshot snapshot)
    {
        Snapshot = snapshot;
    }

    /// <summary>Gets the snapshot reconstructed from persisted build info.</summary>
    internal Snapshot Snapshot { get; }
}

/// <summary>Restores an incremental graph-state wrapper from persisted build info.</summary>
internal static class BuildInfoProgramReader
{
    internal static IncrementalRestoredProgram? ReadBuildInfoProgram(
        ParsedProjectCommandLine config,
        IBuildInfoReader reader,
        IncrementalGraphHost host)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(host);
        BuildInfo? buildInfo = reader.ReadBuildInfo(config);
        if (buildInfo is null || !buildInfo.IsValidVersion() || !buildInfo.IsIncremental())
        {
            return null;
        }

        if (!buildInfo.ContentMapperIdentitiesMatch(null))
        {
            return null;
        }

        if (host.DefaultLibraryPath.AsString().Length == 0)
        {
            throw new InvalidOperationException(
                "IncrementalGraphHost.DefaultLibraryPath is required when restoring build info.");
        }

        RootedFilePath buildInfoFileName = BuildInfoPersistence.GetBuildInfoFileName(config);
        Snapshot snapshot = BuildInfoToSnapshot.Convert(
            buildInfo,
            buildInfoFileName.Directory(),
            host.DefaultLibraryPath,
            config.CaseSensitivity);
        return new IncrementalRestoredProgram(snapshot);
    }
}
