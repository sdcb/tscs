// Apache-2.0 modifications of microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Real-project entry probe using ProjectLoader, Config, FileDiscovery, and OS VFS.

using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using TypeScriptCS.Ast;
using TypeScriptCS.Collections;
using TypeScriptCS.Core;
using TypeScriptCS.TsOptions;
using TypeScriptCS.TsOptions.Config;
using TypeScriptCS.TsOptions.Projects;
using TypeScriptCS.TsPath;
using TypeScriptCS.Vfs;
using TypeScriptCS.Vfs.OsVfs;
using TsPathUtil = TypeScriptCS.TsPath.TsPath;

namespace TypeScriptCS.ProjectCorpusProbe;

internal static class Program
{
    private sealed record ProbeArguments(
        string Root,
        string Config,
        bool ExistingOptions,
        string[] CommandLine,
        string[] RawNullOptions);

    private static int Main(string[] args)
    {
        try
        {
            ProbeArguments probeArguments = ParseArguments(args);
            string normalizedRoot = TsPathUtil.NormalizeSlashes(probeArguments.Root).TrimEnd('/');
            RootedDirectoryPath rootDirectory = TsPathUtil.RootedDirectoryPathFromAbsolute(normalizedRoot);
            RootedFilePath configFileName = rootDirectory.ResolveFile(probeArguments.Config);
            string root = rootDirectory.AsString().TrimEnd('/');

            FS fs = OsVfs.FS();
            var host = new DefaultParseConfigHost(fs);
            CompilerOptions? existingOptions = null;
            OrderedMap<string, object?>? existingOptionsRaw = null;
            if (probeArguments.ExistingOptions)
            {
                ParsedCommandLine commandLine = CommandLineParser.ParseCommandLine(
                    probeArguments.CommandLine,
                    fs,
                    rootDirectory);
                existingOptions = commandLine.CompilerOptions;
                var compilerOptionsRaw = new OrderedMap<string, object?>();
                if (commandLine.Raw is not null)
                {
                    foreach (KeyValuePair<string, object?> entry in commandLine.Raw.Entries)
                    {
                        compilerOptionsRaw.Set(entry.Key, entry.Value);
                    }
                }

                foreach (string key in probeArguments.RawNullOptions)
                {
                    compilerOptionsRaw.Set(key, null);
                }

                existingOptionsRaw = new OrderedMap<string, object?>();
                existingOptionsRaw.Set("compilerOptions", compilerOptionsRaw);
            }

            (ParsedProjectCommandLine? parsed, Diagnostic[] entryErrors) =
                ProjectLoader.GetParsedCommandLineOfConfigFile(
                    configFileName,
                    existingOptions,
                    existingOptionsRaw,
                    host,
                    null);

            using Stream stdout = Console.OpenStandardOutput();
            using (var writer = new Utf8JsonWriter(stdout, new JsonWriterOptions
            {
                Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
                Indented = false,
            }))
            {
                WriteSnapshot(writer, parsed, entryErrors, configFileName, root, fs.CaseSensitivity());
            }

            stdout.WriteByte((byte)'\n');
            stdout.Flush();
            return 0;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine("project-corpus-csharp-probe: " + exception.Message);
            return 2;
        }
    }

    private static ProbeArguments ParseArguments(string[] args)
    {
        string? root = null;
        string? config = null;
        bool existingOptions = false;
        var commandLine = new List<string>();
        var rawNullOptions = new List<string>();
        for (int index = 0; index < args.Length; index++)
        {
            switch (args[index])
            {
                case "--root" when index + 1 < args.Length && root is null:
                    root = args[++index];
                    break;
                case "--config" when index + 1 < args.Length && config is null:
                    config = args[++index];
                    break;
                case "--existing-options":
                    existingOptions = true;
                    break;
                case "--command-line" when index + 1 < args.Length:
                    commandLine.Add(args[++index]);
                    break;
                case "--raw-null-option" when index + 1 < args.Length:
                    rawNullOptions.Add(args[++index]);
                    break;
                default:
                    throw new ArgumentException(
                        "Usage: ProjectCorpusProbe --root <directory> --config <project-relative-config> [--existing-options] [--command-line <arg>]... [--raw-null-option <name>]...");
            }
        }

        return new ProbeArguments(
            root ?? throw new ArgumentException("Missing --root."),
            config ?? throw new ArgumentException("Missing --config."),
            existingOptions,
            commandLine.ToArray(),
            rawNullOptions.ToArray());
    }

    private static void WriteSnapshot(
        Utf8JsonWriter writer,
        ParsedProjectCommandLine? parsed,
        Diagnostic[] entryErrors,
        RootedFilePath requestedConfig,
        string root,
        CaseSensitivity caseSensitivity)
    {
        writer.WriteStartObject();
        writer.WriteNumber("schemaVersion", 1);
        writer.WriteString("config", PortableRooted(requestedConfig.AsString(), root));
        writer.WriteBoolean("commandLinePresent", parsed is not null);
        WriteStringOrNull(writer, "caseSensitivity", parsed is null ? null : CaseSensitivityText(caseSensitivity));
        WriteStringOrNull(writer, "configName", parsed is null ? null : PortableRooted(parsed.ConfigName().AsString(), root));
        WriteStringOrNull(writer, "configFileName", parsed is null ? null : PortableRooted(parsed.ConfigFileName().AsString(), root));
        WriteStringOrNull(writer, "baseDirectory", parsed is null ? null : PortableRooted(parsed.BaseDirectory.AsString(), root));

        RootedFilePath[]? fileNames = parsed?.FileNames();
        writer.WriteNumber("fileCount", fileNames?.Length ?? 0);
        if (fileNames is null)
        {
            writer.WriteNull("fileNames");
        }
        else
        {
            writer.WriteStartArray("fileNames");
            foreach (RootedFilePath fileName in fileNames)
            {
                writer.WriteStringValue(RelativeRooted(fileName.AsString(), root));
            }

            writer.WriteEndArray();
        }

        RootedFilePath[]? literalFileNames = parsed?.LiteralFileNames();
        WriteRootedFileArray(writer, "literalFileNames", literalFileNames, root, relative: true);
        writer.WriteNumber("literalFileNamesLength", parsed?.LiteralFileNamesLength ?? 0);
        WriteRootedFileArray(writer, "extendedSourceFiles", parsed?.ExtendedSourceFiles(), root, relative: false);
        writer.WriteBoolean("compileOnSave", parsed?.CompileOnSave ?? false);
        WriteProjectReferences(writer, parsed?.ProjectReferences(), root);
        WriteRootedFileArray(writer, "resolvedProjectReferencePaths", parsed?.ResolvedProjectReferencePaths(), root, relative: false);
        WriteWildcardDirectories(writer, parsed?.WildcardDirectories(), root);

        if (parsed is null)
        {
            writer.WriteNull("compilerOptions");
            writer.WriteNull("typeAcquisition");
        }
        else
        {
            WriteCompilerOptions(writer, parsed.CompilerOptions(), root);
            WriteTypeAcquisition(writer, parsed.TypeAcquisition());
        }

        WriteDiagnostics(writer, "errors", entryErrors, root);
        WriteDiagnostics(
            writer,
            "configFileParsingDiagnostics",
            parsed?.GetConfigFileParsingDiagnostics(),
            root);
        writer.WritePropertyName("raw");
        WriteRawValue(writer, parsed?.Raw);
        writer.WriteEndObject();
    }

    private static void WriteCompilerOptions(Utf8JsonWriter writer, CompilerOptions options, string root)
    {
        writer.WriteStartObject("compilerOptions");
        writer.WriteNumber("target", (int)options.Target);
        writer.WriteNumber("module", (int)options.Module);
        writer.WriteNumber("moduleResolution", (int)options.ModuleResolution);
        writer.WriteNumber("jsx", (int)options.Jsx);
        writer.WriteNumber("newLine", (int)options.NewLine);
        writer.WriteNumber("moduleDetection", (int)options.ModuleDetection);
        writer.WriteNumber("strict", (int)options.Strict);
        writer.WriteNumber("noUnusedLocals", (int)options.NoUnusedLocals);
        writer.WriteNumber("noUnusedParameters", (int)options.NoUnusedParameters);
        writer.WriteNumber("useDefineForClassFields", (int)options.UseDefineForClassFields);
        writer.WriteNumber("isolatedModules", (int)options.IsolatedModules);
        writer.WriteNumber("esModuleInterop", (int)options.ESModuleInterop);
        writer.WriteNumber("skipLibCheck", (int)options.SkipLibCheck);
        writer.WriteNumber("noEmit", (int)options.NoEmit);
        writer.WriteNumber("forceConsistentCasingInFileNames", (int)options.ForceConsistentCasingInFileNames);
        writer.WriteNumber("allowJs", (int)options.AllowJs);
        writer.WriteNumber("checkJs", (int)options.CheckJs);
        writer.WriteNumber("resolveJsonModule", (int)options.ResolveJsonModule);
        writer.WriteNumber("composite", (int)options.Composite);
        writer.WriteNumber("declaration", (int)options.Declaration);
        writer.WriteNumber("declarationMap", (int)options.DeclarationMap);
        writer.WriteNumber("sourceMap", (int)options.SourceMap);
        writer.WriteNumber("incremental", (int)options.Incremental);
        writer.WriteNumber("emitDeclarationOnly", (int)options.EmitDeclarationOnly);
        WriteStringArray(writer, "lib", options.Lib);
        WriteStringArray(writer, "types", options.Types);
        WriteStringArray(writer, "customConditions", options.CustomConditions);
        WriteStringArray(writer, "moduleSuffixes", options.ModuleSuffixes);
        WriteRootedDirectoryArray(writer, "rootDirs", options.RootDirs, root);
        WriteRootedDirectoryArray(writer, "typeRoots", options.TypeRoots, root);
        WritePaths(writer, options.Paths);
        WritePlugins(writer, options.Plugins);
        writer.WriteString("pathsBasePath", PortableRooted(options.PathsBasePath.AsString(), root));
        writer.WriteString("configFilePath", PortableRooted(options.ConfigFilePath.AsString(), root));
        writer.WriteString("outDir", PortableRooted(options.OutDir.AsString(), root));
        writer.WriteString("declarationDir", PortableRooted(options.DeclarationDir.AsString(), root));
        writer.WriteString("rootDir", PortableRooted(options.RootDir.AsString(), root));
        writer.WriteString("baseUrl", PortableRooted(options.BaseUrl.AsString(), root));
        writer.WriteString("tsBuildInfoFile", PortableRooted(options.TsBuildInfoFile.AsString(), root));
        writer.WriteString("outFile", PortableRooted(options.OutFile.AsString(), root));
        writer.WriteString("sourceRoot", PortableMaybeRooted(options.SourceRoot.AsString(), root));
        writer.WriteString("mapRoot", PortableMaybeRooted(options.MapRoot.AsString(), root));
        writer.WriteString("project", PortableRooted(options.Project.AsString(), root));
        writer.WriteString("locale", options.Locale);
        writer.WriteString("jsxFactory", options.JsxFactory);
        writer.WriteString("jsxFragmentFactory", options.JsxFragmentFactory);
        writer.WriteString("jsxImportSource", options.JsxImportSource);
        writer.WriteString("reactNamespace", options.ReactNamespace);
        writer.WriteString("ignoreDeprecations", options.IgnoreDeprecations);
        if (options.MaxNodeModuleJsDepth is int maxNodeModuleJsDepth)
        {
            writer.WriteNumber("maxNodeModuleJsDepth", maxNodeModuleJsDepth);
        }
        else
        {
            writer.WriteNull("maxNodeModuleJsDepth");
        }

        writer.WriteEndObject();
    }

    private static void WriteTypeAcquisition(Utf8JsonWriter writer, TypeAcquisition options)
    {
        writer.WriteStartObject("typeAcquisition");
        writer.WriteNumber("enable", (int)options.Enable);
        WriteStringArray(writer, "include", options.Include);
        WriteStringArray(writer, "exclude", options.Exclude);
        writer.WriteNumber("disableFilenameBasedTypeAcquisition", (int)options.DisableFilenameBasedTypeAcquisition);
        writer.WriteEndObject();
    }

    private static void WritePaths(Utf8JsonWriter writer, OrderedMap<string, string[]?>? paths)
    {
        if (paths is null)
        {
            writer.WriteNull("paths");
            return;
        }

        writer.WriteStartArray("paths");
        foreach (MapEntry<string, string[]?> entry in paths.Entries())
        {
            writer.WriteStartObject();
            writer.WriteString("pattern", entry.Key);
            WriteStringArray(writer, "targets", entry.Value);
            writer.WriteEndObject();
        }

        writer.WriteEndArray();
    }

    private static void WritePlugins(Utf8JsonWriter writer, PluginImport[]? plugins)
    {
        if (plugins is null)
        {
            writer.WriteNull("plugins");
            return;
        }

        writer.WriteStartArray("plugins");
        foreach (PluginImport plugin in plugins)
        {
            writer.WriteStringValue(plugin.Name);
        }

        writer.WriteEndArray();
    }

    private static void WriteRootedDirectoryArray(
        Utf8JsonWriter writer,
        string propertyName,
        RootedDirectoryPath[]? values,
        string root)
    {
        if (values is null)
        {
            writer.WriteNull(propertyName);
            return;
        }

        writer.WriteStartArray(propertyName);
        foreach (RootedDirectoryPath value in values)
        {
            writer.WriteStringValue(PortableRooted(value.AsString(), root));
        }

        writer.WriteEndArray();
    }

    private static void WriteRootedFileArray(
        Utf8JsonWriter writer,
        string propertyName,
        RootedFilePath[]? values,
        string root,
        bool relative)
    {
        if (values is null)
        {
            writer.WriteNull(propertyName);
            return;
        }

        writer.WriteStartArray(propertyName);
        foreach (RootedFilePath value in values)
        {
            writer.WriteStringValue(relative
                ? RelativeRooted(value.AsString(), root)
                : PortableRooted(value.AsString(), root));
        }

        writer.WriteEndArray();
    }

    private static void WriteStringArray(Utf8JsonWriter writer, string propertyName, string[]? values)
    {
        if (values is null)
        {
            writer.WriteNull(propertyName);
            return;
        }

        writer.WriteStartArray(propertyName);
        foreach (string value in values)
        {
            writer.WriteStringValue(value);
        }

        writer.WriteEndArray();
    }

    private static void WriteNormalizedStringArray(
        Utf8JsonWriter writer,
        string propertyName,
        string[]? values,
        string root)
    {
        if (values is null)
        {
            writer.WriteNull(propertyName);
            return;
        }

        writer.WriteStartArray(propertyName);
        foreach (string value in values)
        {
            writer.WriteStringValue(PortableMaybeRooted(value, root));
        }

        writer.WriteEndArray();
    }

    private static void WriteProjectReferences(
        Utf8JsonWriter writer,
        ProjectReference[]? references,
        string root)
    {
        if (references is null)
        {
            writer.WriteNull("projectReferences");
            return;
        }

        writer.WriteStartArray("projectReferences");
        foreach (ProjectReference reference in references)
        {
            writer.WriteStartObject();
            writer.WriteString("path", PortableRooted(reference.Path.AsString(), root));
            writer.WriteString("originalPath", PortableMaybeRooted(reference.OriginalPath, root));
            writer.WriteBoolean("circular", reference.Circular);
            writer.WriteEndObject();
        }

        writer.WriteEndArray();
    }

    private static void WriteWildcardDirectories(
        Utf8JsonWriter writer,
        Dictionary<RootedDirectoryPath, bool>? directories,
        string root)
    {
        if (directories is null)
        {
            writer.WriteNull("wildcardDirectories");
            return;
        }

        var records = directories
            .Select(entry => (Directory: PortableRooted(entry.Key.AsString(), root), entry.Value))
            .OrderBy(static entry => entry.Directory, StringComparer.Ordinal)
            .ToArray();
        writer.WriteStartArray("wildcardDirectories");
        foreach ((string directory, bool recursive) in records)
        {
            writer.WriteStartObject();
            writer.WriteString("directory", directory);
            writer.WriteBoolean("recursive", recursive);
            writer.WriteEndObject();
        }

        writer.WriteEndArray();
    }

    private static void WriteDiagnostics(
        Utf8JsonWriter writer,
        string propertyName,
        Diagnostic[]? diagnostics,
        string root)
    {
        if (diagnostics is null)
        {
            writer.WriteNull(propertyName);
            return;
        }

        writer.WriteStartArray(propertyName);
        foreach (Diagnostic diagnostic in diagnostics)
        {
            writer.WriteStartObject();
            if (diagnostic.File() is SourceFile file)
            {
                writer.WriteString("file", PortableRooted(file.FileName.AsString(), root));
            }
            else
            {
                writer.WriteNull("file");
            }

            writer.WriteNumber("code", diagnostic.Code());
            writer.WriteNumber("pos", diagnostic.Pos());
            writer.WriteNumber("len", diagnostic.Len());
            writer.WriteNumber("category", (int)diagnostic.Category());
            writer.WriteString("messageKey", diagnostic.MessageKey().Value);
            WriteNormalizedStringArray(writer, "args", diagnostic.MessageArgs(), root);
            writer.WriteEndObject();
        }

        writer.WriteEndArray();
    }

    private static void WriteRawValue(Utf8JsonWriter writer, object? value)
    {
        switch (value)
        {
            case null:
                writer.WriteNullValue();
                return;
            case string text:
                writer.WriteStringValue(text);
                return;
            case bool boolean:
                writer.WriteBooleanValue(boolean);
                return;
            case double number:
                writer.WriteNumberValue(number);
                return;
            case int integer:
                writer.WriteNumberValue(integer);
                return;
            case long longInteger:
                writer.WriteNumberValue(longInteger);
                return;
            case OrderedMap<string, object?> map:
                writer.WriteStartObject();
                foreach (MapEntry<string, object?> entry in map.Entries())
                {
                    writer.WritePropertyName(entry.Key);
                    WriteRawValue(writer, entry.Value);
                }

                writer.WriteEndObject();
                return;
            case string[] stringArray:
                writer.WriteStartArray();
                foreach (string item in stringArray)
                {
                    writer.WriteStringValue(item);
                }

                writer.WriteEndArray();
                return;
            case object?[] array:
                writer.WriteStartArray();
                foreach (object? item in array)
                {
                    WriteRawValue(writer, item);
                }

                writer.WriteEndArray();
                return;
            default:
                throw new InvalidOperationException("Unsupported raw JSON value type: " + value.GetType().FullName);
        }
    }

    private static void WriteStringOrNull(Utf8JsonWriter writer, string propertyName, string? value)
    {
        if (value is null)
        {
            writer.WriteNull(propertyName);
        }
        else
        {
            writer.WriteString(propertyName, value);
        }
    }

    private static string CaseSensitivityText(CaseSensitivity caseSensitivity)
    {
        return caseSensitivity.IsCaseSensitive() ? "case-sensitive" : "case-insensitive";
    }

    private static string PortableRooted(string value, string root)
    {
        if (value.Length == 0)
        {
            return string.Empty;
        }

        string normalized = value.Replace('\\', '/');
        string normalizedRoot = root.Replace('\\', '/').TrimEnd('/');
        if (normalized.Equals(normalizedRoot, StringComparison.OrdinalIgnoreCase))
        {
            return "<ROOT>";
        }

        string prefix = normalizedRoot + "/";
        if (normalized.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            return "<ROOT>" + normalized[normalizedRoot.Length..];
        }

        return "<OUTSIDE>";
    }

    private static string PortableMaybeRooted(string value, string root)
    {
        if (value.Length == 0)
        {
            return string.Empty;
        }

        string normalized = value.Replace('\\', '/');
        if (TsPathUtil.GetRootLength(normalized) > 0)
        {
            return PortableRooted(normalized, root);
        }

        string normalizedRoot = root.Replace('\\', '/').TrimEnd('/');
        if (normalizedRoot.Length == 0)
        {
            return normalized;
        }

        int index;
        while ((index = normalized.IndexOf(normalizedRoot, StringComparison.OrdinalIgnoreCase)) >= 0)
        {
            normalized = normalized[..index] + "<ROOT>" + normalized[(index + normalizedRoot.Length)..];
        }

        return normalized;
    }

    private static string RelativeRooted(string value, string root)
    {
        string normalized = value.Replace('\\', '/');
        string normalizedRoot = root.Replace('\\', '/').TrimEnd('/');
        if (normalized.Equals(normalizedRoot, StringComparison.OrdinalIgnoreCase))
        {
            return ".";
        }

        string prefix = normalizedRoot + "/";
        if (normalized.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            return normalized[prefix.Length..];
        }

        return "<OUTSIDE>";
    }
}
