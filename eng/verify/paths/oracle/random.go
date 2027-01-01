// Derived from microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7), internal/tspath.
// Apache-2.0 modifications for TypeScriptCS: deterministic random path corpus
// and exhaustive leading dot-segment resolution matrix.

package main

import (
	"math"
	"strings"

	"github.com/microsoft/TypeScript/tsc/internal/tspath"
)

const (
	randomSeed  uint32 = 20270102
	randomPaths        = 600
)

type lcg struct {
	state uint32
}

func (r *lcg) next() uint32 {
	r.state = r.state*1664525 + 1013904223
	return r.state
}

func (r *lcg) intn(limit int) int {
	return int((r.next() >> 16) % uint32(limit))
}

func emitRandomCases(s *sectionWriter) {
	rng := &lcg{state: randomSeed}
	segments := []string{
		"", ".", "..", "a", "b", "src", "file", "file.ts", "file.d.ts", "index.js", "node_modules",
		"🚀", "目录", "é", "İ", "ı", "I", "K", "ſ", "a..b", ".a", "a.", "~x", "x~", "?q", "#f", "a:b", "foo bar",
	}
	separators := []string{"/", "/", "/", "\\"}
	prefixes := []string{
		"", "/", "//", "///", "c:", "c:/", "C:\\", "file:///", "file://localhost/", "file://server/",
		"http://server/", "https://例え.jp/", "^/", "^/~ts-uri~/custom/", "^/~ts-uri~/custom/authority",
		"./", "../",
	}
	suffixes := []string{"", "/", "\\", "/.", "/..", "?query", "#fragment", "~", "/~ts-uri-escape~abc~"}

	paths := make([]string, randomPaths)
	for i := range paths {
		path := prefixes[rng.intn(len(prefixes))]
		count := rng.intn(6)
		for j := 0; j < count; j++ {
			if j > 0 {
				path += separators[rng.intn(len(separators))]
			}
			path += segments[rng.intn(len(segments))]
		}
		path += suffixes[rng.intn(len(suffixes))]
		paths[i] = path
	}

	for _, path := range paths {
		value := path
		current := paths[rng.intn(len(paths))]
		other := paths[rng.intn(len(paths))]
		caseName := "insensitive"
		if rng.intn(2) == 0 {
			caseName = "sensitive"
		}
		cs := caseSensitivity(caseName)
		s.Emit("GetEncodedRootLength", []any{value}, func() any { return tspath.GetEncodedRootLength(value) })
		s.Emit("GetRootLength", []any{value}, func() any { return tspath.GetRootLength(value) })
		s.Emit("GetDirectoryPath", []any{value}, func() any { return tspath.GetDirectoryPath(value) })
		s.Emit("GetBaseFileName", []any{value}, func() any { return tspath.GetBaseFileName(value) })
		s.Emit("GetPathComponents", []any{value}, func() any { return nonNilStrings(tspath.GetPathComponents(value)) })
		s.Emit("NormalizePath", []any{value}, func() any { return tspath.NormalizePath(value) })
		s.Emit("GetNormalizedAbsolutePath", []any{value, ""}, func() any {
			return tspath.GetNormalizedAbsolutePath(value, "")
		})
		s.Emit("GetNormalizedAbsolutePath", []any{value, "/home/user"}, func() any {
			return tspath.GetNormalizedAbsolutePath(value, "/home/user")
		})
		s.Emit("GetNormalizedPathComponents", []any{value, "/home/user"}, func() any {
			return nonNilStrings(tspath.GetNormalizedPathComponents(value, "/home/user"))
		})
		s.Emit("CombinePaths", []any{"/base", value, "tail"}, func() any {
			return tspath.CombinePaths("/base", value, "tail")
		})
		s.Emit("ResolvePath", []any{"/base", value, "tail"}, func() any {
			return tspath.ResolvePath("/base", value, "tail")
		})
		s.Emit("ComparePaths", []any{value, other, caseName}, func() any {
			return tspath.ComparePaths(value, other, cs)
		})
		s.Emit("ContainsPath", []any{value, other, caseName}, func() any {
			return tspath.ContainsPath(value, other, cs)
		})
		s.Emit("GetRelativePathFromDirectory", []any{value, other, caseName}, func() any {
			return tspath.GetRelativePathFromDirectory(value, other, cs)
		})
		s.Emit("GetRelativePathToDirectoryOrUrl", []any{value, other, true, caseName}, func() any {
			return tspath.GetRelativePathToDirectoryOrUrl(value, other, true, cs)
		})
		s.Emit("StartsWithDirectory", []any{value, other, caseName}, func() any {
			return tspath.StartsWithDirectory(value, other, cs)
		})
		s.Emit("RemoveAnyFileExtension", []any{value}, func() any { return tspath.RemoveAnyFileExtension(value) })
		s.Emit("GetDeclarationFileExtension", []any{value}, func() any {
			return tspath.GetDeclarationFileExtension(value)
		})
		s.Emit("ChangeAnyExtension", []any{value, ".out", []string{".ts", ".js", ".d.ts", ".y.z"}, caseName}, func() any {
			return tspath.ChangeAnyExtension(value, ".out", []string{".ts", ".js", ".d.ts", ".y.z"}, cs)
		})
		s.Emit("ToRootedPath", []any{value, "/home/user"}, func() any {
			return tspath.ToRootedPath(value, "/home/user").AsString()
		})
		s.Emit("RootedPathFromAbsolute", []any{value}, func() any {
			return tspath.RootedPathFromAbsolute(value).AsString()
		})
		s.Emit("RootedPathFromNormalized", []any{value}, func() any {
			return tspath.RootedPathFromNormalized(value).AsString()
		})
		s.Emit("ToRelativePath", []any{value}, func() any { return tspath.ToRelativePath(value).AsString() })
		s.Emit("RF.Directory", []any{value}, func() any { return tspath.RootedFilePath(value).Directory().AsString() })
		s.Emit("RF.WithoutRoot", []any{value}, func() any { return tspath.RootedFilePath(value).WithoutRoot() })
		s.Emit("RF.SplitAtComponent", []any{value, "a"}, func() any {
			before, through, ok := tspath.RootedFilePath(value).SplitAtComponent("a")
			return []any{before.AsString(), through.AsString(), ok}
		})
		s.Emit("RF.SplitAtLastComponent", []any{value, "a"}, func() any {
			before, through, ok := tspath.RootedFilePath(value).SplitAtLastComponent("a")
			return []any{before.AsString(), through.AsString(), ok}
		})
		s.Emit("RF.AppendSuffix", []any{value, ".js"}, func() any {
			return tspath.RootedFilePath(value).AppendSuffix(".js").AsString()
		})
		s.Emit("RF.ChangeExtension", []any{value, ".js"}, func() any {
			return tspath.RootedFilePath(value).ChangeExtension(".js").AsString()
		})
		s.Emit("RD.ResolveFile", []any{value, "x/y.ts"}, func() any {
			return tspath.RootedDirectoryPath(value).ResolveFile("x/y.ts").AsString()
		})
		s.Emit("RD.ResolveDirectory", []any{value, "../x/"}, func() any {
			return tspath.RootedDirectoryPath(value).ResolveDirectory("../x/").AsString()
		})
		s.Emit("RD.TryResolveDirectory", []any{value, "./x?q/"}, func() any {
			result, ok := tspath.RootedDirectoryPath(value).TryResolveDirectory("./x?q/")
			return pairString(result.AsString(), ok)
		})
		s.Emit("CS.PathKey", []any{value, caseName}, func() any {
			return cs.PathKey(tspath.RootedPath(value)).AsString()
		})
		_ = current
		s.Emit("EncodeDynamicURIPath", []any{value}, func() any { return tspath.EncodeDynamicURIPath(value) })
		s.Emit("EncodeDynamicURIDirectoryPath", []any{value}, func() any {
			return tspath.EncodeDynamicURIDirectoryPath(value)
		})
		s.Emit("EncodeDynamicModuleSpecifier", []any{value}, func() any {
			return tspath.EncodeDynamicModuleSpecifier(value)
		})
		s.Emit("EncodeDynamicLogicalModuleSpecifier", []any{value}, func() any {
			return tspath.EncodeDynamicLogicalModuleSpecifier(value)
		})
		s.Emit("DecodeDynamicURIPath", []any{value}, func() any { return tspath.DecodeDynamicURIPath(value) })
		s.Emit("TryDecodeDynamicURIPath", []any{value}, func() any {
			result, ok := tspath.TryDecodeDynamicURIPath(value)
			return pairString(result, ok)
		})
		s.Emit("DecodeDynamicURIPathForDisk", []any{value}, func() any {
			result, ok := tspath.DecodeDynamicURIPathForDisk(value)
			return pairString(result, ok)
		})
		s.Emit("TryDecodeDynamicURIPathSegment", []any{value}, func() any {
			result, ok := tspath.TryDecodeDynamicURIPathSegment(value)
			return pairString(result, ok)
		})
	}
}

func emitLeadingDotCases(s *sectionWriter) {
	directories := []string{
		"/", "/a", "/a/b/c", "c:/", "c:/a/b", "//server/share", "//server/share/a/b",
		"file:///c:/a/b", "http://server/base/a", "^/untitled/ts-nul-authority/a/b",
	}
	segments := []string{".", "..", "x", "y.ts", ""}
	for _, directory := range directories {
		dir := directory
		for length := 1; length <= 5; length++ {
			total := int(math.Pow(5, float64(length)))
			for code := 0; code < total; code++ {
				parts := make([]string, length)
				value := code
				for i := length - 1; i >= 0; i-- {
					parts[i] = segments[value%5]
					value /= 5
				}
				spec := strings.Join(parts, "/")
				s.Emit("RD.ResolveFile", []any{dir, spec}, func() any {
					return tspath.RootedDirectoryPath(dir).ResolveFile(spec).AsString()
				})
				s.Emit("RD.ResolveDirectory", []any{dir, spec}, func() any {
					return tspath.RootedDirectoryPath(dir).ResolveDirectory(spec).AsString()
				})
			}
		}
	}
}
