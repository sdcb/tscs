// Apache-2.0 modifications of microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Source-generated metadata keeps the verifier compatible with NativeAOT.

using System.Text.Json.Serialization;

namespace TypeScriptCS.Verify.LSPTransport;

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    PropertyNameCaseInsensitive = true,
    WriteIndented = false)]
[JsonSerializable(typeof(OracleOutput))]
[JsonSerializable(typeof(FrameReadResult))]
[JsonSerializable(typeof(BytesResult))]
[JsonSerializable(typeof(IdResult))]
[JsonSerializable(typeof(ErrorValue))]
[JsonSerializable(typeof(RequestValue))]
[JsonSerializable(typeof(ResponseValue))]
[JsonSerializable(typeof(ParseResult))]
[JsonSerializable(typeof(CancelResult))]
internal sealed partial class OracleJsonContext : JsonSerializerContext
{
}
