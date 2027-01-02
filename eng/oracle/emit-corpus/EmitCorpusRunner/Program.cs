// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/compiler/program.go and emitter.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: public SourceEmitter corpus runner over the locked
// Vue/Hono inputs, with single-record first-blocker classification and reports.

using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using TypeScriptCS.Core;
using TypeScriptCS.Public.Emit;

namespace TypeScriptCS.EmitCorpusRunner;

internal static class Program
{
    private const int ExpectedTotalFiles = 282;
    private const string UpstreamVersion = "7.1.2";
    private const string UpstreamCommit = "715a8bf8d11b6ffac48be74167ea8caefa09e7a7";

    private static readonly UTF8Encoding StrictUtf8 = new(
        encoderShouldEmitUTF8Identifier: false,
        throwOnInvalidBytes: true);
    private static readonly Regex ManifestLinePattern = new(
        "^([0-9a-f]{64})  (.+)$",
        RegexOptions.CultureInvariant);
    private static readonly Regex WhitespacePattern = new(
        @"\s+",
        RegexOptions.CultureInvariant);
    private static readonly JsonSerializerOptions CompactJson = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        WriteIndented = false,
    };
    private static readonly JsonSerializerOptions IndentedJson = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        WriteIndented = true,
    };
    private static readonly ManifestSpec[] CorpusSpecs =
    [
        new ManifestSpec(
            "vue",
            125,
            "ac5197f7ec0860ef4fd810a1106aea12c2acc1f6d6915a7e6c0bd8eb0977431e",
            ["TSCS_EMIT_CORPUS_VUE_ROOT", "TSCS_PARSE_CORPUS_VUE_ROOT", "TSCS_PROJECT_CORPUS_VUE_ROOT"]),
        new ManifestSpec(
            "hono",
            157,
            "377720eb9180b29f062f0c828c5ab118bce4bbb32bace3005b0a2b7c6b8dfc3c",
            ["TSCS_EMIT_CORPUS_HONO_ROOT", "TSCS_PARSE_CORPUS_HONO_ROOT", "TSCS_PROJECT_CORPUS_HONO_ROOT"]),
    ];

    private static int Main(string[] args)
    {
        try
        {
            return Run(args);
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine("emit-corpus: " + exception.Message);
            return 2;
        }
    }

    private static int Run(string[] args)
    {
        string repositoryRoot = FindRepositoryRoot();
        ParsedArguments parsed = ParseArguments(args);
        string manifestDirectory = parsed.ManifestDirectory is { Length: > 0 }
            ? ResolvePath(parsed.ManifestDirectory)
            : Path.Combine(repositoryRoot, "eng", "oracle", "parse-corpus", "locked-corpus");
        string reportDirectory = parsed.ReportDirectory is { Length: > 0 }
            ? ResolvePath(parsed.ReportDirectory)
            : Path.Combine(repositoryRoot, "eng", "oracle", "emit-corpus", ".scratch", "reports");
        if (string.IsNullOrWhiteSpace(parsed.GoProbe))
        {
            throw new ArgumentException("Missing required argument --go-probe <path>.");
        }

        string goProbePath = ResolvePath(parsed.GoProbe);
        if (!File.Exists(goProbePath))
        {
            throw new FileNotFoundException("Go emit probe not found.", goProbePath);
        }

        string vueRoot = ResolveCorpusRoot(parsed.VueRoot, CorpusSpecs[0]);
        string honoRoot = ResolveCorpusRoot(parsed.HonoRoot, CorpusSpecs[1]);
        List<InputCase> inputs = LoadAndValidateInputs(manifestDirectory, vueRoot, honoRoot);
        if (inputs.Count != ExpectedTotalFiles || inputs.Where((input, index) => input.Index != index).Any())
        {
            throw new InvalidOperationException(
                $"Locked corpus produced {inputs.Count} inputs; expected exactly {ExpectedTotalFiles}.");
        }

        var localRuns = new LocalRun[inputs.Count];
        for (int index = 0; index < inputs.Count; index++)
        {
            localRuns[index] = RunLocal(inputs[index]);
        }

        GoRun[] goRuns = RunGoOracle(goProbePath, inputs);
        var records = new List<FileReport>(inputs.Count);
        for (int index = 0; index < inputs.Count; index++)
        {
            records.Add(Classify(inputs[index], localRuns[index], goRuns[index]));
        }

        if (records.Count != ExpectedTotalFiles ||
            records.Where((record, index) => record.Index != index).Any())
        {
            throw new InvalidOperationException(
                $"Emit corpus produced {records.Count} report records; expected exactly {ExpectedTotalFiles}.");
        }

        SummaryReport summary = BuildSummary(records);
        WriteReports(reportDirectory, records, summary);

        Console.WriteLine(
            $"EMIT_CORPUS total={summary.ProcessedFiles} passed={summary.PassedFiles} " +
            $"failed={summary.FailedFiles} coverage={summary.Coverage.ToString("0.000000", CultureInfo.InvariantCulture)} " +
            $"unsupported={summary.Categories.Unsupported} syntax={summary.Categories.Syntax} " +
            $"emit={summary.Categories.Emit} bytes_mismatch={summary.Categories.BytesMismatch} " +
            $"report={Path.Combine(reportDirectory, "emit-corpus-summary.md")}");

        return summary.Complete ? 0 : 1;
    }

    private static ParsedArguments ParseArguments(string[] args)
    {
        var parsed = new ParsedArguments();
        for (int index = 0; index < args.Length; index++)
        {
            string name = args[index];
            if (index + 1 >= args.Length)
            {
                throw new ArgumentException($"Missing value for argument {name}.");
            }

            string value = args[++index];
            switch (name)
            {
                case "--vue-root":
                    parsed.VueRoot = value;
                    break;
                case "--hono-root":
                    parsed.HonoRoot = value;
                    break;
                case "--go-probe":
                    parsed.GoProbe = value;
                    break;
                case "--report-dir":
                    parsed.ReportDirectory = value;
                    break;
                case "--manifest-dir":
                    parsed.ManifestDirectory = value;
                    break;
                default:
                    throw new ArgumentException($"Unknown argument {name}.");
            }
        }

        return parsed;
    }

    private static string FindRepositoryRoot()
    {
        string[] starts = [Directory.GetCurrentDirectory(), AppContext.BaseDirectory];
        foreach (string start in starts)
        {
            for (DirectoryInfo? directory = new(start); directory is not null; directory = directory.Parent)
            {
                if (File.Exists(Path.Combine(directory.FullName, "TypeScriptCS.slnx")) &&
                    Directory.Exists(Path.Combine(directory.FullName, "eng", "oracle", "parse-corpus", "locked-corpus")))
                {
                    return directory.FullName;
                }
            }
        }

        throw new DirectoryNotFoundException("Could not locate the TypeScriptCS repository root.");
    }

    private static string ResolvePath(string path)
    {
        return Path.GetFullPath(Path.IsPathRooted(path)
            ? path
            : Path.Combine(Directory.GetCurrentDirectory(), path));
    }

    private static string ResolveCorpusRoot(string? explicitPath, ManifestSpec spec)
    {
        if (!string.IsNullOrWhiteSpace(explicitPath))
        {
            return ResolvePath(explicitPath);
        }

        foreach (string environmentName in spec.EnvironmentNames)
        {
            string? value = Environment.GetEnvironmentVariable(environmentName);
            if (!string.IsNullOrWhiteSpace(value))
            {
                return ResolvePath(value);
            }
        }

        throw new ArgumentException(
            $"Root for '{spec.Label}' is not configured. Pass --vue-root/--hono-root or set {string.Join(" / ", spec.EnvironmentNames)}.");
    }

    private static List<InputCase> LoadAndValidateInputs(
        string manifestDirectory,
        string vueRoot,
        string honoRoot)
    {
        var roots = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["vue"] = vueRoot,
            ["hono"] = honoRoot,
        };
        var inputs = new List<InputCase>(ExpectedTotalFiles);
        foreach (ManifestSpec spec in CorpusSpecs)
        {
            string root = roots[spec.Label];
            if (!Directory.Exists(root))
            {
                throw new DirectoryNotFoundException($"Locked corpus root for '{spec.Label}' does not exist.");
            }

            string manifestPath = Path.Combine(manifestDirectory, spec.Label + ".sha256");
            Dictionary<string, string> manifest = ReadManifest(manifestPath, spec);
            Dictionary<string, byte[]> actualFiles = ReadActualSources(root);

            string[] missing = manifest.Keys.Where(path => !actualFiles.ContainsKey(path)).ToArray();
            string[] extra = actualFiles.Keys.Where(path => !manifest.ContainsKey(path)).ToArray();
            if (missing.Length != 0 || extra.Length != 0 || actualFiles.Count != spec.ExpectedFileCount)
            {
                throw new InvalidOperationException(
                    $"Locked corpus '{spec.Label}' file set mismatch: missing={missing.Length}, extra={extra.Length}, " +
                    $"actual={actualFiles.Count}, expected={spec.ExpectedFileCount}.");
            }

            foreach (string relativePath in manifest.Keys.OrderBy(path => path, StringComparer.Ordinal))
            {
                byte[] bytes = actualFiles[relativePath];
                string actualHash = Sha256Hex(bytes);
                if (!string.Equals(actualHash, manifest[relativePath], StringComparison.Ordinal))
                {
                    throw new InvalidOperationException(
                        $"Locked corpus hash mismatch in '{spec.Label}' for {relativePath}.");
                }

                string? sourceText = null;
                string? decodeError = null;
                try
                {
                    sourceText = StrictUtf8.GetString(bytes);
                }
                catch (DecoderFallbackException exception)
                {
                    decodeError = exception.Message;
                }

                inputs.Add(new InputCase
                {
                    Index = inputs.Count,
                    Corpus = spec.Label,
                    RelativePath = relativePath,
                    LogicalPath = "/corpus/" + spec.Label + "/" + relativePath,
                    PhysicalPath = Path.Combine(root, relativePath.Replace('/', Path.DirectorySeparatorChar)),
                    SourceText = sourceText,
                    DecodeError = decodeError,
                    FileSha256 = manifest[relativePath],
                });
            }
        }

        if (inputs.Count != ExpectedTotalFiles)
        {
            throw new InvalidOperationException(
                $"Locked corpus denominator is {inputs.Count}; expected {ExpectedTotalFiles}.");
        }

        return inputs;
    }

    private static Dictionary<string, string> ReadManifest(string manifestPath, ManifestSpec spec)
    {
        if (!File.Exists(manifestPath))
        {
            throw new FileNotFoundException($"Locked corpus manifest not found for '{spec.Label}'.", manifestPath);
        }

        string[] lines = File.ReadAllLines(manifestPath, new UTF8Encoding(false));
        var entries = new Dictionary<string, string>(StringComparer.Ordinal);
        for (int index = 0; index < lines.Length; index++)
        {
            Match match = ManifestLinePattern.Match(lines[index]);
            if (!match.Success)
            {
                throw new InvalidOperationException(
                    $"Invalid manifest entry for '{spec.Label}' at line {index + 1}.");
            }

            string hash = match.Groups[1].Value;
            string relativePath = match.Groups[2].Value;
            ValidateRelativePath(relativePath, spec.Label);
            if (!entries.TryAdd(relativePath, hash))
            {
                throw new InvalidOperationException(
                    $"Duplicate manifest path '{relativePath}' in '{spec.Label}'.");
            }
        }

        if (entries.Count != spec.ExpectedFileCount)
        {
            throw new InvalidOperationException(
                $"Manifest '{spec.Label}' contains {entries.Count} files; expected {spec.ExpectedFileCount}.");
        }

        var canonical = new StringBuilder();
        foreach (string relativePath in entries.Keys.OrderBy(path => path, StringComparer.Ordinal))
        {
            canonical.Append(entries[relativePath]).Append("  ").Append(relativePath).Append('\n');
        }

        string treeSha256 = Sha256Hex(Encoding.UTF8.GetBytes(canonical.ToString()));
        if (!string.Equals(treeSha256, spec.ExpectedTreeSha256, StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"Manifest '{spec.Label}' canonical tree digest does not match the pinned lock.");
        }

        return entries;
    }

    private static void ValidateRelativePath(string relativePath, string label)
    {
        if (relativePath.Length == 0 ||
            relativePath.Contains('\\') ||
            relativePath.Contains(':') ||
            relativePath.StartsWith('/') ||
            relativePath.EndsWith('/') ||
            relativePath.Contains("//", StringComparison.Ordinal) ||
            relativePath.Split('/').Any(segment => segment is "." or ".."))
        {
            throw new InvalidOperationException($"Invalid relative manifest path in '{label}'.");
        }
    }

    private static Dictionary<string, byte[]> ReadActualSources(string root)
    {
        string fullRoot = Path.GetFullPath(root);
        var files = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        var stack = new System.Collections.Generic.Stack<string>();
        stack.Push(fullRoot);
        while (stack.Count > 0)
        {
            string directory = stack.Pop();
            foreach (string file in Directory.EnumerateFiles(directory))
            {
                string extension = Path.GetExtension(file).ToLowerInvariant();
                if (extension is not (".ts" or ".tsx" or ".mts" or ".cts"))
                {
                    continue;
                }

                string relativePath = Path.GetRelativePath(fullRoot, file).Replace('\\', '/');
                files.Add(relativePath, File.ReadAllBytes(file));
            }

            foreach (string child in Directory.EnumerateDirectories(directory))
            {
                string name = Path.GetFileName(child);
                if (name.Equals("node_modules", StringComparison.OrdinalIgnoreCase) ||
                    name.Equals(".git", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                FileAttributes attributes = File.GetAttributes(child);
                if ((attributes & FileAttributes.ReparsePoint) == 0)
                {
                    stack.Push(child);
                }
            }
        }

        return files;
    }

    private static LocalRun RunLocal(InputCase input)
    {
        if (input.DecodeError is not null || input.SourceText is null)
        {
            return new LocalRun
            {
                Outcome = "decode_error",
                ErrorType = nameof(DecoderFallbackException),
                ErrorMessage = NormalizeMessage(input.DecodeError ?? "Source text could not be decoded.", input),
            };
        }

        var emitOptions = new SourceEmitOptions(
            NewLineKind.LF,
            removeComments: false,
            emitBOM: false,
            verbatimModuleSyntax: true);
        try
        {
            SourceEmitResult result = SourceEmitter.EmitSourceFile(
                input.SourceText,
                input.LogicalPath,
                emitOptions);
            if (result.Succeeded != (result.Outcome == SourceEmitOutcome.Emitted))
            {
                throw new InvalidOperationException(
                    $"SourceEmitter violated its Succeeded/output contract: outcome={result.Outcome}, succeeded={result.Succeeded}.");
            }

            if (result.Outcome == SourceEmitOutcome.Emitted)
            {
                string javaScript = result.JavaScript
                    ?? throw new InvalidOperationException("Successful emit returned null JavaScript.");
                string outputFileName = result.OutputFileName
                    ?? throw new InvalidOperationException("Successful emit returned no output file name.");
                return new LocalRun
                {
                    Outcome = "emitted",
                    Outputs =
                    [
                        new OutputFileData
                        {
                            Name = outputFileName,
                            Bytes = StrictUtf8.GetBytes(javaScript),
                        },
                    ],
                    Diagnostics = [],
                };
            }

            if (result.Outcome == SourceEmitOutcome.NoOutput)
            {
                if (result.JavaScript is not null || result.OutputFileName is not null || result.Diagnostics.Count != 0)
                {
                    throw new InvalidOperationException(
                        "Filtered no-output result exposed output text, a file name, or diagnostics.");
                }

                return new LocalRun
                {
                    Outcome = "no_output",
                    Outputs = [],
                    Diagnostics = [],
                };
            }

            var diagnostics = new List<DiagnosticInfo>(result.Diagnostics.Count);
            foreach (SourceEmitDiagnostic diagnostic in result.Diagnostics)
            {
                diagnostics.Add(new DiagnosticInfo
                {
                    Code = diagnostic.Code,
                    Category = (int)diagnostic.Category,
                    Pos = diagnostic.Range.Pos,
                    End = diagnostic.Range.End,
                    Message = NormalizeMessage(diagnostic.Message, input),
                });
            }

            return new LocalRun
            {
                Outcome = diagnostics.Any(diagnostic => diagnostic.Code == 5033)
                    ? "emit_diagnostic"
                    : "diagnostics",
                Diagnostics = diagnostics,
            };
        }
        catch (NotSupportedException exception)
        {
            return new LocalRun
            {
                Outcome = "not_supported",
                ErrorType = exception.GetType().Name,
                ErrorMessage = NormalizeMessage(exception.Message, input),
                Diagnostics = [],
            };
        }
        catch (Exception exception)
        {
            return new LocalRun
            {
                Outcome = "exception",
                ErrorType = exception.GetType().Name,
                ErrorMessage = NormalizeMessage(exception.Message, input),
                Diagnostics = [],
            };
        }
    }

    private static GoRun[] RunGoOracle(string goProbePath, IReadOnlyList<InputCase> inputs)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = goProbePath,
            WorkingDirectory = Path.GetDirectoryName(goProbePath) ?? Directory.GetCurrentDirectory(),
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(false),
            StandardOutputEncoding = new UTF8Encoding(false),
            StandardErrorEncoding = new UTF8Encoding(false),
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        startInfo.Environment["GOTOOLCHAIN"] = "local";
        startInfo.Environment["GOWORK"] = "off";
        startInfo.Environment["GOPROXY"] = "off";
        startInfo.Environment["GOSUMDB"] = "off";

        using Process process = Process.Start(startInfo)
            ?? throw new InvalidOperationException("Could not start the Go emit probe.");
        Task<string> standardOutput = process.StandardOutput.ReadToEndAsync();
        Task<string> standardError = process.StandardError.ReadToEndAsync();
        foreach (InputCase input in inputs)
        {
            var request = new GoRequest
            {
                ID = input.Index,
                FilePath = input.PhysicalPath,
                LogicalPath = input.LogicalPath,
            };
            process.StandardInput.WriteLine(JsonSerializer.Serialize(request, CompactJson));
        }

        process.StandardInput.Close();
        if (!process.WaitForExit(600_000))
        {
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException)
            {
            }

            throw new TimeoutException("Go emit probe timed out after 600 seconds.");
        }

        process.WaitForExit();
        string output = standardOutput.GetAwaiter().GetResult();
        string error = standardError.GetAwaiter().GetResult();
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException(
                $"Go emit probe exited with code {process.ExitCode}: {Truncate(error.Trim(), 2000)}");
        }

        var responses = new GoRun?[inputs.Count];
        using var reader = new StringReader(output);
        while (reader.ReadLine() is { } line)
        {
            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            GoResponse response = JsonSerializer.Deserialize<GoResponse>(line, CompactJson)
                ?? throw new InvalidOperationException("Go emit probe returned an empty response.");
            if (response.ID < 0 || response.ID >= responses.Length || responses[response.ID] is not null)
            {
                throw new InvalidOperationException(
                    $"Go emit probe returned an invalid or duplicate request id {response.ID}.");
            }

            responses[response.ID] = ConvertGoResponse(response, inputs[response.ID]);
        }

        for (int index = 0; index < responses.Length; index++)
        {
            if (responses[index] is null)
            {
                throw new InvalidOperationException($"Go emit probe omitted request id {index}.");
            }
        }

        return responses.Select(response => response!).ToArray();
    }

    private static GoRun ConvertGoResponse(GoResponse response, InputCase input)
    {
        var diagnostics = response.Diagnostics.Select(diagnostic => new DiagnosticInfo
        {
            Code = diagnostic.Code,
            Category = diagnostic.Category,
            Pos = diagnostic.Pos,
            End = diagnostic.End,
            Message = NormalizeMessage(diagnostic.Message, input),
        }).ToList();
        var syntaxDiagnostics = response.SyntaxDiagnostics.Select(diagnostic => new DiagnosticInfo
        {
            Code = diagnostic.Code,
            Category = diagnostic.Category,
            Pos = diagnostic.Pos,
            End = diagnostic.End,
            Message = NormalizeMessage(diagnostic.Message, input),
        }).ToList();

        var outputs = new List<OutputFileData>(response.Outputs.Count);
        foreach (GoOutput output in response.Outputs)
        {
            byte[] bytes = Convert.FromBase64String(output.TextBase64);
            if (bytes.Length != output.ByteLength)
            {
                throw new InvalidOperationException(
                    $"Go emit probe returned an inconsistent byte length for request id {response.ID}.");
            }

            outputs.Add(new OutputFileData
            {
                Name = NormalizeMessage(output.Name, input),
                Bytes = bytes,
            });
        }

        return new GoRun
        {
            Ok = response.Ok,
            ErrorType = NormalizeMessage(response.ErrorType, input),
            ErrorMessage = NormalizeMessage(response.ErrorMessage, input),
            Skipped = response.Skipped,
            Outputs = outputs,
            EmittedFiles = response.EmittedFiles.Select(file => NormalizeMessage(file, input)).ToList(),
            Diagnostics = diagnostics,
            SyntaxDiagnostics = syntaxDiagnostics,
        };
    }

    private static FileReport Classify(InputCase input, LocalRun local, GoRun go)
    {
        string? category = null;
        string? detail = null;
        int? firstDifference = null;

        if (local.Outcome == "not_supported")
        {
            category = "unsupported";
            detail = local.ErrorMessage ?? "SourceEmitter rejected the input as unsupported.";
        }
        else if (local.Outcome == "exception")
        {
            category = "emit";
            detail = $"local exception {local.ErrorType}: {local.ErrorMessage}";
        }
        else if (local.Outcome == "decode_error")
        {
            category = "syntax";
            detail = $"input decode error: {local.ErrorMessage}";
        }
        else if (local.Outcome is "diagnostics" or "emit_diagnostic")
        {
            category = local.Outcome == "emit_diagnostic" ? "emit" : "syntax";
            detail = BuildLocalDiagnosticDetail(local.Diagnostics);
        }
        else if (local.Outcome is "emitted" or "no_output")
        {
            int expectedLocalOutputCount = local.Outcome == "emitted" ? 1 : 0;
            if (local.Outputs.Count != expectedLocalOutputCount)
            {
                throw new InvalidOperationException(
                    $"Local outcome {local.Outcome} for record {input.Index} carried {local.Outputs.Count} outputs.");
            }

            if (!go.Ok)
            {
                category = "emit";
                detail = $"go {go.ErrorType}: {go.ErrorMessage}";
            }
            else if (go.Skipped)
            {
                category = "emit";
                detail = "go Program.Emit marked the file as skipped.";
            }
            else if (go.Diagnostics.Count != 0)
            {
                category = "emit";
                detail = "go " + BuildDiagnosticDetail(go.Diagnostics);
            }
            else if (go.Outputs.Count != go.EmittedFiles.Count)
            {
                category = "emit";
                detail = $"go output callback count {go.Outputs.Count} != EmittedFiles count {go.EmittedFiles.Count}";
            }
            else if (go.Outputs.Where((output, index) =>
                !string.Equals(output.Name, go.EmittedFiles[index], StringComparison.Ordinal)).Any())
            {
                category = "emit";
                detail = "go output callback paths disagree with EmittedFiles paths";
            }
            else if (local.Outputs.Count != go.Outputs.Count)
            {
                category = "emit";
                detail =
                    $"output count mismatch: local={local.Outputs.Count}, go={go.Outputs.Count}; " +
                    $"localPaths={FormatOutputPaths(local.Outputs)}; goPaths={FormatOutputPaths(go.Outputs)}";
            }
            else
            {
                for (int index = 0; index < local.Outputs.Count; index++)
                {
                    OutputFileData localOutput = local.Outputs[index];
                    OutputFileData goOutput = go.Outputs[index];
                    if (!string.Equals(localOutput.Name, goOutput.Name, StringComparison.Ordinal))
                    {
                        category = "emit";
                        detail =
                            $"output path mismatch at index {index}: local='{localOutput.Name}', go='{goOutput.Name}'";
                        break;
                    }

                    if (!localOutput.Bytes.AsSpan().SequenceEqual(goOutput.Bytes))
                    {
                        category = "bytes_mismatch";
                        firstDifference = FindFirstDifference(localOutput.Bytes, goOutput.Bytes);
                        detail =
                            $"path='{localOutput.Name}'; firstDifference={firstDifference}; " +
                            $"localBytes={localOutput.Bytes.Length}; goBytes={goOutput.Bytes.Length}";
                        break;
                    }
                }

                if (category is null)
                {
                    category = "pass";
                    detail = null;
                }
            }
        }

        if (category is null)
        {
            throw new InvalidOperationException($"Record {input.Index} was not classified.");
        }

        return new FileReport
        {
            Index = input.Index,
            Corpus = input.Corpus,
            RelativePath = input.RelativePath,
            LogicalPath = input.LogicalPath,
            FileSha256 = input.FileSha256,
            Category = category,
            FirstBlocker = detail is null ? null : $"{category}: {detail}",
            Detail = detail,
            FirstDifference = firstDifference,
            Local = new LocalReport
            {
                Outcome = local.Outcome,
                ErrorType = local.ErrorType,
                ErrorMessage = local.ErrorMessage,
                Outputs = SummarizeOutputs(local.Outputs),
                Diagnostics = local.Diagnostics,
            },
            Go = new GoReport
            {
                Ok = go.Ok,
                ErrorType = go.ErrorType,
                ErrorMessage = go.ErrorMessage,
                Skipped = go.Skipped,
                OutputCount = go.Outputs.Count,
                EmittedFileCount = go.EmittedFiles.Count,
                Outputs = SummarizeOutputs(go.Outputs),
                EmittedFiles = go.EmittedFiles,
                Diagnostics = go.Diagnostics,
                SyntaxDiagnostics = go.SyntaxDiagnostics,
            },
        };
    }

    private static SummaryReport BuildSummary(IReadOnlyList<FileReport> records)
    {
        CategoryCounts categories = CountCategories(records);
        var byCorpus = new List<CorpusSummary>();
        foreach (ManifestSpec spec in CorpusSpecs)
        {
            FileReport[] corpusRecords = records.Where(record => record.Corpus == spec.Label).ToArray();
            CategoryCounts corpusCounts = CountCategories(corpusRecords);
            byCorpus.Add(new CorpusSummary
            {
                Corpus = spec.Label,
                Files = corpusRecords.Length,
                Passed = corpusCounts.Pass,
                Categories = corpusCounts,
                Coverage = (double)corpusCounts.Pass / corpusRecords.Length,
            });
        }

        List<BlockerSummary> blockers = records
            .Where(record => record.Category != "pass")
            .GroupBy(record => (record.Category, Detail: record.Detail ?? "unspecified"))
            .Select(group => new BlockerSummary
            {
                Category = group.Key.Category,
                Blocker = group.Key.Detail,
                Count = group.Count(),
                ExamplePaths = group.Take(5).Select(record => record.LogicalPath).ToList(),
            })
            .OrderByDescending(blocker => blocker.Count)
            .ThenBy(blocker => blocker.Category, StringComparer.Ordinal)
            .ThenBy(blocker => blocker.Blocker, StringComparer.Ordinal)
            .ToList();

        int passed = categories.Pass;
        return new SummaryReport
        {
            Upstream = new UpstreamIdentity
            {
                Repository = "microsoft/TypeScript",
                Version = UpstreamVersion,
                Commit = UpstreamCommit,
            },
            Configuration = new EmitConfigurationReport
            {
                Target = "ESNext",
                Module = "ESNext",
                VerbatimModuleSyntax = true,
                NewLine = "LF",
                RemoveComments = false,
                EmitBOM = false,
            },
            ExpectedDenominator = ExpectedTotalFiles,
            ProcessedFiles = records.Count,
            PassedFiles = passed,
            FailedFiles = records.Count - passed,
            Coverage = (double)passed / records.Count,
            Complete = records.Count == ExpectedTotalFiles && passed == records.Count,
            Categories = categories,
            ByCorpus = byCorpus,
            UniqueBlockerCount = blockers.Count,
            FirstBlockers = blockers,
        };
    }

    private static CategoryCounts CountCategories(IReadOnlyList<FileReport> records)
    {
        return new CategoryCounts
        {
            Pass = records.Count(record => record.Category == "pass"),
            Unsupported = records.Count(record => record.Category == "unsupported"),
            Syntax = records.Count(record => record.Category == "syntax"),
            Emit = records.Count(record => record.Category == "emit"),
            BytesMismatch = records.Count(record => record.Category == "bytes_mismatch"),
        };
    }

    private static void WriteReports(
        string reportDirectory,
        IReadOnlyList<FileReport> records,
        SummaryReport summary)
    {
        Directory.CreateDirectory(reportDirectory);
        string filesPath = Path.Combine(reportDirectory, "emit-corpus-files.jsonl");
        using (var stream = new StreamWriter(filesPath, append: false, new UTF8Encoding(false)))
        {
            foreach (FileReport record in records)
            {
                stream.WriteLine(JsonSerializer.Serialize(record, CompactJson));
            }
        }

        string summaryJsonPath = Path.Combine(reportDirectory, "emit-corpus-summary.json");
        string summaryJson = JsonSerializer.Serialize(summary, IndentedJson)
            .Replace("\r\n", "\n", StringComparison.Ordinal) + "\n";
        File.WriteAllText(summaryJsonPath, summaryJson, new UTF8Encoding(false));

        string summaryMarkdownPath = Path.Combine(reportDirectory, "emit-corpus-summary.md");
        File.WriteAllText(summaryMarkdownPath, BuildMarkdown(summary), new UTF8Encoding(false));
    }

    private static string BuildMarkdown(SummaryReport summary)
    {
        var markdown = new StringBuilder();
        markdown.AppendLine("# Emit corpus report").AppendLine();
        markdown.AppendLine(
            $"Upstream: `{summary.Upstream.Repository}` {summary.Upstream.Version} at `{summary.Upstream.Commit}`.")
            .AppendLine();
        markdown.AppendLine(
            $"Configuration: target `{summary.Configuration.Target}`, module `{summary.Configuration.Module}`, " +
            $"`verbatimModuleSyntax={summary.Configuration.VerbatimModuleSyntax.ToString().ToLowerInvariant()}`, " +
            $"newline `{summary.Configuration.NewLine}`, " +
            $"removeComments={summary.Configuration.RemoveComments.ToString().ToLowerInvariant()}, " +
            $"emitBOM={summary.Configuration.EmitBOM.ToString().ToLowerInvariant()}.")
            .AppendLine();
        markdown.AppendLine(
            $"Denominator: **{summary.ExpectedDenominator}** locked files; processed **{summary.ProcessedFiles}**; " +
            $"passed **{summary.PassedFiles}**; failed **{summary.FailedFiles}**; " +
            $"coverage **{summary.Coverage.ToString("0.00%", CultureInfo.InvariantCulture)}**; " +
            $"complete: **{summary.Complete.ToString().ToLowerInvariant()}**.")
            .AppendLine();

        markdown.AppendLine("| Corpus | Files | Passed | unsupported | syntax | emit | bytes mismatch |");
        markdown.AppendLine("| --- | ---: | ---: | ---: | ---: | ---: | ---: |");
        foreach (CorpusSummary corpus in summary.ByCorpus)
        {
            markdown.AppendLine(
                $"| `{corpus.Corpus}` | {corpus.Files} | {corpus.Passed} | {corpus.Categories.Unsupported} | " +
                $"{corpus.Categories.Syntax} | {corpus.Categories.Emit} | {corpus.Categories.BytesMismatch} |");
        }

        markdown.AppendLine(
            $"| Total | {summary.ProcessedFiles} | {summary.Categories.Pass} | {summary.Categories.Unsupported} | " +
            $"{summary.Categories.Syntax} | {summary.Categories.Emit} | {summary.Categories.BytesMismatch} |")
            .AppendLine();
        markdown.AppendLine($"Unique first-blocker groups: **{summary.UniqueBlockerCount}**.").AppendLine();
        if (summary.FirstBlockers.Count == 0)
        {
            markdown.AppendLine("No first blockers were observed; every file matched output count, paths, and bytes.");
        }
        else
        {
            markdown.AppendLine("The table below lists the top 30 groups by file count.");
            markdown.AppendLine("| Category | First blocker | Files | Examples |");
            markdown.AppendLine("| --- | --- | ---: | --- |");
            foreach (BlockerSummary blocker in summary.FirstBlockers.Take(30))
            {
                string examples = string.Join(", ", blocker.ExamplePaths.Take(3));
                markdown.AppendLine(
                    $"| `{blocker.Category}` | {EscapeMarkdownCell(blocker.Blocker, 220)} | {blocker.Count} | " +
                    $"{EscapeMarkdownCell(examples, 220)} |");
            }
        }

        markdown.AppendLine();
        markdown.AppendLine("Per-file first blockers and outcome metadata are recorded in `emit-corpus-files.jsonl`.");
        markdown.AppendLine("The run exits `0` only when all 282 locked files pass; incomplete runs exit `1`.");
        return markdown.ToString();
    }

    private static string BuildLocalDiagnosticDetail(IReadOnlyList<DiagnosticInfo> diagnostics)
    {
        return diagnostics.Count == 0
            ? "SourceEmitter returned a failed result without diagnostics."
            : BuildDiagnosticDetail(diagnostics);
    }

    private static string BuildDiagnosticDetail(IReadOnlyList<DiagnosticInfo> diagnostics)
    {
        DiagnosticInfo first = diagnostics[0];
        string detail = $"TS{first.Code} {first.Message} [{first.Pos},{first.End})";
        return diagnostics.Count > 1 ? $"{detail} (+{diagnostics.Count - 1} more)" : detail;
    }

    private static List<OutputSummary> SummarizeOutputs(IReadOnlyList<OutputFileData> outputs)
    {
        return outputs.Select(output => new OutputSummary
        {
            Name = output.Name,
            ByteLength = output.Bytes.Length,
            Sha256 = Sha256Hex(output.Bytes),
        }).ToList();
    }

    private static string FormatOutputPaths(IReadOnlyList<OutputFileData> outputs)
    {
        return "[" + string.Join(",", outputs.Select(output => output.Name)) + "]";
    }

    private static int FindFirstDifference(byte[] local, byte[] go)
    {
        int common = Math.Min(local.Length, go.Length);
        for (int index = 0; index < common; index++)
        {
            if (local[index] != go[index])
            {
                return index;
            }
        }

        return common;
    }

    private static string NormalizeMessage(string message, InputCase input)
    {
        if (string.IsNullOrEmpty(message))
        {
            return string.Empty;
        }

        string normalized = message
            .Replace(input.PhysicalPath, "<file>", StringComparison.OrdinalIgnoreCase)
            .Replace(input.LogicalPath, "<file>", StringComparison.Ordinal);
        normalized = WhitespacePattern.Replace(normalized, " ").Trim();
        return Truncate(normalized, 800);
    }

    private static string EscapeMarkdownCell(string value, int maxLength)
    {
        return Truncate(value, maxLength)
            .Replace("|", "\\|", StringComparison.Ordinal)
            .Replace("`", "'", StringComparison.Ordinal);
    }

    private static string Truncate(string value, int maxLength)
    {
        return value.Length <= maxLength ? value : value[..(maxLength - 3)] + "...";
    }

    private static string Sha256Hex(byte[] bytes)
    {
        return Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
    }

    internal sealed class ParsedArguments
    {
        public string? VueRoot { get; set; }
        public string? HonoRoot { get; set; }
        public string? GoProbe { get; set; }
        public string? ReportDirectory { get; set; }
        public string? ManifestDirectory { get; set; }
    }
}

internal sealed record ManifestSpec(
    string Label,
    int ExpectedFileCount,
    string ExpectedTreeSha256,
    string[] EnvironmentNames);

internal sealed class InputCase
{
    public int Index { get; init; }
    public string Corpus { get; init; } = string.Empty;
    public string RelativePath { get; init; } = string.Empty;
    public string LogicalPath { get; init; } = string.Empty;
    public string PhysicalPath { get; init; } = string.Empty;
    public string? SourceText { get; init; }
    public string? DecodeError { get; init; }
    public string FileSha256 { get; init; } = string.Empty;
}

internal sealed class DiagnosticInfo
{
    public int Code { get; set; }
    public int Category { get; set; }
    public int Pos { get; set; }
    public int End { get; set; }
    public string Message { get; set; } = string.Empty;
}

internal sealed class LocalRun
{
    public string Outcome { get; init; } = string.Empty;
    public List<OutputFileData> Outputs { get; init; } = [];
    public List<DiagnosticInfo> Diagnostics { get; init; } = [];
    public string? ErrorType { get; init; }
    public string? ErrorMessage { get; init; }
}

internal sealed class OutputFileData
{
    public string Name { get; init; } = string.Empty;
    public byte[] Bytes { get; init; } = [];
}

internal sealed class GoRun
{
    public bool Ok { get; init; }
    public string ErrorType { get; init; } = string.Empty;
    public string ErrorMessage { get; init; } = string.Empty;
    public bool Skipped { get; init; }
    public List<OutputFileData> Outputs { get; init; } = [];
    public List<string> EmittedFiles { get; init; } = [];
    public List<DiagnosticInfo> Diagnostics { get; init; } = [];
    public List<DiagnosticInfo> SyntaxDiagnostics { get; init; } = [];
}

internal sealed class FileReport
{
    public int Index { get; set; }
    public string Corpus { get; set; } = string.Empty;
    public string RelativePath { get; set; } = string.Empty;
    public string LogicalPath { get; set; } = string.Empty;
    public string FileSha256 { get; set; } = string.Empty;
    public string Category { get; set; } = string.Empty;
    public string? FirstBlocker { get; set; }
    public string? Detail { get; set; }
    public int? FirstDifference { get; set; }
    public LocalReport Local { get; set; } = new();
    public GoReport Go { get; set; } = new();
}

internal sealed class LocalReport
{
    public string Outcome { get; set; } = string.Empty;
    public string? ErrorType { get; set; }
    public string? ErrorMessage { get; set; }
    public List<OutputSummary> Outputs { get; set; } = [];
    public List<DiagnosticInfo> Diagnostics { get; set; } = [];
}

internal sealed class OutputSummary
{
    public string Name { get; set; } = string.Empty;
    public int ByteLength { get; set; }
    public string Sha256 { get; set; } = string.Empty;
}

internal sealed class GoReport
{
    public bool Ok { get; set; }
    public string ErrorType { get; set; } = string.Empty;
    public string ErrorMessage { get; set; } = string.Empty;
    public bool Skipped { get; set; }
    public int OutputCount { get; set; }
    public int EmittedFileCount { get; set; }
    public List<OutputSummary> Outputs { get; set; } = [];
    public List<string> EmittedFiles { get; set; } = [];
    public List<DiagnosticInfo> Diagnostics { get; set; } = [];
    public List<DiagnosticInfo> SyntaxDiagnostics { get; set; } = [];
}

internal sealed class SummaryReport
{
    public int SchemaVersion { get; set; } = 1;
    public UpstreamIdentity Upstream { get; set; } = new();
    public EmitConfigurationReport Configuration { get; set; } = new();
    public int ExpectedDenominator { get; set; }
    public int ProcessedFiles { get; set; }
    public int PassedFiles { get; set; }
    public int FailedFiles { get; set; }
    public double Coverage { get; set; }
    public bool Complete { get; set; }
    public CategoryCounts Categories { get; set; } = new();
    public List<CorpusSummary> ByCorpus { get; set; } = [];
    public int UniqueBlockerCount { get; set; }
    public List<BlockerSummary> FirstBlockers { get; set; } = [];
}

internal sealed class UpstreamIdentity
{
    public string Repository { get; set; } = string.Empty;
    public string Version { get; set; } = string.Empty;
    public string Commit { get; set; } = string.Empty;
}

internal sealed class EmitConfigurationReport
{
    public string Target { get; set; } = string.Empty;
    public string Module { get; set; } = string.Empty;
    public bool VerbatimModuleSyntax { get; set; }
    public string NewLine { get; set; } = string.Empty;
    public bool RemoveComments { get; set; }
    public bool EmitBOM { get; set; }
}

internal sealed class CategoryCounts
{
    public int Pass { get; set; }
    public int Unsupported { get; set; }
    public int Syntax { get; set; }
    public int Emit { get; set; }
    public int BytesMismatch { get; set; }
}

internal sealed class CorpusSummary
{
    public string Corpus { get; set; } = string.Empty;
    public int Files { get; set; }
    public int Passed { get; set; }
    public double Coverage { get; set; }
    public CategoryCounts Categories { get; set; } = new();
}

internal sealed class BlockerSummary
{
    public string Category { get; set; } = string.Empty;
    public string Blocker { get; set; } = string.Empty;
    public int Count { get; set; }
    public List<string> ExamplePaths { get; set; } = [];
}

internal sealed class GoRequest
{
    [JsonPropertyName("id")]
    public int ID { get; set; }
    public string FilePath { get; set; } = string.Empty;
    public string LogicalPath { get; set; } = string.Empty;
}

internal sealed class GoDiagnostic
{
    public int Code { get; set; }
    public int Category { get; set; }
    public int Pos { get; set; }
    public int End { get; set; }
    public string Message { get; set; } = string.Empty;
}

internal sealed class GoOutput
{
    public string Name { get; set; } = string.Empty;
    public string TextBase64 { get; set; } = string.Empty;
    public int ByteLength { get; set; }
}

internal sealed class GoResponse
{
    [JsonPropertyName("id")]
    public int ID { get; set; }

    [JsonPropertyName("ok")]
    public bool Ok { get; set; }
    public string ErrorType { get; set; } = string.Empty;
    public string ErrorMessage { get; set; } = string.Empty;
    public bool Skipped { get; set; }
    public List<GoOutput> Outputs { get; set; } = [];
    public List<string> EmittedFiles { get; set; } = [];
    public List<GoDiagnostic> Diagnostics { get; set; } = [];
    public List<GoDiagnostic> SyntaxDiagnostics { get; set; } = [];
}
