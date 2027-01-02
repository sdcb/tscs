// Apache-2.0 modifications of microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// JSON records exchanged with the offline Go oracle.

namespace TypeScriptCS.Verify.LSPTransport;

internal sealed class OracleOutput
{
    public string GoVersion { get; set; } = string.Empty;

    public FrameReadResult[] Frames { get; set; } = [];

    public BytesResult[] Writes { get; set; } = [];

    public IdResult[] Ids { get; set; } = [];

    public BytesResult[] Marshals { get; set; } = [];

    public ParseResult[] Parses { get; set; } = [];

    public BytesResult[] Errors { get; set; } = [];

    public CancelResult[] Cancels { get; set; } = [];
}

internal sealed class FrameReadResult
{
    public string Name { get; set; } = string.Empty;

    public string[] Frames { get; set; } = [];

    public string Error { get; set; } = string.Empty;
}

internal sealed class BytesResult
{
    public string Name { get; set; } = string.Empty;

    public string Output { get; set; } = string.Empty;

    public string Error { get; set; } = string.Empty;
}

internal sealed class IdResult
{
    public string Name { get; set; } = string.Empty;

    public string String { get; set; } = string.Empty;

    public bool TryInt { get; set; }

    public int Int { get; set; }

    public int MustInt { get; set; }

    public bool MustIntPanic { get; set; }

    public string PanicText { get; set; } = string.Empty;

    public string Marshal { get; set; } = string.Empty;

    public string ErrorCode { get; set; } = string.Empty;
}

internal sealed class ErrorValue
{
    public int Code { get; set; }

    public string Message { get; set; } = string.Empty;

    public bool HasData { get; set; }

    public string Data { get; set; } = string.Empty;
}

internal sealed class RequestValue
{
    public bool HasID { get; set; }

    public string ID { get; set; } = string.Empty;

    public bool IDInteger { get; set; }

    public int IDInt { get; set; }

    public string Method { get; set; } = string.Empty;

    public bool HasParams { get; set; }

    public string Params { get; set; } = string.Empty;
}

internal sealed class ResponseValue
{
    public bool HasID { get; set; }

    public string ID { get; set; } = string.Empty;

    public bool IDInteger { get; set; }

    public int IDInt { get; set; }

    public bool HasResult { get; set; }

    public string Result { get; set; } = string.Empty;

    public ErrorValue? Error { get; set; }
}

internal sealed class ParseResult
{
    public string Name { get; set; } = string.Empty;

    public string ErrorCode { get; set; } = string.Empty;

    public int Kind { get; set; }

    public bool IsRequest { get; set; }

    public bool IsNotification { get; set; }

    public bool IsResponse { get; set; }

    public RequestValue? Request { get; set; }

    public ResponseValue? Response { get; set; }

    public string Remarshal { get; set; } = string.Empty;
}

internal sealed class CancelResult
{
    public string Name { get; set; } = string.Empty;

    public string ErrorCode { get; set; } = string.Empty;

    public bool HasID { get; set; }

    public string ID { get; set; } = string.Empty;

    public bool TryInt { get; set; }

    public int Int { get; set; }
}
