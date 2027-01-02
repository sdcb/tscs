// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/jsonrpc and tsc/internal/lsp/lsproto.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: offline oracle that invokes the real Go framing,
// JSON-RPC, raw JSON, and cancellation-parameter code for differential checks.

package main

import (
	"bytes"
	"encoding/base64"
	stdjson "encoding/json"
	"errors"
	"fmt"
	"io"
	"os"
	"runtime"

	tsjson "github.com/microsoft/TypeScript/tsc/internal/json"
	"github.com/microsoft/TypeScript/tsc/internal/jsonrpc"
	"github.com/microsoft/TypeScript/tsc/internal/lsp/lsproto"
)

func readLSPMessage(data []byte) (*lsproto.Message, error) {
	msg := &lsproto.Message{}
	if err := tsjson.Unmarshal(data, msg); err != nil {
		if errors.Is(err, lsproto.ErrorCodeInvalidParams) {
			return msg, fmt.Errorf("%w: %w", lsproto.ErrorCodeInvalidParams, err)
		}
		return nil, fmt.Errorf("%w: %w", lsproto.ErrorCodeInvalidRequest, err)
	}
	return msg, nil
}

type frameInput struct {
	Name     string `json:"name"`
	Data     []byte `json:"data"`
	MaxChunk int    `json:"maxChunk"`
}

type frameReadResult struct {
	Name   string   `json:"name"`
	Frames []string `json:"frames"`
	Error  string   `json:"error"`
}

type bytesResult struct {
	Name   string `json:"name"`
	Output string `json:"output"`
	Error  string `json:"error"`
}

type idResult struct {
	Name          string `json:"name"`
	String        string `json:"string"`
	TryInt        bool   `json:"tryInt"`
	Int           int32  `json:"int"`
	MustInt       int32  `json:"mustInt"`
	MustIntPanic  bool   `json:"mustIntPanic"`
	PanicText     string `json:"panicText"`
	Marshal       string `json:"marshal"`
	ErrorCode     string `json:"errorCode"`
}

type errorValue struct {
	Code    int32  `json:"code"`
	Message string `json:"message"`
	HasData bool   `json:"hasData"`
	Data    string `json:"data"`
}

type requestValue struct {
	HasID     bool   `json:"hasId"`
	ID        string `json:"id"`
	IDInteger bool   `json:"idInteger"`
	IDInt     int32  `json:"idInt"`
	Method    string `json:"method"`
	HasParams bool   `json:"hasParams"`
	Params    string `json:"params"`
}

type responseValue struct {
	HasID     bool         `json:"hasId"`
	ID        string       `json:"id"`
	IDInteger bool         `json:"idInteger"`
	IDInt     int32        `json:"idInt"`
	HasResult bool         `json:"hasResult"`
	Result    string       `json:"result"`
	Error     *errorValue  `json:"error"`
}

type parseResult struct {
	Name       string         `json:"name"`
	ErrorCode  string         `json:"errorCode"`
	Kind       int            `json:"kind"`
	IsRequest  bool           `json:"isRequest"`
	IsNotify   bool           `json:"isNotification"`
	IsResponse bool           `json:"isResponse"`
	Request    *requestValue  `json:"request"`
	Response   *responseValue `json:"response"`
	Remarshal  string         `json:"remarshal"`
}

type cancelResult struct {
	Name      string `json:"name"`
	ErrorCode string `json:"errorCode"`
	HasID     bool   `json:"hasId"`
	ID        string `json:"id"`
	TryInt    bool   `json:"tryInt"`
	Int       int32  `json:"int"`
}

type oracleOutput struct {
	GoVersion string            `json:"goVersion"`
	Frames    []frameReadResult `json:"frames"`
	Writes    []bytesResult     `json:"writes"`
	IDs       []idResult        `json:"ids"`
	Marshals  []bytesResult     `json:"marshals"`
	Parses    []parseResult     `json:"parses"`
	Errors    []bytesResult     `json:"errors"`
	Cancels   []cancelResult    `json:"cancels"`
}

type chunkReader struct {
	data []byte
	max  int
}

func (r *chunkReader) Read(p []byte) (int, error) {
	if len(r.data) == 0 {
		return 0, io.EOF
	}
	n := min(len(p), len(r.data), r.max)
	copy(p[:n], r.data[:n])
	r.data = r.data[n:]
	return n, nil
}

func b64(data []byte) string {
	return base64.StdEncoding.EncodeToString(data)
}

func frame(payload []byte) []byte {
	return append([]byte(fmt.Sprintf("Content-Length: %d\r\n\r\n", len(payload))), payload...)
}

func concatenate(parts ...[]byte) []byte {
	var out []byte
	for _, part := range parts {
		out = append(out, part...)
	}
	return out
}

func errorCode(err error) string {
	if err == nil {
		return ""
	}
	switch {
	case errors.Is(err, lsproto.ErrorCodeInvalidRequest):
		return "InvalidRequest"
	case errors.Is(err, lsproto.ErrorCodeInvalidParams):
		return "InvalidParams"
	default:
		return "Other"
	}
}

func rawBytes(value any) (bool, []byte) {
	if value == nil {
		return false, nil
	}
	if raw, ok := value.(tsjson.Value); ok {
		return true, []byte(raw)
	}
	out, err := tsjson.Marshal(value)
	if err != nil {
		return true, nil
	}
	return true, out
}

func main() {
	p1 := []byte("{\"jsonrpc\":\"2.0\",\"id\":\"α\",\"method\":\"测试/émoji\",\"params\":{\"text\":\"你好🙂\"}}")
	p2 := []byte("{\"jsonrpc\":\"2.0\",\"id\":7,\"result\":{\"message\":\"第二帧\"}}")
	p3 := []byte("{\"jsonrpc\":\"2.0\",\"method\":\"窗口/log\",\"params\":[\"नमस्ते\",1,true]}")

	frameInputs := []frameInput{
		{Name: "empty", Data: []byte("Content-Length: 0\r\n\r\n"), MaxChunk: 2},
		{Name: "early-end", Data: []byte("oops"), MaxChunk: 2},
		{Name: "negative", Data: []byte("Content-Length: -1\r\n\r\n"), MaxChunk: 3},
		{Name: "invalid-content", Data: []byte("Content-Length: 1\r\n\r\n{"), MaxChunk: 1},
		{Name: "valid-content", Data: []byte("Content-Length: 2\r\n\r\n{}"), MaxChunk: 1},
		{Name: "extra-header", Data: []byte("Content-Length: 2\r\nExtra: 1\r\n\r\n{}"), MaxChunk: 4},
		{Name: "truncated", Data: []byte("Content-Length: 100\r\n\r\n{}"), MaxChunk: 5},
		{Name: "missing-length", Data: []byte("Content-Length: \r\n\r\n{}"), MaxChunk: 2},
		{Name: "invalid-header", Data: []byte("Nope\r\n\r\n{}"), MaxChunk: 2},
		{Name: "unknown-and-repeated", Data: []byte("X-Test: a:b\r\nContent-Length: 1\r\nContent-Length: 2\r\n\r\n{}"), MaxChunk: 3},
		{Name: "lf-blank-rejected", Data: []byte("Content-Length: 2\r\n\n{}"), MaxChunk: 2},
		{Name: "plus-length", Data: []byte("Content-Length: +2\r\n\r\n{}"), MaxChunk: 1},
		{Name: "whitespace-length", Data: []byte("Content-Length: \t2 \r\n\r\n{}"), MaxChunk: 2},
		{Name: "zero-prefixed-length", Data: []byte("Content-Length: 0002\r\n\r\n{}"), MaxChunk: 2},
		{Name: "lf-header-line", Data: []byte("Content-Length: 2\n\r\n{}"), MaxChunk: 2},
		{Name: "bare-lf-blank", Data: []byte("Content-Length: 2\n\n{}"), MaxChunk: 2},
		{Name: "fraction-length", Data: []byte("Content-Length: 1.5\r\n\r\n{}"), MaxChunk: 2},
		{Name: "overflow-length", Data: []byte("Content-Length: 999999999999999999999999\r\n\r\n{}"), MaxChunk: 2},
		{Name: "invalid-then-valid", Data: []byte("Content-Length: nope\r\nContent-Length: 2\r\n\r\n{}"), MaxChunk: 2},
		{Name: "unicode-space-length", Data: []byte("Content-Length: \u00a02\u00a0\r\n\r\n{}"), MaxChunk: 2},
		{Name: "printable-invalid-header", Data: []byte("é🧪\r\n\r\n{}"), MaxChunk: 2},
		{Name: "control-invalid-header", Data: []byte("\x01\r\n\r\n{}"), MaxChunk: 2},
		{Name: "invalid-utf8-invalid-header", Data: []byte{0xff, '\r', '\n', '\r', '\n'}, MaxChunk: 2},
		{Name: "non-ascii-multi-frame", Data: concatenate(frame(p1), frame(p2), frame(p3)), MaxChunk: 1},
		{Name: "non-ascii-multi-frame-chunks", Data: concatenate(frame(p3), frame(p1), frame(p2)), MaxChunk: 3},
	}

	frames := make([]frameReadResult, 0, len(frameInputs))
	for _, input := range frameInputs {
		var source io.Reader = bytes.NewReader(input.Data)
		if input.MaxChunk > 0 {
			source = &chunkReader{data: append([]byte(nil), input.Data...), max: input.MaxChunk}
		}
		reader := jsonrpc.NewReader(source)
		result := frameReadResult{Name: input.Name, Frames: []string{}}
		for {
			payload, err := reader.Read()
			if err != nil {
				if !errors.Is(err, io.EOF) {
					result.Error = err.Error()
				}
				break
			}
			result.Frames = append(result.Frames, b64(payload))
		}
		frames = append(frames, result)
	}

	writePayloads := [][]byte{
		[]byte("{}"),
		[]byte("{\"key\":\"你好🙂\"}"),
		p1,
		{},
	}
	writes := make([]bytesResult, 0, len(writePayloads))
	for i, payload := range writePayloads {
		var out bytes.Buffer
		err := jsonrpc.NewWriter(&out).Write(payload)
		result := bytesResult{Name: fmt.Sprintf("write-%d", i), Output: b64(out.Bytes())}
		if err != nil {
			result.Error = err.Error()
		}
		writes = append(writes, result)
	}

	intZero := int32(0)
	intNeg := int32(-42)
	intMax := int32(2147483647)
	intSeven := int32(7)
	strZ := "z"
	ids := []idResult{}
	makeIDResult := func(name string, id *jsonrpc.ID) idResult {
		entry := idResult{Name: name, String: id.String()}
		value, ok := id.TryInt()
		entry.TryInt = ok
		entry.Int = value
		func() {
			defer func() {
				if recovered := recover(); recovered != nil {
					entry.MustIntPanic = true
					entry.PanicText = fmt.Sprint(recovered)
				}
			}()
			entry.MustInt = id.MustInt()
		}()
		if data, err := id.MarshalJSON(); err == nil {
			entry.Marshal = b64(data)
		}
		return entry
	}
	ids = append(ids, makeIDResult("int-zero", jsonrpc.NewIDInt(intZero)))
	ids = append(ids, makeIDResult("int-negative", jsonrpc.NewIDInt(intNeg)))
	ids = append(ids, makeIDResult("int-max", jsonrpc.NewIDInt(intMax)))
	ids = append(ids, makeIDResult("string-ascii", jsonrpc.NewIDString("abc")))
	ids = append(ids, makeIDResult("string-unicode", jsonrpc.NewIDString("αβ/你好")))
	ids = append(ids, makeIDResult("string-empty-normalizes-to-zero", jsonrpc.NewIDString("")))
	ids = append(ids, makeIDResult("new-id-int", jsonrpc.NewID(jsonrpc.IntegerOrString{Integer: &intSeven})))
	ids = append(ids, makeIDResult("new-id-string", jsonrpc.NewID(jsonrpc.IntegerOrString{String: &strZ})))

	for _, token := range []string{"\"hello\"", "\"\"", "\"a\\u0062\"", "0", "-0", "-7", "2147483647", "-2147483648", "2147483648", "-2147483649", "1.0", "1e0", "1.5", "true", "null"} {
		var id jsonrpc.ID
		err := id.UnmarshalJSON([]byte(token))
		entry := idResult{Name: "parse-" + token, ErrorCode: errorCode(err)}
		if err == nil {
			entry = makeIDResult(entry.Name, &id)
		}
		ids = append(ids, entry)
	}

	text := "invalid <b>&amp; \"quoted\" \\ \b\f\n\r\t\u0001 你好 é 🙂 \u2028 \u2029"
	dataValue := tsjson.Value([]byte(`{"detail":"line\nbreak","n":1}`))
	paramsValue := tsjson.Value([]byte(`{ "x" : 1, "text" : "你好🙂" }`))
	resultValue := tsjson.Value([]byte(`{"ok":true,"value":"é"}`))
	arrayValue := tsjson.Value([]byte(`["नमस्ते", 2, null]`))
	cancelInt := int32(-12)
	cancelString := "请求-α"
	cancelEmpty := ""
	marshalMessages := []struct {
		name string
		msg  any
	}{
		{"response-result", (&lsproto.ResponseMessage{ID: jsonrpc.NewIDInt(1), Result: resultValue}).Message()},
		{"response-null-result", (&lsproto.ResponseMessage{ID: jsonrpc.NewIDString("a"), Result: tsjson.Value([]byte("null"))}).Message()},
		{"response-omitted-result", (&lsproto.ResponseMessage{ID: jsonrpc.NewIDInt(2)}).Message()},
		{"response-error-data", (&lsproto.ResponseMessage{ID: jsonrpc.NewIDInt(2), Error: &jsonrpc.ResponseError{Code: -32601, Message: text, Data: dataValue}}).Message()},
		{"response-error-no-data", (&lsproto.ResponseMessage{ID: jsonrpc.NewIDString("err"), Error: &jsonrpc.ResponseError{Code: -32800, Message: "RequestCancelled"}}).Message()},
		{"request-string-id", (&lsproto.RequestMessage{ID: jsonrpc.NewIDString("ts1\"\\你好"), Method: lsproto.MethodWorkspaceConfiguration, Params: paramsValue}).Message()},
		{"request-int-id-array", (&lsproto.RequestMessage{ID: jsonrpc.NewIDInt(-7), Method: "custom/test", Params: arrayValue}).Message()},
		{"request-no-params", (&lsproto.RequestMessage{ID: jsonrpc.NewIDInt(9), Method: "shutdown"}).Message()},
		{"notification-text", (&lsproto.RequestMessage{Method: lsproto.MethodWindowLogMessage, Params: paramsValue}).Message()},
		{"request-empty-string-id", (&lsproto.RequestMessage{ID: jsonrpc.NewIDString(""), Method: "x"}).Message()},
		{"notification-empty-method", (&lsproto.RequestMessage{Method: ""}).Message()},
		{"response-compact-result", (&lsproto.ResponseMessage{ID: jsonrpc.NewIDInt(-2147483648), Result: tsjson.Value([]byte("{ \"line\" : \"a\\n\\u4f60\" }")), Error: &jsonrpc.ResponseError{Code: 1, Message: "m", Data: tsjson.Value([]byte("[ 1, 2 ]"))}}).Message()},
		{"cancel-int", lsproto.CancelRequestInfo.NewNotificationMessage(&lsproto.CancelParams{Id: lsproto.IntegerOrString{Integer: &cancelInt}}).Message()},
		{"cancel-string", lsproto.CancelRequestInfo.NewNotificationMessage(&lsproto.CancelParams{Id: lsproto.IntegerOrString{String: &cancelString}}).Message()},
		{"cancel-empty-string", lsproto.CancelRequestInfo.NewNotificationMessage(&lsproto.CancelParams{Id: lsproto.IntegerOrString{String: &cancelEmpty}}).Message()},
	}
	marshals := make([]bytesResult, 0, len(marshalMessages))
	for _, tc := range marshalMessages {
		out, err := tsjson.Marshal(tc.msg)
		result := bytesResult{Name: tc.name, Output: b64(out)}
		if err != nil {
			result.Error = err.Error()
		}
		marshals = append(marshals, result)
	}

	parseInputs := []struct {
		name string
		data string
	}{
		{"request-int", `{"jsonrpc":"2.0","id":1,"method":"initialize","params":{ "capabilities" : {} }}`},
		{"request-string-array", `{"jsonrpc":"2.0","id":"abc","method":"custom/array","params":["你好",1,null]}`},
		{"notification-omitted-params", `{"jsonrpc":"2.0","method":"initialized"}`},
		{"notification-null-params", `{"jsonrpc":"2.0","method":"custom/null","params":null}`},
		{"response-result-object", `{"jsonrpc":"2.0","id":7,"result":{ "text" : "你好🙂" }}`},
		{"response-error-data", `{"jsonrpc":"2.0","id":"e1","error":{"code":-32602,"message":"bad \"param\"","data":{"detail":"你好"}}}`},
		{"response-null-result", `{"jsonrpc":"2.0","id":3,"result":null}`},
		{"response-error-null", `{"jsonrpc":"2.0","id":4,"error":null,"result":true}`},
		{"empty-method-with-id-is-response", `{"jsonrpc":"2.0","id":5,"method":"","result":1}`},
		{"null-id-with-method-is-notification", `{"jsonrpc":"2.0","id":null,"method":"hello","params":{}}`},
		{"missing-version-is-accepted", `{"id":8,"method":"ping"}`},
		{"unknown-fields-ignored", `{"jsonrpc":"2.0","id":9,"method":"ping","extra":{"x":1}}`},
		{"method-null", `{"jsonrpc":"2.0","id":10,"method":null,"result":2}`},
		{"empty-object", `{}`},
		{"empty-string-id-normalizes", `{"jsonrpc":"2.0","id":"","method":"x"}`},
		{"escaped-version-accepted", `{"jsonrpc":"2\u002e0","id":11,"method":"x"}`},
		{"trailing-whitespace-accepted", `{"jsonrpc":"2.0","id":12,"result":true}   `},
		{"escaped-raw-params", `{"jsonrpc":"2.0","id":"escape","method":"custom/escape","params":{"text":"line\n\u4f60\/\u003c\u2028","space":"a b"}}`},
		{"error-data-string-escapes", `{"jsonrpc":"2.0","id":13,"error":{"code":-1,"message":"m","data":"\u4f60\n\/"}}`},
		{"error-data-number", `{"jsonrpc":"2.0","id":14,"error":{"code":-1,"message":"m","data":1e2}}`},
		{"error-empty-object", `{"jsonrpc":"2.0","id":15,"error":{}}`},
		{"error-data-null", `{"jsonrpc":"2.0","id":16,"error":{"code":-1,"message":"m","data":null}}`},
		{"error-data-negative-zero", `{"jsonrpc":"2.0","id":17,"error":{"code":-1,"message":"m","data":-0}}`},
		{"error-data-large-integer", `{"jsonrpc":"2.0","id":18,"error":{"code":-1,"message":"m","data":9007199254740993}}`},
		{"error-data-small-exponent", `{"jsonrpc":"2.0","id":19,"error":{"code":-1,"message":"m","data":1e-7}}`},
		{"error-data-large-exponent", `{"jsonrpc":"2.0","id":20,"error":{"code":-1,"message":"m","data":1e21}}`},
		{"wrong-version", `{"jsonrpc":"1.0","id":1,"method":"x"}`},
		{"null-version", `{"jsonrpc":null,"id":1,"method":"x"}`},
		{"invalid-syntax", `{"jsonrpc":"2.0",`},
		{"non-object-array", `[]`},
		{"non-object-null", `null`},
		{"duplicate-top-level", `{"jsonrpc":"2.0","id":1,"method":"a","method":"b"}`},
		{"duplicate-nested-params", `{"jsonrpc":"2.0","id":1,"method":"a","params":{"x":1,"x":2}}`},
		{"duplicate-nested-error", `{"jsonrpc":"2.0","id":1,"error":{"code":-1,"code":-2,"message":"x"}}`},
		{"id-bool-invalid", `{"jsonrpc":"2.0","id":true,"method":"x"}`},
		{"id-float-invalid", `{"jsonrpc":"2.0","id":1.5,"method":"x"}`},
		{"id-overflow-invalid", `{"jsonrpc":"2.0","id":2147483648,"method":"x"}`},
		{"method-number-invalid", `{"jsonrpc":"2.0","id":1,"method":5}`},
		{"error-code-string-invalid", `{"jsonrpc":"2.0","id":1,"error":{"code":"x","message":"bad"}}`},
		{"error-message-number-invalid", `{"jsonrpc":"2.0","id":1,"error":{"code":-1,"message":5}}`},
		{"error-not-object", `{"jsonrpc":"2.0","id":1,"error":"bad"}`},
		{"trailing-token", `{"jsonrpc":"2.0","id":1,"method":"x"} {}`},
	}
	parses := make([]parseResult, 0, len(parseInputs))
	for _, input := range parseInputs {
		msg, err := readLSPMessage([]byte(input.data))
		result := parseResult{Name: input.name, ErrorCode: errorCode(err)}
		if err != nil {
			parses = append(parses, result)
			continue
		}
		result.Kind = int(msg.Kind)
		if msg.Kind == jsonrpc.MessageKindResponse {
			resp := msg.AsResponse()
			value := &responseValue{}
			if resp.ID != nil {
				value.HasID = true
				value.ID = resp.ID.String()
				value.IDInt, value.IDInteger = resp.ID.TryInt()
			}
			hasResult, raw := rawBytes(resp.Result)
			value.HasResult = hasResult
			if value.HasResult {
				value.Result = b64(raw)
			}
			if resp.Error != nil {
				value.Error = &errorValue{Code: resp.Error.Code, Message: resp.Error.Message}
				value.Error.HasData, raw = rawBytes(resp.Error.Data)
				if value.Error.HasData {
					value.Error.Data = b64(raw)
				}
			}
			result.Response = value
			result.IsResponse = msg.Kind == jsonrpc.MessageKindResponse
		} else {
			req := msg.AsRequest()
			value := &requestValue{Method: string(req.Method)}
			if req.ID != nil {
				value.HasID = true
				value.ID = req.ID.String()
				value.IDInteger = func() bool { _, ok := req.ID.TryInt(); return ok }()
				if value.IDInteger {
					value.IDInt = req.ID.MustInt()
				}
			}
			hasParams, raw := rawBytes(req.Params)
			value.HasParams = hasParams
			if value.HasParams {
				value.Params = b64(raw)
			}
			result.Request = value
			result.IsRequest = msg.Kind == jsonrpc.MessageKindRequest
			result.IsNotify = msg.Kind == jsonrpc.MessageKindNotification
		}
		if out, err := tsjson.Marshal(msg); err == nil {
			result.Remarshal = b64(out)
		}
		parses = append(parses, result)
	}

	errorInputs := []struct {
		name string
		err  *jsonrpc.ResponseError
	}{
		{"nil-receiver", nil},
		{"nil-data", &jsonrpc.ResponseError{Code: -32603, Message: "failed"}},
		{"json-data", &jsonrpc.ResponseError{Code: -32602, Message: "invalid params", Data: dataValue}},
		{"string-data", &jsonrpc.ResponseError{Code: -32601, Message: text, Data: "你好\n"}},
	}
	errorsOut := make([]bytesResult, 0, len(errorInputs))
	for _, tc := range errorInputs {
		text := tc.err.String()
		if tc.err != nil && tc.err.Error() != text {
			text = "mismatch"
		}
		errorsOut = append(errorsOut, bytesResult{Name: tc.name, Output: b64([]byte(text))})
	}

	cancelInputs := []struct {
		name string
		data string
	}{
		{"int-id", `{"jsonrpc":"2.0","method":"$/cancelRequest","params":{"id":7}}`},
		{"negative-int-id", `{"jsonrpc":"2.0","method":"$/cancelRequest","params":{"id":-12}}`},
		{"string-id", `{"jsonrpc":"2.0","method":"$/cancelRequest","params":{"id":"请求-α"}}`},
		{"empty-string-id", `{"jsonrpc":"2.0","method":"$/cancelRequest","params":{"id":""}}`},
		{"missing-id", `{"jsonrpc":"2.0","method":"$/cancelRequest","params":{}}`},
		{"null-id", `{"jsonrpc":"2.0","method":"$/cancelRequest","params":{"id":null}}`},
		{"bool-id", `{"jsonrpc":"2.0","method":"$/cancelRequest","params":{"id":true}}`},
		{"float-id", `{"jsonrpc":"2.0","method":"$/cancelRequest","params":{"id":1.5}}`},
		{"scalar-params", `{"jsonrpc":"2.0","method":"$/cancelRequest","params":7}`},
		{"array-params", `{"jsonrpc":"2.0","method":"$/cancelRequest","params":[7]}`},
		{"missing-params", `{"jsonrpc":"2.0","method":"$/cancelRequest"}`},
		{"null-params", `{"jsonrpc":"2.0","method":"$/cancelRequest","params":null}`},
		{"extra-field", `{"jsonrpc":"2.0","method":"$/cancelRequest","params":{"id":"x","extra":1}}`},
		{"duplicate-id", `{"jsonrpc":"2.0","method":"$/cancelRequest","params":{"id":1,"id":2}}`},
	}
	cancels := make([]cancelResult, 0, len(cancelInputs))
	for _, input := range cancelInputs {
		msg, err := readLSPMessage([]byte(input.data))
		if err != nil {
			cancels = append(cancels, cancelResult{Name: input.name, ErrorCode: errorCode(err)})
			continue
		}
		req := msg.AsRequest()
		params, err := req.UnmarshalParams[*lsproto.CancelParams]()
		result := cancelResult{Name: input.name, ErrorCode: errorCode(err)}
		if err == nil && params != nil {
			id := lsproto.NewID(params.Id)
			result.HasID = true
			result.ID = id.String()
			value, ok := id.TryInt()
			result.TryInt = ok
			result.Int = value
		}
		cancels = append(cancels, result)
	}

	output := oracleOutput{
		GoVersion: runtime.Version(),
		Frames:    frames,
		Writes:    writes,
		IDs:       ids,
		Marshals:  marshals,
		Parses:    parses,
		Errors:    errorsOut,
		Cancels:   cancels,
	}
	if err := stdjson.NewEncoder(os.Stdout).Encode(output); err != nil {
		panic(err)
	}
}
