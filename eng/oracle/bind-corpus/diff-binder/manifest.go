// Apache-2.0 modifications: locked manifest loader for the real-file Binder
// differential over the shared parse-corpus Vue and Hono source locks.
// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/binder/binder.go.
package main

import (
	"crypto/sha256"
	"encoding/hex"
	"fmt"
	"os"
	"path/filepath"
	"strings"
)

type manifestEntry struct {
	Relative string
	FullPath string
}

type labeledPath struct {
	Label string
	Path  string
}

func parseLabeledPaths(specs []string) ([]labeledPath, error) {
	result := make([]labeledPath, 0, len(specs))
	seen := make(map[string]bool)
	for _, spec := range specs {
		label, rawPath, ok := strings.Cut(spec, "=")
		label = strings.TrimSpace(label)
		rawPath = strings.TrimSpace(rawPath)
		if !ok || label == "" || rawPath == "" {
			return nil, fmt.Errorf("expected label=path, got %q", spec)
		}
		if seen[label] {
			return nil, fmt.Errorf("duplicate label %q", label)
		}
		seen[label] = true
		result = append(result, labeledPath{Label: label, Path: rawPath})
	}
	return result, nil
}

func loadManifest(label, manifestPath, rootPath string) ([]manifestEntry, error) {
	rootAbsolute, err := filepath.Abs(rootPath)
	if err != nil {
		return nil, fmt.Errorf("resolve root for %q: %w", label, err)
	}
	rootAbsolute = filepath.Clean(rootAbsolute)
	rootInfo, err := os.Stat(rootAbsolute)
	if err != nil {
		return nil, fmt.Errorf("stat root for %q: %w", label, err)
	}
	if !rootInfo.IsDir() {
		return nil, fmt.Errorf("root for %q is not a directory", label)
	}

	data, err := os.ReadFile(manifestPath)
	if err != nil {
		return nil, fmt.Errorf("read manifest for %q: %w", label, err)
	}
	lines := strings.Split(strings.ReplaceAll(string(data), "\r\n", "\n"), "\n")
	entries := make([]manifestEntry, 0, len(lines))
	seen := make(map[string]bool)
	for lineIndex, line := range lines {
		if line == "" && lineIndex == len(lines)-1 {
			continue
		}
		expectedHash, relative, ok := strings.Cut(line, "  ")
		if !ok || !isLowerHexSHA256(expectedHash) || !isSafeRelativeManifestPath(relative) {
			return nil, fmt.Errorf("invalid manifest entry for %q at line %d", label, lineIndex+1)
		}
		if seen[relative] {
			return nil, fmt.Errorf("duplicate manifest path %q for %q", relative, label)
		}
		seen[relative] = true
		fullPath := filepath.Join(rootAbsolute, filepath.FromSlash(relative))
		actualHash, err := hashFile(fullPath)
		if err != nil {
			return nil, fmt.Errorf("hash %s/%s: %w", label, relative, err)
		}
		if actualHash != expectedHash {
			return nil, fmt.Errorf("manifest hash mismatch for %s/%s", label, relative)
		}
		entries = append(entries, manifestEntry{Relative: relative, FullPath: fullPath})
	}
	if len(entries) == 0 {
		return nil, fmt.Errorf("manifest for %q is empty", label)
	}
	return entries, nil
}

func isLowerHexSHA256(value string) bool {
	if len(value) != 64 {
		return false
	}
	for _, r := range value {
		if !(r >= '0' && r <= '9' || r >= 'a' && r <= 'f') {
			return false
		}
	}
	return true
}

func isSafeRelativeManifestPath(relative string) bool {
	if relative == "" || strings.HasPrefix(relative, "/") || strings.HasSuffix(relative, "/") ||
		strings.ContainsAny(relative, "\\:") || strings.Contains(relative, "//") {
		return false
	}
	for _, segment := range strings.Split(relative, "/") {
		if segment == "" || segment == "." || segment == ".." {
			return false
		}
	}
	return true
}

func hashFile(path string) (string, error) {
	data, err := os.ReadFile(path)
	if err != nil {
		return "", err
	}
	digest := sha256.Sum256(data)
	return hex.EncodeToString(digest[:]), nil
}
