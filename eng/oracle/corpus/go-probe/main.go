// Apache-2.0 modifications: original persistent corpus probe for the locked Go
// scanner at microsoft/TypeScript v7.1.2 commit
// 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
package main

import (
	"bufio"
	"encoding/base64"
	"encoding/hex"
	"fmt"
	"io"
	"os"
	"path/filepath"
	"strconv"
	"strings"

	"github.com/microsoft/TypeScript/tsc/internal/ast"
	"github.com/microsoft/TypeScript/tsc/internal/core"
	"github.com/microsoft/TypeScript/tsc/internal/diagnostics"
	"github.com/microsoft/TypeScript/tsc/internal/scanner"
)

type diagnosticRecord struct {
	code   int
	pos    int
	length int
}

func main() {
	if err := run(); err != nil {
		fmt.Fprintln(os.Stderr, "corpus-go-probe:", err)
		os.Exit(1)
	}
}

func run() error {
	reader := bufio.NewReaderSize(os.Stdin, 64*1024)
	writer := bufio.NewWriterSize(os.Stdout, 64*1024)
	for {
		line, readErr := reader.ReadString('\n')
		if readErr != nil && len(line) == 0 {
			if readErr == io.EOF {
				return nil
			}
			return readErr
		}
		line = strings.TrimSuffix(strings.TrimSuffix(line, "\n"), "\r")
		if line != "" {
			id, path, err := parseRequest(line)
			if err != nil {
				return err
			}
			if err := scanFile(writer, id, path); err != nil {
				return err
			}
			if err := writer.Flush(); err != nil {
				return err
			}
		}
		if readErr == io.EOF {
			return nil
		}
		if readErr != nil {
			return readErr
		}
	}
}

func parseRequest(line string) (int, string, error) {
	tab := strings.IndexByte(line, '\t')
	if tab < 0 {
		return 0, "", fmt.Errorf("malformed request: %q", line)
	}
	id, err := strconv.Atoi(line[:tab])
	if err != nil {
		return 0, "", fmt.Errorf("invalid request id: %w", err)
	}
	pathBytes, err := base64.StdEncoding.DecodeString(line[tab+1:])
	if err != nil {
		return 0, "", fmt.Errorf("invalid base64 path: %w", err)
	}
	return id, string(pathBytes), nil
}

func scanFile(writer *bufio.Writer, id int, path string) error {
	data, err := os.ReadFile(path)
	if err != nil {
		return writeError(writer, id, err.Error())
	}
	extension := strings.ToLower(filepath.Ext(path))
	variant := core.LanguageVariantStandard
	if extension == ".tsx" || extension == ".jsx" {
		variant = core.LanguageVariantJSX
	}

	s := scanner.NewScanner()
	s.SetLanguageVariant(variant)
	s.SetScriptTarget(core.ScriptTargetESNext)
	s.SetSkipTrivia(true)
	var pending []diagnosticRecord
	s.SetOnError(func(d *diagnostics.Message, start, length int, args ...any) {
		pending = append(pending, diagnosticRecord{code: int(d.Code()), pos: start, length: length})
	})
	s.SetText(string(data))

	maxTokens := len(data) + 2
	if maxTokens < 16 {
		maxTokens = 16
	}
	tokenCount := 0
	diagnosticCount := 0
	for {
		if tokenCount >= maxTokens {
			return writeError(writer, id, fmt.Sprintf("scanner exceeded %d tokens", maxTokens))
		}
		pending = pending[:0]
		kind := s.Scan()
		diagnosticCount += len(pending)
		diagnosticField := formatDiagnostics(pending)
		text := s.TokenText()
		value := s.TokenValue()
		_, err := fmt.Fprintf(
			writer,
			"TOKEN\t%d\t%d\t%d\t%d\t%d\t%d\t%d\t%s\t%s\t%s\n",
			id,
			tokenCount,
			s.TokenFullStart(),
			s.TokenStart(),
			s.TokenEnd(),
			int(kind),
			int(s.TokenFlags()),
			hex.EncodeToString([]byte(text)),
			hex.EncodeToString([]byte(value)),
			diagnosticField,
		)
		if err != nil {
			return err
		}
		tokenCount++
		if kind == ast.KindEndOfFile {
			break
		}
	}
	_, err = fmt.Fprintf(writer, "END\t%d\t%d\t%d\n", id, tokenCount, diagnosticCount)
	return err
}

func formatDiagnostics(diagnostics []diagnosticRecord) string {
	if len(diagnostics) == 0 {
		return "-"
	}
	parts := make([]string, len(diagnostics))
	for i, diagnostic := range diagnostics {
		parts[i] = fmt.Sprintf("%d:%d:%d", diagnostic.code, diagnostic.pos, diagnostic.length)
	}
	return strings.Join(parts, ",")
}

func writeError(writer *bufio.Writer, id int, message string) error {
	_, err := fmt.Fprintf(writer, "ERROR\t%d\t%s\nEND\t%d\t0\t0\n", id, base64.StdEncoding.EncodeToString([]byte(message)), id)
	return err
}
