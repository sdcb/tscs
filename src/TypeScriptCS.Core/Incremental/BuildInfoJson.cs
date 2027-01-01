// Apache-2.0 modifications of microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Source: .reference/TypeScript/tsc/internal/execute/incremental/buildInfo.go
// and the JSON methods on the types in that file.
// English documentation is part of the TypeScriptCS port.

using System.Buffers;
using System.Text.Encodings.Web;
using System.Text.Json;
using TypeScriptCS.Ast;
using TypeScriptCS.Collections;
using TypeScriptCS.Core;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.TsOptions;
using TypeScriptCS.TsPath;

namespace TypeScriptCS.Incremental;

/// <summary>Provides AOT-safe, order-preserving JSON encoding and decoding for build info.</summary>
internal static class BuildInfoJson
{
    private static readonly JsonWriterOptions WriterOptions = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Indented = false,
        SkipValidation = false,
    };

    /// <summary>Serializes build info using the compact upstream field order and zero omission.</summary>
    internal static byte[] Marshal(BuildInfo buildInfo)
    {
        ArgumentNullException.ThrowIfNull(buildInfo);
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer, WriterOptions))
        {
            WriteBuildInfo(writer, buildInfo);
            writer.Flush();
        }

        return UnescapeLineSeparators(buffer.WrittenSpan);
    }

    /// <summary>Deserializes build info from upstream-compatible JSON bytes.</summary>
    internal static BuildInfo Unmarshal(ReadOnlySpan<byte> utf8Json)
    {
        using JsonDocument document = JsonDocument.Parse(utf8Json.ToArray());
        JsonElement root = document.RootElement;
        if (root.ValueKind == JsonValueKind.Null)
        {
            return new BuildInfo();
        }

        RequireKind(root, JsonValueKind.Object, "BuildInfo");
        var result = new BuildInfo();
        foreach (JsonProperty property in root.EnumerateObject())
        {
            switch (property.Name)
            {
                case "version":
                    result.Version = ReadString(property.Value);
                    break;
                case "errors":
                    result.Errors = ReadBoolean(property.Value);
                    break;
                case "checkPending":
                    result.CheckPending = ReadBoolean(property.Value);
                    break;
                case "root":
                    result.Root = ReadNullableArray(property.Value, ReadBuildInfoRoot);
                    break;
                case "packageJsons":
                    result.PackageJsons = ReadNullableArray(property.Value, ReadBuildInfoPath);
                    break;
                case "missingPackageJsons":
                    result.MissingPackageJsons = ReadNullableArray(property.Value, ReadBuildInfoPath);
                    break;
                case "contentMapperIdentities":
                    result.ContentMapperIdentities = ReadNullableArray(property.Value, ReadString);
                    break;
                case "fileNames":
                    result.FileNames = ReadNullableArray(property.Value, ReadBuildInfoPath);
                    break;
                case "fileInfos":
                    result.FileInfos = ReadNullableArray(property.Value, ReadBuildInfoFileInfo);
                    break;
                case "fileIdsList":
                    result.FileIdsList = ReadNullableArray(
                        property.Value,
                        static value => ReadNullableArray(value, ReadBuildInfoFileId));
                    break;
                case "options":
                    result.Options = ReadCompilerOptions(property.Value);
                    break;
                case "referencedMap":
                    result.ReferencedMap = ReadNullableArray(property.Value, ReadReferenceMapEntry);
                    break;
                case "semanticDiagnosticsPerFile":
                    result.SemanticDiagnosticsPerFile = ReadNullableArray(property.Value, ReadSemanticDiagnostic);
                    break;
                case "emitDiagnosticsPerFile":
                    result.EmitDiagnosticsPerFile = ReadNullableArray(property.Value, ReadNullableDiagnosticsOfFile);
                    break;
                case "changeFileSet":
                    result.ChangeFileSet = ReadNullableArray(property.Value, ReadBuildInfoFileId);
                    break;
                case "affectedFilesPendingEmit":
                    result.AffectedFilesPendingEmit = ReadNullableArray(property.Value, ReadPendingEmit);
                    break;
                case "latestChangedDtsFile":
                    result.LatestChangedDtsFile = ReadBuildInfoPath(property.Value);
                    break;
                case "emitSignatures":
                    result.EmitSignatures = ReadNullableArray(property.Value, ReadEmitSignature);
                    break;
                case "resolvedRoot":
                    result.ResolvedRoot = ReadNullableArray(property.Value, ReadResolvedRoot);
                    break;
                case "semanticErrors":
                    result.SemanticErrors = ReadBoolean(property.Value);
                    break;
            }
        }

        return result;
    }

    private static void WriteBuildInfo(Utf8JsonWriter writer, BuildInfo buildInfo)
    {
        writer.WriteStartObject();
        WriteNonEmptyString(writer, "version", buildInfo.Version);
        WriteTrue(writer, "errors", buildInfo.Errors);
        WriteTrue(writer, "checkPending", buildInfo.CheckPending);
        WriteArrayIfPresent(writer, "root", buildInfo.Root, WriteBuildInfoRoot);
        WriteArrayIfPresent(writer, "packageJsons", buildInfo.PackageJsons, WriteBuildInfoPath);
        WriteArrayIfPresent(writer, "missingPackageJsons", buildInfo.MissingPackageJsons, WriteBuildInfoPath);
        WriteArrayIfPresent(writer, "contentMapperIdentities", buildInfo.ContentMapperIdentities, WriteString);
        WriteArrayIfPresent(writer, "fileNames", buildInfo.FileNames, WriteBuildInfoPath);
        WriteArrayIfPresent(writer, "fileInfos", buildInfo.FileInfos, WriteBuildInfoFileInfo);
        WriteArrayIfPresent(
            writer,
            "fileIdsList",
            buildInfo.FileIdsList,
            static (target, value) => WriteArray(target, value, WriteBuildInfoFileId));
        if (buildInfo.Options is not null)
        {
            writer.WritePropertyName("options");
            WriteCompilerOptions(writer, buildInfo.Options);
        }

        WriteArrayIfPresent(writer, "referencedMap", buildInfo.ReferencedMap, WriteReferenceMapEntry);
        WriteArrayIfPresent(writer, "semanticDiagnosticsPerFile", buildInfo.SemanticDiagnosticsPerFile, WriteSemanticDiagnostic);
        WriteArrayIfPresent(writer, "emitDiagnosticsPerFile", buildInfo.EmitDiagnosticsPerFile, WriteNullableDiagnosticsOfFile);
        WriteArrayIfPresent(writer, "changeFileSet", buildInfo.ChangeFileSet, WriteBuildInfoFileId);
        WriteArrayIfPresent(writer, "affectedFilesPendingEmit", buildInfo.AffectedFilesPendingEmit, WritePendingEmit);
        WriteNonEmptyString(writer, "latestChangedDtsFile", buildInfo.LatestChangedDtsFile.AsString());
        WriteArrayIfPresent(writer, "emitSignatures", buildInfo.EmitSignatures, WriteEmitSignature);
        WriteArrayIfPresent(writer, "resolvedRoot", buildInfo.ResolvedRoot, WriteResolvedRoot);
        WriteTrue(writer, "semanticErrors", buildInfo.SemanticErrors);
        writer.WriteEndObject();
    }

    private static void WriteBuildInfoRoot(Utf8JsonWriter writer, BuildInfoRoot root)
    {
        if (root.Start.Value != 0)
        {
            if (root.End.Value != 0)
            {
                writer.WriteStartArray();
                writer.WriteNumberValue(root.Start.Value);
                writer.WriteNumberValue(root.End.Value);
                writer.WriteEndArray();
            }
            else
            {
                writer.WriteNumberValue(root.Start.Value);
            }
        }
        else
        {
            writer.WriteStringValue(root.NonIncremental.AsString());
        }
    }

    private static void WriteBuildInfoFileInfo(Utf8JsonWriter writer, BuildInfoFileInfo fileInfo)
    {
        if (fileInfo.Signature.Length != 0)
        {
            writer.WriteStringValue(fileInfo.Signature);
            return;
        }

        writer.WriteStartObject();
        if (fileInfo.NoSignatureValue is not null)
        {
            BuildInfoFileInfoNoSignature value = fileInfo.NoSignatureValue;
            WriteNonEmptyString(writer, "version", value.Version);
            WriteTrue(writer, "noSignature", value.NoSignature);
            WriteTrue(writer, "affectsGlobalScope", value.AffectsGlobalScope);
            WriteNonZeroInt(writer, "impliedNodeFormat", (int)value.ImpliedNodeFormat);
        }
        else if (fileInfo.WithSignature is not null)
        {
            BuildInfoFileInfoWithSignature value = fileInfo.WithSignature;
            WriteNonEmptyString(writer, "version", value.Version);
            WriteNonEmptyString(writer, "signature", value.Signature);
            WriteTrue(writer, "affectsGlobalScope", value.AffectsGlobalScope);
            WriteNonZeroInt(writer, "impliedNodeFormat", (int)value.ImpliedNodeFormat);
        }
        else
        {
            throw new InvalidOperationException("BuildInfoFileInfo has neither a signature nor an object payload.");
        }

        writer.WriteEndObject();
    }

    private static void WriteReferenceMapEntry(Utf8JsonWriter writer, BuildInfoReferenceMapEntry entry)
    {
        writer.WriteStartArray();
        writer.WriteNumberValue(entry.FileId.Value);
        writer.WriteNumberValue(entry.FileIdListId.Value);
        writer.WriteEndArray();
    }

    private static void WriteDiagnostic(Utf8JsonWriter writer, BuildInfoDiagnostic diagnostic)
    {
        writer.WriteStartObject();
        WriteNonZeroInt(writer, "file", diagnostic.File.Value);
        WriteTrue(writer, "noFile", diagnostic.NoFile);
        WriteNonZeroInt(writer, "pos", diagnostic.Pos);
        WriteNonZeroInt(writer, "end", diagnostic.End);
        WriteNonZeroInt(writer, "code", diagnostic.Code);
        WriteNonZeroInt(writer, "category", (int)diagnostic.Category);
        WriteNonEmptyString(writer, "source", diagnostic.Source);
        WriteNonEmptyString(writer, "messageText", diagnostic.MessageText);
        WriteNonEmptyString(writer, "messageKey", diagnostic.MessageKey.Value);
        WriteArrayIfPresent(writer, "messageArgs", diagnostic.MessageArgs, WriteString);
        WriteArrayIfPresent(writer, "messageChain", diagnostic.MessageChain, WriteDiagnostic);
        WriteArrayIfPresent(
            writer,
            "relatedInformation",
            diagnostic.RelatedInformation,
            WriteDiagnostic);
        WriteTrue(writer, "reportsUnnecessary", diagnostic.ReportsUnnecessary);
        WriteTrue(writer, "reportsDeprecated", diagnostic.ReportsDeprecated);
        WriteTrue(writer, "skippedOnNoEmit", diagnostic.SkippedOnNoEmit);
        if (diagnostic.RepopulateInfo is not null)
        {
            writer.WritePropertyName("repopulateInfo");
            WriteRepopulateInfo(writer, diagnostic.RepopulateInfo);
        }

        writer.WriteEndObject();
    }

    private static void WriteRepopulateInfo(Utf8JsonWriter writer, BuildInfoRepopulateInfo info)
    {
        writer.WriteStartObject();
        writer.WriteNumber("kind", (int)info.Kind);
        WriteNonEmptyString(writer, "moduleReference", info.ModuleReference);
        WriteNonZeroInt(writer, "mode", (int)info.Mode);
        WriteNonEmptyString(writer, "packageName", info.PackageName);
        writer.WriteEndObject();
    }

    private static void WriteDiagnosticsOfFile(Utf8JsonWriter writer, BuildInfoDiagnosticsOfFile diagnostics)
    {
        writer.WriteStartArray();
        writer.WriteNumberValue(diagnostics.FileId.Value);
        WriteArray(writer, diagnostics.Diagnostics, WriteDiagnostic);
        writer.WriteEndArray();
    }

    private static void WriteNullableDiagnosticsOfFile(
        Utf8JsonWriter writer,
        BuildInfoDiagnosticsOfFile? diagnostics)
    {
        if (diagnostics is null)
        {
            writer.WriteNullValue();
        }
        else
        {
            WriteDiagnosticsOfFile(writer, diagnostics);
        }
    }

    private static void WriteSemanticDiagnostic(Utf8JsonWriter writer, BuildInfoSemanticDiagnostic diagnostic)
    {
        if (diagnostic.FileId.Value != 0)
        {
            writer.WriteNumberValue(diagnostic.FileId.Value);
        }
        else if (diagnostic.Diagnostics is null)
        {
            writer.WriteNullValue();
        }
        else
        {
            WriteDiagnosticsOfFile(writer, diagnostic.Diagnostics);
        }
    }

    private static void WritePendingEmit(Utf8JsonWriter writer, BuildInfoFilePendingEmit pending)
    {
        if (pending.EmitKind == FileEmitKind.None)
        {
            writer.WriteNumberValue(pending.FileId.Value);
        }
        else if (pending.EmitKind == FileEmitKind.Dts)
        {
            writer.WriteStartArray();
            writer.WriteNumberValue(pending.FileId.Value);
            writer.WriteEndArray();
        }
        else
        {
            writer.WriteStartArray();
            writer.WriteNumberValue(pending.FileId.Value);
            writer.WriteNumberValue((uint)pending.EmitKind);
            writer.WriteEndArray();
        }
    }

    private static void WriteEmitSignature(Utf8JsonWriter writer, BuildInfoEmitSignature signature)
    {
        if (signature.NoEmitSignature())
        {
            writer.WriteNumberValue(signature.FileId.Value);
            return;
        }

        writer.WriteStartArray();
        writer.WriteNumberValue(signature.FileId.Value);
        if (signature.DiffersOnlyInDtsMap)
        {
            writer.WriteStartArray();
            writer.WriteEndArray();
        }
        else if (signature.DiffersInOptions)
        {
            writer.WriteStartArray();
            writer.WriteStringValue(signature.Signature);
            writer.WriteEndArray();
        }
        else
        {
            writer.WriteStringValue(signature.Signature);
        }

        writer.WriteEndArray();
    }

    private static void WriteResolvedRoot(Utf8JsonWriter writer, BuildInfoResolvedRoot resolved)
    {
        writer.WriteStartArray();
        writer.WriteNumberValue(resolved.Resolved.Value);
        writer.WriteNumberValue(resolved.Root.Value);
        writer.WriteEndArray();
    }

    private static void WriteCompilerOptions(Utf8JsonWriter writer, BuildInfoCompilerOptions options)
    {
        writer.WriteStartObject();
        foreach (KeyValuePair<string, object?> entry in options.Entries)
        {
            writer.WritePropertyName(entry.Key);
            WriteRawValue(writer, entry.Value);
        }

        writer.WriteEndObject();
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
            case Tristate tristate:
                if (tristate == Tristate.TSUnknown)
                {
                    writer.WriteNullValue();
                }
                else
                {
                    writer.WriteBooleanValue(tristate == Tristate.TSTrue);
                }

                return;
            case int number:
                writer.WriteNumberValue(number);
                return;
            case long number:
                writer.WriteNumberValue(number);
                return;
            case uint number:
                writer.WriteNumberValue(number);
                return;
            case double number:
                writer.WriteNumberValue(number);
                return;
            case float number:
                writer.WriteNumberValue(number);
                return;
            case JsxEmit jsx:
                writer.WriteNumberValue((int)jsx);
                return;
            case ModuleKind moduleKind:
                writer.WriteNumberValue((int)moduleKind);
                return;
            case ModuleResolutionKind moduleResolution:
                writer.WriteNumberValue((int)moduleResolution);
                return;
            case ModuleDetectionKind moduleDetection:
                writer.WriteNumberValue((int)moduleDetection);
                return;
            case NewLineKind newLine:
                writer.WriteNumberValue((int)newLine);
                return;
            case ScriptTarget target:
                writer.WriteNumberValue((int)target);
                return;
            case SourceMapLocation sourceMapLocation:
                writer.WriteStringValue(sourceMapLocation.AsString());
                return;
            case RootedFilePath rootedFile:
                writer.WriteStringValue(rootedFile.AsString());
                return;
            case RootedDirectoryPath rootedDirectory:
                writer.WriteStringValue(rootedDirectory.AsString());
                return;
            case RootedPath rootedPath:
                writer.WriteStringValue(rootedPath.AsString());
                return;
            case string[] strings:
                WriteStringArray(writer, strings);
                return;
            case RootedFilePath[] rootedFiles:
                WriteStringArray(writer, Array.ConvertAll(rootedFiles, static item => item.AsString()));
                return;
            case RootedDirectoryPath[] rootedDirectories:
                WriteStringArray(writer, Array.ConvertAll(rootedDirectories, static item => item.AsString()));
                return;
            case BuildInfoPath[] paths:
                WriteStringArray(writer, Array.ConvertAll(paths, static item => item.AsString()));
                return;
            case object?[] values:
                writer.WriteStartArray();
                foreach (object? item in values)
                {
                    WriteRawValue(writer, item);
                }

                writer.WriteEndArray();
                return;
            case OrderedMap<string, string[]?> stringMap:
                writer.WriteStartObject();
                foreach (MapEntry<string, string[]?> entry in stringMap.Entries())
                {
                    writer.WritePropertyName(entry.Key);
                    if (entry.Value is null)
                    {
                        writer.WriteNullValue();
                    }
                    else
                    {
                        WriteStringArray(writer, entry.Value);
                    }
                }

                writer.WriteEndObject();
                return;
            case OrderedMap<string, object?> rawMap:
                writer.WriteStartObject();
                foreach (MapEntry<string, object?> entry in rawMap.Entries())
                {
                    writer.WritePropertyName(entry.Key);
                    WriteRawValue(writer, entry.Value);
                }

                writer.WriteEndObject();
                return;
            case OptionOrderedMap<string, object?> orderedMap:
                writer.WriteStartObject();
                foreach (KeyValuePair<string, object?> entry in orderedMap.Entries)
                {
                    writer.WritePropertyName(entry.Key);
                    WriteRawValue(writer, entry.Value);
                }

                writer.WriteEndObject();
                return;
            default:
                throw new InvalidOperationException(
                    "Unsupported build-info compiler option value type: " + value.GetType().Name);
        }
    }

    private static BuildInfoRoot ReadBuildInfoRoot(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.String)
        {
            return new BuildInfoRoot { NonIncremental = value.GetString() ?? string.Empty };
        }

        if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out int start))
        {
            return new BuildInfoRoot { Start = new BuildInfoFileId(start) };
        }

        if (value.ValueKind == JsonValueKind.Array && value.GetArrayLength() == 2)
        {
            return new BuildInfoRoot
            {
                Start = new BuildInfoFileId(ReadInt32(value[0])),
                End = new BuildInfoFileId(ReadInt32(value[1])),
            };
        }

        throw new JsonException("invalid BuildInfoRoot JSON value");
    }

    private static BuildInfoFileInfo ReadBuildInfoFileInfo(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.String)
        {
            return new BuildInfoFileInfo { Signature = value.GetString() ?? string.Empty };
        }

        RequireKind(value, JsonValueKind.Object, "BuildInfoFileInfo");
        if (value.TryGetProperty("noSignature", out JsonElement noSignatureElement) &&
            noSignatureElement.ValueKind == JsonValueKind.True)
        {
            return new BuildInfoFileInfo
            {
                NoSignatureValue = new BuildInfoFileInfoNoSignature
                {
                    Version = ReadOptionalString(value, "version"),
                    NoSignature = true,
                    AffectsGlobalScope = ReadOptionalBoolean(value, "affectsGlobalScope"),
                    ImpliedNodeFormat = (ModuleKind)ReadOptionalInt32(value, "impliedNodeFormat"),
                },
            };
        }

        return new BuildInfoFileInfo
        {
            WithSignature = new BuildInfoFileInfoWithSignature
            {
                Version = ReadOptionalString(value, "version"),
                Signature = ReadOptionalString(value, "signature"),
                AffectsGlobalScope = ReadOptionalBoolean(value, "affectsGlobalScope"),
                ImpliedNodeFormat = (ModuleKind)ReadOptionalInt32(value, "impliedNodeFormat"),
            },
        };
    }

    private static BuildInfoReferenceMapEntry ReadReferenceMapEntry(JsonElement value)
    {
        RequireKind(value, JsonValueKind.Array, "BuildInfoReferenceMapEntry");
        if (value.GetArrayLength() != 2)
        {
            throw new JsonException("invalid BuildInfoReferenceMapEntry JSON array length");
        }

        return new BuildInfoReferenceMapEntry
        {
            FileId = new BuildInfoFileId(ReadInt32(value[0])),
            FileIdListId = new BuildInfoFileIdListId(ReadInt32(value[1])),
        };
    }

    private static BuildInfoDiagnostic ReadDiagnostic(JsonElement value)
    {
        RequireKind(value, JsonValueKind.Object, "BuildInfoDiagnostic");
        var result = new BuildInfoDiagnostic();
        foreach (JsonProperty property in value.EnumerateObject())
        {
            switch (property.Name)
            {
                case "file":
                    result.File = new BuildInfoFileId(ReadInt32(property.Value));
                    break;
                case "noFile":
                    result.NoFile = ReadBoolean(property.Value);
                    break;
                case "pos":
                    result.Pos = ReadInt32(property.Value);
                    break;
                case "end":
                    result.End = ReadInt32(property.Value);
                    break;
                case "code":
                    result.Code = ReadInt32(property.Value);
                    break;
                case "category":
                    result.Category = (Category)ReadInt32(property.Value);
                    break;
                case "source":
                    result.Source = ReadString(property.Value);
                    break;
                case "messageText":
                    result.MessageText = ReadString(property.Value);
                    break;
                case "messageKey":
                    result.MessageKey = new Key(ReadString(property.Value));
                    break;
                case "messageArgs":
                    result.MessageArgs = ReadNullableArray(property.Value, ReadString);
                    break;
                case "messageChain":
                    result.MessageChain = ReadNullableArray(property.Value, ReadDiagnostic);
                    break;
                case "relatedInformation":
                    result.RelatedInformation = ReadNullableArray(property.Value, ReadDiagnostic);
                    break;
                case "reportsUnnecessary":
                    result.ReportsUnnecessary = ReadBoolean(property.Value);
                    break;
                case "reportsDeprecated":
                    result.ReportsDeprecated = ReadBoolean(property.Value);
                    break;
                case "skippedOnNoEmit":
                    result.SkippedOnNoEmit = ReadBoolean(property.Value);
                    break;
                case "repopulateInfo":
                    result.RepopulateInfo = property.Value.ValueKind == JsonValueKind.Null
                        ? null
                        : ReadRepopulateInfo(property.Value);
                    break;
            }
        }

        return result;
    }

    private static BuildInfoRepopulateInfo ReadRepopulateInfo(JsonElement value)
    {
        RequireKind(value, JsonValueKind.Object, "BuildInfoRepopulateInfo");
        var result = new BuildInfoRepopulateInfo();
        if (value.TryGetProperty("kind", out JsonElement kind))
        {
            result.Kind = (RepopulateDiagnosticKind)ReadInt32(kind);
        }

        result.ModuleReference = ReadOptionalString(value, "moduleReference");
        result.Mode = (ModuleKind)ReadOptionalInt32(value, "mode");
        result.PackageName = ReadOptionalString(value, "packageName");
        return result;
    }

    private static BuildInfoDiagnosticsOfFile ReadDiagnosticsOfFile(JsonElement value)
    {
        RequireKind(value, JsonValueKind.Array, "BuildInfoDiagnosticsOfFile");
        if (value.GetArrayLength() != 2)
        {
            throw new JsonException("invalid BuildInfoDiagnosticsOfFile: expected 2 elements");
        }

        return new BuildInfoDiagnosticsOfFile
        {
            FileId = new BuildInfoFileId(ReadInt32(value[0])),
            Diagnostics = ReadNullableArray(value[1], ReadDiagnostic),
        };
    }

    private static BuildInfoDiagnosticsOfFile? ReadNullableDiagnosticsOfFile(JsonElement value) =>
        value.ValueKind == JsonValueKind.Null ? null : ReadDiagnosticsOfFile(value);

    private static BuildInfoSemanticDiagnostic ReadSemanticDiagnostic(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Number)
        {
            return new BuildInfoSemanticDiagnostic { FileId = new BuildInfoFileId(ReadInt32(value)) };
        }

        return new BuildInfoSemanticDiagnostic { Diagnostics = ReadDiagnosticsOfFile(value) };
    }

    private static BuildInfoFilePendingEmit ReadPendingEmit(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Number)
        {
            return new BuildInfoFilePendingEmit { FileId = new BuildInfoFileId(ReadInt32(value)) };
        }

        RequireKind(value, JsonValueKind.Array, "BuildInfoFilePendingEmit");
        int length = value.GetArrayLength();
        if (length == 1)
        {
            return new BuildInfoFilePendingEmit
            {
                FileId = new BuildInfoFileId(ReadInt32(value[0])),
                EmitKind = FileEmitKind.Dts,
            };
        }

        if (length == 2)
        {
            return new BuildInfoFilePendingEmit
            {
                FileId = new BuildInfoFileId(ReadInt32(value[0])),
                EmitKind = (FileEmitKind)unchecked((uint)ReadInt32(value[1])),
            };
        }

        throw new JsonException("invalid BuildInfoFilePendingEmit: expected 1 or 2 integers");
    }

    private static BuildInfoEmitSignature ReadEmitSignature(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Number)
        {
            return new BuildInfoEmitSignature { FileId = new BuildInfoFileId(ReadInt32(value)) };
        }

        RequireKind(value, JsonValueKind.Array, "BuildInfoEmitSignature");
        if (value.GetArrayLength() != 2)
        {
            throw new JsonException("invalid BuildInfoEmitSignature: expected 2 elements");
        }

        var result = new BuildInfoEmitSignature { FileId = new BuildInfoFileId(ReadInt32(value[0])) };
        JsonElement signature = value[1];
        if (signature.ValueKind == JsonValueKind.String)
        {
            result.Signature = signature.GetString() ?? string.Empty;
            return result;
        }

        RequireKind(signature, JsonValueKind.Array, "BuildInfoEmitSignature signature");
        int length = signature.GetArrayLength();
        if (length == 0)
        {
            result.DiffersOnlyInDtsMap = true;
            return result;
        }

        if (length == 1)
        {
            result.Signature = ReadString(signature[0]);
            result.DiffersInOptions = true;
            return result;
        }

        throw new JsonException("invalid BuildInfoEmitSignature: expected string or array with 0 or 1 elements");
    }

    private static BuildInfoResolvedRoot ReadResolvedRoot(JsonElement value)
    {
        RequireKind(value, JsonValueKind.Array, "BuildInfoResolvedRoot");
        if (value.GetArrayLength() != 2)
        {
            throw new JsonException("invalid BuildInfoResolvedRoot JSON array length");
        }

        return new BuildInfoResolvedRoot
        {
            Resolved = new BuildInfoFileId(ReadInt32(value[0])),
            Root = new BuildInfoFileId(ReadInt32(value[1])),
        };
    }

    private static BuildInfoCompilerOptions? ReadCompilerOptions(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        RequireKind(value, JsonValueKind.Object, "BuildInfoCompilerOptions");
        var options = new BuildInfoCompilerOptions();
        foreach (JsonProperty property in value.EnumerateObject())
        {
            if (property.Name == "paths" && property.Value.ValueKind == JsonValueKind.Object)
            {
                options.Set(property.Name, ReadOrderedObject(property.Value));
            }
            else
            {
                options.Set(property.Name, ReadRawValue(property.Value));
            }
        }

        return options;
    }

    private static OrderedMap<string, object?> ReadOrderedObject(JsonElement value)
    {
        var result = new OrderedMap<string, object?>();
        foreach (JsonProperty property in value.EnumerateObject())
        {
            result.Set(property.Name, ReadRawValue(property.Value));
        }

        return result;
    }

    private static object? ReadRawValue(JsonElement value)
    {
        switch (value.ValueKind)
        {
            case JsonValueKind.Null:
            case JsonValueKind.Undefined:
                return null;
            case JsonValueKind.True:
                return true;
            case JsonValueKind.False:
                return false;
            case JsonValueKind.Number:
                return value.GetDouble();
            case JsonValueKind.String:
                return value.GetString() ?? string.Empty;
            case JsonValueKind.Array:
            {
                var values = new object?[value.GetArrayLength()];
                for (int index = 0; index < values.Length; index++)
                {
                    values[index] = ReadRawValue(value[index]);
                }

                return values;
            }
            case JsonValueKind.Object:
                return ReadOrderedObject(value);
            default:
                throw new JsonException("Unsupported JSON token in build-info option value.");
        }
    }

    private static BuildInfoFileId ReadBuildInfoFileId(JsonElement value) =>
        new(ReadInt32(value));

    private static BuildInfoPath ReadBuildInfoPath(JsonElement value) =>
        new(ReadString(value));

    private static T[]? ReadNullableArray<T>(JsonElement value, Func<JsonElement, T> readItem)
    {
        if (value.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        RequireKind(value, JsonValueKind.Array, "JSON array");
        int length = value.GetArrayLength();
        var result = new T[length];
        for (int index = 0; index < length; index++)
        {
            result[index] = readItem(value[index]);
        }

        return result;
    }

    private static string ReadString(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Null)
        {
            return string.Empty;
        }

        RequireKind(value, JsonValueKind.String, "string");
        return value.GetString() ?? string.Empty;
    }

    private static bool ReadBoolean(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Null)
        {
            return false;
        }

        return value.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            _ => throw new JsonException("Expected a JSON boolean."),
        };
    }

    private static int ReadInt32(JsonElement value)
    {
        if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt32(out int result))
        {
            throw new JsonException("Expected a signed 32-bit JSON integer.");
        }

        return result;
    }

    private static string ReadOptionalString(JsonElement value, string name) =>
        value.TryGetProperty(name, out JsonElement property) ? ReadString(property) : string.Empty;

    private static bool ReadOptionalBoolean(JsonElement value, string name) =>
        value.TryGetProperty(name, out JsonElement property) && ReadBoolean(property);

    private static int ReadOptionalInt32(JsonElement value, string name) =>
        value.TryGetProperty(name, out JsonElement property) ? ReadInt32(property) : 0;

    private static void RequireKind(JsonElement value, JsonValueKind expected, string description)
    {
        if (value.ValueKind != expected)
        {
            throw new JsonException("Invalid " + description + " JSON kind: " + value.ValueKind);
        }
    }

    private static void WriteNonEmptyString(Utf8JsonWriter writer, string name, string value)
    {
        if (value.Length != 0)
        {
            writer.WriteString(name, value);
        }
    }

    private static void WriteTrue(Utf8JsonWriter writer, string name, bool value)
    {
        if (value)
        {
            writer.WriteBoolean(name, true);
        }
    }

    private static void WriteNonZeroInt(Utf8JsonWriter writer, string name, int value)
    {
        if (value != 0)
        {
            writer.WriteNumber(name, value);
        }
    }

    private static void WriteArrayIfPresent<T>(Utf8JsonWriter writer, string name, T[]? values, Action<Utf8JsonWriter, T> writeItem)
    {
        if (values is null)
        {
            return;
        }

        writer.WritePropertyName(name);
        WriteArray(writer, values, writeItem);
    }

    private static void WriteArray<T>(Utf8JsonWriter writer, T[]? values, Action<Utf8JsonWriter, T> writeItem)
    {
        if (values is null)
        {
            writer.WriteNullValue();
            return;
        }

        writer.WriteStartArray();
        foreach (T value in values)
        {
            writeItem(writer, value);
        }

        writer.WriteEndArray();
    }

    private static void WriteString(Utf8JsonWriter writer, string value) =>
        writer.WriteStringValue(value);

    private static void WriteStringArray(Utf8JsonWriter writer, string[] values)
    {
        writer.WriteStartArray();
        foreach (string value in values)
        {
            writer.WriteStringValue(value);
        }

        writer.WriteEndArray();
    }

    private static void WriteBuildInfoFileId(Utf8JsonWriter writer, BuildInfoFileId value) =>
        writer.WriteNumberValue(value.Value);

    private static void WriteBuildInfoPath(Utf8JsonWriter writer, BuildInfoPath value) =>
        writer.WriteStringValue(value.AsString());

    // System.Text.Json always escapes U+2028 and U+2029 even with the relaxed encoder,
    // while the upstream JSON encoder writes those scalar values directly as UTF-8.
    private static byte[] UnescapeLineSeparators(ReadOnlySpan<byte> json)
    {
        var output = new List<byte>(json.Length);
        int index = 0;
        while (index < json.Length)
        {
            if (json[index] != (byte)'\\')
            {
                output.Add(json[index++]);
                continue;
            }

            int start = index;
            while (index < json.Length && json[index] == (byte)'\\')
            {
                index++;
            }

            int backslashCount = index - start;
            bool isLineSeparator =
                index + 5 <= json.Length &&
                json[index] == (byte)'u' &&
                json[index + 1] == (byte)'2' &&
                json[index + 2] == (byte)'0' &&
                json[index + 3] == (byte)'2' &&
                (json[index + 4] == (byte)'8' || json[index + 4] == (byte)'9');
            if ((backslashCount & 1) == 0 || !isLineSeparator)
            {
                for (int copy = 0; copy < backslashCount; copy++)
                {
                    output.Add((byte)'\\');
                }

                continue;
            }

            for (int copy = 0; copy < backslashCount - 1; copy++)
            {
                output.Add((byte)'\\');
            }

            output.Add(0xe2);
            output.Add(0x80);
            output.Add(json[index + 4] == (byte)'8' ? (byte)0xa8 : (byte)0xa9);
            index += 5;
        }

        return output.ToArray();
    }
}
