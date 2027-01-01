// Derived from microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7), internal/packagejson.
// Apache-2.0 modifications: offline Go oracle streaming canonical summaries
// of the upstream parser and version-path selection for differential verification.

package main

import (
	"bufio"
	"bytes"
	"encoding/base64"
	"fmt"
	"math"
	"os"
	"runtime"
	"sort"
	"strconv"
	"strings"

	"github.com/microsoft/TypeScript/tsc/internal/diagnostics"
	"github.com/microsoft/TypeScript/tsc/internal/packagejson"
)

type traceRecord struct {
	message *diagnostics.Message
	args    []any
}

func main() {
	in := bufio.NewScanner(os.Stdin)
	in.Buffer(make([]byte, 4096), 16<<20)
	out := bufio.NewWriter(os.Stdout)
	defer out.Flush()

	fmt.Fprintf(out, "PJ1\t%s\n", runtime.Version())
	if err := out.Flush(); err != nil {
		fmt.Fprintln(os.Stderr, err)
		os.Exit(1)
	}

	for in.Scan() {
		data, err := base64.StdEncoding.DecodeString(in.Text())
		if err != nil {
			fmt.Fprintln(os.Stderr, "invalid request:", err)
			os.Exit(1)
		}
		summary := summarize(data)
		fmt.Fprintln(out, base64.StdEncoding.EncodeToString([]byte(summary)))
		if err := out.Flush(); err != nil {
			fmt.Fprintln(os.Stderr, err)
			os.Exit(1)
		}
	}
	if err := in.Err(); err != nil {
		fmt.Fprintln(os.Stderr, err)
		os.Exit(1)
	}
}

func summarize(data []byte) (summary string) {
	defer func() {
		if recover() != nil {
			summary = "PANIC;"
		}
	}()

	fields, err := packagejson.Parse(data)
	if err != nil {
		return "ERR;"
	}

	var b strings.Builder
	b.WriteString("F|")
	appendFields(&b, fields)

	pkg := &packagejson.PackageJson{Fields: fields, Parseable: true}
	var traces []traceRecord
	versionPaths := pkg.GetVersionPaths(func(message *diagnostics.Message, args ...any) {
		traces = append(traces, traceRecord{message: message, args: args})
	})
	b.WriteString("|V|")
	appendVersionPaths(&b, versionPaths, traces)
	return b.String()
}

func appendFields(b *strings.Builder, fields packagejson.Fields) {
	b.WriteString("name=")
	appendExpectedString(b, fields.Name)
	b.WriteString(",version=")
	appendExpectedString(b, fields.Version)
	b.WriteString(",type=")
	appendExpectedString(b, fields.Type)
	b.WriteString(",tsconfig=")
	appendExpectedString(b, fields.TSConfig)
	b.WriteString(",main=")
	appendExpectedString(b, fields.Main)
	b.WriteString(",types=")
	appendExpectedString(b, fields.Types)
	b.WriteString(",typings=")
	appendExpectedString(b, fields.Typings)
	b.WriteString(",typesVersions=")
	appendRawValue(b, fields.TypesVersions)
	b.WriteString(",imports=")
	appendExports(b, fields.Imports)
	b.WriteString(",exports=")
	appendExports(b, fields.Exports)
	b.WriteString(",dependencies=")
	appendExpectedStringMap(b, fields.Dependencies)
	b.WriteString(",devDependencies=")
	appendExpectedStringMap(b, fields.DevDependencies)
	b.WriteString(",peerDependencies=")
	appendExpectedStringMap(b, fields.PeerDependencies)
	b.WriteString(",optionalDependencies=")
	appendExpectedStringMap(b, fields.OptionalDependencies)
	b.WriteString(",contentMapper=")
	appendExpectedContentMapper(b, fields.ContentMapper)
}

func appendExpectedString(b *strings.Builder, value packagejson.Expected[string]) {
	appendExpected(b, value, func(out *strings.Builder, item string) {
		out.WriteString("str:")
		out.WriteString(base64.StdEncoding.EncodeToString([]byte(item)))
	})
}

func appendExpectedBool(b *strings.Builder, value packagejson.Expected[bool]) {
	appendExpected(b, value, func(out *strings.Builder, item bool) {
		if item {
			out.WriteString("bool:1")
		} else {
			out.WriteString("bool:0")
		}
	})
}

func appendExpectedStringSlice(b *strings.Builder, value packagejson.Expected[[]string]) {
	appendExpected(b, value, func(out *strings.Builder, item []string) {
		if item == nil {
			out.WriteString("nil")
			return
		}
		out.WriteString("slice:")
		out.WriteString(strconv.Itoa(len(item)))
		out.WriteByte(':')
		for _, entry := range item {
			out.WriteString(base64.StdEncoding.EncodeToString([]byte(entry)))
			out.WriteByte('.')
		}
	})
}

func appendExpectedStringMap(b *strings.Builder, value packagejson.Expected[map[string]string]) {
	appendExpected(b, value, func(out *strings.Builder, item map[string]string) {
		if item == nil {
			out.WriteString("nil")
			return
		}
		keys := make([]string, 0, len(item))
		for key := range item {
			keys = append(keys, key)
		}
		sort.Slice(keys, func(i, j int) bool {
			return bytes.Compare([]byte(keys[i]), []byte(keys[j])) < 0
		})
		out.WriteString("map:")
		out.WriteString(strconv.Itoa(len(keys)))
		out.WriteByte(':')
		for _, key := range keys {
			out.WriteString(base64.StdEncoding.EncodeToString([]byte(key)))
			out.WriteByte('=')
			out.WriteString(base64.StdEncoding.EncodeToString([]byte(item[key])))
			out.WriteByte('.')
		}
	})
}

func appendExpectedContentMapper(b *strings.Builder, value packagejson.Expected[packagejson.ContentMapperFields]) {
	appendExpected(b, value, func(out *strings.Builder, item packagejson.ContentMapperFields) {
		out.WriteString("mapper:")
		appendExpectedStringSlice(out, item.Extensions)
		out.WriteByte(',')
		appendExpectedStringSlice(out, item.Exec)
		out.WriteByte(',')
		appendExpectedStringSlice(out, item.CompilerOptions)
		out.WriteByte(',')
		appendExpectedBool(out, item.DynamicConfig)
		out.WriteByte(',')
		appendExpectedStringMap(out, item.OutputExtensions)
	})
}

func appendExpected[T any](b *strings.Builder, value packagejson.Expected[T], appendValue func(*strings.Builder, T)) {
	b.WriteString("present:")
	if value.IsPresent() {
		b.WriteByte('1')
	} else {
		b.WriteByte('0')
	}
	b.WriteString(",null:")
	if value.Null {
		b.WriteByte('1')
	} else {
		b.WriteByte('0')
	}
	b.WriteString(",valid:")
	if value.Valid {
		b.WriteByte('1')
	} else {
		b.WriteByte('0')
	}
	b.WriteString(",exp:")
	b.WriteString(base64.StdEncoding.EncodeToString([]byte(value.ExpectedJSONType())))
	b.WriteString(",act:")
	b.WriteString(base64.StdEncoding.EncodeToString([]byte(value.ActualJSONType())))
	b.WriteString(",val:")
	appendValue(b, value.Value)
	b.WriteByte(';')
}

func appendExports(b *strings.Builder, value packagejson.ExportsOrImports) {
	appendExportsValue(b, value)
	b.WriteString(":sub:")
	if value.IsSubpaths() {
		b.WriteByte('1')
	} else {
		b.WriteByte('0')
	}
	b.WriteString(":imp:")
	if value.IsImports() {
		b.WriteByte('1')
	} else {
		b.WriteByte('0')
	}
	b.WriteString(":cond:")
	if value.IsConditions() {
		b.WriteByte('1')
	} else {
		b.WriteByte('0')
	}
}

func appendExportsValue(b *strings.Builder, value packagejson.ExportsOrImports) {
	switch value.Type {
	case packagejson.JSONValueTypeNotPresent:
		b.WriteString("absent;")
	case packagejson.JSONValueTypeNull:
		b.WriteString("null;")
	case packagejson.JSONValueTypeString:
		b.WriteString("str:")
		b.WriteString(base64.StdEncoding.EncodeToString([]byte(value.AsString())))
		b.WriteByte(';')
	case packagejson.JSONValueTypeNumber:
		b.WriteString("num:")
		b.WriteString(fmt.Sprintf("%016x", math.Float64bits(value.Value.(float64))))
		b.WriteByte(';')
	case packagejson.JSONValueTypeBoolean:
		if value.Value.(bool) {
			b.WriteString("bool:1;")
		} else {
			b.WriteString("bool:0;")
		}
	case packagejson.JSONValueTypeArray:
		items := value.AsArray()
		b.WriteString("arr:")
		b.WriteString(strconv.Itoa(len(items)))
		b.WriteByte('[')
		for _, item := range items {
			appendExportsValue(b, item)
		}
		b.WriteByte(']')
	case packagejson.JSONValueTypeObject:
		object := value.AsObject()
		b.WriteString("obj:")
		b.WriteString(strconv.Itoa(object.Size()))
		b.WriteByte('{')
		for key, item := range object.Entries() {
			b.WriteString(base64.StdEncoding.EncodeToString([]byte(key)))
			b.WriteByte('=')
			appendExportsValue(b, item)
		}
		b.WriteByte('}')
	default:
		b.WriteString("unknown:")
		b.WriteString(strconv.Itoa(int(value.Type)))
		b.WriteByte(';')
	}
}

func appendRawValue(b *strings.Builder, value packagejson.JSONValue) {
	switch value.Type {
	case packagejson.JSONValueTypeNotPresent:
		b.WriteString("absent;")
	case packagejson.JSONValueTypeNull:
		b.WriteString("null;")
	case packagejson.JSONValueTypeString:
		b.WriteString("str:")
		b.WriteString(base64.StdEncoding.EncodeToString([]byte(value.AsString())))
		b.WriteByte(';')
	case packagejson.JSONValueTypeNumber:
		b.WriteString("num:")
		b.WriteString(fmt.Sprintf("%016x", math.Float64bits(value.Value.(float64))))
		b.WriteByte(';')
	case packagejson.JSONValueTypeBoolean:
		if value.Value.(bool) {
			b.WriteString("bool:1;")
		} else {
			b.WriteString("bool:0;")
		}
	case packagejson.JSONValueTypeArray:
		items := value.AsArray()
		b.WriteString("arr:")
		b.WriteString(strconv.Itoa(len(items)))
		b.WriteByte('[')
		for _, item := range items {
			appendRawValue(b, item)
		}
		b.WriteByte(']')
	case packagejson.JSONValueTypeObject:
		object := value.AsObject()
		b.WriteString("obj:")
		b.WriteString(strconv.Itoa(object.Size()))
		b.WriteByte('{')
		for key, item := range object.Entries() {
			b.WriteString(base64.StdEncoding.EncodeToString([]byte(key)))
			b.WriteByte('=')
			appendRawValue(b, item)
		}
		b.WriteByte('}')
	default:
		b.WriteString("unknown:")
		b.WriteString(strconv.Itoa(int(value.Type)))
		b.WriteByte(';')
	}
}

func appendVersionPaths(b *strings.Builder, paths packagejson.VersionPaths, traces []traceRecord) {
	if paths.Exists() {
		b.WriteString("exists:1,")
	} else {
		b.WriteString("exists:0,")
	}
	b.WriteString("version:")
	b.WriteString(base64.StdEncoding.EncodeToString([]byte(paths.Version)))
	b.WriteString(",traces:")
	b.WriteString(strconv.Itoa(len(traces)))
	b.WriteByte(':')
	for _, trace := range traces {
		b.WriteString(strconv.Itoa(int(trace.message.Code())))
		b.WriteByte(':')
		b.WriteString(strconv.Itoa(len(trace.args)))
		b.WriteByte(':')
		for _, arg := range trace.args {
			if text, ok := arg.(string); ok {
				b.WriteByte('s')
				b.WriteString(base64.StdEncoding.EncodeToString([]byte(text)))
			} else {
				b.WriteByte('x')
				b.WriteString(base64.StdEncoding.EncodeToString([]byte(fmt.Sprint(arg))))
			}
			b.WriteByte('.')
		}
		b.WriteByte(';')
	}

	b.WriteString(",paths:")
	projected := paths.GetPaths()
	if projected == nil {
		b.WriteString("nil;")
		return
	}
	b.WriteString(strconv.Itoa(projected.Size()))
	b.WriteByte('{')
	for key, items := range projected.Entries() {
		b.WriteString(base64.StdEncoding.EncodeToString([]byte(key)))
		b.WriteByte('=')
		b.WriteString(strconv.Itoa(len(items)))
		b.WriteByte(':')
		for _, item := range items {
			b.WriteString(base64.StdEncoding.EncodeToString([]byte(item)))
			b.WriteByte('.')
		}
		b.WriteByte(';')
	}
	b.WriteByte('}')
}
