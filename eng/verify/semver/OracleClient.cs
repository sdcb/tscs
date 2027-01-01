// Derived from microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7), internal/semver.
// Apache-2.0 modifications for TypeScriptCS: manages the offline Go 1.27.4 oracle process.

using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace TypeScriptCS.Verify.Semver;

internal sealed class OracleRequest
{
    public string Op { get; init; } = string.Empty;

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Text { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Left { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Right { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string?[]? Versions { get; init; }
}

internal sealed class OracleResponse
{
    public string Value { get; init; } = string.Empty;

    public bool Ok { get; init; }

    public string ErrorKind { get; init; } = string.Empty;

    public string ErrorMessage { get; init; } = string.Empty;

    public int? Comparison { get; init; }

    public bool[]? Tests { get; init; }

    public string? Panic { get; init; }

    public int[]? PrereleaseRunes { get; init; }

    public int[]? BuildRunes { get; init; }

    public int[]? TrimSpaceRunes { get; init; }
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(OracleRequest))]
[JsonSerializable(typeof(OracleResponse))]
internal partial class OracleJsonContext : JsonSerializerContext
{
}

/// <summary>Owns a request/response session with the committed Go semver oracle.</summary>
internal sealed class OracleClient : IDisposable
{
    private readonly Process _process;
    private readonly StreamWriter _writer;
    private readonly StreamReader _reader;
    private readonly Task<string> _errorTask;
    private bool _completed;

    private OracleClient(Process process, string requiredGoVersion)
    {
        _process = process;
        _writer = process.StandardInput;
        _writer.AutoFlush = true;
        _reader = process.StandardOutput;
        _errorTask = process.StandardError.ReadToEndAsync();

        string? headerLine = _reader.ReadLine();
        if (headerLine is null)
        {
            _process.WaitForExit(5_000);
            string error = _errorTask.IsCompleted ? _errorTask.GetAwaiter().GetResult() : string.Empty;
            throw new InvalidDataException("Go semver oracle produced no header: " + error.Trim());
        }

        using JsonDocument header = JsonDocument.Parse(headerLine);
        JsonElement root = header.RootElement;
        if (!root.TryGetProperty("magic", out JsonElement magic) ||
            !string.Equals(magic.GetString(), "SEM1", StringComparison.Ordinal))
        {
            throw new InvalidDataException("Go semver oracle reported an unexpected magic value.");
        }
        if (!root.TryGetProperty("goVersion", out JsonElement goVersion) ||
            !string.Equals(goVersion.GetString(), requiredGoVersion, StringComparison.Ordinal))
        {
            string reportedGoVersion = goVersion.GetString() ?? "<missing>";
            throw new InvalidDataException(
                $"Go semver oracle version: expected {requiredGoVersion}, got {reportedGoVersion}.");
        }
    }

    public static OracleClient Start(string workingDirectory, string requiredGoVersion)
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
            StandardInputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
            StandardOutputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
            StandardErrorEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
        };
        startInfo.ArgumentList.Add("run");
        startInfo.ArgumentList.Add(".");
        startInfo.Environment["GOTOOLCHAIN"] = requiredGoVersion;
        startInfo.Environment["GOWORK"] = "off";
        startInfo.Environment["GOPROXY"] = "off";
        startInfo.Environment["GOFLAGS"] = "";

        Process? process = Process.Start(startInfo);
        if (process is null)
        {
            throw new InvalidOperationException("Failed to start the Go semver oracle process.");
        }
        return new OracleClient(process, requiredGoVersion);
    }

    public OracleResponse Send(OracleRequest request)
    {
        ObjectDisposedException.ThrowIf(_completed, this);
        _writer.WriteLine(JsonSerializer.Serialize(request, OracleJsonContext.Default.OracleRequest));
        string? line = _reader.ReadLine();
        if (line is null)
        {
            string error = GetErrorText();
            throw new InvalidOperationException(
                $"Go semver oracle exited before replying to '{request.Op}': {error.Trim()}");
        }
        return JsonSerializer.Deserialize(line, OracleJsonContext.Default.OracleResponse) ??
            throw new InvalidDataException($"Go semver oracle returned a null response for '{request.Op}'.");
    }

    public void Complete()
    {
        if (_completed)
        {
            return;
        }
        _completed = true;
        _writer.Close();
        if (!_process.WaitForExit(10_000))
        {
            _process.Kill(entireProcessTree: true);
            throw new TimeoutException("Go semver oracle did not exit after its input was closed.");
        }
        string standardError = _errorTask.GetAwaiter().GetResult();
        int exitCode = _process.ExitCode;
        _process.Dispose();
        if (exitCode != 0)
        {
            throw new InvalidOperationException(
                $"Go semver oracle exited with code {exitCode}: {standardError.Trim()}");
        }
    }

    public void Dispose()
    {
        if (_completed)
        {
            return;
        }
        _completed = true;
        try
        {
            _writer.Close();
        }
        catch (IOException)
        {
        }

        if (!_process.WaitForExit(2_000))
        {
            try
            {
                _process.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException)
            {
            }
        }
        _process.Dispose();
    }

    private string GetErrorText()
    {
        if (!_process.HasExited)
        {
            _process.WaitForExit(5_000);
        }
        return _errorTask.IsCompleted ? _errorTask.GetAwaiter().GetResult() : string.Empty;
    }
}
