// Apache-2.0 modifications of microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Upstream sources: internal/tsoptions/tsconfigparsing.go,
// internal/tsoptions/parsedcommandline.go, and internal/vfs/vfsmatch/vfsmatch.go.
// Differential oracle over the real read-only upstream Go implementation.

package main

import (
	"encoding/json"
	"fmt"
	"os"

	"github.com/microsoft/TypeScript/tsc/internal/tsoptions"
	"github.com/microsoft/TypeScript/tsc/internal/tsoptions/tsoptionstest"
	"github.com/microsoft/TypeScript/tsc/internal/tspath"
)

type oracleRequest struct {
	ID            string            `json:"id"`
	ConfigPath    string            `json:"configPath"`
	BasePath      string            `json:"basePath"`
	Files         map[string]string `json:"files"`
	Symlinks      map[string]string `json:"symlinks"`
	CaseSensitive bool              `json:"caseSensitive"`
}

type oracleResponse struct {
	ID           string   `json:"id"`
	FileNames    []string `json:"fileNames"`
	LiteralCount int      `json:"literalCount"`
}

func main() {
	var requests []oracleRequest
	if err := json.NewDecoder(os.Stdin).Decode(&requests); err != nil {
		fatalf("decode requests: %v", err)
	}

	responses := make([]oracleResponse, 0, len(requests))
	for _, request := range requests {
		responses = append(responses, runRequest(request))
	}

	encoder := json.NewEncoder(os.Stdout)
	encoder.SetEscapeHTML(false)
	if err := encoder.Encode(responses); err != nil {
		fatalf("encode responses: %v", err)
	}
}

func runRequest(request oracleRequest) oracleResponse {
	caseSensitivity := tspath.CaseInsensitive
	if request.CaseSensitive {
		caseSensitivity = tspath.CaseSensitive
	}
	basePath := tspath.RootedDirectoryPathFromNormalized(request.BasePath)
	configFileName := tspath.RootedFilePathFromNormalized(request.ConfigPath)
	fs := tsoptionstest.NewVFSWithSymlinks(request.Files, request.Symlinks, basePath, caseSensitivity)
	configText, ok := request.Files[request.ConfigPath]
	if !ok {
		fatalf("request %q is missing config text at %q", request.ID, request.ConfigPath)
	}
	sourceFile := tsoptions.NewTsconfigSourceFileFromFilePath(
		configFileName,
		fs.CaseSensitivity().PathKey(configFileName.AsPath()),
		configText,
	)
	parsed := tsoptions.ParseJsonSourceFileConfigFileContent(
		sourceFile,
		tsoptions.NewDefaultParseConfigHost(fs),
		basePath,
		nil,
		nil,
		nil,
		nil,
	)
	fileNames := make([]string, 0, len(parsed.FileNames()))
	for _, fileName := range parsed.FileNames() {
		fileNames = append(fileNames, fileName.AsString())
	}
	literalCount := 0
	if parsed.ConfigFile != nil {
		literalCount = len(parsed.LiteralFileNames())
	}
	return oracleResponse{
		ID:           request.ID,
		FileNames:    fileNames,
		LiteralCount: literalCount,
	}
}

func fatalf(format string, arguments ...any) {
	_, _ = fmt.Fprintf(os.Stderr, format+"\n", arguments...)
	os.Exit(1)
}
