// Apache-2.0 modifications of microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Standalone differential verifier for the C# LSP transport slice.

using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using TypeScriptCS.Lsp.Transport;

namespace TypeScriptCS.Verify.LSPTransport;

internal static class Program
{
    private const string RequiredGoVersion = "go1.27.4";

    private static int Main(string[] args)
    {
        try
        {
            string repositoryRoot = FindRepositoryRoot();
            string upstreamInternal = ResolveUpstreamInternal(repositoryRoot, ParseUpstreamArgument(args));
            VerifyRequiredFiles(upstreamInternal);

            OracleOutput actual = BuildLocalResults();
            OracleOutput expected = RunGoOracle(repositoryRoot, upstreamInternal);
            if (!expected.GoVersion.StartsWith(RequiredGoVersion, StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    $"Go oracle ran with {expected.GoVersion}; expected {RequiredGoVersion}.");
            }

            RequireSameSection(expected.Frames, actual.Frames, "frame reads");
            RequireSameSection(expected.Writes, actual.Writes, "frame writes");
            RequireSameSection(expected.Ids, actual.Ids, "IDs");
            RequireSameSection(expected.Marshals, actual.Marshals, "message serialization");
            RequireSameSection(expected.Parses, actual.Parses, "message parsing");
            RequireSameSection(expected.Errors, actual.Errors, "error strings");
            RequireSameSection(expected.Cancels, actual.Cancels, "cancel params");

            VerifyDirectTransportChecks();
            VerifyCancellationChecks();

            Console.WriteLine(
                $"PASS LSP transport: {actual.Frames.Length} framed-read cases, " +
                $"{actual.Writes.Length} framed-write cases, {actual.Ids.Length} ID cases, " +
                $"{actual.Marshals.Length} serialization cases, {actual.Parses.Length} parse cases, " +
                $"{actual.Errors.Length} error cases, {actual.Cancels.Length} cancellation-param cases, " +
                $"and direct streaming/cancellation checks matched {RequiredGoVersion}.");
            return 0;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine(exception.Message);
            return 1;
        }
    }

    private static OracleOutput BuildLocalResults()
    {
        var result = new OracleOutput
        {
            GoVersion = "local",
            Frames = BuildLocalFrames(),
            Writes = BuildLocalWrites(),
            Ids = BuildLocalIds(),
            Marshals = BuildLocalMarshals(),
            Parses = BuildLocalParses(),
            Errors = BuildLocalErrors(),
            Cancels = BuildLocalCancels(),
        };
        return result;
    }

    private static FrameReadResult[] BuildLocalFrames()
    {
        byte[] p1 = Encoding.UTF8.GetBytes(
            "{\"jsonrpc\":\"2.0\",\"id\":\"α\",\"method\":\"测试/émoji\",\"params\":{\"text\":\"你好🙂\"}}");
        byte[] p2 = Encoding.UTF8.GetBytes(
            "{\"jsonrpc\":\"2.0\",\"id\":7,\"result\":{\"message\":\"第二帧\"}}");
        byte[] p3 = Encoding.UTF8.GetBytes(
            "{\"jsonrpc\":\"2.0\",\"method\":\"窗口/log\",\"params\":[\"नमस्ते\",1,true]}");

        (string Name, byte[] Data, int MaxChunk)[] inputs =
        [
            ("empty", Encoding.ASCII.GetBytes("Content-Length: 0\r\n\r\n"), 2),
            ("early-end", Encoding.ASCII.GetBytes("oops"), 2),
            ("negative", Encoding.ASCII.GetBytes("Content-Length: -1\r\n\r\n"), 3),
            ("invalid-content", Encoding.ASCII.GetBytes("Content-Length: 1\r\n\r\n{"), 1),
            ("valid-content", Encoding.ASCII.GetBytes("Content-Length: 2\r\n\r\n{}"), 1),
            ("extra-header", Encoding.ASCII.GetBytes("Content-Length: 2\r\nExtra: 1\r\n\r\n{}"), 4),
            ("truncated", Encoding.ASCII.GetBytes("Content-Length: 100\r\n\r\n{}"), 5),
            ("missing-length", Encoding.ASCII.GetBytes("Content-Length: \r\n\r\n{}"), 2),
            ("invalid-header", Encoding.ASCII.GetBytes("Nope\r\n\r\n{}"), 2),
            ("unknown-and-repeated", Encoding.ASCII.GetBytes("X-Test: a:b\r\nContent-Length: 1\r\nContent-Length: 2\r\n\r\n{}"), 3),
            ("lf-blank-rejected", Encoding.ASCII.GetBytes("Content-Length: 2\r\n\n{}"), 2),
            ("plus-length", Encoding.ASCII.GetBytes("Content-Length: +2\r\n\r\n{}"), 1),
            ("whitespace-length", Encoding.ASCII.GetBytes("Content-Length: \t2 \r\n\r\n{}"), 2),
            ("zero-prefixed-length", Encoding.ASCII.GetBytes("Content-Length: 0002\r\n\r\n{}"), 2),
            ("lf-header-line", Encoding.ASCII.GetBytes("Content-Length: 2\n\r\n{}"), 2),
            ("bare-lf-blank", Encoding.ASCII.GetBytes("Content-Length: 2\n\n{}"), 2),
            ("fraction-length", Encoding.ASCII.GetBytes("Content-Length: 1.5\r\n\r\n{}"), 2),
            ("overflow-length", Encoding.ASCII.GetBytes("Content-Length: 999999999999999999999999\r\n\r\n{}"), 2),
            ("invalid-then-valid", Encoding.ASCII.GetBytes("Content-Length: nope\r\nContent-Length: 2\r\n\r\n{}"), 2),
            ("unicode-space-length", Encoding.UTF8.GetBytes("Content-Length: \u00a02\u00a0\r\n\r\n{}"), 2),
            ("printable-invalid-header", Encoding.UTF8.GetBytes("é🧪\r\n\r\n{}"), 2),
            ("control-invalid-header", Encoding.UTF8.GetBytes("\u0001\r\n\r\n{}"), 2),
            ("invalid-utf8-invalid-header", new byte[] { 0xff, (byte)'\r', (byte)'\n', (byte)'\r', (byte)'\n' }, 2),
            ("non-ascii-multi-frame", Concatenate(Frame(p1), Frame(p2), Frame(p3)), 1),
            ("non-ascii-multi-frame-chunks", Concatenate(Frame(p3), Frame(p1), Frame(p2)), 3),
        ];

        var results = new List<FrameReadResult>(inputs.Length);
        foreach ((string name, byte[] data, int maxChunk) in inputs)
        {
            var reader = new Reader(new ChunkedStream(data, maxChunk));
            var frames = new List<string>();
            string error = string.Empty;
            while (true)
            {
                try
                {
                    byte[]? payload = reader.Read();
                    if (payload is null)
                    {
                        break;
                    }

                    frames.Add(B64(payload));
                }
                catch (JsonRpcTransportException exception)
                {
                    error = exception.Message;
                    break;
                }
            }

            results.Add(new FrameReadResult { Name = name, Frames = [.. frames], Error = error });
        }

        return [.. results];
    }

    private static BytesResult[] BuildLocalWrites()
    {
        byte[] p1 = Encoding.UTF8.GetBytes(
            "{\"jsonrpc\":\"2.0\",\"id\":\"α\",\"method\":\"测试/émoji\",\"params\":{\"text\":\"你好🙂\"}}");
        byte[][] payloads =
        [
            Encoding.ASCII.GetBytes("{}"),
            Encoding.UTF8.GetBytes("{\"key\":\"你好🙂\"}"),
            p1,
            [],
        ];

        var results = new List<BytesResult>(payloads.Length);
        for (int index = 0; index < payloads.Length; index++)
        {
            using var stream = new MemoryStream();
            var writer = new Writer(stream);
            writer.Write(payloads[index]);
            results.Add(new BytesResult
            {
                Name = $"write-{index.ToString(CultureInfo.InvariantCulture)}",
                Output = B64(stream.ToArray()),
            });
        }

        return [.. results];
    }

    private static IdResult[] BuildLocalIds()
    {
        var results = new List<IdResult>
        {
            DescribeID("int-zero", ID.NewInt(0)),
            DescribeID("int-negative", ID.NewInt(-42)),
            DescribeID("int-max", ID.NewInt(int.MaxValue)),
            DescribeID("string-ascii", ID.NewString("abc")),
            DescribeID("string-unicode", ID.NewString("αβ/你好")),
            DescribeID("string-empty-normalizes-to-zero", ID.NewString(string.Empty)),
            DescribeID("new-id-int", ID.New(IntegerOrString.FromInt(7))),
            DescribeID("new-id-string", ID.New(IntegerOrString.FromString("z"))),
        };

        string[] tokens = ["\"hello\"", "\"\"", "\"a\\u0062\"", "0", "-0", "-7", "2147483647", "-2147483648", "2147483648", "-2147483649", "1.0", "1e0", "1.5", "true", "null"];
        foreach (string token in tokens)
        {
            try
            {
                ID id = JsonRPCWire.ParseID(Encoding.UTF8.GetBytes(token));
                results.Add(DescribeID("parse-" + token, id));
            }
            catch
            {
                results.Add(new IdResult { Name = "parse-" + token, ErrorCode = "Other" });
            }
        }

        return [.. results];
    }

    private static IdResult DescribeID(string name, ID id)
    {
        var result = new IdResult
        {
            Name = name,
            String = id.String(),
            TryInt = id.TryInt(out int tryValue),
            Int = tryValue,
            Marshal = B64(JsonRPCWire.SerializeID(id)),
        };

        try
        {
            result.MustInt = id.MustInt();
        }
        catch (InvalidOperationException exception)
        {
            result.MustIntPanic = true;
            result.PanicText = exception.Message;
        }

        return result;
    }

    private static BytesResult[] BuildLocalMarshals()
    {
        string text = "invalid <b>&amp; \"quoted\" \\ \b\f\n\r\t\u0001 你好 é 🙂 \u2028 \u2029";
        JsonValue dataValue = JsonValue.Parse(Encoding.UTF8.GetBytes("{\"detail\":\"line\\nbreak\",\"n\":1}"));
        JsonValue paramsValue = JsonValue.Parse(Encoding.UTF8.GetBytes("{ \"x\" : 1, \"text\" : \"你好🙂\" }"));
        JsonValue resultValue = JsonValue.Parse(Encoding.UTF8.GetBytes("{\"ok\":true,\"value\":\"é\"}"));
        JsonValue arrayValue = JsonValue.Parse(Encoding.UTF8.GetBytes("[\"नमस्ते\", 2, null]"));

        object[] messages =
        [
            new ResponseMessage { ID = ID.NewInt(1), Result = resultValue },
            new ResponseMessage { ID = ID.NewString("a"), Result = JsonValue.Parse("null"u8) },
            new ResponseMessage { ID = ID.NewInt(2) },
            new ResponseMessage
            {
                ID = ID.NewInt(2),
                Error = new ResponseError { Code = -32601, Message = text, Data = dataValue },
            },
            new ResponseMessage
            {
                ID = ID.NewString("err"),
                Error = new ResponseError { Code = -32800, Message = "RequestCancelled" },
            },
            new RequestMessage { ID = ID.NewString("ts1\"\\你好"), Method = "workspace/configuration", Params = paramsValue },
            new RequestMessage { ID = ID.NewInt(-7), Method = "custom/test", Params = arrayValue },
            new RequestMessage { ID = ID.NewInt(9), Method = "shutdown" },
            new RequestMessage { Method = "window/logMessage", Params = paramsValue },
            new RequestMessage { ID = ID.NewString(string.Empty), Method = "x" },
            new RequestMessage { Method = string.Empty },
            new ResponseMessage
            {
                ID = ID.NewInt(int.MinValue),
                Result = JsonValue.Parse(Encoding.UTF8.GetBytes("{ \"line\" : \"a\\n\\u4f60\" }")),
                Error = new ResponseError
                {
                    Code = 1,
                    Message = "m",
                    Data = JsonValue.Parse(Encoding.UTF8.GetBytes("[ 1, 2 ]")),
                },
            },
            JsonRPCWire.NewCancelRequestNotification(IntegerOrString.FromInt(-12)),
            JsonRPCWire.NewCancelRequestNotification(IntegerOrString.FromString("请求-α")),
            JsonRPCWire.NewCancelRequestNotification(IntegerOrString.FromString(string.Empty)),
        ];
        string[] names =
        [
            "response-result",
            "response-null-result",
            "response-omitted-result",
            "response-error-data",
            "response-error-no-data",
            "request-string-id",
            "request-int-id-array",
            "request-no-params",
            "notification-text",
            "request-empty-string-id",
            "notification-empty-method",
            "response-compact-result",
            "cancel-int",
            "cancel-string",
            "cancel-empty-string",
        ];

        var results = new List<BytesResult>(messages.Length);
        for (int index = 0; index < messages.Length; index++)
        {
            byte[] output = messages[index] switch
            {
                ResponseMessage response => JsonRPCWire.Serialize(response),
                RequestMessage request => JsonRPCWire.Serialize(request),
                _ => throw new InvalidOperationException("unsupported message case"),
            };
            results.Add(new BytesResult { Name = names[index], Output = B64(output) });
        }

        return [.. results];
    }

    private static ParseResult[] BuildLocalParses()
    {
        (string Name, string Data)[] inputs =
        [
            ("request-int", "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"initialize\",\"params\":{ \"capabilities\" : {} }}"),
            ("request-string-array", "{\"jsonrpc\":\"2.0\",\"id\":\"abc\",\"method\":\"custom/array\",\"params\":[\"你好\",1,null]}"),
            ("notification-omitted-params", "{\"jsonrpc\":\"2.0\",\"method\":\"initialized\"}"),
            ("notification-null-params", "{\"jsonrpc\":\"2.0\",\"method\":\"custom/null\",\"params\":null}"),
            ("response-result-object", "{\"jsonrpc\":\"2.0\",\"id\":7,\"result\":{ \"text\" : \"你好🙂\" }}"),
            ("response-error-data", "{\"jsonrpc\":\"2.0\",\"id\":\"e1\",\"error\":{\"code\":-32602,\"message\":\"bad \\\"param\\\"\",\"data\":{\"detail\":\"你好\"}}}"),
            ("response-null-result", "{\"jsonrpc\":\"2.0\",\"id\":3,\"result\":null}"),
            ("response-error-null", "{\"jsonrpc\":\"2.0\",\"id\":4,\"error\":null,\"result\":true}"),
            ("empty-method-with-id-is-response", "{\"jsonrpc\":\"2.0\",\"id\":5,\"method\":\"\",\"result\":1}"),
            ("null-id-with-method-is-notification", "{\"jsonrpc\":\"2.0\",\"id\":null,\"method\":\"hello\",\"params\":{}}"),
            ("missing-version-is-accepted", "{\"id\":8,\"method\":\"ping\"}"),
            ("unknown-fields-ignored", "{\"jsonrpc\":\"2.0\",\"id\":9,\"method\":\"ping\",\"extra\":{\"x\":1}}"),
            ("method-null", "{\"jsonrpc\":\"2.0\",\"id\":10,\"method\":null,\"result\":2}"),
            ("empty-object", "{}"),
            ("empty-string-id-normalizes", "{\"jsonrpc\":\"2.0\",\"id\":\"\",\"method\":\"x\"}"),
            ("escaped-version-accepted", "{\"jsonrpc\":\"2\\u002e0\",\"id\":11,\"method\":\"x\"}"),
            ("trailing-whitespace-accepted", "{\"jsonrpc\":\"2.0\",\"id\":12,\"result\":true}   "),
            ("escaped-raw-params", "{\"jsonrpc\":\"2.0\",\"id\":\"escape\",\"method\":\"custom/escape\",\"params\":{\"text\":\"line\\n\\u4f60\\/\\u003c\\u2028\",\"space\":\"a b\"}}"),
            ("error-data-string-escapes", "{\"jsonrpc\":\"2.0\",\"id\":13,\"error\":{\"code\":-1,\"message\":\"m\",\"data\":\"\\u4f60\\n\\/\"}}"),
            ("error-data-number", "{\"jsonrpc\":\"2.0\",\"id\":14,\"error\":{\"code\":-1,\"message\":\"m\",\"data\":1e2}}"),
            ("error-empty-object", "{\"jsonrpc\":\"2.0\",\"id\":15,\"error\":{}}"),
            ("error-data-null", "{\"jsonrpc\":\"2.0\",\"id\":16,\"error\":{\"code\":-1,\"message\":\"m\",\"data\":null}}"),
            ("error-data-negative-zero", "{\"jsonrpc\":\"2.0\",\"id\":17,\"error\":{\"code\":-1,\"message\":\"m\",\"data\":-0}}"),
            ("error-data-large-integer", "{\"jsonrpc\":\"2.0\",\"id\":18,\"error\":{\"code\":-1,\"message\":\"m\",\"data\":9007199254740993}}"),
            ("error-data-small-exponent", "{\"jsonrpc\":\"2.0\",\"id\":19,\"error\":{\"code\":-1,\"message\":\"m\",\"data\":1e-7}}"),
            ("error-data-large-exponent", "{\"jsonrpc\":\"2.0\",\"id\":20,\"error\":{\"code\":-1,\"message\":\"m\",\"data\":1e21}}"),
            ("wrong-version", "{\"jsonrpc\":\"1.0\",\"id\":1,\"method\":\"x\"}"),
            ("null-version", "{\"jsonrpc\":null,\"id\":1,\"method\":\"x\"}"),
            ("invalid-syntax", "{\"jsonrpc\":\"2.0\","),
            ("non-object-array", "[]"),
            ("non-object-null", "null"),
            ("duplicate-top-level", "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"a\",\"method\":\"b\"}"),
            ("duplicate-nested-params", "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"a\",\"params\":{\"x\":1,\"x\":2}}"),
            ("duplicate-nested-error", "{\"jsonrpc\":\"2.0\",\"id\":1,\"error\":{\"code\":-1,\"code\":-2,\"message\":\"x\"}}"),
            ("id-bool-invalid", "{\"jsonrpc\":\"2.0\",\"id\":true,\"method\":\"x\"}"),
            ("id-float-invalid", "{\"jsonrpc\":\"2.0\",\"id\":1.5,\"method\":\"x\"}"),
            ("id-overflow-invalid", "{\"jsonrpc\":\"2.0\",\"id\":2147483648,\"method\":\"x\"}"),
            ("method-number-invalid", "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":5}"),
            ("error-code-string-invalid", "{\"jsonrpc\":\"2.0\",\"id\":1,\"error\":{\"code\":\"x\",\"message\":\"bad\"}}"),
            ("error-message-number-invalid", "{\"jsonrpc\":\"2.0\",\"id\":1,\"error\":{\"code\":-1,\"message\":5}}"),
            ("error-not-object", "{\"jsonrpc\":\"2.0\",\"id\":1,\"error\":\"bad\"}"),
            ("trailing-token", "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"x\"} {}"),
        ];

        var results = new List<ParseResult>(inputs.Length);
        foreach ((string name, string data) in inputs)
        {
            Message message;
            try
            {
                message = JsonRPCWire.ParseMessage(Encoding.UTF8.GetBytes(data));
            }
            catch (JsonRpcProtocolException exception)
            {
                results.Add(new ParseResult { Name = name, ErrorCode = exception.Code.AsGoString() });
                continue;
            }
            catch
            {
                results.Add(new ParseResult { Name = name, ErrorCode = "Other" });
                continue;
            }

            var parsed = new ParseResult
            {
                Name = name,
                Kind = (int)message.Kind,
                IsRequest = message.Kind == MessageKind.Request,
                IsNotification = message.Kind == MessageKind.Notification,
                IsResponse = message.Kind == MessageKind.Response,
                Remarshal = B64(JsonRPCWire.Serialize(message)),
            };

            if (message.Kind == MessageKind.Response)
            {
                ResponseMessage response = message.AsResponse();
                var value = new ResponseValue
                {
                    HasID = response.ID is not null,
                    HasResult = response.Result is not null || response.ResultIsTypedNil,
                    Result = response.Result is null ? string.Empty : B64(response.Result.UTF8.Span),
                };
                if (response.ID is not null)
                {
                    value.ID = response.ID.String();
                    value.IDInteger = response.ID.IsInteger;
                    value.IDInt = response.ID.IntegerValue;
                }

                if (response.Error is not null)
                {
                    value.Error = new ErrorValue
                    {
                        Code = response.Error.Code,
                        Message = response.Error.Message,
                        HasData = response.Error.Data is not null,
                        Data = response.Error.Data is null ? string.Empty : B64(response.Error.Data.CompactUTF8()),
                    };
                }

                parsed.Response = value;
            }
            else
            {
                RequestMessage request = message.AsRequest();
                var value = new RequestValue
                {
                    Method = request.Method,
                    HasParams = request.Params is not null,
                    Params = request.Params is null ? string.Empty : B64(request.Params.UTF8.Span),
                };
                if (request.ID is not null)
                {
                    value.HasID = true;
                    value.ID = request.ID.String();
                    value.IDInteger = request.ID.IsInteger;
                    value.IDInt = request.ID.IntegerValue;
                }

                parsed.Request = value;
            }

            results.Add(parsed);
        }

        return [.. results];
    }

    private static BytesResult[] BuildLocalErrors()
    {
        string text = "invalid <b>&amp; \"quoted\" \\ \b\f\n\r\t\u0001 你好 é 🙂 \u2028 \u2029";
        JsonValue dataValue = JsonValue.Parse(Encoding.UTF8.GetBytes("{\"detail\":\"line\\nbreak\",\"n\":1}"));
        ResponseError? nilReceiver = null;
        return
        [
            new BytesResult { Name = "nil-receiver", Output = B64(Encoding.UTF8.GetBytes(nilReceiver?.ToString() ?? string.Empty)) },
            new BytesResult
            {
                Name = "nil-data",
                Output = B64(Encoding.UTF8.GetBytes(new ResponseError { Code = -32603, Message = "failed" }.ToString())),
            },
            new BytesResult
            {
                Name = "json-data",
                Output = B64(Encoding.UTF8.GetBytes(new ResponseError { Code = -32602, Message = "invalid params", Data = dataValue }.ToString())),
            },
            new BytesResult
            {
                Name = "string-data",
                Output = B64(Encoding.UTF8.GetBytes(new ResponseError { Code = -32601, Message = text, Data = JsonValue.FromString("你好\n") }.ToString())),
            },
        ];
    }

    private static CancelResult[] BuildLocalCancels()
    {
        (string Name, string Data)[] inputs =
        [
            ("int-id", "{\"jsonrpc\":\"2.0\",\"method\":\"$/cancelRequest\",\"params\":{\"id\":7}}"),
            ("negative-int-id", "{\"jsonrpc\":\"2.0\",\"method\":\"$/cancelRequest\",\"params\":{\"id\":-12}}"),
            ("string-id", "{\"jsonrpc\":\"2.0\",\"method\":\"$/cancelRequest\",\"params\":{\"id\":\"请求-α\"}}"),
            ("empty-string-id", "{\"jsonrpc\":\"2.0\",\"method\":\"$/cancelRequest\",\"params\":{\"id\":\"\"}}"),
            ("missing-id", "{\"jsonrpc\":\"2.0\",\"method\":\"$/cancelRequest\",\"params\":{}}"),
            ("null-id", "{\"jsonrpc\":\"2.0\",\"method\":\"$/cancelRequest\",\"params\":{\"id\":null}}"),
            ("bool-id", "{\"jsonrpc\":\"2.0\",\"method\":\"$/cancelRequest\",\"params\":{\"id\":true}}"),
            ("float-id", "{\"jsonrpc\":\"2.0\",\"method\":\"$/cancelRequest\",\"params\":{\"id\":1.5}}"),
            ("scalar-params", "{\"jsonrpc\":\"2.0\",\"method\":\"$/cancelRequest\",\"params\":7}"),
            ("array-params", "{\"jsonrpc\":\"2.0\",\"method\":\"$/cancelRequest\",\"params\":[7]}"),
            ("missing-params", "{\"jsonrpc\":\"2.0\",\"method\":\"$/cancelRequest\"}"),
            ("null-params", "{\"jsonrpc\":\"2.0\",\"method\":\"$/cancelRequest\",\"params\":null}"),
            ("extra-field", "{\"jsonrpc\":\"2.0\",\"method\":\"$/cancelRequest\",\"params\":{\"id\":\"x\",\"extra\":1}}"),
            ("duplicate-id", "{\"jsonrpc\":\"2.0\",\"method\":\"$/cancelRequest\",\"params\":{\"id\":1,\"id\":2}}"),
        ];

        var results = new List<CancelResult>(inputs.Length);
        foreach ((string name, string data) in inputs)
        {
            var result = new CancelResult { Name = name };
            try
            {
                Message message = JsonRPCWire.ParseMessage(Encoding.UTF8.GetBytes(data));
                CancelParams parameters = JsonRPCWire.ParseCancelParams(message.AsRequest().Params);
                ID id = ID.New(parameters.ID);
                result.HasID = true;
                result.ID = id.String();
                result.TryInt = id.TryInt(out int value);
                result.Int = value;
            }
            catch (JsonRpcProtocolException exception)
            {
                result.ErrorCode = exception.Code.AsGoString();
            }
            catch
            {
                result.ErrorCode = "Other";
            }

            results.Add(result);
        }

        return [.. results];
    }

    private static void VerifyDirectTransportChecks()
    {
        var reader = new Reader(new MemoryStream());
        Require(reader.Read() is null, "clean empty stream must return EOF/null");

        RequireFrameError("Content-Length: 0\r\n\r\n", FrameErrorKind.NoContentLength, "jsonrpc: no content length");
        RequireFrameError("Nope\r\n\r\n{}", FrameErrorKind.InvalidHeader, "jsonrpc: invalid header: \"Nope\\r\\n\"");
        RequireFrameError("Content-Length: -1\r\n\r\n", FrameErrorKind.InvalidContentLength, "jsonrpc: invalid content length: negative value -1");
        RequireFrameError("Content-Length: 4\r\n\r\n{}", FrameErrorKind.ReadContent, "jsonrpc: read content: unexpected EOF");
        RequireFrameError("Content-Length: 4\r\n\r\n", FrameErrorKind.ReadContent, "jsonrpc: read content: EOF");
        RequireFrameError("Content-Length: 999999999999999999999999\r\n\r\n", FrameErrorKind.InvalidContentLength, "jsonrpc: invalid content length: parse error: strconv.ParseInt: parsing \"999999999999999999999999\": value out of range");

        var flushStream = new FlushTrackingStream();
        var writer = new Writer(flushStream);
        writer.Write("abc"u8);
        writer.Write("你好"u8);
        Require(flushStream.FlushCount == 2, "writer must flush every frame");
        Require(
            flushStream.ToArray().AsSpan().SequenceEqual(
                Concatenate(
                    Encoding.ASCII.GetBytes("Content-Length: 3\r\n\r\nabc"),
                    Encoding.ASCII.GetBytes("Content-Length: 6\r\n\r\n"),
                    Encoding.UTF8.GetBytes("你好"))),
            "writer byte counts must count UTF-8 bytes and frames must not interleave");

        JsonValue raw = JsonValue.Parse(Encoding.UTF8.GetBytes(" { \"x\" : [1, 2] } "));
        Require(raw.ToJsonText() == "{ \"x\" : [1, 2] }", "raw JSON value must preserve interior token bytes");
        Require(JsonValue.FromBoolean(true) == JsonValue.True, "boolean JSON values must be canonical");
        Require(JsonValue.FromInt32(-12).ToJsonText() == "-12", "int32 JSON encoding mismatch");
        RequireThrows<JsonException>(() => JsonValue.Parse("1 2"u8), "JsonValue must reject trailing tokens");

        Message notification = JsonRPCWire.ParseMessage(Encoding.UTF8.GetBytes("{\"jsonrpc\":\"2.0\",\"method\":\"initialized\"}"));
        Require(notification.Kind == MessageKind.Notification, "notification classification failed");
        Require(notification.IsNotification() && !notification.IsRequest() && !notification.IsResponse(), "notification predicates failed");
        Require(notification.AsRequest().ID is null, "notification request view must not invent an ID");
        RequireThrows<InvalidOperationException>(() => notification.AsResponse(), "request cannot be viewed as response");

        RequestMessage outbound = new RequestMessage { ID = ID.NewString("1"), Method = "x" };
        Require(outbound.Message().Kind == MessageKind.Request, "outbound request wrapper kind mismatch");
        Require(new RequestMessage { Method = "x" }.Message().Kind == MessageKind.Notification, "outbound notification wrapper kind mismatch");
        Require(JsonRPCWire.Serialize(outbound).AsSpan().SequenceEqual("{\"jsonrpc\":\"2.0\",\"id\":\"1\",\"method\":\"x\"}"u8), "request serialization mismatch");

        RequireThrows<JsonRpcProtocolException>(() => JsonRPCWire.ParseMessage("[]"u8), "non-object message must fail");
        RequireThrows<JsonRpcProtocolException>(() => JsonRPCWire.ParseMessage("{"u8), "invalid JSON must fail");
        RequireThrows<JsonRpcProtocolException>(() => JsonRPCWire.ParseCancelParams(null), "missing cancel params must fail");

        ResponseMessage internalError = ResponseMessage.FromException(ID.NewInt(3), new InvalidOperationException("boom"));
        Require(internalError.Error is { Code: -32603, Message: "boom" }, "internal exception mapping mismatch");
    }

    private static void VerifyCancellationChecks()
    {
        var registry = new RequestCancellationRegistry();
        ID intID = ID.NewInt(7);
        ID stringID = ID.NewString("7");
        RequestCancellationRegistry.PendingRequest intPending = registry.BeginRequest(intID);
        RequestCancellationRegistry.PendingRequest stringPending = registry.BeginRequest(stringID);
        Require(registry.PendingCount == 2, "pending request count must track both ID forms");

        Message cancelInt = ParseText("{\"jsonrpc\":\"2.0\",\"method\":\"$/cancelRequest\",\"params\":{\"id\":7}}");
        Require(registry.HandleCancelRequest(cancelInt), "cancel notification must be consumed");
        Require(intPending.Token.IsCancellationRequested, "integer ID request must be cancelled");
        Require(!stringPending.Token.IsCancellationRequested, "string ID with same digits must remain distinct");
        Require(registry.PendingCount == 1, "cancelled entry must be removed from pending map");
        Require(registry.HandleCancelRequest(cancelInt), "repeated cancellation remains consumed");

        Require(registry.HandleCancelRequest(ParseText("{\"jsonrpc\":\"2.0\",\"method\":\"$/cancelRequest\",\"params\":{\"id\":\"7\"}}")), "string cancel notification must be consumed");
        Require(stringPending.Token.IsCancellationRequested, "string ID request must be cancelled");
        Require(registry.PendingCount == 0, "all cancelled entries must be removed");
        intPending.Dispose();
        stringPending.Dispose();

        ID unicodeID = ID.NewString("请求-α");
        using RequestCancellationRegistry.PendingRequest unicodePending = registry.BeginRequest(unicodeID);
        Message cancelUnicode = ParseText("{\"jsonrpc\":\"2.0\",\"method\":\"$/cancelRequest\",\"params\":{\"id\":\"请求-α\"}}");
        Require(registry.HandleCancelRequest(cancelUnicode) && unicodePending.Token.IsCancellationRequested, "non-ASCII string ID cancellation failed");
        Require(registry.PendingCount == 0, "non-ASCII cancellation must remove the entry");

        RequestCancellationRegistry.PendingRequest untouched = registry.BeginRequest(ID.NewInt(11));
        Require(registry.HandleCancelRequest(ParseText("{\"jsonrpc\":\"2.0\",\"method\":\"$/cancelRequest\",\"params\":{}}")), "malformed cancel must still be consumed");
        Require(!untouched.Token.IsCancellationRequested && registry.PendingCount == 1, "malformed cancellation must not cancel pending work");
        Require(!registry.HandleCancelRequest(ParseText("{\"jsonrpc\":\"2.0\",\"method\":\"custom\",\"params\":{}}")), "unrelated notification must not be consumed");
        Require(!registry.HandleCancelRequest(ParseText("{\"jsonrpc\":\"2.0\",\"id\":1,\"result\":null}")), "response must not be treated as cancel request");
        untouched.Dispose();
        Require(registry.PendingCount == 0, "disposing untouched request must remove the entry");

        using var parent = new CancellationTokenSource();
        RequestCancellationRegistry.PendingRequest linked = registry.BeginRequest(ID.NewInt(12), parent.Token);
        parent.Cancel();
        Require(linked.Token.IsCancellationRequested, "parent cancellation must cancel the pending request token");
        linked.Dispose();
        Require(registry.PendingCount == 0, "disposing pending request must remove remaining tracked entries");

        ID disposeID = ID.NewInt(13);
        RequestCancellationRegistry.PendingRequest disposed = registry.BeginRequest(disposeID);
        disposed.Dispose();
        Require(registry.PendingCount == 0 && disposed.Token.IsCancellationRequested, "dispose must remove and trigger deferred cancel");
        Require(!registry.Cancel(disposeID), "cancelling an absent entry must return false");
        Require(registry.Cancel(IntegerOrString.FromInt(99)) == false, "cancelling absent IntegerOrString must return false");

        ResponseMessage cancelled = ResponseMessage.FromError(ID.NewInt(9), ErrorCode.RequestCancelled);
        Require(cancelled.Error is { Code: -32800, Message: "RequestCancelled" }, "cancelled response mapping mismatch");
        Require(
            JsonRPCWire.Serialize(cancelled).AsSpan().SequenceEqual(
                "{\"jsonrpc\":\"2.0\",\"id\":9,\"error\":{\"code\":-32800,\"message\":\"RequestCancelled\"}}"u8),
            "cancelled error response serialization mismatch");
        ResponseMessage fromException = ResponseMessage.FromException(ID.NewString("c"), new OperationCanceledException());
        Require(fromException.Error is { Code: -32800, Message: "RequestCancelled" }, "OperationCanceledException must map to RequestCancelled");
    }

    private static void RequireFrameError(string input, FrameErrorKind expectedKind, string expectedMessage)
    {
        var reader = new Reader(new MemoryStream(Encoding.ASCII.GetBytes(input)));
        try
        {
            _ = reader.Read();
            throw new InvalidOperationException($"expected framing failure for {input}");
        }
        catch (JsonRpcTransportException exception)
        {
            Require(exception.Kind == expectedKind, $"frame error kind mismatch: {exception.Kind} != {expectedKind}");
            Require(exception.Message == expectedMessage, $"frame error message mismatch: {exception.Message} != {expectedMessage}");
        }
    }

    private static Message ParseText(string json) => JsonRPCWire.ParseMessage(Encoding.UTF8.GetBytes(json));

    private static byte[] Frame(byte[] payload)
    {
        byte[] header = Encoding.ASCII.GetBytes(
            $"Content-Length: {payload.Length.ToString(CultureInfo.InvariantCulture)}\r\n\r\n");
        return Concatenate(header, payload);
    }

    private static byte[] Concatenate(params byte[][] parts)
    {
        int length = 0;
        foreach (byte[] part in parts)
        {
            length += part.Length;
        }

        byte[] result = new byte[length];
        int offset = 0;
        foreach (byte[] part in parts)
        {
            part.CopyTo(result, offset);
            offset += part.Length;
        }

        return result;
    }

    private static string B64(ReadOnlySpan<byte> bytes) => Convert.ToBase64String(bytes);

    private static void RequireSameSection<T>(T[] expected, T[] actual, string section)
    {
        Require(expected.Length == actual.Length, $"Go differential count mismatch in {section}: {expected.Length} != {actual.Length}");
        for (int index = 0; index < expected.Length; index++)
        {
            string expectedJson = SerializeForDiff(expected[index]);
            string actualJson = SerializeForDiff(actual[index]);
            if (!string.Equals(expectedJson, actualJson, StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    $"Go differential mismatch in {section} at index {index.ToString(CultureInfo.InvariantCulture)}." +
                    Environment.NewLine + "Go: " + Shorten(expectedJson) + Environment.NewLine + "C#: " + Shorten(actualJson));
            }
        }
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }

    private static void RequireThrows<TException>(Action action, string message)
        where TException : Exception
    {
        try
        {
            action();
        }
        catch (TException)
        {
            return;
        }

        throw new InvalidOperationException(message);
    }

    private static string Shorten(string text) => text.Length <= 700 ? text : text[..700] + "…";

    private static string SerializeForDiff<T>(T value) => value switch
    {
        FrameReadResult item => JsonSerializer.Serialize(item, OracleJsonContext.Default.FrameReadResult),
        BytesResult item => JsonSerializer.Serialize(item, OracleJsonContext.Default.BytesResult),
        IdResult item => JsonSerializer.Serialize(item, OracleJsonContext.Default.IdResult),
        ParseResult item => JsonSerializer.Serialize(item, OracleJsonContext.Default.ParseResult),
        CancelResult item => JsonSerializer.Serialize(item, OracleJsonContext.Default.CancelResult),
        _ => throw new InvalidOperationException("Unsupported differential result type."),
    };

    private static string ParseUpstreamArgument(string[] args)
    {
        if (args.Length == 0)
        {
            return Environment.GetEnvironmentVariable("UPSTREAM_TSC_ROOT") ?? string.Empty;
        }

        if (args.Length == 2 && args[0] == "--upstream")
        {
            return args[1];
        }

        throw new ArgumentException("Usage: LSPTransportVerifier [--upstream <internal-directory>]");
    }

    private static string FindRepositoryRoot()
    {
        string[] starts = [Directory.GetCurrentDirectory(), AppContext.BaseDirectory];
        foreach (string start in starts)
        {
            for (DirectoryInfo? directory = new(start); directory is not null; directory = directory.Parent)
            {
                if (File.Exists(Path.Combine(directory.FullName, "TypeScriptCS.slnx")) &&
                    Directory.Exists(Path.Combine(directory.FullName, "eng", "verify", "lsptransport")))
                {
                    return directory.FullName;
                }
            }
        }

        throw new DirectoryNotFoundException("Could not locate the TypeScriptCS repository root.");
    }

    private static string ResolveUpstreamInternal(string repositoryRoot, string requested)
    {
        string configured = string.IsNullOrEmpty(requested)
            ? Path.Combine(repositoryRoot, ".reference", "TypeScript", "tsc", "internal")
            : requested;
        string candidate = Path.GetFullPath(configured);
        if (!File.Exists(Path.Combine(candidate, "jsonrpc", "baseproto.go")) &&
            File.Exists(Path.Combine(candidate, "internal", "jsonrpc", "baseproto.go")))
        {
            candidate = Path.Combine(candidate, "internal");
        }

        if (!File.Exists(Path.Combine(candidate, "jsonrpc", "baseproto.go")))
        {
            throw new DirectoryNotFoundException(
                $"Upstream internal directory not found at '{configured}'. Expected jsonrpc/baseproto.go.");
        }

        return candidate;
    }

    private static void VerifyRequiredFiles(string upstreamInternal)
    {
        string[] required =
        [
            Path.Combine("json", "json.go"),
            Path.Combine("jsonrpc", "baseproto.go"),
            Path.Combine("jsonrpc", "jsonrpc.go"),
            Path.Combine("lsp", "lsproto", "baseproto.go"),
            Path.Combine("lsp", "lsproto", "jsonrpc.go"),
            Path.Combine("lsp", "lsproto", "lsp.go"),
            Path.Combine("lsp", "lsproto", "lsp_generated.go"),
            Path.Combine("lsp", "server.go"),
        ];
        foreach (string relative in required)
        {
            string path = Path.Combine(upstreamInternal, relative);
            if (!File.Exists(path))
            {
                throw new FileNotFoundException($"Required upstream file is missing: {relative}", path);
            }
        }
    }

    private static OracleOutput RunGoOracle(string repositoryRoot, string upstreamInternal)
    {
        string tscRoot = Directory.GetParent(upstreamInternal)?.FullName
            ?? throw new DirectoryNotFoundException("Upstream internal directory has no parent tsc root.");
        string runDirectory = Path.Combine(
            repositoryRoot,
            ".scratch",
            "lsptransport-oracle",
            Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
        Directory.CreateDirectory(runDirectory);

        string oracleSource = Path.Combine(repositoryRoot, "eng", "verify", "lsptransport", "oracle", "main.go");
        File.Copy(oracleSource, Path.Combine(runDirectory, "main.go"));
        string upstreamGoSum = Path.Combine(tscRoot, "go.sum");
        if (File.Exists(upstreamGoSum))
        {
            File.Copy(upstreamGoSum, Path.Combine(runDirectory, "go.sum"));
        }

        string quotedRoot = "\"" + JsonEncodedText.Encode(tscRoot.Replace('\\', '/')).ToString() + "\"";
        string goMod =
            "module github.com/microsoft/TypeScript/tsc/verify/lsptransport/oracle\n\n" +
            "go 1.27\n\n" +
            "require github.com/microsoft/TypeScript/tsc v0.0.0\n\n" +
            $"replace github.com/microsoft/TypeScript/tsc => {quotedRoot}\n";
        File.WriteAllText(Path.Combine(runDirectory, "go.mod"), goMod, new UTF8Encoding(false));

        string goExecutable = ResolveGoExecutable();
        var startInfo = new ProcessStartInfo
        {
            FileName = goExecutable,
            WorkingDirectory = runDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        startInfo.ArgumentList.Add("run");
        startInfo.ArgumentList.Add(".");
        startInfo.Environment["GOTOOLCHAIN"] = RequiredGoVersion;
        startInfo.Environment["GOWORK"] = "off";
        startInfo.Environment["GOPROXY"] = "off";
        startInfo.Environment["GOSUMDB"] = "off";
        startInfo.Environment["GOFLAGS"] = "-mod=mod";

        using var process = new Process { StartInfo = startInfo };
        if (!process.Start())
        {
            throw new InvalidOperationException("Failed to start the Go transport oracle.");
        }

        Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync();
        Task<string> stderrTask = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(120));
        try
        {
            process.WaitForExitAsync(timeout.Token).GetAwaiter().GetResult();
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException("Go transport oracle did not finish within 120 seconds.");
        }

        string stdout = stdoutTask.GetAwaiter().GetResult();
        string stderr = stderrTask.GetAwaiter().GetResult();
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException(
                $"Go transport oracle failed with exit code {process.ExitCode.ToString(CultureInfo.InvariantCulture)}." +
                Environment.NewLine + Shorten(stderr));
        }

        return JsonSerializer.Deserialize(stdout, OracleJsonContext.Default.OracleOutput)
            ?? throw new InvalidDataException("Go transport oracle returned empty output.");
    }

    private static string ResolveGoExecutable()
    {
        string? configured = Environment.GetEnvironmentVariable("TSCS_GO1274");
        if (!string.IsNullOrEmpty(configured))
        {
            return configured;
        }

        string platform = RuntimeInformation.IsOSPlatform(OSPlatform.Windows)
            ? "windows-amd64"
            : RuntimeInformation.IsOSPlatform(OSPlatform.OSX)
                ? RuntimeInformation.ProcessArchitecture == Architecture.Arm64 ? "darwin-arm64" : "darwin-amd64"
                : RuntimeInformation.ProcessArchitecture == Architecture.Arm64 ? "linux-arm64" : "linux-amd64";
        string executableName = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? "go.exe" : "go";
        string moduleCache = Environment.GetEnvironmentVariable("GOMODCACHE") is { Length: > 0 } configuredCache
            ? configuredCache
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "go", "pkg", "mod");
        string cachedToolchain = Path.Combine(
            moduleCache,
            $"golang.org/toolchain@v0.0.1-go1.27.4.{platform}",
            "bin",
            executableName);
        return File.Exists(cachedToolchain) ? cachedToolchain : "go";
    }

    private sealed class ChunkedStream : Stream
    {
        private readonly byte[] _data;
        private readonly int _maxChunk;
        private int _position;

        internal ChunkedStream(byte[] data, int maxChunk)
        {
            _data = data;
            _maxChunk = maxChunk;
        }

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => _data.Length;

        public override long Position
        {
            get => _position;
            set => throw new NotSupportedException();
        }

        public override void Flush()
        {
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            int available = Math.Min(Math.Min(count, _maxChunk), _data.Length - _position);
            if (available <= 0)
            {
                return 0;
            }

            _data.AsSpan(_position, available).CopyTo(buffer.AsSpan(offset, available));
            _position += available;
            return available;
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private sealed class FlushTrackingStream : MemoryStream
    {
        internal int FlushCount { get; private set; }

        public override void Flush()
        {
            FlushCount++;
            base.Flush();
        }
    }

}
