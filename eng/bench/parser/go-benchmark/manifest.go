// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream paths: .reference/TypeScript/tsc/internal/core/scriptkind.go and
// .reference/TypeScript/tsc/internal/tspath.
// Apache-2.0 modifications: original manifest lock, SHA-256 validation, UTF-8 source
// loading, and logical parse-option preparation for this benchmark.
package main

import (
	"crypto/sha256"
	"fmt"
	"os"
	"path"
	"path/filepath"
	"strings"

	"github.com/microsoft/TypeScript/tsc/internal/ast"
	"github.com/microsoft/TypeScript/tsc/internal/core"
	"github.com/microsoft/TypeScript/tsc/internal/tspath"
)

const (
	expectedVueInputs  = 125
	expectedHonoInputs = 157
	expectedAllInputs  = expectedVueInputs + expectedHonoInputs
)

type manifestEntry struct {
	ID     int
	Corpus string
	Path   string
	SHA256 string
	Bytes  []byte
}

func loadLockedInputs(manifestDir, vueRoot, honoRoot string) ([]manifestEntry, error) {
	manifestRoot, err := filepath.Abs(manifestDir)
	if err != nil {
		return nil, fmt.Errorf("resolve manifest directory: %w", err)
	}
	vue, err := loadManifest("vue", vueRoot, filepath.Join(manifestRoot, "vue.sha256"), 1, expectedVueInputs)
	if err != nil {
		return nil, err
	}
	hono, err := loadManifest("hono", honoRoot, filepath.Join(manifestRoot, "hono.sha256"), 1+expectedVueInputs, expectedHonoInputs)
	if err != nil {
		return nil, err
	}
	entries := make([]manifestEntry, 0, expectedAllInputs)
	entries = append(entries, vue...)
	entries = append(entries, hono...)
	if len(entries) != expectedAllInputs {
		return nil, fmt.Errorf("locked corpus has %d inputs, expected %d", len(entries), expectedAllInputs)
	}
	return entries, nil
}

func loadManifest(corpus, root, manifestPath string, firstID, expectedCount int) ([]manifestEntry, error) {
	rootAbs, err := filepath.Abs(root)
	if err != nil {
		return nil, fmt.Errorf("resolve %s root: %w", corpus, err)
	}
	info, err := os.Stat(rootAbs)
	if err != nil || !info.IsDir() {
		return nil, fmt.Errorf("%s root is not a readable directory: %s", corpus, rootAbs)
	}

	raw, err := os.ReadFile(manifestPath)
	if err != nil {
		return nil, fmt.Errorf("read %s manifest: %w", corpus, err)
	}
	text := strings.TrimSuffix(string(raw), "\n")
	if text == "" {
		return nil, fmt.Errorf("%s manifest is empty", corpus)
	}
	lines := strings.Split(text, "\n")
	if len(lines) != expectedCount {
		return nil, fmt.Errorf("%s manifest has %d entries, expected %d", corpus, len(lines), expectedCount)
	}

	entries := make([]manifestEntry, 0, expectedCount)
	seen := make(map[string]struct{}, expectedCount)
	for i, rawLine := range lines {
		line := strings.TrimSuffix(rawLine, "\r")
		if len(line) < 67 || line[64] != ' ' || line[65] != ' ' {
			return nil, fmt.Errorf("%s manifest line %d is malformed", corpus, i+1)
		}
		expectedHash := line[:64]
		if !isLowerHex64(expectedHash) {
			return nil, fmt.Errorf("%s manifest line %d has an invalid SHA-256 digest", corpus, i+1)
		}
		relPath := line[66:]
		if !isSafeRelativePath(relPath) {
			return nil, fmt.Errorf("%s manifest line %d has an unsafe relative path", corpus, i+1)
		}
		if _, exists := seen[relPath]; exists {
			return nil, fmt.Errorf("%s manifest line %d duplicates %s", corpus, i+1, relPath)
		}
		seen[relPath] = struct{}{}

		fullPath, err := rootedFullPath(rootAbs, relPath)
		if err != nil {
			return nil, fmt.Errorf("%s manifest line %d: %w", corpus, i+1, err)
		}
		bytes, err := os.ReadFile(fullPath)
		if err != nil {
			return nil, fmt.Errorf("read locked input %s/%s: %w", corpus, relPath, err)
		}
		actualHash := fmt.Sprintf("%x", sha256.Sum256(bytes))
		if actualHash != expectedHash {
			return nil, fmt.Errorf("locked input digest mismatch for %s/%s: expected %s, got %s", corpus, relPath, expectedHash, actualHash)
		}
		entries = append(entries, manifestEntry{
			ID:     firstID + i,
			Corpus: corpus,
			Path:   relPath,
			SHA256: expectedHash,
			Bytes:  bytes,
		})
	}
	return entries, nil
}

func isLowerHex64(value string) bool {
	if len(value) != 64 {
		return false
	}
	for i := 0; i < len(value); i++ {
		c := value[i]
		if !((c >= '0' && c <= '9') || (c >= 'a' && c <= 'f')) {
			return false
		}
	}
	return true
}

func isSafeRelativePath(value string) bool {
	if value == "" || strings.HasPrefix(value, "/") || strings.Contains(value, "\\") || strings.ContainsRune(value, '\x00') {
		return false
	}
	for _, segment := range strings.Split(value, "/") {
		if segment == "" || segment == "." || segment == ".." {
			return false
		}
	}
	return true
}

func rootedFullPath(root, relativePosix string) (string, error) {
	if !isSafeRelativePath(relativePosix) {
		return "", fmt.Errorf("unsafe relative path %q", relativePosix)
	}
	rootClean := filepath.Clean(root)
	full := filepath.Join(rootClean, filepath.FromSlash(relativePosix))
	rel, err := filepath.Rel(rootClean, full)
	if err != nil || rel == ".." || strings.HasPrefix(rel, ".."+string(filepath.Separator)) {
		return "", fmt.Errorf("path %q escapes root", relativePosix)
	}
	return full, nil
}

func prepareParse(relativePath string) (ast.SourceFileParseOptions, core.ScriptKind, string) {
	virtualFileName := "/parse-corpus/" + path.Base(relativePath)
	fileName := tspath.RootedFilePathFromNormalized(virtualFileName)
	ops := ast.SourceFileParseOptions{
		FileName: fileName,
		PathKey:  tspath.CaseSensitive.PathKey(fileName.AsPath()),
	}
	return ops, core.GetScriptKindFromFileName(fileName), virtualFileName
}
