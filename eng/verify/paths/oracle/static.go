// Derived from microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7), internal/tspath and
// internal/stringutil.
// Apache-2.0 modifications for TypeScriptCS: frozen boundary corpus for
// differential path verification.

package main

import (
	"sort"

	"github.com/microsoft/TypeScript/tsc/internal/stringutil"
	"github.com/microsoft/TypeScript/tsc/internal/tspath"
)

func emitStaticCases(s *sectionWriter) {
	emitRootAndDirectoryCases(s)
	emitRootLengthUtf8Cases(s)
	emitCompositionAndRelativeCases(s)
	emitExtensionCases(s)
	emitTypedPathCases(s)
	emitCaseSensitivityCases(s)
	emitPathKeyAndModuleCases(s)
	emitDynamicAndMiscCases(s)
}

func emitRootLengthUtf8Cases(s *sectionWriter) {
	samples := []string{
		"//服务器",
		"//服务器/share",
		"\\\\服务器\\share",
		"é://server/path",
		"🚀://例え.jp/路径",
		"目录://例え.jp/路径",
		"é://例え.jp",
		"https://例え.jp",
		"https://例え.jp/",
		"^/~ts-uri~/",
		"^/~ts-uri~/计划/例え",
		"^/~ts-uri~/计划/例え/",
		"^/~ts-uri~/计划/例え/文件",
		"^/~ts-uri~/😀/例え/文件",
		"file://localhoſt/c:/path",
		"file://localhost/c%3a/目录",
		"file:///c:/目录",
		"file:///c",
	}
	for _, p := range samples {
		value := p
		s.Emit("GetEncodedRootLength", []any{value}, func() any { return tspath.GetEncodedRootLength(value) })
		s.Emit("GetRootLength", []any{value}, func() any { return tspath.GetRootLength(value) })
		s.Emit("PathIsAbsolute", []any{value}, func() any { return tspath.PathIsAbsolute(value) })
		s.Emit("IsUrl", []any{value}, func() any { return tspath.IsUrl(value) })
		s.Emit("IsRootedDiskPath", []any{value}, func() any { return tspath.IsRootedDiskPath(value) })
	}
}

func emitRootAndDirectoryCases(s *sectionWriter) {
	rootSamples := []string{
		"", "a", "/", "/path", "c:", "c:d", "c:/", "c:\\", "//server", "//server/", "//server/share",
		"\\\\server", "\\\\server\\share", "///", "////", "file:///", "file:///path", "file:///c:", "file:///c:d",
		"file:///c:/path", "file:///c%3a", "file:///c%3ad", "file:///c%3a/path", "file:///c%3A", "file:///c%3Ad",
		"file:///c%3A/path", "file://localhost", "file://LOCALHOST/", "file://localhost/path", "file://localhost/c:",
		"file://localhost/c:d", "file://localhost/c:/path", "file://localhost/c%3a", "file://localhost/c%3ad",
		"file://localhost/c%3a/path", "file://server", "file://server/", "file://server/path", "http://server",
		"http://server/path", "https://example.com/路径", "^/untitled/ts-nul-authority/Untitled-1", "^/",
		"^/~ts-uri~/custom/ts-nul-authority", "^/~ts-uri~/custom/authority?query", "^/~ts-uri~/custom/authority/Foo.ts",
		"/a://b?x/../y", "./a", "../a", "é/../🚀.ts", "é.ts", "/目录/🚀/file.ts", "Ł:/not-a-drive",
		"FILE:///c:/path", "fİle:///c:/path",
	}
	for _, p := range rootSamples {
		value := p
		s.Emit("GetEncodedRootLength", []any{value}, func() any { return tspath.GetEncodedRootLength(value) })
		s.Emit("GetRootLength", []any{value}, func() any { return tspath.GetRootLength(value) })
		s.Emit("PathIsAbsolute", []any{value}, func() any { return tspath.PathIsAbsolute(value) })
		s.Emit("IsUrl", []any{value}, func() any { return tspath.IsUrl(value) })
		s.Emit("IsRootedDiskPath", []any{value}, func() any { return tspath.IsRootedDiskPath(value) })
		s.Emit("IsDynamicFileName", []any{value}, func() any { return tspath.IsDynamicFileName(value) })
		s.Emit("GetDirectoryPath", []any{value}, func() any { return tspath.GetDirectoryPath(value) })
		s.Emit("GetBaseFileName", []any{value}, func() any { return tspath.GetBaseFileName(value) })
		s.Emit("GetPathComponents", []any{value}, func() any { return nonNilStrings(tspath.GetPathComponents(value)) })
		s.Emit("NormalizePath", []any{value}, func() any { return tspath.NormalizePath(value) })
		s.Emit("GetNormalizedAbsolutePath", []any{value, ""}, func() any {
			return tspath.GetNormalizedAbsolutePath(value, "")
		})
		s.Emit("GetNormalizedAbsolutePath", []any{value, "/home"}, func() any {
			return tspath.GetNormalizedAbsolutePath(value, "/home")
		})
		s.Emit("GetNormalizedPathComponents", []any{value, ""}, func() any {
			return nonNilStrings(tspath.GetNormalizedPathComponents(value, ""))
		})
		s.Emit("PathIsRelative", []any{value}, func() any { return tspath.PathIsRelative(value) })
		s.Emit("EnsurePathIsNonModuleName", []any{value}, func() any { return tspath.EnsurePathIsNonModuleName(value) })
		s.Emit("IsExternalModuleNameRelative", []any{value}, func() any { return tspath.IsExternalModuleNameRelative(value) })
		s.Emit("HasExtension", []any{value}, func() any { return tspath.HasExtension(value) })
	}

	dirSamples := []string{
		"", ".", "./", "..", "../", "a", "a/b", "a/", "/", "/a", "/a/", "/a/b", "/a/b/", "c:", "c:d", "c:/",
		"c:/path", "c:/path/", "//server", "//server/", "//server/share", "//server/share/", "\\\\server",
		"\\\\server\\", "\\\\server\\share", "\\\\server\\share\\", "file:///", "file:///path", "file:///path/",
		"file:///c:", "file:///c:d", "file:///c:/", "file:///c:/path", "file:///c:/path/", "file://server",
		"file://server/", "file://server/path", "file://server/path/", "http://server", "http://server/",
		"http://server/path", "http://server/path/",
	}
	for _, p := range dirSamples {
		value := p
		s.Emit("GetDirectoryPath", []any{value}, func() any { return tspath.GetDirectoryPath(value) })
		s.Emit("GetBaseFileName", []any{value}, func() any { return tspath.GetBaseFileName(value) })
	}
}

func emitCompositionAndRelativeCases(s *sectionWriter) {
	combineCases := [][]string{
		{"path", "to", "file.ext"},
		{"path", "dir", "..", "to", "file.ext"},
		{"/path", "to", "file.ext"},
		{"/path", "/to", "file.ext"},
		{"c:/path", "to", "file.ext"},
		{"c:/path", "c:/to", "file.ext"},
		{"file:///path", "to", "file.ext"},
		{"file:///path", "file:///to", "file.ext"},
		{"/", "/node_modules/@types"},
		{"/a/..", ""},
		{"/a/..", "b"},
		{"/a/..", "b/"},
		{"/a/..", "/"},
		{"/a/..", "/b"},
		{"", "a\\b", "", "/c"},
		{"\\\\server\\share", "目录", "🚀.ts"},
	}
	for _, values := range combineCases {
		caseValues := append([]string(nil), values...)
		s.Emit("CombinePaths", anyStrings(caseValues...), func() any {
			return tspath.CombinePaths(caseValues[0], caseValues[1:]...)
		})
		s.Emit("ResolvePath", anyStrings(caseValues...), func() any {
			return tspath.ResolvePath(caseValues[0], caseValues[1:]...)
		})
		s.Emit("ResolvePathWithoutTrailingDirectorySeparator", anyStrings(caseValues...), func() any {
			return tspath.ResolvePathWithoutTrailingDirectorySeparator(caseValues[0], caseValues[1:]...)
		})
	}

	normalizedPairs := [][2]string{
		{"/", ""}, {"/.", ""}, {"/./", ""}, {"/../", ""}, {"/a/", ""}, {"/a/.", ""}, {"/a/foo.", ""},
		{"/a/./", ""}, {"/a/./b", ""}, {"/a/./b/", ""}, {"/a/..", ""}, {"/a/../", ""}, {"/a/../b", ""},
		{"/a/../b/", ""}, {"/a/..", "/"}, {"/a/..", "b/"}, {"/a/.", "b"}, {"/a/.", "."},
		{"", ""}, {".", ""}, {"./", ""}, {"..", ""}, {"../", ""}, {"", "/home"}, {".", "/home"},
		{"..", "/home"}, {"../", "/home"}, {"a", "b"}, {"a", "b/c"}, {".a", ""}, {"..a", ""},
		{"a.", ""}, {"a..", ""}, {"/base/./.a", ""}, {"/base/../.a", ""}, {"/base/./..a", ""},
		{"/base/../..a", ""}, {"/base/./..a/b", ""}, {"/base/../..a/b", ""}, {"a/..", ""},
		{"/a//", ""}, {"//a", "a"}, {"/\\", ""}, {"a///", "a"}, {"/.//", ""}, {"//\\\\", ""},
		{".//a", "."}, {"a/../..", ""}, {"../..", "\\a"}, {"a:", "b"}, {"a/../..", ".."},
		{"a/../..", "b"}, {"a//../..", ".."}, {"a//b", ""}, {"a///b", ""}, {"a/b//c", ""},
		{"/a/b//c", ""}, {"//a/b//c", ""}, {"a\\\\b", ""}, {"a\\\\\\b", ""}, {"a\\b\\\\c", ""},
		{"\\a\\b\\\\c", ""}, {"\\\\a\\b\\\\c", ""}, {"a/\\b", ""}, {"a\\/b", ""}, {"a\\/\\b", ""},
		{"a\\b//c", ""}, {"é/../🚀/./file.ts", ""}, {"目录/../../🚀/../文件.ts", "/根"},
		{"/a/b/c/d/e/f/g/h/i/j/k/l/m/n/o/p/q/r/s/t/u/v/w/x/y/z", ""},
		{"a/b/c/d/e/f/g/h/i/j/k/l/m/n/o/p/q/r/s/t/u/v/w/x/y/z", "/root"},
	}
	for _, pair := range normalizedPairs {
		input, current := pair[0], pair[1]
		s.Emit("GetNormalizedAbsolutePath", []any{input, current}, func() any {
			return tspath.GetNormalizedAbsolutePath(input, tspath.RootedDirectoryPath(current))
		})
		s.Emit("GetNormalizedPathComponents", []any{input, current}, func() any {
			return nonNilStrings(tspath.GetNormalizedPathComponents(input, current))
		})
	}

	relativePairs := [][2]string{
		{"/a", "/a"}, {"/a/", "/a"}, {"/a", "/"}, {"/a", "/b"}, {"/a/b", "/b"}, {"/a/b/c", "/b"},
		{"/a/b/c", "/b/c"}, {"/a/b/c", "/a/b"}, {"c:", "d:"}, {"file:///", "file:///"}, {"file:///a", "file:///a"},
		{"file:///a/", "file:///a"}, {"file:///a", "file:///"}, {"file:///a", "file:///b"}, {"file:///a/b", "file:///b"},
		{"file:///c:", "file:///d:"}, {"src", "lib/a.ts"}, {"/project/src", "/project/lib/util.ts"},
		{"/PROJECT/src", "/Project/lib/util.ts"}, {"/repo/K", "/repo/k/a.ts"}, {"c:/project/src", "d:/project/lib/a.ts"},
		{"^/~ts-uri~/custom/authority", "^/~ts-uri~/custom/authority/Foo.ts"}, {"/目录/🚀", "/目录/🚀/文件.ts"},
	}
	for _, pair := range relativePairs {
		from, to := pair[0], pair[1]
		for _, csName := range []string{"sensitive", "insensitive"} {
			csNameCopy := csName
			cs := caseSensitivity(csNameCopy)
			s.Emit("GetPathComponentsRelativeTo", []any{from, to, csNameCopy}, func() any {
				return nonNilStrings(tspath.GetPathComponentsRelativeTo(from, to, cs))
			})
			s.Emit("GetRelativePathFromDirectory", []any{from, to, csNameCopy}, func() any {
				return tspath.GetRelativePathFromDirectory(from, to, cs)
			})
			s.Emit("GetRelativePathFromFile", []any{from, to, csNameCopy}, func() any {
				return tspath.GetRelativePathFromFile(from, to, cs)
			})
			s.Emit("GetRelativePathToDirectoryOrUrl", []any{from, to, false, csNameCopy}, func() any {
				return tspath.GetRelativePathToDirectoryOrUrl(from, to, false, cs)
			})
			s.Emit("GetRelativePathToDirectoryOrUrl", []any{from, to, true, csNameCopy}, func() any {
				return tspath.GetRelativePathToDirectoryOrUrl(from, to, true, cs)
			})
			s.Emit("ComparePaths", []any{from, to, csNameCopy}, func() any {
				return tspath.ComparePaths(from, to, cs)
			})
			s.Emit("ContainsPath", []any{from, to, csNameCopy}, func() any {
				return tspath.ContainsPath(from, to, cs)
			})
		}
		s.Emit("ResolveRelativePathFromDirectory", []any{from, to, "/project", "sensitive"}, func() any {
			return tspath.ResolveRelativePathFromDirectory(from, to, "/project", tspath.CaseSensitive)
		})
		s.Emit("ResolveRelativePathToDirectoryOrUrl", []any{from, to, true, "/project", "sensitive"}, func() any {
			return tspath.ResolveRelativePathToDirectoryOrUrl(from, to, true, "/project", tspath.CaseSensitive)
		})
		s.Emit("ComparePathsRelativeTo", []any{from, to, "/project", "sensitive"}, func() any {
			return tspath.ComparePathsRelativeTo(from, to, "/project", tspath.CaseSensitive)
		})
	}
	s.Emit("ComparePathsRelativeTo", []any{"src/a.ts", "/project/src/a.ts", "/project", "sensitive"}, func() any {
		return tspath.ComparePathsRelativeTo("src/a.ts", "/project/src/a.ts", "/project", tspath.CaseSensitive)
	})
	s.Emit("ConvertToRelativePath", []any{"/project/src/a.ts", "/project", "sensitive"}, func() any {
		return tspath.ConvertToRelativePath("/project/src/a.ts", "/project", tspath.CaseSensitive)
	})
	s.Emit("ConvertToRelativePath", []any{"src/a.ts", "/project", "sensitive"}, func() any {
		return tspath.ConvertToRelativePath("src/a.ts", "/project", tspath.CaseSensitive)
	})
	s.Emit("CompareNumberOfDirectorySeparators", []any{"a/b/c", "x/y"}, func() any {
		return tspath.CompareNumberOfDirectorySeparators("a/b/c", "x/y")
	})
	s.Emit("CompareNumberOfDirectorySeparators", []any{"a\\b\\c", "x/y"}, func() any {
		return tspath.CompareNumberOfDirectorySeparators("a\\b\\c", "x/y")
	})
	for _, value := range []string{"C:foo/bar", "c:\\\\foo", "1:foo", ":", "Ł:foo/bar", "A:foo/bar"} {
		input := value
		s.Emit("SplitVolumePath", []any{input}, func() any {
			volume, remainder, ok := tspath.SplitVolumePath(input)
			return []any{volume, remainder, ok}
		})
	}

	caseInputs := []string{
		"", "/project/src/file.ts", "C:\\project\\src\\file.ts", "/project/src/", "/project/src",
		"/project/src2/a.ts", "src/file.ts", "/repo/K/a.ts", "/repo/k/a.ts", "/repo/İ/a.ts",
		"/repo/i/a.ts", "/repo/ſ/a.ts", "/repo/s/a.ts", "/目录/🚀/文件.ts",
	}
	for _, file := range caseInputs {
		for _, directory := range caseInputs {
			fileName, directoryName := file, directory
			for _, csName := range []string{"sensitive", "insensitive"} {
				csNameCopy := csName
				cs := caseSensitivity(csNameCopy)
				s.Emit("StartsWithDirectory", []any{fileName, directoryName, csNameCopy}, func() any {
					return tspath.StartsWithDirectory(fileName, directoryName, cs)
				})
			}
		}
	}
}

func emitExtensionCases(s *sectionWriter) {
	extPaths := []string{
		"", "file", "file.ts", "file.TS", "file.d.ts", "file.d.cts", "file.d.mts", "file.d.foo.ts",
		"file.d..ts", "file.tsx", "file.js", "file.jsx", "file.json", "file.mts", "file.mjs", "file.cts",
		"file.cjs", "file.d.json.ts", "file.vue", "/src/Component.vue", "/src/Component.d.ts",
		"/src/Component.y.z", "/src/Component.y.Z", "/src/dir.ts/file", "/src/file.ts/", "/目录/🚀.d.ts",
		"file.d.é.ts", "file.ts?query",
	}
	for _, p := range extPaths {
		value := p
		s.Emit("RemoveFileExtension", []any{value}, func() any { return tspath.RemoveFileExtension(value) })
		s.Emit("RemoveAnyFileExtension", []any{value}, func() any { return tspath.RemoveAnyFileExtension(value) })
		s.Emit("TryGetExtensionFromPath", []any{value}, func() any { return tspath.TryGetExtensionFromPath(value) })
		s.Emit("ExtensionIsTs", []any{value}, func() any { return tspath.ExtensionIsTs(value) })
		s.Emit("TryExtractTSExtension", []any{value}, func() any { return tspath.TryExtractTSExtension(value) })
		s.Emit("HasTSFileExtension", []any{value}, func() any { return tspath.HasTSFileExtension(value) })
		s.Emit("HasImplementationTSFileExtension", []any{value}, func() any {
			return tspath.HasImplementationTSFileExtension(value)
		})
		s.Emit("HasJSFileExtension", []any{value}, func() any { return tspath.HasJSFileExtension(value) })
		s.Emit("HasJSONFileExtension", []any{value}, func() any { return tspath.HasJSONFileExtension(value) })
		s.Emit("IsDeclarationFileName", []any{value}, func() any { return tspath.IsDeclarationFileName(value) })
		s.Emit("GetDeclarationFileExtension", []any{value}, func() any { return tspath.GetDeclarationFileExtension(value) })
		s.Emit("GetDeclarationEmitExtensionForPath", []any{value}, func() any {
			return tspath.GetDeclarationEmitExtensionForPath(value)
		})
		s.Emit("ChangeExtension", []any{value, ".js"}, func() any { return tspath.ChangeExtension(value, ".js") })
		s.Emit("ChangeFullExtension", []any{value, ".js"}, func() any { return tspath.ChangeFullExtension(value, ".js") })
		s.Emit("GetPossibleOriginalInputExtensionForExtension", []any{value}, func() any {
			return nonNilStrings(tspath.GetPossibleOriginalInputExtensionForExtension(value))
		})
		for _, extensions := range [][]string{{}, {".ts", ".js", "y.z", ".y.Z"}} {
			exts := append([]string{}, extensions...)
			for _, csName := range []string{"sensitive", "insensitive"} {
				csNameCopy := csName
				cs := caseSensitivity(csNameCopy)
				s.Emit("GetAnyExtensionFromPath", []any{value, exts, csNameCopy}, func() any {
					return tspath.GetAnyExtensionFromPath(value, exts, cs)
				})
			}
		}
		for _, csName := range []string{"sensitive", "insensitive"} {
			csNameCopy := csName
			cs := caseSensitivity(csNameCopy)
			s.Emit("GetLongestExtensionFromPath", []any{value, []string{".z", ".y.z", ".other", ".Y.Z"}, csNameCopy}, func() any {
				return tspath.GetLongestExtensionFromPath(value, []string{".z", ".y.z", ".other", ".Y.Z"}, cs)
			})
		}
		if len(value) > 2 {
			rooted := value
			if rooted[0] != '/' {
				rooted = "/src/" + rooted
			}
			s.Emit("RF.Extension", []any{rooted}, func() any { return tspath.RootedFilePath(rooted).Extension() })
			s.Emit("RF.BaseName", []any{rooted}, func() any { return tspath.RootedFilePath(rooted).BaseName() })
			s.Emit("RF.HasExtension", []any{rooted}, func() any { return tspath.RootedFilePath(rooted).HasExtension() })
			s.Emit("RF.HasTSFileExtension", []any{rooted}, func() any {
				return tspath.RootedFilePath(rooted).HasTSFileExtension()
			})
			s.Emit("RF.HasImplementationTSFileExtension", []any{rooted}, func() any {
				return tspath.RootedFilePath(rooted).HasImplementationTSFileExtension()
			})
			s.Emit("RF.HasJSFileExtension", []any{rooted}, func() any {
				return tspath.RootedFilePath(rooted).HasJSFileExtension()
			})
			s.Emit("RF.HasJSONFileExtension", []any{rooted}, func() any {
				return tspath.RootedFilePath(rooted).HasJSONFileExtension()
			})
			s.Emit("RF.IsDeclarationFile", []any{rooted}, func() any {
				return tspath.RootedFilePath(rooted).IsDeclarationFile()
			})
			s.Emit("RF.DeclarationFileExtension", []any{rooted}, func() any {
				return tspath.RootedFilePath(rooted).DeclarationFileExtension()
			})
			s.Emit("RF.DeclarationEmitExtension", []any{rooted}, func() any {
				return tspath.RootedFilePath(rooted).DeclarationEmitExtension()
			})
			s.Emit("RF.PossibleOriginalInputExtensions", []any{rooted}, func() any {
				return nonNilStrings(tspath.RootedFilePath(rooted).PossibleOriginalInputExtensions())
			})
			s.Emit("RF.TryExtractTSExtension", []any{rooted}, func() any {
				return tspath.RootedFilePath(rooted).TryExtractTSExtension()
			})
			s.Emit("RF.ExtensionIs", []any{rooted, ".ts"}, func() any {
				return tspath.RootedFilePath(rooted).ExtensionIs(".ts")
			})
			s.Emit("RF.ExtensionIsOneOf", []any{rooted, []string{".ts", ".tsx", ".d.ts"}}, func() any {
				return tspath.RootedFilePath(rooted).ExtensionIsOneOf([]string{".ts", ".tsx", ".d.ts"})
			})
			s.Emit("RF.AnyExtension", []any{rooted, []string{".ts", ".js", ".d.ts"}, "insensitive"}, func() any {
				return tspath.RootedFilePath(rooted).AnyExtension([]string{".ts", ".js", ".d.ts"}, tspath.CaseInsensitive)
			})
			s.Emit("RF.LongestExtension", []any{rooted, []string{".z", ".y.z", ".other"}, "insensitive"}, func() any {
				return tspath.RootedFilePath(rooted).LongestExtension([]string{".z", ".y.z", ".other"}, tspath.CaseInsensitive)
			})
			s.Emit("RF.RemoveFileExtension", []any{rooted}, func() any {
				return tspath.RootedFilePath(rooted).RemoveFileExtension().AsString()
			})
			s.Emit("RF.AsStem", []any{rooted}, func() any { return tspath.RootedFilePath(rooted).AsStem().AsString() })
			s.Emit("RF.ChangeExtension", []any{rooted, ".js"}, func() any {
				return tspath.RootedFilePath(rooted).ChangeExtension(".js").AsString()
			})
			s.Emit("RF.ChangeFullExtension", []any{rooted, ".js"}, func() any {
				return tspath.RootedFilePath(rooted).ChangeFullExtension(".js").AsString()
			})
		}
	}
	s.Emit("RemoveExtension", []any{"/src/file.ts", ".ts"}, func() any {
		return tspath.RemoveExtension("/src/file.ts", ".ts")
	})
	s.Emit("RemoveExtension", []any{"abc", ".ts"}, func() any { return tspath.RemoveExtension("abc", ".ts") })
	s.Emit("FileExtensionIs", []any{".ts", ".ts"}, func() any { return tspath.FileExtensionIs(".ts", ".ts") })
	s.Emit("FileExtensionIs", []any{"a.ts", ".ts"}, func() any { return tspath.FileExtensionIs("a.ts", ".ts") })
	s.Emit("FileExtensionIsOneOf", []any{"a.ts", []string{".js", ".ts"}}, func() any {
		return tspath.FileExtensionIsOneOf("a.ts", []string{".js", ".ts"})
	})
	s.Emit("ExtensionIsOneOf", []any{".ts", []string{".js", ".ts"}}, func() any {
		return tspath.ExtensionIsOneOf(".ts", []string{".js", ".ts"})
	})
	s.Emit("ExtensionIsTs", []any{".d.foo.ts"}, func() any { return tspath.ExtensionIsTs(".d.foo.ts") })
	s.Emit("ExtensionIsTs", []any{".d..ts"}, func() any { return tspath.ExtensionIsTs(".d..ts") })
	s.Emit("ChangeAnyExtension", []any{"/path/to/file.ext", ".js", []string{".ext", ".ts"}, "sensitive"}, func() any {
		return tspath.ChangeAnyExtension("/path/to/file.ext", ".js", []string{".ext", ".ts"}, tspath.CaseSensitive)
	})
	s.Emit("ChangeAnyExtension", []any{"/path/to/file.ext", "js", []string{".ext"}, "insensitive"}, func() any {
		return tspath.ChangeAnyExtension("/path/to/file.ext", "js", []string{".ext"}, tspath.CaseInsensitive)
	})
	s.Emit("ChangeAnyExtension", []any{"/path/to/file.ts/", ".js", []string{".ts"}, "sensitive"}, func() any {
		return tspath.ChangeAnyExtension("/path/to/file.ts/", ".js", []string{".ts"}, tspath.CaseSensitive)
	})
	s.Emit("ChangeAnyExtension", []any{"/path/to/file.ext", "", []string{".ext"}, "sensitive"}, func() any {
		return tspath.ChangeAnyExtension("/path/to/file.ext", "", []string{".ext"}, tspath.CaseSensitive)
	})
}

func emitTypedPathCases(s *sectionWriter) {
	typedInputs := []string{
		"", "/", "/a", "/a/", "/a/..", "/a/../b", "/a//b", "/project/.ts", "/project/..ts", "/project/...ts",
		"c:", "c:/", "c:/a", "//server", "//server/", "//server/share", "file:///project/src/a.ts",
		"file:///project/src/", "file:///project/src/../lib/", "file://server", "file://server/",
		"http://server?query#fragment", "http://server?x/../y", "file:///c:?query/path",
		"^/untitled/ts-nul-authority/Untitled-1", "^/", "^/~ts-uri~/custom/ts-nul-authority",
		"^/~ts-uri~/custom/authority?query", "^/~ts-uri~/custom/authority/Foo.ts", "//server//share/a.ts",
		"file://server//a.ts", "/目录/🚀/file.ts",
	}
	for _, p := range typedInputs {
		value := p
		s.Emit("ToRootedPath", []any{value, "/ignored"}, func() any {
			return tspath.ToRootedPath(value, "/ignored").AsString()
		})
		s.Emit("ToRootedFilePath", []any{value, "/ignored"}, func() any {
			return tspath.ToRootedFilePath(value, "/ignored").AsString()
		})
		s.Emit("ToRootedDirectoryPath", []any{value, "/ignored"}, func() any {
			return tspath.ToRootedDirectoryPath(value, "/ignored").AsString()
		})
		s.Emit("RootedPathFromAbsolute", []any{value}, func() any { return tspath.RootedPathFromAbsolute(value).AsString() })
		s.Emit("RootedFilePathFromAbsolute", []any{value}, func() any {
			return tspath.RootedFilePathFromAbsolute(value).AsString()
		})
		s.Emit("RootedDirectoryPathFromAbsolute", []any{value}, func() any {
			return tspath.RootedDirectoryPathFromAbsolute(value).AsString()
		})
		s.Emit("TryRootedPathFromAbsolute", []any{value}, func() any {
			result, ok := tspath.TryRootedPathFromAbsolute(value)
			return pairString(result.AsString(), ok)
		})
		s.Emit("TryRootedFilePathFromAbsolute", []any{value}, func() any {
			result, ok := tspath.TryRootedFilePathFromAbsolute(value)
			return pairString(result.AsString(), ok)
		})
		s.Emit("RootedPathFromNormalized", []any{value}, func() any {
			return tspath.RootedPathFromNormalized(value).AsString()
		})
		s.Emit("RootedFilePathFromNormalized", []any{value}, func() any {
			return tspath.RootedFilePathFromNormalized(value).AsString()
		})
		s.Emit("RootedDirectoryPathFromNormalized", []any{value}, func() any {
			return tspath.RootedDirectoryPathFromNormalized(value).AsString()
		})
		s.Emit("TryRootedPathFromNormalized", []any{value}, func() any {
			result, ok := tspath.TryRootedPathFromNormalized(value)
			return pairString(result.AsString(), ok)
		})
		s.Emit("TryRootedFilePathFromNormalized", []any{value}, func() any {
			result, ok := tspath.TryRootedFilePathFromNormalized(value)
			return pairString(result.AsString(), ok)
		})
		s.Emit("PathKeyFromCanonical", []any{value}, func() any { return tspath.PathKeyFromCanonical(value).AsString() })
		s.Emit("TryPathKeyFromCanonical", []any{value}, func() any {
			result, ok := tspath.TryPathKeyFromCanonical(value)
			return pairString(result.AsString(), ok)
		})
		s.Emit("RP.Directory", []any{value}, func() any { return tspath.RootedPath(value).Directory().AsString() })
		s.Emit("RP.BaseName", []any{value}, func() any { return tspath.RootedPath(value).BaseName() })
		s.Emit("RP.IsDynamic", []any{value}, func() any { return tspath.RootedPath(value).IsDynamic() })
		s.Emit("RP.RelativeTo", []any{value, "/"}, func() any {
			result, ok := tspath.RootedPath(value).RelativeTo("/")
			return pairString(result.AsString(), ok)
		})
		s.Emit("RF.Directory", []any{value}, func() any { return tspath.RootedFilePath(value).Directory().AsString() })
		s.Emit("RF.WithoutRoot", []any{value}, func() any { return tspath.RootedFilePath(value).WithoutRoot() })
		s.Emit("RF.RootAndRelativePath", []any{value}, func() any {
			root, relative := tspath.RootedFilePath(value).RootAndRelativePath()
			return []any{root.AsString(), relative}
		})
		s.Emit("RF.DirectorySeparatorCount", []any{value}, func() any {
			return tspath.RootedFilePath(value).DirectorySeparatorCount()
		})
		s.Emit("RF.Components", []any{value}, func() any {
			return nonNilStrings(tspath.RootedFilePath(value).Components())
		})
		s.Emit("RF.RootLength", []any{value}, func() any { return tspath.RootedFilePath(value).RootLength() })
		s.Emit("RF.IsDynamic", []any{value}, func() any { return tspath.RootedFilePath(value).IsDynamic() })
		s.Emit("RF.BaseName", []any{value}, func() any { return tspath.RootedFilePath(value).BaseName() })
		s.Emit("RD.BaseName", []any{value}, func() any { return tspath.RootedDirectoryPath(value).BaseName() })
		s.Emit("RD.Components", []any{value}, func() any {
			return nonNilStrings(tspath.RootedDirectoryPath(value).Components())
		})
	}

	validRoots := []string{
		"/", "/a", "/a/b/c", "/project/src/file.ts", "/project/.ts", "/project/..ts", "c:/", "c:/a/b",
		"//server/share", "//server/share/a.ts", "file:///c:/a/b", "file:///project/src/a.ts",
		"http://server/base", "http://server/file.ts", "^/untitled/ts-nul-authority/a/b",
		"^/~ts-uri~/custom/authority/Foo.ts", "/目录/🚀/file.ts",
	}
	for _, p := range validRoots {
		value := p
		s.Emit("RF.AppendSuffix", []any{value, ".js"}, func() any {
			return tspath.RootedFilePath(value).AppendSuffix(".js").AsString()
		})
		s.Emit("RF.AppendSuffix", []any{value, "?query"}, func() any {
			return tspath.RootedFilePath(value).AppendSuffix("?query").AsString()
		})
		s.Emit("RF.RemoveFileExtension", []any{value}, func() any {
			return tspath.RootedFilePath(value).RemoveFileExtension().AsString()
		})
		s.Emit("RF.ChangeExtension", []any{value, ".js"}, func() any {
			return tspath.RootedFilePath(value).ChangeExtension(".js").AsString()
		})
		s.Emit("RF.ChangeFullExtension", []any{value, ".js"}, func() any {
			return tspath.RootedFilePath(value).ChangeFullExtension(".js").AsString()
		})
		s.Emit("RF.SplitAtComponent", []any{value, "a"}, func() any {
			before, through, ok := tspath.RootedFilePath(value).SplitAtComponent("a")
			return []any{before.AsString(), through.AsString(), ok}
		})
		s.Emit("RF.SplitAtComponent", []any{value, "node_modules"}, func() any {
			before, through, ok := tspath.RootedFilePath(value).SplitAtComponent("node_modules")
			return []any{before.AsString(), through.AsString(), ok}
		})
		s.Emit("RF.SplitAtLastComponent", []any{value, "a"}, func() any {
			before, through, ok := tspath.RootedFilePath(value).SplitAtLastComponent("a")
			return []any{before.AsString(), through.AsString(), ok}
		})
		s.Emit("RF.SplitAtLastComponent", []any{value, "node_modules"}, func() any {
			before, through, ok := tspath.RootedFilePath(value).SplitAtLastComponent("node_modules")
			return []any{before.AsString(), through.AsString(), ok}
		})
		s.Emit("RF.ContainsLowercaseDirectorySequence", []any{value, "/node_modules/"}, func() any {
			return tspath.RootedFilePath(value).ContainsLowercaseDirectorySequence("/node_modules/")
		})
		s.Emit("PK.Parent", []any{value}, func() any { return tspath.PathKey(value).Parent().AsString() })
		s.Emit("PK.RemoveTrailingDirectorySeparator", []any{value}, func() any {
			return tspath.PathKey(value).RemoveTrailingDirectorySeparator().AsString()
		})
		s.Emit("PK.Extension", []any{value}, func() any { return tspath.PathKey(value).Extension() })
		s.Emit("PK.ExtensionIsOneOf", []any{value, []string{".ts", ".js", ".d.ts"}}, func() any {
			return tspath.PathKey(value).ExtensionIsOneOf([]string{".ts", ".js", ".d.ts"})
		})
		s.Emit("PK.HasJSFileExtension", []any{value}, func() any { return tspath.PathKey(value).HasJSFileExtension() })
		s.Emit("PK.BaseName", []any{value}, func() any { return tspath.PathKey(value).BaseName() })
		s.Emit("PK.IsDynamic", []any{value}, func() any { return tspath.PathKey(value).IsDynamic() })
		s.Emit("PK.CaseInsensitiveKey", []any{value}, func() any { return tspath.PathKey(value).CaseInsensitiveKey().AsString() })
		s.Emit("PK.SplitAtCanonicalComponent", []any{value, "a"}, func() any {
			before, through, ok := tspath.PathKey(value).SplitAtCanonicalComponent("a")
			return []any{before.AsString(), through.AsString(), ok}
		})
		s.Emit("PK.SplitAtCanonicalComponent", []any{value, "node_modules"}, func() any {
			before, through, ok := tspath.PathKey(value).SplitAtCanonicalComponent("node_modules")
			return []any{before.AsString(), through.AsString(), ok}
		})
		s.Emit("PK.ContainsLowercaseDirectorySequence", []any{value, "/node_modules/"}, func() any {
			return tspath.PathKey(value).ContainsLowercaseDirectorySequence("/node_modules/")
		})
		s.Emit("PK.ForEachAncestorDirectory", []any{value}, func() any {
			values := []string{}
			tspath.PathKey(value).ForEachAncestorDirectory(func(path tspath.PathKey) (struct{}, bool) {
				values = append(values, path.AsString())
				return struct{}{}, false
			})
			return values
		})
	}
	for _, p := range []string{"/a/b/c", "/project/src", "file:///project/src", "^/~ts-uri~/custom/ts-nul-authority", "/目录/🚀"} {
		value := p
		s.Emit("PK.AppendCanonicalComponent", []any{value, "file.ts"}, func() any {
			return tspath.PathKey(value).AppendCanonicalComponent("file.ts").AsString()
		})
		s.Emit("PK.AppendCanonicalSuffix", []any{value, ".js"}, func() any {
			return tspath.PathKey(value).AppendCanonicalSuffix(".js").AsString()
		})
		s.Emit("PK.AppendCanonicalSuffix", []any{value, "?query"}, func() any {
			return tspath.PathKey(value).AppendCanonicalSuffix("?query").AsString()
		})
		s.Emit("PK.AppendCanonicalComponent", []any{value, "?"}, func() any {
			return tspath.PathKey(value).AppendCanonicalComponent("?").AsString()
		})
	}
	s.Emit("PK.ReplaceCanonicalExtension", []any{"/a/file.ts", ".ts", ".js"}, func() any {
		return tspath.PathKey("/a/file.ts").ReplaceCanonicalExtension(".ts", ".js").AsString()
	})
	s.Emit("PK.ReplaceCanonicalExtension", []any{"/a/file.ts", ".js", ".ts"}, func() any {
		return tspath.PathKey("/a/file.ts").ReplaceCanonicalExtension(".js", ".ts").AsString()
	})
	s.Emit("PK.ContainsPath", []any{"/project/src", "/project/src/a.ts"}, func() any {
		return tspath.PathKey("/project/src").ContainsPath("/project/src/a.ts")
	})
	s.Emit("PK.ContainsPath", []any{"/project/src", "/project/source/a.ts"}, func() any {
		return tspath.PathKey("/project/src").ContainsPath("/project/source/a.ts")
	})
	s.Emit("PK.ContainsPath", []any{"/project/src/", "/project/src/a.ts"}, func() any {
		return tspath.PathKey("/project/src/").ContainsPath("/project/src/a.ts")
	})
	s.Emit("PK.ContainsPath", []any{"^/~ts-uri~/custom/Authority/src", "^/~ts-uri~/custom/authority/src/file.ts"}, func() any {
		return tspath.PathKey("^/~ts-uri~/custom/Authority/src").ContainsPath("^/~ts-uri~/custom/authority/src/file.ts")
	})
	s.Emit("RP.Compare", []any{"/a", "/b"}, func() any { return tspath.RootedPath("/a").Compare("/b") })
	s.Emit("RP.Compare", []any{"😀", "\uE000"}, func() any { return tspath.RootedPath("😀").Compare("\uE000") })
	s.Emit("RP.Compare", []any{"\uE000", "😀"}, func() any { return tspath.RootedPath("\uE000").Compare("😀") })
	s.Emit("RP.Compare", []any{"K", "k"}, func() any { return tspath.RootedPath("K").Compare("k") })
	s.Emit("RP.RelativeTo", []any{"c:/project/a.ts", "C:/project"}, func() any {
		result, ok := tspath.RootedPath("c:/project/a.ts").RelativeTo("C:/project")
		return pairString(result.AsString(), ok)
	})
	s.Emit("RP.RelativeTo", []any{"^/~ts-uri~/custom/ts-nul-authority/Foo.ts", "^/~ts-uri~/custom/ts-nul-authority"}, func() any {
		result, ok := tspath.RootedPath("^/~ts-uri~/custom/ts-nul-authority/Foo.ts").RelativeTo("^/~ts-uri~/custom/ts-nul-authority")
		return pairString(result.AsString(), ok)
	})

	utf8Path := "/目录/🚀/file.ts"
	for _, index := range []int{12, 7, 2, 13, 21} {
		position := index
		s.Emit("RF.DirectoryBefore", []any{utf8Path, position}, func() any {
			return tspath.RootedFilePath(utf8Path).DirectoryBefore(position).AsString()
		})
	}
	for _, index := range []int{12, 7, 0} {
		position := index
		s.Emit("RF.SuffixAfterSeparator", []any{utf8Path, position}, func() any {
			return tspath.RootedFilePath(utf8Path).SuffixAfterSeparator(position)
		})
	}
	s.Emit("RF.DirectoryBefore", []any{utf8Path, 21}, func() any {
		return tspath.RootedFilePath(utf8Path).DirectoryBefore(21).AsString()
	})

	splitFiles := []string{
		"/store/node_modules/pkg/node_modules/dep/index.d.ts", "/node_modules/pkg/index.d.ts",
		"c:/node_modules/pkg/index.d.ts", "file:///node_modules/pkg/index.d.ts", "//node_modules/pkg/index.d.ts",
		"http://node_modules/pkg/index.d.ts", "file:///c:/pkg/index.d.ts", "^/~ts-uri~/https/node_modules/file.ts",
		"/project/not_node_modules/pkg/index.ts", "/目录/🚀/node_modules/文件.ts",
	}
	for _, file := range splitFiles {
		fileName := file
		s.Emit("RF.SplitAtComponent", []any{fileName, "node_modules"}, func() any {
			before, through, ok := tspath.RootedFilePath(fileName).SplitAtComponent("node_modules")
			return []any{before.AsString(), through.AsString(), ok}
		})
		s.Emit("RF.SplitAtLastComponent", []any{fileName, "node_modules"}, func() any {
			before, through, ok := tspath.RootedFilePath(fileName).SplitAtLastComponent("node_modules")
			return []any{before.AsString(), through.AsString(), ok}
		})
		s.Emit("PK.SplitAtCanonicalComponent", []any{fileName, "node_modules"}, func() any {
			before, through, ok := tspath.PathKey(fileName).SplitAtCanonicalComponent("node_modules")
			return []any{before.AsString(), through.AsString(), ok}
		})
		for _, csName := range []string{"sensitive", "insensitive"} {
			csNameCopy := csName
			cs := caseSensitivity(csNameCopy)
			s.Emit("CS.SplitFilePathAtComponent", []any{fileName, "node_modules", csNameCopy}, func() any {
				before, through, ok := cs.SplitFilePathAtComponent(tspath.RootedFilePath(fileName), "node_modules")
				return []any{before.AsString(), through.AsString(), ok}
			})
		}
	}

	dirs := []string{
		"/", "/project", "/project/src", "/project/src/", "c:/project/src", "http://server/base",
		"http://server/base/", "^/~ts-uri~/custom/ts-nul-authority", "^/~ts-uri~/custom/ts-nul-authority/",
		"/目录/🚀", "",
	}
	relFiles := []string{
		"", "file.ts", "nested/file.ts", "./file.ts", "../file.ts", "nested\\file.ts", "nested/file.ts/",
		"a/../b", "types", "types/", "../other/", "file.ts?query", "file.ts#fragment", "/absolute/file.ts",
		"c:/absolute/file.ts", "file:///absolute/file.ts", "https://example.com/a?b/",
		"http://localhost/#/routes/", "./foo https://example.com/?x/",
	}
	for _, directory := range dirs {
		dir := directory
		for _, relative := range relFiles {
			rel := relative
			s.Emit("RD.ResolveFile", []any{dir, rel}, func() any {
				return tspath.RootedDirectoryPath(dir).ResolveFile(rel).AsString()
			})
			s.Emit("RD.ResolveDirectory", []any{dir, rel}, func() any {
				return tspath.RootedDirectoryPath(dir).ResolveDirectory(rel).AsString()
			})
			s.Emit("RD.TryResolveDirectory", []any{dir, rel}, func() any {
				result, ok := tspath.RootedDirectoryPath(dir).TryResolveDirectory(rel)
				return pairString(result.AsString(), ok)
			})
			s.Emit("RD.ResolveRelativeFile", []any{dir, rel}, func() any {
				return tspath.RootedDirectoryPath(dir).ResolveRelativeFile(tspath.RelativePath(rel)).AsString()
			})
			s.Emit("RD.ResolveRelativeDirectory", []any{dir, rel}, func() any {
				return tspath.RootedDirectoryPath(dir).ResolveRelativeDirectory(tspath.RelativePath(rel)).AsString()
			})
			if rel != "" && dir != "" {
				s.Emit("RD.ResolveFileFromNormalizedRelative", []any{dir, rel}, func() any {
					return tspath.RootedDirectoryPath(dir).ResolveFileFromNormalizedRelative(rel).AsString()
				})
			}
		}
	}
	for _, directory := range dirs[:len(dirs)-1] {
		dir := directory
		s.Emit("RD.ForEachAncestorDirectory", []any{dir}, func() any {
			values := []string{}
			tspath.RootedDirectoryPath(dir).ForEachAncestorDirectory(func(path tspath.RootedDirectoryPath) (struct{}, bool) {
				values = append(values, path.AsString())
				return struct{}{}, false
			})
			return values
		})
		s.Emit("ForEachAncestorDirectory", []any{dir}, func() any {
			values := []string{}
			tspath.ForEachAncestorDirectory(dir, func(path string) (struct{}, bool) {
				values = append(values, path)
				return struct{}{}, false
			})
			return values
		})
	}
	s.Emit("ForEachAncestorDirectory", []any{""}, func() any {
		values := []string{}
		tspath.ForEachAncestorDirectory("", func(path string) (struct{}, bool) {
			values = append(values, path)
			return struct{}{}, false
		})
		return values
	})
}

func emitCaseSensitivityCases(s *sectionWriter) {
	relPaths := []string{
		"", ".", "..", "./", "../", ".\\src\\..\\lib\\file.ts", "lib/file.ts", "../lib/file.ts",
		"..file.ts", "lib/", "/lib/file.ts", "a/../../lib/../file.ts", "目录/🚀/文件.ts",
	}
	for _, p := range relPaths {
		value := p
		s.Emit("ToRelativePath", []any{value}, func() any { return tspath.ToRelativePath(value).AsString() })
		s.Emit("RelativePathFromNormalized", []any{value}, func() any {
			return tspath.RelativePathFromNormalized(value).AsString()
		})
		s.Emit("Rel.AsModuleSpecifier", []any{value}, func() any {
			return tspath.RelativePath(value).AsModuleSpecifier().AsString()
		})
		s.Emit("Rel.BaseName", []any{value}, func() any { return tspath.RelativePath(value).BaseName() })
		s.Emit("Rel.IsParentRelative", []any{value}, func() any { return tspath.RelativePath(value).IsParentRelative() })
		s.Emit("Rel.HasTrailingDirectorySeparator", []any{value}, func() any {
			return tspath.RelativePath(value).HasTrailingDirectorySeparator()
		})
		s.Emit("Rel.WithoutTrailingDirectorySeparator", []any{value}, func() any {
			return tspath.RelativePath(value).WithoutTrailingDirectorySeparator().AsString()
		})
		s.Emit("Rel.WithTrailingDirectorySeparator", []any{value}, func() any {
			return tspath.RelativePath(value).WithTrailingDirectorySeparator().AsString()
		})
		s.Emit("Rel.ChangeExtension", []any{value, ".js"}, func() any {
			return tspath.RelativePath(value).ChangeExtension(".js").AsString()
		})
		s.Emit("CS.CanonicalRelativePath", []any{value, "insensitive"}, func() any {
			return tspath.CaseInsensitive.CanonicalRelativePath(tspath.RelativePath(value)).AsString()
		})
	}
	for _, pair := range [][2]string{
		{"../lib/file.ts", "../lib/file.js"}, {"src", "lib/a.ts"}, {"", "a/b"}, {"a/b", ""},
		{"目录/🚀", "目录/文件.ts"},
	} {
		left, right := pair[0], pair[1]
		for _, csName := range []string{"sensitive", "insensitive"} {
			csNameCopy := csName
			cs := caseSensitivity(csNameCopy)
			s.Emit("CS.RelativePathFromRelativeDirectory", []any{left, right, csNameCopy}, func() any {
				return cs.RelativePathFromRelativeDirectory(tspath.RelativePath(left), tspath.RelativePath(right)).AsString()
			})
		}
	}

	csPaths := []string{
		"/project/src/file.ts", "/project/src", "/PROJECT/SRC", "/project/lib/file.ts", "/repo/K/a.ts",
		"/repo/k/b.ts", "/repo/İ/a.ts", "/repo/i/b.ts", "/repo/ı/a.ts", "/repo/I/b.ts", "/repo/ſ/a.ts",
		"/repo/s/b.ts", "/repo/ς/a.ts", "/repo/Σ/a.ts", "/repo/σ/a.ts", "/repo/µ/a.ts", "/repo/Μ/a.ts",
		"/repo/μ/a.ts", "/repo/Ꙋ/a.ts", "/repo/ꙋ/a.ts", "/repo/ᲈ/a.ts", "/repo/\u1C89/a.ts", "/repo/\u1C8A/a.ts",
		"/repo/\uA7CB/a.ts", "/repo/\u0264/a.ts", "/repo/\uA7CC/a.ts", "/repo/\uA7CD/a.ts",
		"/repo/\uA7CE/a.ts", "/repo/\uA7CF/a.ts", "^/~ts-uri~/custom/authority/Foo.ts",
		"^/~ts-uri~/custom/authority/foo.ts", "/目录/🚀/文件.ts",
	}
	for _, left := range csPaths {
		for _, right := range csPaths {
			leftValue, rightValue := left, right
			for _, csName := range []string{"sensitive", "insensitive"} {
				csNameCopy := csName
				cs := caseSensitivity(csNameCopy)
				s.Emit("CS.CompareFilePaths", []any{leftValue, rightValue, csNameCopy}, func() any {
					return cs.CompareFilePaths(tspath.RootedFilePath(leftValue), tspath.RootedFilePath(rightValue))
				})
				s.Emit("CS.ComparePathsRooted", []any{leftValue, rightValue, csNameCopy}, func() any {
					return cs.ComparePaths(tspath.RootedPath(leftValue), tspath.RootedPath(rightValue))
				})
				s.Emit("CS.SplitFilePathAtComponent", []any{leftValue, "src", csNameCopy}, func() any {
					before, through, ok := cs.SplitFilePathAtComponent(tspath.RootedFilePath(leftValue), "src")
					return []any{before.AsString(), through.AsString(), ok}
				})
			}
		}
		s.Emit("RF.RelativeTo", []any{left, "/project/src"}, func() any {
			result, ok := tspath.RootedFilePath(left).RelativeTo("/project/src")
			return pairString(result.AsString(), ok)
		})
		s.Emit("RF.RelativeTo", []any{left, "^/~ts-uri~/custom/authority"}, func() any {
			result, ok := tspath.RootedFilePath(left).RelativeTo("^/~ts-uri~/custom/authority")
			return pairString(result.AsString(), ok)
		})
	}
	for _, directory := range []string{
		"/project/src", "/PROJECT/SRC", "/repo/K", "/repo/k", "/repo/İ", "/repo/i", "/repo/ı", "/repo/I",
		"^/~ts-uri~/custom/authority", "C:/project", "FILE:///C:/project",
	} {
		for _, path := range csPaths {
			dir, value := directory, path
			for _, csName := range []string{"sensitive", "insensitive"} {
				csNameCopy := csName
				cs := caseSensitivity(csNameCopy)
				s.Emit("CS.ContainsFilePath", []any{dir, value, csNameCopy}, func() any {
					return cs.ContainsFilePath(tspath.RootedDirectoryPath(dir), tspath.RootedFilePath(value))
				})
				s.Emit("CS.ContainsPathRooted", []any{dir, value, csNameCopy}, func() any {
					return cs.ContainsPath(tspath.RootedDirectoryPath(dir), tspath.RootedPath(value))
				})
				s.Emit("CS.StartsWithDirectoryRooted", []any{value, dir, csNameCopy}, func() any {
					return cs.StartsWithDirectory(tspath.RootedFilePath(value), tspath.RootedDirectoryPath(dir))
				})
				s.Emit("CS.RelativeFilePathFromDirectory", []any{dir, value, csNameCopy}, func() any {
					result, ok := cs.RelativeFilePathFromDirectory(tspath.RootedDirectoryPath(dir), tspath.RootedFilePath(value))
					return pairString(result.AsString(), ok)
				})
				s.Emit("CS.RelativePathWithinDirectory", []any{dir, value, csNameCopy}, func() any {
					result, ok := cs.RelativePathWithinDirectory(tspath.RootedDirectoryPath(dir), tspath.RootedPath(value))
					return pairString(result.AsString(), ok)
				})
			}
		}
	}
	commonSets := [][]string{
		{"/Project/src/a.ts", "/project/src/nested/b.ts", "/project/test/c.ts"},
		{"/repo/İproject/a.ts", "/repo/iproject/b.ts"},
		{"c:/a/b.ts", "d:/a/c.ts"},
		{"/a/b.ts"},
		{},
		{"^/~ts-uri~/custom/ts-nul-authority/A/a.ts", "^/~ts-uri~/custom/ts-nul-authority/a/b.ts"},
		{"/目录/🚀/a.ts", "/目录/🚀/b.ts"},
	}
	for _, set := range commonSets {
		files := append([]string{}, set...)
		for _, csName := range []string{"sensitive", "insensitive"} {
			csNameCopy := csName
			cs := caseSensitivity(csNameCopy)
			s.Emit("CS.CommonDirectoryOfFiles", []any{files, csNameCopy}, func() any {
				typed := make([]tspath.RootedFilePath, len(files))
				for i, file := range files {
					typed[i] = tspath.RootedFilePath(file)
				}
				return cs.CommonDirectoryOfFiles(typed).AsString()
			})
		}
	}
	for _, text := range []string{
		"", "/Project/SRC/a.ts", "/user/UserName/projects/projectß/file.ts",
		"/user/UserName/projects/İproject/file.ts", "/user/UserName/projects/ı/file.ts",
		"/repo/K/a.ts", "/repo/ſ/a.ts", "/repo/ς/a.ts", "/repo/Σ/a.ts", "/repo/σ/a.ts",
		"/repo/Μ/μ/µ/Ꙋ/ꙋ/ᲈ/\u1C89/\u1C8A/\uA7CB/\u0264/\uA7CC/\uA7CD/\uA7CE/\uA7CF", "ÄÖÜ/次😀",
	} {
		value := text
		s.Emit("ToFileNameLowerCase", []any{value}, func() any { return tspath.ToFileNameLowerCase(value) })
		s.Emit("CS.Canonicalize", []any{"insensitive", value}, func() any {
			return tspath.CaseInsensitive.Canonicalize(value)
		})
		s.Emit("CS.Canonicalize", []any{"sensitive", value}, func() any {
			return tspath.CaseSensitive.Canonicalize(value)
		})
		s.Emit("PK.CaseInsensitiveKey", []any{value}, func() any { return tspath.PathKey(value).CaseInsensitiveKey().AsString() })
	}
	for _, pair := range [][2]string{
		{"/kkk/a.ts", "/KKK"}, {"/project/SRC/file.ts", "/project/src"}, {"/other", "/project"},
		{"/project/src", "/project/src"}, {"/目录/🚀/文件.ts", "/目录/🚀"}, {"/repo/i/a.ts", "/repo/İ"},
		{"/repo/I/a.ts", "/repo/ı"},
	} {
		text, prefix := pair[0], pair[1]
		for _, csName := range []string{"sensitive", "insensitive"} {
			csNameCopy := csName
			cs := caseSensitivity(csNameCopy)
			s.Emit("CS.TrimPrefix", []any{text, prefix, csNameCopy}, func() any {
				remainder, ok := cs.TrimPrefix(text, prefix)
				return pairString(remainder, ok)
			})
		}
	}

	casingPairs := [][2]string{
		{"", ""}, {"/repo/İ/a", "/repo/i/a"}, {"/repo/ı/a", "/repo/I/a"}, {"K", "K"},
		{"S", "ſ"}, {"Σ", "ς"}, {"µ", "μ"}, {"\u1C89", "\u1C8A"}, {"\uA7CB", "\u0264"},
		{"\uA7CC", "\uA7CD"}, {"\uA7CE", "\uA7CF"}, {"/repo/İ/a", "/repo/k/a"},
		{"/repo/k/a", "/repo/İ/a"}, {"/repo/ı/a", "/repo/I/a"}, {"/repo/I/a", "/repo/ı/a"},
		{"😀", "\uE000"}, {"\uE000", "😀"},
	}
	for _, pair := range casingPairs {
		left, right := pair[0], pair[1]
		s.Emit("CaseText.Compare", []any{left, right}, func() any {
			return int(stringutil.CompareStringsCaseInsensitive(left, right))
		})
		s.Emit("CaseText.Equals", []any{left, right}, func() any {
			return stringutil.EquateStringCaseInsensitive(left, right)
		})
	}
	for _, pair := range [][3]string{
		{"/repo/İ", "/repo/i/a.ts", "insensitive"},
		{"/repo/ı", "/repo/I/a.ts", "insensitive"},
		{"/repo/K", "/repo/K/a.ts", "insensitive"},
		{"/repo/İ", "/repo/k", "insensitive"},
		{"/repo/ı", "/repo/I", "insensitive"},
	} {
		parent, child, csName := pair[0], pair[1], pair[2]
		s.Emit("ContainsPath", []any{parent, child, csName}, func() any {
			return tspath.ContainsPath(parent, child, caseSensitivity(csName))
		})
		s.Emit("ComparePaths", []any{parent, child, csName}, func() any {
			return tspath.ComparePaths(parent, child, caseSensitivity(csName))
		})
	}

	parentDirectories := []string{"/a/b/c/d", "/a/b/c/e", "/a/b/f/g", "/x/y"}
	for _, tc := range []struct {
		paths         []string
		minComponents int
	}{
		{parentDirectories, 4},
		{parentDirectories[:3], 1},
		{append(append([]string(nil), parentDirectories...), "/x/y/z"), 1},
		{append(append([]string(nil), parentDirectories...), "/x/y/z"), 3},
		{[]string{"c:/a/b/c/d", "d:/a/b/c/d"}, 1},
		{[]string{"/a/b/c/d", "/a/b/c/d"}, 1},
		{[]string{"/a/x/1/p", "/a/x/2/q", "/a/y/3/r"}, 4},
		{nil, 1},
		{[]string{"/a"}, 2},
	} {
		paths := append([]string{}, tc.paths...)
		minimum := tc.minComponents
		s.Emit("GetCommonParentDirectories", []any{paths, minimum, "insensitive"}, func() any {
			directories := make([]tspath.RootedDirectoryPath, len(paths))
			for i, path := range paths {
				directories[i] = tspath.RootedDirectoryPath(path)
			}
			parents, ignored := tspath.GetCommonParentDirectories(
				directories,
				minimum,
				func(directory tspath.RootedDirectoryPath) []string {
					return tspath.GetPathComponents(directory.AsString())
				},
				tspath.CaseInsensitive,
			)
			parentStrings := make([]string, len(parents))
			for i, parent := range parents {
				parentStrings[i] = parent.AsString()
			}
			ignoredStrings := make([]string, 0, len(ignored))
			for ignoredDirectory := range ignored {
				ignoredStrings = append(ignoredStrings, ignoredDirectory.AsString())
			}
			sort.Strings(ignoredStrings)
			return []any{parentStrings, ignoredStrings}
		})
	}
}

func emitPathKeyAndModuleCases(s *sectionWriter) {
	rewrites := []tspath.ExtensionRewrite{
		{Source: ".z", Target: ".js"},
		{Source: ".y.z", Target: ".mjs", Runtime: true},
		{Source: ".identity.y.z", Target: ".identity.y.z", Runtime: true},
		{Source: ".astro", Target: ".js"},
	}
	rewriteCases := []string{
		"./Widget.y.z", "./Widget.Y.Z", ".y", "./Widget.IDENTITY.Y.Z", "./Widget.identity.y.z",
		"./Card.astro", "../Card.astro", "./file.ts", "./file.d.ts", "./file.d.astro.ts", "./file.js",
		"package.astro", "/Card.astro", "/src/Widget.y.z", "/src/Widget.Y.Z", "/src/Widget.IDENTITY.Y.Z",
		"/src/Widget.txt", "http://server/file.ts",
	}
	for _, p := range rewriteCases {
		value := p
		for _, csName := range []string{"sensitive", "insensitive"} {
			csNameCopy := csName
			cs := caseSensitivity(csNameCopy)
			args := []any{value, rewriteArgs(rewrites), csNameCopy}
			s.Emit("RF.GetExtensionRewrite", args, func() any {
				rewrite, ok := tspath.RootedFilePath(value).GetExtensionRewrite(rewrites, cs)
				return []any{rewrite.Source, rewrite.Target, rewrite.Runtime, ok}
			})
			s.Emit("RF.RewriteExtension", args, func() any {
				result, ok := tspath.RootedFilePath(value).RewriteExtension(rewrites, cs)
				return pairString(result.AsString(), ok)
			})
			s.Emit("MS.RewriteExtension", args, func() any {
				result, ok := tspath.ToModuleSpecifier(value).RewriteExtension(rewrites, cs)
				return pairString(result.AsString(), ok)
			})
			s.Emit("MS.ShouldRewriteExtension", args, func() any {
				return tspath.ToModuleSpecifier(value).ShouldRewriteExtension(rewrites, cs)
			})
		}
		s.Emit("RF.RewriteExtension", []any{value, rewriteArgs(rewrites[:2]), "sensitive"}, func() any {
			result, ok := tspath.RootedFilePath(value).RewriteExtension(rewrites[:2], tspath.CaseSensitive)
			return pairString(result.AsString(), ok)
		})
	}
	for _, runtimeValue := range [][3]any{
		{rewrites, true},
		{[]tspath.ExtensionRewrite{{Source: ".a", Target: ".b"}}, false},
		{[]tspath.ExtensionRewrite{{Source: ".a", Target: ".a", Runtime: true}}, false},
		{[]tspath.ExtensionRewrite{{Source: ".a", Target: ".b", Runtime: true}}, true},
	} {
		items := runtimeValue[0].([]tspath.ExtensionRewrite)
		expected := runtimeValue[1].(bool)
		_ = expected
		s.Emit("HasRuntimeExtensionRewrites", []any{rewriteArgs(items)}, func() any {
			return tspath.HasRuntimeExtensionRewrites(items)
		})
	}

	msPaths := []string{"", "pkg", "./src", "../src", "/project/lib", "pkg/lib/file.d.ts", "目录/🚀/文件.ts", "pkg\\src"}
	for _, p := range msPaths {
		value := p
		s.Emit("MS.IsAbsolute", []any{value}, func() any { return tspath.ToModuleSpecifier(value).IsAbsolute() })
		s.Emit("MS.IsRelative", []any{value}, func() any { return tspath.ToModuleSpecifier(value).IsRelative() })
		s.Emit("MS.Contains", []any{value, "lib"}, func() any {
			return tspath.ToModuleSpecifier(value).Contains("lib")
		})
		s.Emit("MS.RemoveFileExtension", []any{value}, func() any {
			return tspath.ToModuleSpecifier(value).RemoveFileExtension().AsString()
		})
		s.Emit("MS.Resolve", []any{value, "./dist", "file.js"}, func() any {
			return tspath.ToModuleSpecifier(value).Resolve("./dist", "file.js").AsString()
		})
		s.Emit("MS.ResolveRelative", []any{value, "lib/file.js"}, func() any {
			return tspath.ToModuleSpecifier(value).ResolveRelative(tspath.RelativePath("lib/file.js")).AsString()
		})
		s.Emit("MS.CombineRelative", []any{value, "lib/file.js"}, func() any {
			return tspath.ToModuleSpecifier(value).CombineRelative(tspath.RelativePath("lib/file.js")).AsString()
		})
	}
	for _, p := range []string{"/project/file.ts", "/project/.ts"} {
		value := p
		s.Emit("Stem.AppendSuffix", []any{value, ".js"}, func() any {
			return tspath.RootedFilePath(value).RemoveFileExtension().AppendSuffix(".js").AsString()
		})
		s.Emit("Stem.AppendSuffix", []any{value, ""}, func() any {
			return tspath.RootedFilePath(value).RemoveFileExtension().AppendSuffix("").AsString()
		})
	}
	s.Emit("RF.AsModuleSpecifier", []any{"/project/lib/file.ts"}, func() any {
		return tspath.RootedFilePath("/project/lib/file.ts").AsModuleSpecifier().AsString()
	})
	s.Emit("RewriteInitializer", []any{".z", ".js", true}, func() any {
		rewrite := tspath.ExtensionRewrite{Source: ".z", Target: ".js", Runtime: true}
		return []any{rewrite.Source, rewrite.Target, rewrite.Runtime}
	})
}

func emitDynamicAndMiscCases(s *sectionWriter) {
	dynamicPaths := []string{
		"", "a", "a/b", "a\\b", "./a/../b", "../a", "/a/b", "C:\\a\\b", "a//b", ".", "..", "/", "a/b/",
		"目录/🚀.ts", "file.d.ts", "~ts-uri-escape~abc", "~ts-uri-spec~abc", "~ts-uri-no-path~abc",
		"http://server/a?b#c", "a.b.js", "foo/bar~baz",
	}
	for _, p := range dynamicPaths {
		value := p
		s.Emit("IsEncodedDynamicFileName", []any{value}, func() any { return tspath.IsEncodedDynamicFileName(value) })
		s.Emit("EncodeDynamicURIPath", []any{value}, func() any { return tspath.EncodeDynamicURIPath(value) })
		s.Emit("EncodeDynamicURIPathWithSuffix", []any{value, ".map"}, func() any {
			return tspath.EncodeDynamicURIPathWithSuffix(value, ".map")
		})
		s.Emit("EncodeDynamicURIPathWithSuffix", []any{value, ""}, func() any {
			return tspath.EncodeDynamicURIPathWithSuffix(value, "")
		})
		s.Emit("EncodeDynamicURIDirectoryPath", []any{value}, func() any {
			return tspath.EncodeDynamicURIDirectoryPath(value)
		})
		s.Emit("EncodeDynamicRelativeURIPath", []any{value}, func() any {
			return tspath.EncodeDynamicRelativeURIPath(value)
		})
		s.Emit("EncodeDynamicRelativeURIDirectoryPath", []any{value}, func() any {
			return tspath.EncodeDynamicRelativeURIDirectoryPath(value)
		})
		s.Emit("ForceEncodeDynamicURIPathSegment", []any{value, true}, func() any {
			return tspath.ForceEncodeDynamicURIPathSegment(value, true)
		})
		s.Emit("ForceEncodeDynamicURIPathSegment", []any{value, false}, func() any {
			return tspath.ForceEncodeDynamicURIPathSegment(value, false)
		})
		s.Emit("EncodeDynamicModuleSpecifier", []any{value}, func() any {
			return tspath.EncodeDynamicModuleSpecifier(value)
		})
		s.Emit("EncodeDynamicDirectorySpecifier", []any{value}, func() any {
			return tspath.EncodeDynamicDirectorySpecifier(value)
		})
		s.Emit("DynamicURIPathToModuleSpecifier", []any{value}, func() any {
			return tspath.DynamicURIPathToModuleSpecifier(value)
		})
		s.Emit("EncodeDynamicLogicalModuleSpecifier", []any{value}, func() any {
			return tspath.EncodeDynamicLogicalModuleSpecifier(value)
		})
		s.Emit("EncodeDynamicURINoPath", []any{value}, func() any { return tspath.EncodeDynamicURINoPath(value) })
		s.Emit("DecodeDynamicURINoPath", []any{value}, func() any {
			result, ok := tspath.DecodeDynamicURINoPath(value)
			return pairString(result, ok)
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
		s.Emit("DecodeDynamicURIPathSegment", []any{value}, func() any {
			return tspath.DecodeDynamicURIPathSegment(value)
		})
		s.Emit("TryDecodeDynamicURIPathSegment", []any{value}, func() any {
			result, ok := tspath.TryDecodeDynamicURIPathSegment(value)
			return pairString(result, ok)
		})
		s.Emit("ToRootedPath", []any{"^/~ts-uri~/" + value, "/ignored"}, func() any {
			return tspath.ToRootedPath("^/~ts-uri~/"+value, "/ignored").AsString()
		})
	}
	for _, value := range []string{
		"~ts-uri-escape~2e2e~", "~ts-uri-escape~612e642e7473~", "~ts-uri-escape~66696c652e7473~",
		"~ts-uri-escape~66696c6500747378~.ts", "~ts-uri-escape~ff~", "~ts-uri-escape~abc",
		"~ts-uri-escape~~", "~ts-uri-spec~612e7473~", "~ts-uri-no-path~", "~ts-uri-no-path~6162~",
		"~ts-uri-no-path~ff~", "~ts-uri-no-path~6162~~", "a/b", "a//b", ".", "..", "\\",
	} {
		segment := value
		s.Emit("DecodeDynamicURIPathSegment", []any{segment}, func() any {
			return tspath.DecodeDynamicURIPathSegment(segment)
		})
		s.Emit("TryDecodeDynamicURIPathSegment", []any{segment}, func() any {
			result, ok := tspath.TryDecodeDynamicURIPathSegment(segment)
			return pairString(result, ok)
		})
		s.Emit("DecodeDynamicURIPath", []any{segment}, func() any { return tspath.DecodeDynamicURIPath(segment) })
		s.Emit("TryDecodeDynamicURIPath", []any{segment}, func() any {
			result, ok := tspath.TryDecodeDynamicURIPath(segment)
			return pairString(result, ok)
		})
		s.Emit("DecodeDynamicURIPathForDisk", []any{segment}, func() any {
			result, ok := tspath.DecodeDynamicURIPathForDisk(segment)
			return pairString(result, ok)
		})
		s.Emit("DecodeDynamicURINoPath", []any{segment}, func() any {
			result, ok := tspath.DecodeDynamicURINoPath(segment)
			return pairString(result, ok)
		})
		s.Emit("DynamicURIPathToModuleSpecifier", []any{segment}, func() any {
			return tspath.DynamicURIPathToModuleSpecifier(segment)
		})
		s.Emit("EncodeDynamicModuleSpecifier", []any{segment}, func() any {
			return tspath.EncodeDynamicModuleSpecifier(segment)
		})
	}
	s.Emit("DecodeDynamicURINoPath", []any{"~ts-uri-no-path~" + "e79bae5f55bd2f9f9a84e5ad90" + "~"}, func() any {
		encoded := "~ts-uri-no-path~e79bae5f55bd2f9f9a84e5ad90~"
		result, ok := tspath.DecodeDynamicURINoPath(encoded)
		return pairString(result, ok)
	})

	for _, p := range []string{
		"/project/node_modules/.pnpm/file.ts", "/project/.git/hooks/pre-commit", "/project/src/file.ts.#",
		"/project/src/file.ts", "/project/NODE_MODULES/.PNPM/file.ts", "/node_modules./file.ts",
		"node_modules.file.ts", "",
	} {
		value := p
		s.Emit("ContainsIgnoredPathRooted", []any{value}, func() any {
			return tspath.ContainsIgnoredPath(tspath.RootedPath(value))
		})
		s.Emit("ContainsIgnoredDirectory", []any{value}, func() any {
			return tspath.ContainsIgnoredDirectory(tspath.RootedDirectoryPath(value))
		})
		s.Emit("ContainsIgnoredPathKey", []any{value}, func() any {
			return tspath.ContainsIgnoredPathKey(tspath.PathKey(value))
		})
	}
	for _, p := range []string{"", "maps\\generated", "/maps\\generated", "file:///maps/a", "http://server/maps"} {
		value := p
		s.Emit("ToSourceMapLocation", []any{value}, func() any { return tspath.ToSourceMapLocation(value).AsString() })
		s.Emit("SourceMap.IsRelative", []any{value}, func() any { return tspath.ToSourceMapLocation(value).IsRelative() })
		s.Emit("SourceMap.ResolveDirectory", []any{value, "/project/src", "/project"}, func() any {
			return tspath.ToSourceMapLocation(value).ResolveDirectory("/project/src", "/project").AsString()
		})
		s.Emit("SourceMap.MarshalText", []any{value}, func() any {
			bytes, _ := tspath.ToSourceMapLocation(value).MarshalText()
			return string(bytes)
		})
	}
	s.Emit("SourceMap.UnmarshalText", []any{"maps\\generated\\🚀"}, func() any {
		var location tspath.SourceMapLocation
		if err := location.UnmarshalText([]byte("maps\\generated\\🚀")); err != nil {
			panic(err)
		}
		return location.AsString()
	})
	s.Emit("ToFileSpec", []any{"src\\config.json"}, func() any { return string(tspath.ToFileSpec("src\\config.json")) })
	s.Emit("ToPathPattern", []any{"**\\*.ts"}, func() any { return string(tspath.ToPathPattern("**\\*.ts")) })
	s.Emit("NormalizeSlashes", []any{"a\\b/目录\\🚀.ts"}, func() any {
		return tspath.NormalizeSlashes("a\\b/目录\\🚀.ts")
	})
	s.Emit("GetPathFromPathComponents", []any{[]string{"", "a", "b"}}, func() any {
		return tspath.GetPathFromPathComponents([]string{"", "a", "b"})
	})
	s.Emit("GetPathFromPathComponents", []any{[]string{"/"}}, func() any {
		return tspath.GetPathFromPathComponents([]string{"/"})
	})
	s.Emit("GetPathFromPathComponents", []any{[]string{"/a", "b"}}, func() any {
		return tspath.GetPathFromPathComponents([]string{"/a", "b"})
	})
	s.Emit("GetPathFromPathComponents", []any{[]string{"file:///c:/", "目录", "🚀.ts"}}, func() any {
		return tspath.GetPathFromPathComponents([]string{"file:///c:/", "目录", "🚀.ts"})
	})
	s.Emit("CaseString", []any{"sensitive"}, func() any { return tspath.CaseSensitive.String() })
	s.Emit("CaseString", []any{"insensitive"}, func() any { return tspath.CaseInsensitive.String() })
}
