// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/vfs/osvfs/os.go and tsc/internal/vfs/internal/internal.go.
// Apache-2.0 modifications: offline differential oracle for host file reads,
// including shared read/write access and Go UTF-16 code-unit projection.

package main

import (
	"encoding/hex"
	"encoding/json"
	"fmt"
	"os"
	"strings"
	"unicode/utf16"

	"github.com/microsoft/TypeScript/tsc/internal/tspath"
	"github.com/microsoft/TypeScript/tsc/internal/vfs/osvfs"
)

type oracleRequest struct {
	ID   string `json:"id"`
	Path string `json:"path"`
	Mode string `json:"mode"`
}

type oracleResponse struct {
	ID    string `json:"id"`
	OK    bool   `json:"ok"`
	Units string `json:"units"`
	Error string `json:"error,omitempty"`
}

func main() {
	var requests []oracleRequest
	if err := json.NewDecoder(os.Stdin).Decode(&requests); err != nil {
		fatal("decode requests: %v", err)
	}

	fs := osvfs.FS()
	responses := make([]oracleResponse, 0, len(requests))
	for _, request := range requests {
		response := oracleResponse{ID: request.ID}
		var contents string
		switch request.Mode {
		case "", "read":
			contents, response.OK = fs.ReadFile(tspath.RootedFilePathFromAbsolute(request.Path))
		case "shared-read":
			holder, err := os.OpenFile(request.Path, os.O_RDWR, 0)
			if err != nil {
				response.Error = err.Error()
				responses = append(responses, response)
				continue
			}
			contents, response.OK = fs.ReadFile(tspath.RootedFilePathFromAbsolute(request.Path))
			if err := holder.Close(); err != nil {
				fatal("close shared holder for %s: %v", request.ID, err)
			}
		default:
			fatal("unknown mode %q for %s", request.Mode, request.ID)
		}

		if response.OK {
			response.Units = utf16CodeUnitsHex(contents)
		}
		responses = append(responses, response)
	}

	encoder := json.NewEncoder(os.Stdout)
	encoder.SetEscapeHTML(false)
	if err := encoder.Encode(responses); err != nil {
		fatal("encode responses: %v", err)
	}
}

// utf16CodeUnitsHex projects Go's decoded string to UTF-16 code units.
// Invalid UTF-8 bytes become one U+FFFD per byte when ranged as Go runes.
func utf16CodeUnitsHex(value string) string {
	units := utf16.Encode([]rune(value))
	encoded := make([]byte, len(units)*2)
	for index, unit := range units {
		encoded[index*2] = byte(unit >> 8)
		encoded[index*2+1] = byte(unit)
	}
	return strings.ToUpper(hex.EncodeToString(encoded))
}

func fatal(format string, args ...any) {
	fmt.Fprintf(os.Stderr, format+"\n", args...)
	os.Exit(2)
}
