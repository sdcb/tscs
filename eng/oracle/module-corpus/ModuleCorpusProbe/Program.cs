// Apache-2.0 modifications of microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Real-project probe using ProjectLoader, Parser, and DefaultResolver over the
// OS-backed virtual file system. All offsets are internal UTF-8 byte offsets.

using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using TypeScriptCS.Ast;
using TypeScriptCS.Collections;
using TypeScriptCS.Core;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.Module;
using TypeScriptCS.PackageJson;
using TypeScriptCS.Parser;
using TypeScriptCS.Scanner;
using TypeScriptCS.TsOptions.Config;
using TypeScriptCS.TsOptions.Projects;
using TypeScriptCS.TsPath;
using TypeScriptCS.Vfs;
using TypeScriptCS.Vfs.OsVfs;
using AstApi = TypeScriptCS.Ast.Ast;
using ParserApi = TypeScriptCS.Parser.Parser;
using TsPathApi = TypeScriptCS.TsPath.TsPath;

namespace TypeScriptCS.ModuleCorpusProbe;

internal static class Program
{
    private static readonly string[] NodeModulePackageJsonTypeSuppressedExtensions =
    [
        TsPathApi.ExtensionMts,
        TsPathApi.ExtensionCts,
        TsPathApi.ExtensionMjs,
        TsPathApi.ExtensionCjs,
    ];

    private static readonly string[] NodeModuleEsmExtensions =
    [
        TsPathApi.ExtensionDmts,
        TsPathApi.ExtensionMts,
        TsPathApi.ExtensionMjs,
    ];

    private static readonly string[] NodeModuleCommonJsExtensions =
    [
        TsPathApi.ExtensionDcts,
        TsPathApi.ExtensionCts,
        TsPathApi.ExtensionCjs,
    ];

    private static readonly string[] NodeModulePackageAwareExtensions =
    [
        TsPathApi.ExtensionDts,
        TsPathApi.ExtensionTs,
        TsPathApi.ExtensionTsx,
        TsPathApi.ExtensionJs,
        TsPathApi.ExtensionJsx,
    ];

    private static int Main(string[] args)
    {
        try
        {
            (string rootArgument, string configArgument) = ParseArguments(args);
            string normalizedRoot = TsPathApi.NormalizeSlashes(rootArgument).TrimEnd('/');
            RootedDirectoryPath rootDirectory = TsPathApi.RootedDirectoryPathFromAbsolute(normalizedRoot);
            RootedFilePath configFileName = rootDirectory.ResolveFile(configArgument);
            string root = rootDirectory.AsString().TrimEnd('/');

            FS fs = OsVfs.FS();
            var parseHost = new DefaultParseConfigHost(fs);
            (ParsedProjectCommandLine? parsed, Diagnostic[] entryErrors) =
                ProjectLoader.GetParsedCommandLineOfConfigFile(configFileName, parseHost);
            Snapshot snapshot = BuildSnapshot(parsed, entryErrors, root, fs);

            using Stream stdout = Console.OpenStandardOutput();
            using (var writer = new Utf8JsonWriter(stdout, new JsonWriterOptions
            {
                Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
                Indented = false,
            }))
            {
                WriteSnapshot(writer, snapshot);
            }

            stdout.WriteByte((byte)'\n');
            stdout.Flush();
            return 0;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine("module-corpus-csharp-probe: " + exception.Message);
            return 2;
        }
    }

    private static (string Root, string Config) ParseArguments(string[] args)
    {
        string? root = null;
        string? config = null;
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
                default:
                    throw new ArgumentException(
                        "Usage: ModuleCorpusProbe --root <directory> --config <project-relative-config>");
            }
        }

        return (
            root ?? throw new ArgumentException("Missing --root."),
            config ?? throw new ArgumentException("Missing --config."));
    }

    private static Snapshot BuildSnapshot(
        ParsedProjectCommandLine? parsed,
        Diagnostic[] entryErrors,
        string root,
        FS fs)
    {
        var snapshot = new Snapshot
        {
            SchemaVersion = 1,
            CaseSensitivity = fs.CaseSensitivity().IsCaseSensitive()
                ? "case-sensitive"
                : "case-insensitive",
            ProjectLoaded = parsed is not null,
            EntryErrorCount = entryErrors.Length,
            Files = [],
        };
        if (parsed is null)
        {
            return snapshot;
        }

        CompilerOptions options = parsed.CompilerOptions();
        snapshot.CompilerOptions = CollectCompilerOptions(options, root);
        RootedFilePath[] fileNames = parsed.FileNames();
        snapshot.FileCount = fileNames.Length;
        var resolutionHost = new CorpusResolutionHost(fs, parsed.BaseDirectory);
        DefaultResolver resolver = DefaultResolver.NewResolver(new ResolverOptions
        {
            Host = resolutionHost,
            CompilerOptions = options,
        });
        foreach (RootedFilePath fileName in fileNames)
        {
            FileRecord record = BuildFileRecord(fileName, root, resolutionHost, resolver, fs);
            snapshot.Files.Add(record);
            foreach (ImportRecord import in record.Imports)
            {
                snapshot.ImportCount++;
                if (import.Resolved)
                {
                    snapshot.ResolvedCount++;
                }
                else
                {
                    snapshot.UnresolvedCount++;
                }
            }
        }

        return snapshot;
    }

    private static FileRecord BuildFileRecord(
        RootedFilePath fileName,
        string root,
        CorpusResolutionHost host,
        DefaultResolver resolver,
        FS fs)
    {
        string relativeFile = RelativeRooted(fileName.AsString(), root);
        try
        {
            byte[] sourceBytes = File.ReadAllBytes(fileName.AsString());
            string sourceText = ScannerUTF8.Decode(sourceBytes);
            ScriptKind scriptKind = GetScriptKindFromFileName(fileName.BaseName());
            if (scriptKind == ScriptKind.Unknown)
            {
                return new FileRecord
                {
                    File = relativeFile,
                    OK = false,
                    ErrorKind = "unsupported_script_kind",
                    ErrorMessage = "unsupported script extension for " + fileName.BaseName(),
                };
            }

            CompilerOptions options = resolver.GetResolutionData().CompilerOptions;
            SourceFileMetaData metadata = LoadSourceFileMetaData(fileName, options, host, resolver);
            var parseOptions = new SourceFileParseOptions
            {
                FileName = fileName,
                PathKey = fs.CaseSensitivity().PathKey(fileName.AsPath()),
                ExternalModuleIndicatorOptions = AstApi.GetExternalModuleIndicatorOptions(
                    fileName,
                    options,
                    metadata),
            };
            SourceFile source = ParserApi.ParseSourceFile(parseOptions, sourceText, scriptKind);
            return new FileRecord
            {
                File = relativeFile,
                ScriptKind = (int)scriptKind,
                OK = true,
                Imports = CollectImports(source, fileName, options, metadata, root, resolver),
            };
        }
        catch (Exception exception)
        {
            return new FileRecord
            {
                File = relativeFile,
                OK = false,
                ErrorKind = exception is NotSupportedException ? "not_supported" : "exception",
                ErrorType = exception.GetType().FullName ?? exception.GetType().Name,
                ErrorMessage = SanitizeMessage(exception.Message, root),
            };
        }
    }

    private static ScriptKind GetScriptKindFromFileName(string baseName)
    {
        int dot = baseName.LastIndexOf('.');
        string extension = (dot >= 0 ? baseName[dot..] : string.Empty).ToLowerInvariant();
        return extension switch
        {
            ".js" or ".cjs" or ".mjs" => ScriptKind.JS,
            ".jsx" => ScriptKind.JSX,
            ".ts" or ".cts" or ".mts" => ScriptKind.TS,
            ".tsx" => ScriptKind.TSX,
            ".json" => ScriptKind.JSON,
            _ => ScriptKind.Unknown,
        };
    }

    private static SourceFileMetaData LoadSourceFileMetaData(
        RootedFilePath fileName,
        CompilerOptions options,
        CorpusResolutionHost host,
        DefaultResolver resolver)
    {
        DefaultResolver metadataResolver = resolver.GetResolutionData().NewResolver(host);
        InfoCacheEntry? packageScope = metadataResolver.GetPackageScopeForPath(fileName.Directory());
        ModuleResolutionKind moduleResolution = options.GetModuleResolutionKind();
        string packageJsonType = string.Empty;
        RootedDirectoryPath packageJsonDirectory = default;
        if (packageScope is not null && packageScope.Exists() && packageScope.Contents is not null)
        {
            packageJsonDirectory = packageScope.PackageDirectory.AsDirectoryPath();
            (string value, bool ok) = packageScope.Contents.Type.GetValue();
            if (ok &&
                ((!fileName.ExtensionIsOneOf(NodeModulePackageJsonTypeSuppressedExtensions) &&
                    (int)ModuleResolutionKind.Node16 <= (int)moduleResolution &&
                    (int)moduleResolution <= (int)ModuleResolutionKind.NodeNext) ||
                    fileName.ContainsLowercaseDirectorySequence("/node_modules/")))
            {
                packageJsonType = value;
            }
        }

        return new SourceFileMetaData
        {
            PackageJsonType = packageJsonType,
            PackageJsonDirectory = packageJsonDirectory,
            ImpliedNodeFormat = GetImpliedNodeFormatForFile(fileName, packageJsonType),
        };
    }

    private static ModuleKind GetImpliedNodeFormatForFile(
        RootedFilePath fileName,
        string packageJsonType)
    {
        if (fileName.ExtensionIsOneOf(NodeModuleEsmExtensions))
        {
            return ModuleKind.ESNext;
        }

        if (fileName.ExtensionIsOneOf(NodeModuleCommonJsExtensions))
        {
            return ModuleKind.CommonJS;
        }

        if (fileName.ExtensionIsOneOf(NodeModulePackageAwareExtensions))
        {
            return packageJsonType == "module" ? ModuleKind.ESNext : ModuleKind.CommonJS;
        }

        return ModuleKind.None;
    }

    private static ModuleKind GetEmitModuleFormatOfFile(
        RootedFilePath fileName,
        CompilerOptions options,
        SourceFileMetaData metadata)
    {
        ModuleKind result = AstApi.GetImpliedNodeFormatForEmitWorker(
            fileName,
            options.GetEmitModuleKind(),
            metadata);
        return result != ModuleKind.None ? result : options.GetEmitModuleKind();
    }

    private static bool ImportSyntaxAffectsModuleResolution(CompilerOptions options)
    {
        ModuleResolutionKind moduleResolution = options.GetModuleResolutionKind();
        return ((int)ModuleResolutionKind.Node16 <= (int)moduleResolution &&
                (int)moduleResolution <= (int)ModuleResolutionKind.NodeNext) ||
            options.GetResolvePackageJsonExports() ||
            options.GetResolvePackageJsonImports();
    }

    private static List<ImportRecord> CollectImports(
        SourceFile source,
        RootedFilePath fileName,
        CompilerOptions options,
        SourceFileMetaData metadata,
        string root,
        DefaultResolver resolver)
    {
        var records = new List<ImportRecord>();
        Node[]? statements = source.Statements?.Nodes;
        if (statements is null)
        {
            return records;
        }

        foreach (Node statement in statements)
        {
            if (statement is null)
            {
                continue;
            }

            Node? specifier;
            bool isTypeOnly = false;
            bool importEquals = false;
            ModuleKind overrideMode = ModuleKind.None;
            bool overrideOk = false;
            switch (statement.Kind)
            {
                case Kind.ImportDeclaration:
                case Kind.JSImportDeclaration:
                {
                    var declaration = (ImportDeclaration)statement;
                    specifier = declaration.ModuleSpecifier;
                    if (declaration.ImportClause is ImportClause clause)
                    {
                        isTypeOnly = clause.PhaseModifier == Kind.TypeKeyword;
                    }

                    (overrideMode, overrideOk) = GetResolutionModeOverride(declaration.Attributes);
                    break;
                }
                case Kind.ExportDeclaration:
                {
                    var declaration = (ExportDeclaration)statement;
                    specifier = declaration.ModuleSpecifier;
                    isTypeOnly = declaration.IsTypeOnly;
                    (overrideMode, overrideOk) = GetResolutionModeOverride(declaration.Attributes);
                    break;
                }
                case Kind.ImportEqualsDeclaration:
                {
                    var declaration = (ImportEqualsDeclaration)statement;
                    isTypeOnly = declaration.IsTypeOnly;
                    importEquals = true;
                    specifier = declaration.ModuleReference is ExternalModuleReference reference
                        ? reference.Expression
                        : null;
                    break;
                }
                default:
                    continue;
            }

            if (specifier is not StringLiteral literal || literal.Text.Length == 0)
            {
                continue;
            }

            string moduleName = literal.Text;
            bool affectsResolution = ImportSyntaxAffectsModuleResolution(options);
            ModuleKind resolutionMode = ModuleKind.None;
            if (importEquals)
            {
                if (affectsResolution)
                {
                    resolutionMode = ModuleKind.CommonJS;
                }
            }
            else if (isTypeOnly && overrideOk)
            {
                resolutionMode = overrideMode;
            }
            else if (affectsResolution)
            {
                resolutionMode = GetEmitModuleFormatOfFile(fileName, options, metadata);
            }

            var record = new ImportRecord
            {
                Index = records.Count,
                StatementKind = (int)statement.Kind,
                StatementPos = statement.Pos(),
                StatementEnd = statement.End(),
                ModuleName = moduleName,
                Pos = literal.Pos(),
                End = literal.End(),
                IsTypeOnly = isTypeOnly,
                ResolutionMode = (int)resolutionMode,
                ResolutionOk = true,
            };

            ResolvedModule? resolved = null;
            try
            {
                (ResolvedModule? result, DiagAndArgs[]? trace, Exception? error) =
                    resolver.ResolveModuleName(moduleName, fileName, resolutionMode, redirectedReference: null);
                record.TraceCount = trace?.Length ?? 0;
                if (error is not null)
                {
                    record.ResolutionOk = false;
                    record.ResolutionErrorKind = "error";
                    record.ResolutionErrorType = error.GetType().FullName ?? error.GetType().Name;
                    record.ResolutionErrorMessage = SanitizeMessage(error.Message, root);
                }

                resolved = result;
            }
            catch (Exception exception)
            {
                record.ResolutionOk = false;
                record.ResolutionErrorKind = exception is NotSupportedException ? "not_supported" : "exception";
                record.ResolutionErrorType = exception.GetType().FullName ?? exception.GetType().Name;
                record.ResolutionErrorMessage = SanitizeMessage(exception.Message, root);
            }

            PackageId packageId = default;
            if (resolved is not null)
            {
                record.Resolved = resolved.IsResolved();
                record.ResolvedFileName = PortableRooted(resolved.ResolvedFileName.AsString(), root);
                record.ResolvedPath = PortableRooted(resolved.ResolvedPath.AsString(), root);
                record.OriginalPath = PortableRooted(resolved.OriginalPath.AsString(), root);
                record.Extension = resolved.Extension;
                record.ResolvedUsingTsExtension = resolved.ResolvedUsingTsExtension;
                record.ResolvedUsingExtraExtensions = resolved.ResolvedUsingExtraExtensions;
                record.IsExternalLibraryImport = resolved.IsExternalLibraryImport;
                record.IsCustomResolution = resolved.IsCustomResolution;
                packageId = resolved.PackageId;
                record.AlternateResult = PortableRooted(resolved.AlternateResult.AsString(), root);
                record.UnclaimedContentMapperFile = PortableRooted(
                    resolved.UnclaimedContentMapperFile.AsString(),
                    root);
                record.ResolutionDiagnostics = CollectDiagnostics(resolved.ResolutionDiagnostics);
            }

            record.PackageId = new PackageIdRecord
            {
                Name = packageId.Name,
                SubModuleName = packageId.SubModuleName,
                Version = packageId.Version,
                PeerDependencies = packageId.PeerDependencies,
                Text = packageId.ToString(),
            };
            records.Add(record);
        }

        return records;
    }

    private static (ModuleKind Mode, bool Ok) GetResolutionModeOverride(Node? attributesNode)
    {
        if (attributesNode is not ImportAttributes attributes)
        {
            return (ModuleKind.None, false);
        }

        Node[]? entries = attributes.Attributes?.Nodes;
        if (entries is null)
        {
            return (ModuleKind.None, false);
        }

        foreach (Node entry in entries)
        {
            if (entry is not ImportAttribute attribute)
            {
                continue;
            }

            string? name = attribute.Name switch
            {
                StringLiteral literal => literal.Text,
                Identifier identifier => identifier.Text,
                _ => null,
            };
            if (!string.Equals(name, "resolution-mode", StringComparison.Ordinal))
            {
                continue;
            }

            string? value = attribute.Value switch
            {
                StringLiteral literal => literal.Text,
                NoSubstitutionTemplateLiteral literal => literal.Text,
                _ => null,
            };
            if (value == "import")
            {
                return (ModuleKind.ESNext, true);
            }

            if (value == "require")
            {
                return (ModuleKind.CommonJS, true);
            }

            return (ModuleKind.None, false);
        }

        return (ModuleKind.None, false);
    }

    private static List<DiagnosticRecord> CollectDiagnostics(Diagnostic[]? items)
    {
        var records = new List<DiagnosticRecord>(items?.Length ?? 0);
        if (items is null)
        {
            return records;
        }

        foreach (Diagnostic item in items)
        {
            if (item is null)
            {
                continue;
            }

            records.Add(new DiagnosticRecord
            {
                Code = item.Code(),
                Pos = item.Pos(),
                End = item.End(),
                Category = (int)item.Category(),
                Source = item.Source(),
                MessageKey = item.MessageKey().Value,
                Message = item.Localize(null),
            });
        }

        return records;
    }

    private static CompilerOptionsRecord CollectCompilerOptions(CompilerOptions options, string root)
    {
        return new CompilerOptionsRecord
        {
            Target = (int)options.Target,
            Module = (int)options.Module,
            ModuleResolution = (int)options.ModuleResolution,
            AllowJs = (int)options.AllowJs,
            CheckJs = (int)options.CheckJs,
            ResolveJsonModule = (int)options.ResolveJsonModule,
            ModuleDetection = (int)options.ModuleDetection,
            Jsx = (int)options.Jsx,
            AllowImportingTsExtensions = (int)options.AllowImportingTsExtensions,
            RewriteRelativeImportExtensions = (int)options.RewriteRelativeImportExtensions,
            PreserveSymlinks = (int)options.PreserveSymlinks,
            NoDtsResolution = (int)options.NoDtsResolution,
            ResolvePackageJsonExports = (int)options.ResolvePackageJsonExports,
            ResolvePackageJsonImports = (int)options.ResolvePackageJsonImports,
            VerbatimModuleSyntax = (int)options.VerbatimModuleSyntax,
            TraceResolution = (int)options.TraceResolution,
            CustomConditions = options.CustomConditions,
            ModuleSuffixes = options.ModuleSuffixes,
            RootDirs = options.RootDirs?.Select(value => PortableRooted(value.AsString(), root)).ToArray(),
            TypeRoots = options.TypeRoots?.Select(value => PortableRooted(value.AsString(), root)).ToArray(),
            Paths = options.Paths?.Entries()
                .Select(entry => new PathMappingRecord
                {
                    Pattern = entry.Key,
                    Targets = entry.Value,
                })
                .ToList(),
            BaseUrl = PortableRooted(options.BaseUrl.AsString(), root),
            PathsBasePath = PortableRooted(options.PathsBasePath.AsString(), root),
            ConfigFilePath = PortableRooted(options.ConfigFilePath.AsString(), root),
        };
    }

    private static void WriteSnapshot(Utf8JsonWriter writer, Snapshot snapshot)
    {
        writer.WriteStartObject();
        writer.WriteNumber("schemaVersion", snapshot.SchemaVersion);
        writer.WriteString("caseSensitivity", snapshot.CaseSensitivity);
        writer.WriteBoolean("projectLoaded", snapshot.ProjectLoaded);
        writer.WriteNumber("entryErrorCount", snapshot.EntryErrorCount);
        WriteCompilerOptions(writer, snapshot.CompilerOptions);
        writer.WriteNumber("fileCount", snapshot.FileCount);
        writer.WriteNumber("importCount", snapshot.ImportCount);
        writer.WriteNumber("resolvedCount", snapshot.ResolvedCount);
        writer.WriteNumber("unresolvedCount", snapshot.UnresolvedCount);
        writer.WriteStartArray("files");
        foreach (FileRecord file in snapshot.Files)
        {
            WriteFile(writer, file);
        }

        writer.WriteEndArray();
        writer.WriteEndObject();
    }

    private static void WriteCompilerOptions(Utf8JsonWriter writer, CompilerOptionsRecord? options)
    {
        if (options is null)
        {
            writer.WriteNull("compilerOptions");
            return;
        }

        writer.WriteStartObject("compilerOptions");
        writer.WriteNumber("target", options.Target);
        writer.WriteNumber("module", options.Module);
        writer.WriteNumber("moduleResolution", options.ModuleResolution);
        writer.WriteNumber("allowJs", options.AllowJs);
        writer.WriteNumber("checkJs", options.CheckJs);
        writer.WriteNumber("resolveJsonModule", options.ResolveJsonModule);
        writer.WriteNumber("moduleDetection", options.ModuleDetection);
        writer.WriteNumber("jsx", options.Jsx);
        writer.WriteNumber("allowImportingTsExtensions", options.AllowImportingTsExtensions);
        writer.WriteNumber("rewriteRelativeImportExtensions", options.RewriteRelativeImportExtensions);
        writer.WriteNumber("preserveSymlinks", options.PreserveSymlinks);
        writer.WriteNumber("noDtsResolution", options.NoDtsResolution);
        writer.WriteNumber("resolvePackageJsonExports", options.ResolvePackageJsonExports);
        writer.WriteNumber("resolvePackageJsonImports", options.ResolvePackageJsonImports);
        writer.WriteNumber("verbatimModuleSyntax", options.VerbatimModuleSyntax);
        writer.WriteNumber("traceResolution", options.TraceResolution);
        WriteNullableStringArray(writer, "customConditions", options.CustomConditions);
        WriteNullableStringArray(writer, "moduleSuffixes", options.ModuleSuffixes);
        WriteNullableStringArray(writer, "rootDirs", options.RootDirs);
        WriteNullableStringArray(writer, "typeRoots", options.TypeRoots);
        if (options.Paths is null)
        {
            writer.WriteNull("paths");
        }
        else
        {
            writer.WriteStartArray("paths");
            foreach (PathMappingRecord mapping in options.Paths)
            {
                writer.WriteStartObject();
                writer.WriteString("pattern", mapping.Pattern);
                WriteNullableStringArray(writer, "targets", mapping.Targets);
                writer.WriteEndObject();
            }

            writer.WriteEndArray();
        }

        writer.WriteString("baseUrl", options.BaseUrl);
        writer.WriteString("pathsBasePath", options.PathsBasePath);
        writer.WriteString("configFilePath", options.ConfigFilePath);
        writer.WriteEndObject();
    }

    private static void WriteFile(Utf8JsonWriter writer, FileRecord file)
    {
        writer.WriteStartObject();
        writer.WriteString("file", file.File);
        writer.WriteNumber("scriptKind", file.ScriptKind);
        writer.WriteBoolean("ok", file.OK);
        writer.WriteString("errorKind", file.ErrorKind);
        writer.WriteString("errorType", file.ErrorType);
        writer.WriteString("errorMessage", file.ErrorMessage);
        writer.WriteStartArray("imports");
        foreach (ImportRecord import in file.Imports)
        {
            WriteImport(writer, import);
        }

        writer.WriteEndArray();
        writer.WriteEndObject();
    }

    private static void WriteImport(Utf8JsonWriter writer, ImportRecord import)
    {
        writer.WriteStartObject();
        writer.WriteNumber("index", import.Index);
        writer.WriteNumber("statementKind", import.StatementKind);
        writer.WriteNumber("statementPos", import.StatementPos);
        writer.WriteNumber("statementEnd", import.StatementEnd);
        writer.WriteString("moduleName", import.ModuleName);
        writer.WriteNumber("pos", import.Pos);
        writer.WriteNumber("end", import.End);
        writer.WriteBoolean("isTypeOnly", import.IsTypeOnly);
        writer.WriteNumber("resolutionMode", import.ResolutionMode);
        writer.WriteBoolean("resolutionOk", import.ResolutionOk);
        writer.WriteString("resolutionErrorKind", import.ResolutionErrorKind);
        writer.WriteString("resolutionErrorType", import.ResolutionErrorType);
        writer.WriteString("resolutionErrorMessage", import.ResolutionErrorMessage);
        writer.WriteBoolean("resolved", import.Resolved);
        writer.WriteString("resolvedFileName", import.ResolvedFileName);
        writer.WriteString("resolvedPath", import.ResolvedPath);
        writer.WriteString("originalPath", import.OriginalPath);
        writer.WriteString("extension", import.Extension);
        writer.WriteBoolean("resolvedUsingTsExtension", import.ResolvedUsingTsExtension);
        writer.WriteBoolean("resolvedUsingExtraExtensions", import.ResolvedUsingExtraExtensions);
        writer.WriteBoolean("isExternalLibraryImport", import.IsExternalLibraryImport);
        writer.WriteBoolean("isCustomResolution", import.IsCustomResolution);
        writer.WriteStartObject("packageId");
        writer.WriteString("name", import.PackageId.Name);
        writer.WriteString("subModuleName", import.PackageId.SubModuleName);
        writer.WriteString("version", import.PackageId.Version);
        writer.WriteString("peerDependencies", import.PackageId.PeerDependencies);
        writer.WriteString("text", import.PackageId.Text);
        writer.WriteEndObject();
        writer.WriteString("alternateResult", import.AlternateResult);
        writer.WriteString("unclaimedContentMapperFile", import.UnclaimedContentMapperFile);
        writer.WriteStartArray("resolutionDiagnostics");
        foreach (DiagnosticRecord diagnostic in import.ResolutionDiagnostics)
        {
            writer.WriteStartObject();
            writer.WriteNumber("code", diagnostic.Code);
            writer.WriteNumber("pos", diagnostic.Pos);
            writer.WriteNumber("end", diagnostic.End);
            writer.WriteNumber("category", diagnostic.Category);
            writer.WriteString("source", diagnostic.Source);
            writer.WriteString("messageKey", diagnostic.MessageKey);
            writer.WriteString("message", diagnostic.Message);
            writer.WriteEndObject();
        }

        writer.WriteEndArray();
        writer.WriteNumber("traceCount", import.TraceCount);
        writer.WriteEndObject();
    }

    private static void WriteNullableStringArray(Utf8JsonWriter writer, string name, string[]? values)
    {
        if (values is null)
        {
            writer.WriteNull(name);
            return;
        }

        writer.WriteStartArray(name);
        foreach (string value in values)
        {
            writer.WriteStringValue(value);
        }

        writer.WriteEndArray();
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

    private static string SanitizeMessage(string message, string root)
    {
        message = message.Replace(root, "<ROOT>", StringComparison.Ordinal);
        string normalizedRoot = root.Replace('\\', '/').TrimEnd('/');
        message = message.Replace(normalizedRoot, "<ROOT>", StringComparison.Ordinal);
        return message;
    }

    private sealed class CorpusResolutionHost : ResolutionHost
    {
        private readonly FS _fs;
        private readonly RootedDirectoryPath _currentDirectory;

        internal CorpusResolutionHost(FS fs, RootedDirectoryPath currentDirectory)
        {
            _fs = fs;
            _currentDirectory = currentDirectory;
        }

        public FS FS() => _fs;

        public RootedDirectoryPath GetCurrentDirectory() => _currentDirectory;
    }

    private sealed class Snapshot
    {
        internal int SchemaVersion { get; init; }
        internal string CaseSensitivity { get; init; } = string.Empty;
        internal bool ProjectLoaded { get; init; }
        internal int EntryErrorCount { get; init; }
        internal CompilerOptionsRecord? CompilerOptions { get; set; }
        internal int FileCount { get; set; }
        internal int ImportCount { get; set; }
        internal int ResolvedCount { get; set; }
        internal int UnresolvedCount { get; set; }
        internal List<FileRecord> Files { get; init; } = [];
    }

    private sealed class CompilerOptionsRecord
    {
        internal int Target { get; init; }
        internal int Module { get; init; }
        internal int ModuleResolution { get; init; }
        internal int AllowJs { get; init; }
        internal int CheckJs { get; init; }
        internal int ResolveJsonModule { get; init; }
        internal int ModuleDetection { get; init; }
        internal int Jsx { get; init; }
        internal int AllowImportingTsExtensions { get; init; }
        internal int RewriteRelativeImportExtensions { get; init; }
        internal int PreserveSymlinks { get; init; }
        internal int NoDtsResolution { get; init; }
        internal int ResolvePackageJsonExports { get; init; }
        internal int ResolvePackageJsonImports { get; init; }
        internal int VerbatimModuleSyntax { get; init; }
        internal int TraceResolution { get; init; }
        internal string[]? CustomConditions { get; init; }
        internal string[]? ModuleSuffixes { get; init; }
        internal string[]? RootDirs { get; init; }
        internal string[]? TypeRoots { get; init; }
        internal List<PathMappingRecord>? Paths { get; init; }
        internal string BaseUrl { get; init; } = string.Empty;
        internal string PathsBasePath { get; init; } = string.Empty;
        internal string ConfigFilePath { get; init; } = string.Empty;
    }

    private sealed class PathMappingRecord
    {
        internal string Pattern { get; init; } = string.Empty;
        internal string[]? Targets { get; init; }
    }

    private sealed class FileRecord
    {
        internal string File { get; init; } = string.Empty;
        internal int ScriptKind { get; init; }
        internal bool OK { get; init; }
        internal string ErrorKind { get; init; } = string.Empty;
        internal string ErrorType { get; init; } = string.Empty;
        internal string ErrorMessage { get; init; } = string.Empty;
        internal List<ImportRecord> Imports { get; init; } = [];
    }

    private sealed class ImportRecord
    {
        internal int Index { get; init; }
        internal int StatementKind { get; init; }
        internal int StatementPos { get; init; }
        internal int StatementEnd { get; init; }
        internal string ModuleName { get; init; } = string.Empty;
        internal int Pos { get; init; }
        internal int End { get; init; }
        internal bool IsTypeOnly { get; init; }
        internal int ResolutionMode { get; init; }
        internal bool ResolutionOk { get; set; } = true;
        internal string ResolutionErrorKind { get; set; } = string.Empty;
        internal string ResolutionErrorType { get; set; } = string.Empty;
        internal string ResolutionErrorMessage { get; set; } = string.Empty;
        internal bool Resolved { get; set; }
        internal string ResolvedFileName { get; set; } = string.Empty;
        internal string ResolvedPath { get; set; } = string.Empty;
        internal string OriginalPath { get; set; } = string.Empty;
        internal string Extension { get; set; } = string.Empty;
        internal bool ResolvedUsingTsExtension { get; set; }
        internal bool ResolvedUsingExtraExtensions { get; set; }
        internal bool IsExternalLibraryImport { get; set; }
        internal bool IsCustomResolution { get; set; }
        internal PackageIdRecord PackageId { get; set; } = new();
        internal string AlternateResult { get; set; } = string.Empty;
        internal string UnclaimedContentMapperFile { get; set; } = string.Empty;
        internal List<DiagnosticRecord> ResolutionDiagnostics { get; set; } = [];
        internal int TraceCount { get; set; }
    }

    private sealed class PackageIdRecord
    {
        internal string Name { get; init; } = string.Empty;
        internal string SubModuleName { get; init; } = string.Empty;
        internal string Version { get; init; } = string.Empty;
        internal string PeerDependencies { get; init; } = string.Empty;
        internal string Text { get; init; } = "@";
    }

    private sealed class DiagnosticRecord
    {
        internal int Code { get; init; }
        internal int Pos { get; init; }
        internal int End { get; init; }
        internal int Category { get; init; }
        internal string Source { get; init; } = string.Empty;
        internal string MessageKey { get; init; } = string.Empty;
        internal string Message { get; init; } = string.Empty;
    }
}
