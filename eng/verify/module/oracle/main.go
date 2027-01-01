// Derived from microsoft/TypeScript v7.1.2
// (715a8bf8d11b6ffac48be74167ea8caefa09e7a7), internal/module.
// Apache-2.0 modifications for TypeScriptCS: compact differential oracle
// against the read-only upstream package and a few exact extracted functions.

package main

import (
	"encoding/json"
	"fmt"
	"os"

	"github.com/microsoft/TypeScript/tsc/internal/ast"
	"github.com/microsoft/TypeScript/tsc/internal/collections"
	"github.com/microsoft/TypeScript/tsc/internal/core"
	modulepkg "github.com/microsoft/TypeScript/tsc/internal/module"
	"github.com/microsoft/TypeScript/tsc/internal/tspath"
)

var oracleEncoder *json.Encoder

func emit(section, name string, value any) {
	if err := oracleEncoder.Encode(map[string]any{
		"section": section,
		"name":    name,
		"value":   value,
	}); err != nil {
		panic(err)
	}
}

func boolText(value bool) string {
	if value {
		return "true"
	}
	return "false"
}

func candidateSnapshot(candidate resolutionCandidate) []string {
	return []string{
		candidate.path.AsString(),
		candidate.directoryPath.AsString(),
		boolText(candidate.directoryOnly),
		candidate.AsString(),
		candidate.AsDirectoryPath().AsString(),
		candidate.Directory().AsString(),
		boolText(candidate.HasTrailingDirectorySeparator()),
	}
}

func emitPackageRoots() {
	cases := []struct {
		name     string
		path     string
		isFolder bool
	}{
		{"file in package", "/a/node_modules/b/lib/index.d.ts", false},
		{"file in scoped package", "/a/node_modules/@scope/b/lib/index.d.ts", false},
		{"folder subpath", "/a/node_modules/b/lib/File", true},
		{"folder subpath scoped", "/a/node_modules/@scope/b/lib/File", true},
		{"package root folder", "/a/node_modules/b", true},
		{"scoped package root folder", "/a/node_modules/@scope/b", true},
		{"package root interpreted as file", "/a/node_modules/b", false},
		{"scoped package root interpreted as file", "/a/node_modules/@scope/b", false},
		{"scope-only folder", "/a/node_modules/@scope", true},
		{"types scope-only folder", "/a/node_modules/@types", true},
		{"not in node_modules", "/a/src/index.ts", false},
		{"unicode package", "/项目/node_modules/@scope/pkg/模块/index.d.ts", false},
	}
	for _, test := range cases {
		var result string
		if test.isFolder {
			result = modulepkg.NodeModulePackageRootForDirectory(
				tspath.RootedDirectoryPathFromNormalized(test.path),
			).AsString()
		} else {
			result = modulepkg.NodeModulePackageRootForFile(
				tspath.RootedFilePathFromNormalized(test.path),
			).AsString()
		}
		emit("packageRoot", test.name, result)
	}
}

func emitPackageNames() {
	parseCases := []string{
		"", "pkg", "pkg/", "pkg/sub/path", "@scope", "@scope/",
		"@scope/pkg", "@scope/pkg/", "@scope/pkg/sub/path", "@scope/pkg/sub/",
		"@scope/pkg/@inner/x", "pkg//sub", "@/x", "包/子路径",
	}
	for index, moduleName := range parseCases {
		packageName, rest := modulepkg.ParsePackageName(moduleName)
		emit("parsePackageName", fmt.Sprintf("%d", index), []string{packageName, rest})
	}

	mangleCases := []string{"", "pkg", "@scope", "@scope/pkg", "@scope/pkg/sub", "@types/pkg"}
	for index, value := range mangleCases {
		name := fmt.Sprintf("%d", index)
		emit("mangle", name, modulepkg.MangleScopedPackageName(value))
		emit("typesPackage", name, modulepkg.GetTypesPackageName(value))
	}
	unmangleCases := []string{
		"", "pkg", "scope__pkg", "scope__pkg__sub", "__x", "a____b", "no_sep",
		"@types/pkg", "@types/scope__pkg", "@types/",
	}
	for index, value := range unmangleCases {
		name := fmt.Sprintf("%d", index)
		emit("unmangle", name, modulepkg.UnmangleScopedPackageName(value))
		emit("packageFromTypes", name, modulepkg.GetPackageNameFromTypesPackageName(value))
	}
}

func emitPatternKeyOrder() {
	keys := []string{
		"", "*", "@scope/*", "a*b", "ab*", "@scope/pkg/*", "a/b*", "a/c*",
		"é*", "aa*", "😀*", "abcd*",
	}
	for left := range keys {
		for right := range keys {
			emit(
				"comparePatternKeys",
				fmt.Sprintf("%d-%d", left, right),
				modulepkg.ComparePatternKeys(keys[left], keys[right]),
			)
		}
	}
}

func emitJsExtensions() {
	cases := []struct {
		name string
		file string
	}{
		{"empty", ""}, {"ts", "file.ts"}, {"dot-ts", ".ts"}, {"dts", "file.d.ts"},
		{"tsx", "file.tsx"}, {"js", "file.js"}, {"jsx", "file.jsx"},
		{"json", "file.json"}, {"mjs", "file.mjs"}, {"mts", "file.mts"},
		{"dmts", "file.d.mts"}, {"cjs", "file.cjs"}, {"cts", "file.cts"},
		{"dcts", "file.d.cts"}, {"upper-ts", "file.TS"}, {"css", "file.css"},
		{"directory-like", "dir.ts/file"}, {"dotted-json", "file.d.json.ts"},
	}
	for _, test := range cases {
		withoutPreserve := &core.CompilerOptions{Jsx: core.JsxEmitNone}
		withPreserve := &core.CompilerOptions{Jsx: core.JsxEmitPreserve}
		emit("jsExtension", test.name+"|none", modulepkg.TryGetJSExtensionForFile(test.file, withoutPreserve))
		emit("jsExtension", test.name+"|preserve", modulepkg.TryGetJSExtensionForFile(test.file, withPreserve))
	}
	emit("jsExtensionFileName", "ts", modulepkg.TryGetJSExtensionForFileName(
		tspath.RootedFilePathFromNormalized("/project/file.ts"),
		&core.CompilerOptions{},
	))
	emit("jsExtensionFileName", "tsx-preserve", modulepkg.TryGetJSExtensionForFileName(
		tspath.RootedFilePathFromNormalized("/project/file.tsx"),
		&core.CompilerOptions{Jsx: core.JsxEmitPreserve},
	))
}

func emitResolutionDiagnostics() {
	type diagCase struct {
		name            string
		extension       string
		extra           bool
		declarationFile bool
		jsx             core.JsxEmit
		allowJs         core.Tristate
		strict          core.Tristate
		noImplicitAny   core.Tristate
		resolveJson     core.Tristate
		allowArbitrary  core.Tristate
	}
	cases := []diagCase{
		{"ts", ".ts", false, false, core.JsxEmitNone, core.TSFalse, core.TSFalse, core.TSFalse, core.TSFalse, core.TSFalse},
		{"dts", ".d.ts", false, false, core.JsxEmitNone, core.TSFalse, core.TSFalse, core.TSFalse, core.TSFalse, core.TSFalse},
		{"mts", ".mts", false, false, core.JsxEmitNone, core.TSFalse, core.TSFalse, core.TSFalse, core.TSFalse, core.TSFalse},
		{"tsx-no-jsx", ".tsx", false, false, core.JsxEmitNone, core.TSFalse, core.TSFalse, core.TSFalse, core.TSFalse, core.TSFalse},
		{"tsx-preserve", ".tsx", false, false, core.JsxEmitPreserve, core.TSFalse, core.TSFalse, core.TSFalse, core.TSFalse, core.TSFalse},
		{"jsx-no-jsx-allow", ".jsx", false, false, core.JsxEmitNone, core.TSTrue, core.TSFalse, core.TSFalse, core.TSFalse, core.TSFalse},
		{"jsx-preserve-strict", ".jsx", false, false, core.JsxEmitPreserve, core.TSFalse, core.TSFalse, core.TSTrue, core.TSFalse, core.TSFalse},
		{"jsx-preserve-allow", ".jsx", false, false, core.JsxEmitPreserve, core.TSTrue, core.TSFalse, core.TSFalse, core.TSFalse, core.TSFalse},
		{"js-strict-fallback", ".js", false, false, core.JsxEmitNone, core.TSFalse, core.TSTrue, core.TSUnknown, core.TSFalse, core.TSFalse},
		{"js-no-implicit-overrides", ".js", false, false, core.JsxEmitNone, core.TSFalse, core.TSTrue, core.TSFalse, core.TSFalse, core.TSFalse},
		{"js-allow", ".js", false, false, core.JsxEmitNone, core.TSTrue, core.TSTrue, core.TSTrue, core.TSFalse, core.TSFalse},
		{"mjs-strict", ".mjs", false, false, core.JsxEmitNone, core.TSFalse, core.TSUnknown, core.TSTrue, core.TSFalse, core.TSFalse},
		{"json-disallowed", ".json", false, false, core.JsxEmitNone, core.TSFalse, core.TSFalse, core.TSFalse, core.TSFalse, core.TSFalse},
		{"json-allowed", ".json", false, false, core.JsxEmitNone, core.TSFalse, core.TSFalse, core.TSFalse, core.TSTrue, core.TSFalse},
		{"css-disallowed", ".css", false, false, core.JsxEmitNone, core.TSFalse, core.TSFalse, core.TSFalse, core.TSFalse, core.TSFalse},
		{"css-declaration-file", ".css", false, true, core.JsxEmitNone, core.TSFalse, core.TSFalse, core.TSFalse, core.TSFalse, core.TSFalse},
		{"css-allowed", ".css", false, false, core.JsxEmitNone, core.TSFalse, core.TSFalse, core.TSFalse, core.TSFalse, core.TSTrue},
		{"tsx-extra", ".tsx", true, false, core.JsxEmitNone, core.TSFalse, core.TSFalse, core.TSFalse, core.TSFalse, core.TSFalse},
		{"jsx-extra", ".jsx", true, false, core.JsxEmitNone, core.TSFalse, core.TSFalse, core.TSFalse, core.TSFalse, core.TSFalse},
		{"unknown-extension", ".mtsx", false, false, core.JsxEmitNone, core.TSFalse, core.TSFalse, core.TSFalse, core.TSFalse, core.TSFalse},
	}
	for _, test := range cases {
		options := &core.CompilerOptions{
			Jsx:                      test.jsx,
			AllowJs:                  test.allowJs,
			Strict:                   test.strict,
			NoImplicitAny:            test.noImplicitAny,
			ResolveJsonModule:        test.resolveJson,
			AllowArbitraryExtensions: test.allowArbitrary,
		}
		resolvedModule := &modulepkg.ResolvedModule{
			Extension:                    test.extension,
			ResolvedUsingExtraExtensions: test.extra,
		}
		file := &ast.SourceFile{IsDeclarationFile: test.declarationFile}
		diagnostic := modulepkg.GetResolutionDiagnostic(options, resolvedModule, file)
		code := 0
		if diagnostic != nil {
			code = int(diagnostic.Code())
		}
		emit("resolutionDiagnostic", test.name, code)
	}
}

func emitConditionsAndFeatures() {
	type conditionCase struct {
		name             string
		moduleResolution core.ModuleResolutionKind
		module           core.ModuleKind
		mode             core.ResolutionMode
		noDtsResolution  core.Tristate
		customConditions []string
	}
	cases := []conditionCase{
		{"bundler-none", core.ModuleResolutionKindBundler, core.ModuleKindNone, core.ResolutionModeNone, core.TSUnknown, nil},
		{"bundler-esm", core.ModuleResolutionKindBundler, core.ModuleKindNone, core.ResolutionModeESM, core.TSUnknown, nil},
		{"bundler-cjs", core.ModuleResolutionKindBundler, core.ModuleKindNone, core.ResolutionModeCommonJS, core.TSUnknown, nil},
		{"node16-cjs", core.ModuleResolutionKindNode16, core.ModuleKindNone, core.ResolutionModeCommonJS, core.TSUnknown, nil},
		{"node16-esm", core.ModuleResolutionKindNode16, core.ModuleKindNone, core.ResolutionModeESM, core.TSUnknown, nil},
		{"nodenext-none", core.ModuleResolutionKindNodeNext, core.ModuleKindNone, core.ResolutionModeNone, core.TSUnknown, nil},
		{"nodenext-esm-nodts", core.ModuleResolutionKindNodeNext, core.ModuleKindNone, core.ResolutionModeESM, core.TSTrue, nil},
		{"node16-esm-nodts-false", core.ModuleResolutionKindNode16, core.ModuleKindNone, core.ResolutionModeESM, core.TSFalse, nil},
		{"node16-custom", core.ModuleResolutionKindNode16, core.ModuleKindNone, core.ResolutionModeESM, core.TSUnknown, []string{"browser", "development"}},
		{"bundler-custom-empty", core.ModuleResolutionKindBundler, core.ModuleKindNone, core.ResolutionModeNone, core.TSUnknown, []string{}},
		{"effective-node16", core.ModuleResolutionKindUnknown, core.ModuleKindNode16, core.ResolutionModeESM, core.TSUnknown, nil},
		{"effective-default", core.ModuleResolutionKindUnknown, core.ModuleKindNone, core.ResolutionModeNone, core.TSUnknown, nil},
	}
	for _, test := range cases {
		options := &core.CompilerOptions{
			ModuleResolution: test.moduleResolution,
			Module:           test.module,
			NoDtsResolution:  test.noDtsResolution,
			CustomConditions: test.customConditions,
		}
		emit("conditions", test.name, modulepkg.GetConditions(options, test.mode))
	}

	type featureCase struct {
		name             string
		moduleResolution core.ModuleResolutionKind
		module           core.ModuleKind
		exports          core.Tristate
		imports          core.Tristate
	}
	featureCases := []featureCase{
		{"node16-default", core.ModuleResolutionKindNode16, core.ModuleKindNone, core.TSUnknown, core.TSUnknown},
		{"nodenext-default", core.ModuleResolutionKindNodeNext, core.ModuleKindNone, core.TSUnknown, core.TSUnknown},
		{"bundler-default", core.ModuleResolutionKindBundler, core.ModuleKindNone, core.TSUnknown, core.TSUnknown},
		{"node16-disable-exports", core.ModuleResolutionKindNode16, core.ModuleKindNone, core.TSFalse, core.TSUnknown},
		{"node16-disable-imports", core.ModuleResolutionKindNode16, core.ModuleKindNone, core.TSUnknown, core.TSFalse},
		{"nodenext-disable-both", core.ModuleResolutionKindNodeNext, core.ModuleKindNone, core.TSFalse, core.TSFalse},
		{"bundler-disable-exports", core.ModuleResolutionKindBundler, core.ModuleKindNone, core.TSFalse, core.TSUnknown},
		{"effective-node16", core.ModuleResolutionKindUnknown, core.ModuleKindNode16, core.TSUnknown, core.TSUnknown},
		{"effective-bundler-disable-exports", core.ModuleResolutionKindUnknown, core.ModuleKindNone, core.TSFalse, core.TSUnknown},
	}
	for _, test := range featureCases {
		options := &core.CompilerOptions{
			ModuleResolution:         test.moduleResolution,
			Module:                   test.module,
			ResolvePackageJsonExports: test.exports,
			ResolvePackageJsonImports: test.imports,
		}
		emit("features", test.name, int(getNodeResolutionFeatures(options)))
	}
	emit("featureConstant", "imports", int(modulepkg.NodeResolutionFeaturesImports))
	emit("featureConstant", "selfName", int(modulepkg.NodeResolutionFeaturesSelfName))
	emit("featureConstant", "exports", int(modulepkg.NodeResolutionFeaturesExports))
	emit("featureConstant", "trailers", int(modulepkg.NodeResolutionFeaturesExportsPatternTrailers))
	emit("featureConstant", "importsPatternRoot", int(modulepkg.NodeResolutionFeaturesImportsPatternRoot))
	emit("featureConstant", "all", int(modulepkg.NodeResolutionFeaturesAll))
	emit("featureConstant", "node16Default", int(modulepkg.NodeResolutionFeaturesNode16Default))
	emit("featureConstant", "nodeNextDefault", int(modulepkg.NodeResolutionFeaturesNodeNextDefault))
	emit("featureConstant", "bundlerDefault", int(modulepkg.NodeResolutionFeaturesBundlerDefault))
}

func emitPatterns() {
	keys := []string{"", "exact", "@scope/*", "*", "a*b", "ab*", "a**b", "é*"}
	candidates := []string{"", "exact", "exact-more", "@scope/x/y", "abZZ", "aZZb", "a**b", "éclair", "missing"}
	pathMappings := collections.NewOrderedMapWithSizeHint[string, []string](len(keys))
	for _, key := range keys {
		pathMappings.Set(key, []string{"value"})
	}
	patterns := modulepkg.TryParsePatterns(pathMappings)
	for index, candidate := range candidates {
		pattern := modulepkg.MatchPatternOrExact(patterns, candidate)
		emit("pattern", fmt.Sprintf("mapped/%d", index), []any{pattern.Text, pattern.StarIndex})
	}
	empty := modulepkg.TryParsePatterns(collections.NewOrderedMapWithSizeHint[string, []string](0))
	pattern := modulepkg.MatchPatternOrExact(empty, "anything")
	emit("pattern", "empty/0", []any{pattern.Text, pattern.StarIndex})
}

func emitCandidates() {
	type normalizeCase struct {
		name                string
		containingDirectory string
		moduleName          string
	}
	cases := []normalizeCase{
		{"file", "/project", "file"},
		{"trailing separator", "/project", "directory/"},
		{"current directory", "/project", "."},
		{"current directory with backslash", "/project", ".\\"},
		{"nested parent directory", "/project/src", "../lib/"},
		{"nested parent directory with backslashes", "/project/src", "..\\lib\\"},
		{"posix root", "/project", ".."},
		{"drive root", "c:/project", ".."},
		{"drive root without separator", "/project", "c:"},
		{"UNC root without separator", "/project", "//server"},
		{"URL root", "file:///project", ".."},
		{"URL authority root without separator", "/project", "file://server"},
		{"dynamic reserved prefix", "^/~ts-uri~/custom/ts-nul-authority/folder", "./~ts-uri-escape~file"},
		{"dynamic reserved prefix with extension", "^/~ts-uri~/custom/ts-nul-authority/folder", "./~ts-uri-escape~file.ts"},
		{"dynamic reserved directory prefix", "^/~ts-uri~/custom/ts-nul-authority/folder", "./~ts-uri-escape~dir/file"},
		{"dynamic dotted directory intent", "^/~ts-uri~/custom/ts-nul-authority/folder", "./~ts-uri-escape~dir.js/"},
		{"unicode directory", "/项目", "目录/"},
	}
	for _, test := range cases {
		candidate := normalizePathForCJSResolution(
			tspath.RootedDirectoryPathFromNormalized(test.containingDirectory),
			test.moduleName,
		)
		emit("candidateNormalize", test.name, candidateSnapshot(candidate))
	}

	dynamicDirectory := tspath.RootedDirectoryPathFromNormalized("^/~ts-uri~/custom/ts-nul-authority/folder")
	projectDirectory := tspath.RootedDirectoryPathFromNormalized("/project")
	emit("candidateFactory", "normalized-file", candidateSnapshot(resolutionCandidateFromNormalized("/project/file.ts")))
	emit("candidateFactory", "normalized-dir", candidateSnapshot(resolutionCandidateFromNormalized("/project/dir/")))
	emit("candidateFactory", "normalized-root", candidateSnapshot(resolutionCandidateFromNormalized("/")))
	emit("candidateFactory", "normalized-drive-root", candidateSnapshot(resolutionCandidateFromNormalized("c:/")))
	emit("candidateFactory", "resolved-relative", candidateSnapshot(resolveResolutionCandidate("/project", "src", "file.ts")))
	emit("candidateFactory", "resolved-parent", candidateSnapshot(resolveResolutionCandidate("/project/src", "../lib/file.ts")))
	emit("candidateFactory", "resolved-trailing", candidateSnapshot(resolveResolutionCandidate("/project/src", "../lib/")))
	emit("candidateFactory", "from-directory", candidateSnapshot(resolutionCandidateFromDirectory(projectDirectory)))
	emit("candidateFactory", "from-filename", candidateSnapshot(resolutionCandidateFromFileName(tspath.RootedFilePathFromNormalized("/project/file.ts"))))
	emit("candidateFactory", "from-directory-path-file", candidateSnapshot(resolutionCandidateFromDirectoryPath(projectDirectory, "file.ts")))
	emit("candidateFactory", "from-directory-path-dir", candidateSnapshot(resolutionCandidateFromDirectoryPath(projectDirectory, "dir/")))
	emit("candidateFactory", "from-directory-path-dot", candidateSnapshot(resolutionCandidateFromDirectoryPath(projectDirectory, ".")))
	emit("candidateFactory", "from-directory-path-dotdot", candidateSnapshot(resolutionCandidateFromDirectoryPath(tspath.RootedDirectoryPathFromNormalized("/project/src"), "..")))
	emit("candidateFactory", "from-dynamic-logical-empty", candidateSnapshot(resolutionCandidateFromDynamicLogicalPath(dynamicDirectory, "")))
	emit("candidateFactory", "from-dynamic-logical-file", candidateSnapshot(resolutionCandidateFromDynamicLogicalPath(dynamicDirectory, "dir/file.ts")))
	emit("candidateFactory", "from-dynamic-logical-trailing", candidateSnapshot(resolutionCandidateFromDynamicLogicalPath(dynamicDirectory, "dir/")))
	emit("candidateFactory", "from-disk-logical-empty-file", candidateSnapshot(resolutionCandidateFromDiskLogicalPath(dynamicDirectory, "", false)))
	emit("candidateFactory", "from-disk-logical-empty-dir", candidateSnapshot(resolutionCandidateFromDiskLogicalPath(dynamicDirectory, "", true)))
	emit("candidateFactory", "from-disk-logical-file", candidateSnapshot(resolutionCandidateFromDiskLogicalPath(dynamicDirectory, "dir/file.ts", false)))
	emit("candidateFactory", "from-disk-logical-dir", candidateSnapshot(resolutionCandidateFromDiskLogicalPath(dynamicDirectory, "dir/", true)))
	sourceDirectory := tspath.RootedDirectoryPathFromNormalized("/project/src")
	emit("candidateFactory", "from-relative-file", candidateSnapshot(resolutionCandidateFromRelativePath(sourceDirectory, tspath.ToRelativePath("../lib/file.ts"))))
	emit("candidateFactory", "from-relative-dir", candidateSnapshot(resolutionCandidateFromRelativePath(sourceDirectory, tspath.ToRelativePath("../lib/"))))
	emit("candidateFactory", "from-relative-empty", candidateSnapshot(resolutionCandidateFromRelativePath(sourceDirectory, tspath.RelativePath(""))))
	logicalSpecifier := "./~ts-uri-escape~file.ts"
	emit("candidateFactory", "from-encoded-reserved", candidateSnapshot(resolutionCandidateFromEncodedPaths(
		dynamicDirectory,
		tspath.EncodeDynamicModuleSpecifier(logicalSpecifier),
		tspath.EncodeDynamicDirectorySpecifier(logicalSpecifier),
		false,
	)))

	extraExtensions := []string{".native.custom", ".native", ""}
	for _, test := range []struct {
		name string
		path string
	}{
		{"dot-js", "/project/.js"},
		{"dotdot-js", "/project/..js"},
		{"dotdotdot-js", "/project/...js"},
		{"ts", "/project/a.ts"},
		{"compound-extra", "/project/file.native.custom"},
		{"plain-dot", "/project/file.xyz"},
	} {
		candidate := resolutionCandidateFromNormalized(test.path)
		extensionless, extension := candidate.SplitExtension(extraExtensions)
		emit("candidateSplit", test.name, []string{extensionless.AsString(), extension})
	}
	compound := resolutionCandidateFromNormalized("/project/file.native.custom")
	emit("candidateRemove", "file-extension", compound.RemoveFileExtension().AsString())
	emit("candidateRemove", "specific-extension", compound.RemoveExtension(".native.custom").AsString())
	emit("candidateResolve", "relative", candidateSnapshot(compound.Resolve("../other.ts")))
	emit("candidatePrefix", "inside", resolutionCandidateFromNormalized("/project/src/file.ts").HasDirectoryPrefix(projectDirectory))
	emit("candidatePrefix", "self-file", resolutionCandidateFromNormalized("/project/file.ts").HasDirectoryPrefix(tspath.RootedDirectoryPathFromNormalized("/project/file.ts")))
	emit("candidatePrefix", "self-dir", resolutionCandidateFromNormalized("/project/dir/").HasDirectoryPrefix(tspath.RootedDirectoryPathFromNormalized("/project/dir")))
	emit("candidateRelative", "inside", resolutionCandidateFromNormalized("/project/src/file.ts").RelativeToDirectory(projectDirectory).AsString())
	emit("candidateRelative", "dir", resolutionCandidateFromNormalized("/project/dir/").RelativeToDirectory(projectDirectory).AsString())

	trailerCases := []struct{ target, name string }{
		{"@scope/*/x", "@scope/pkg/x"},
		{"@scope/*", "@scope/pkg"},
		{"a*b", "ab"},
		{"a*b", "a/b"},
		{"*suffix", "prefixsuffix"},
		{"plain", "plain"},
		{"a**b", "a**b"},
	}
	for index, test := range trailerCases {
		emit("trailerPattern", fmt.Sprintf("%d", index), matchesPatternWithTrailer(test.target, test.name))
	}

	maskCases := []extensions{0, extensionsTypeScript, extensionsJavaScript, extensionsDeclaration, extensionsJson, extensionsImplementationFiles, extensionsTypeScript | extensionsDeclaration, extensionsTypeScript | extensionsJavaScript | extensionsDeclaration | extensionsJson}
	extensionCases := []string{"", ".ts", ".tsx", ".mts", ".cts", ".d.ts", ".d.mts", ".d.cts", ".js", ".jsx", ".mjs", ".cjs", ".json", ".css"}
	for maskIndex, mask := range maskCases {
		for extensionIndex, extension := range extensionCases {
			emit("extensionIsOk", fmt.Sprintf("%d-%d", maskIndex, extensionIndex), extensionIsOk(mask, extension))
		}
	}
	for mask := extensions(0); mask <= 15; mask++ {
		emit("extensionsFormat", fmt.Sprintf("%d", mask), []any{mask.String(), mask.Array()})
	}
}

func emitValueTypes() {
	packageCases := []struct {
		name                     string
		packageID                modulepkg.PackageId
	}{
		{"zero", modulepkg.PackageId{}},
		{"plain", modulepkg.PackageId{Name: "pkg", Version: "1.2.3"}},
		{"submodule", modulepkg.PackageId{Name: "pkg", SubModuleName: "sub", Version: "1.2.3", PeerDependencies: "(peer@1)"}},
		{"scoped", modulepkg.PackageId{Name: "@scope/pkg", Version: "0.0.0", PeerDependencies: "peer"}},
	}
	for _, test := range packageCases {
		emit("packageId", test.name, []string{test.packageID.PackageName(), test.packageID.String()})
	}

	var nilModule *modulepkg.ResolvedModule
	emit("resolvedPredicate", "module-nil", nilModule.IsResolved())
	emit("resolvedPredicate", "module-empty", (&modulepkg.ResolvedModule{}).IsResolved())
	emit("resolvedPredicate", "module-set", (&modulepkg.ResolvedModule{ResolvedFileName: tspath.RootedFilePath("/a.ts")}).IsResolved())
	var nilDirective *modulepkg.ResolvedTypeReferenceDirective
	emit("resolvedPredicate", "directive-nil-panics", directiveResolvedPanics(nilDirective))
	emit("resolvedPredicate", "directive-empty", (&modulepkg.ResolvedTypeReferenceDirective{}).IsResolved())
	emit("resolvedPredicate", "directive-set", (&modulepkg.ResolvedTypeReferenceDirective{ResolvedFileName: tspath.RootedFilePath("/a.d.ts")}).IsResolved())
	emit("moduleConstant", "inferredTypesContainingFile", modulepkg.InferredTypesContainingFile)
}

type fakeFallbackResolver struct {
	base  tspath.RootedDirectoryPath
	calls []string
}

func (r *fakeFallbackResolver) BaseDirectory() tspath.RootedDirectoryPath {
	r.calls = append(r.calls, "base")
	return r.base
}

func (r *fakeFallbackResolver) ResolveModuleName(
	moduleName string,
	containingFile tspath.RootedFilePath,
	resolutionMode core.ResolutionMode,
	redirectedReference modulepkg.ResolvedProjectReference,
) (*modulepkg.ResolvedModule, []modulepkg.DiagAndArgs, error) {
	r.calls = append(r.calls, fmt.Sprintf("module:%s:%s:%d", moduleName, containingFile.AsString(), int(resolutionMode)))
	return &modulepkg.ResolvedModule{ResolvedFileName: tspath.RootedFilePath("/fallback/" + moduleName + ".d.ts")}, nil, nil
}

func (r *fakeFallbackResolver) ResolveModuleNameFromDirectory(
	moduleName string,
	containingDirectory tspath.RootedDirectoryPath,
	resolutionMode core.ResolutionMode,
) (*modulepkg.ResolvedModule, []modulepkg.DiagAndArgs, error) {
	r.calls = append(r.calls, fmt.Sprintf("directory:%s:%s:%d", moduleName, containingDirectory.AsString(), int(resolutionMode)))
	return &modulepkg.ResolvedModule{ResolvedFileName: tspath.RootedFilePath("/fallback-dir/" + moduleName + ".d.ts")}, nil, nil
}

func (r *fakeFallbackResolver) ResolveTypeReferenceDirective(
	typeReferenceDirectiveName string,
	containingFile tspath.RootedFilePath,
	resolutionMode core.ResolutionMode,
	redirectedReference modulepkg.ResolvedProjectReference,
) (*modulepkg.ResolvedTypeReferenceDirective, []modulepkg.DiagAndArgs) {
	r.calls = append(r.calls, fmt.Sprintf("types:%s:%s:%d", typeReferenceDirectiveName, containingFile.AsString(), int(resolutionMode)))
	return &modulepkg.ResolvedTypeReferenceDirective{ResolvedFileName: tspath.RootedFilePath("/fallback-types/" + typeReferenceDirectiveName + ".d.ts")}, nil
}

func (r *fakeFallbackResolver) GetResolutionData() *modulepkg.ResolutionData {
	r.calls = append(r.calls, "data")
	return nil
}

func staticResolvedName(result *modulepkg.ResolvedModule) any {
	if result == nil {
		return nil
	}
	return result.ResolvedFileName.AsString()
}

func directiveResolvedPanics(result *modulepkg.ResolvedTypeReferenceDirective) (panicked bool) {
	defer func() {
		if recover() != nil {
			panicked = true
		}
	}()
	_ = result.IsResolved()
	return false
}

func emitStaticResolver() {
	esm := core.ResolutionModeESM
	resolutions, err := modulepkg.NewStaticResolutions(
		[]modulepkg.StaticResolutionEntry{
			{ModuleName: "provided", Result: &modulepkg.ResolvedModule{ResolvedFileName: tspath.RootedFilePath("/global.d.ts")}},
			{ModuleName: "provided", ContainingDirectory: tspath.RootedDirectoryPath("/repo/src"), Result: &modulepkg.ResolvedModule{ResolvedFileName: tspath.RootedFilePath("/directory.d.ts")}},
			{ModuleName: "provided", ResolutionMode: &esm, Result: &modulepkg.ResolvedModule{ResolvedFileName: tspath.RootedFilePath("/esm.d.ts")}},
			{ModuleName: "provided", ContainingDirectory: tspath.RootedDirectoryPath("/repo/src"), ResolutionMode: &esm, Result: &modulepkg.ResolvedModule{ResolvedFileName: tspath.RootedFilePath("/directory-esm.d.ts")}},
			{ModuleName: "unresolved"},
		},
		true,
		tspath.RootedDirectoryPath("/repo"),
		tspath.CaseSensitive,
	)
	if err != nil {
		panic(err)
	}
	fallback := &fakeFallbackResolver{base: tspath.RootedDirectoryPath("/repo"), calls: []string{}}
	resolver := modulepkg.NewStaticResolver(fallback, resolutions)
	emit("staticResolver", "baseDirectory", resolver.BaseDirectory().AsString())

	result, _, resolveErr := resolver.ResolveModuleName("provided", tspath.RootedFilePath("/repo/src/index.ts"), core.ResolutionModeESM, nil)
	if resolveErr != nil {
		panic(resolveErr)
	}
	emit("staticResolver", "provided-esm-dir", staticResolvedName(result))
	result, _, resolveErr = resolver.ResolveModuleName("provided", tspath.RootedFilePath("/repo/src/index.ts"), core.ResolutionModeCommonJS, nil)
	if resolveErr != nil {
		panic(resolveErr)
	}
	emit("staticResolver", "provided-cjs-dir", staticResolvedName(result))
	result, _, resolveErr = resolver.ResolveModuleName("provided", tspath.RootedFilePath("/repo/other/index.ts"), core.ResolutionModeESM, nil)
	if resolveErr != nil {
		panic(resolveErr)
	}
	emit("staticResolver", "provided-esm-other", staticResolvedName(result))
	result, _, resolveErr = resolver.ResolveModuleName("provided", tspath.RootedFilePath("/repo/other/index.ts"), core.ResolutionModeCommonJS, nil)
	if resolveErr != nil {
		panic(resolveErr)
	}
	emit("staticResolver", "provided-cjs-other", staticResolvedName(result))
	result, _, resolveErr = resolver.ResolveModuleName("fallback", tspath.RootedFilePath("/repo/src/index.ts"), core.ResolutionModeESM, nil)
	if resolveErr != nil {
		panic(resolveErr)
	}
	emit("staticResolver", "fallback-file", staticResolvedName(result))
	result, _, resolveErr = resolver.ResolveModuleName("unresolved", tspath.RootedFilePath("/repo/src/index.ts"), core.ResolutionModeESM, nil)
	if resolveErr != nil {
		panic(resolveErr)
	}
	emit("staticResolver", "unresolved", staticResolvedName(result))
	result, _, resolveErr = resolver.ResolveModuleNameFromDirectory("provided", tspath.RootedDirectoryPath("/repo/src"), core.ResolutionModeESM)
	if resolveErr != nil {
		panic(resolveErr)
	}
	emit("staticResolver", "provided-directory-static", staticResolvedName(result))
	result, _, resolveErr = resolver.ResolveModuleNameFromDirectory("fallback", tspath.RootedDirectoryPath("/repo/src"), core.ResolutionModeESM)
	if resolveErr != nil {
		panic(resolveErr)
	}
	emit("staticResolver", "provided-directory-fallback", staticResolvedName(result))
	typeResult, _ := resolver.ResolveTypeReferenceDirective("pkg", tspath.RootedFilePath("/repo/src/index.ts"), core.ResolutionModeESM, nil)
	if typeResult == nil {
		emit("staticResolver", "type-reference", nil)
	} else {
		emit("staticResolver", "type-reference", typeResult.ResolvedFileName.AsString())
	}
	emit("staticResolver", "resolution-data-is-null", resolver.GetResolutionData() == nil)
	emit("staticCallLog", "calls", fallback.calls)

	withoutFallback, err := modulepkg.NewStaticResolutions(
		[]modulepkg.StaticResolutionEntry{{ModuleName: "provided", Result: &modulepkg.ResolvedModule{ResolvedFileName: tspath.RootedFilePath("/only.d.ts")}}},
		false,
		tspath.RootedDirectoryPath("/repo"),
		tspath.CaseSensitive,
	)
	if err != nil {
		panic(err)
	}
	nofallbackDelegate := &fakeFallbackResolver{base: tspath.RootedDirectoryPath("/repo"), calls: []string{}}
	withoutFallbackResolver := modulepkg.NewStaticResolver(nofallbackDelegate, withoutFallback)
	result, _, resolveErr = withoutFallbackResolver.ResolveModuleName("provided", tspath.RootedFilePath("/repo/index.ts"), core.ResolutionModeESM, nil)
	if resolveErr != nil {
		panic(resolveErr)
	}
	emit("staticNoFallback", "found", staticResolvedName(result))
	result, _, resolveErr = withoutFallbackResolver.ResolveModuleName("missing", tspath.RootedFilePath("/repo/index.ts"), core.ResolutionModeESM, nil)
	if resolveErr != nil {
		panic(resolveErr)
	}
	emit("staticNoFallback", "missing", staticResolvedName(result))
	result, _, resolveErr = withoutFallbackResolver.ResolveModuleNameFromDirectory("missing", tspath.RootedDirectoryPath("/repo"), core.ResolutionModeESM)
	if resolveErr != nil {
		panic(resolveErr)
	}
	emit("staticNoFallback", "directory-missing", staticResolvedName(result))
	emit("staticNoFallbackCalls", "calls", nofallbackDelegate.calls)

	_, emptyErr := modulepkg.NewStaticResolutions([]modulepkg.StaticResolutionEntry{{ModuleName: ""}}, true, tspath.RootedDirectoryPath("/repo"), tspath.CaseSensitive)
	emit("staticError", "empty", emptyErr.Error())
	_, duplicateErr := modulepkg.NewStaticResolutions([]modulepkg.StaticResolutionEntry{{ModuleName: "dup"}, {ModuleName: "dup"}}, true, tspath.RootedDirectoryPath("/repo"), tspath.CaseSensitive)
	emit("staticError", "duplicate", duplicateErr.Error())
	escapedName := "quote\"slash\\line\nbell\a\b\f\v\r\t\u00a0\u2028😀"
	_, escapedDuplicateErr := modulepkg.NewStaticResolutions([]modulepkg.StaticResolutionEntry{{ModuleName: escapedName}, {ModuleName: escapedName}}, true, tspath.RootedDirectoryPath("/repo"), tspath.CaseSensitive)
	emit("staticError", "duplicate-escaping", escapedDuplicateErr.Error())
	_, insensitiveDuplicateErr := modulepkg.NewStaticResolutions([]modulepkg.StaticResolutionEntry{
		{ModuleName: "dup", ContainingDirectory: tspath.RootedDirectoryPath("/Repo/Src")},
		{ModuleName: "dup", ContainingDirectory: tspath.RootedDirectoryPath("/repo/src")},
	}, true, tspath.RootedDirectoryPath("/repo"), tspath.CaseInsensitive)
	emit("staticError", "duplicate-insensitive-directory", insensitiveDuplicateErr.Error())
	_, sensitiveErr := modulepkg.NewStaticResolutions([]modulepkg.StaticResolutionEntry{
		{ModuleName: "dup", ContainingDirectory: tspath.RootedDirectoryPath("/Repo/Src")},
		{ModuleName: "dup", ContainingDirectory: tspath.RootedDirectoryPath("/repo/src")},
	}, true, tspath.RootedDirectoryPath("/repo"), tspath.CaseSensitive)
	emit("staticError", "case-sensitive-directory-ok", sensitiveErr == nil)
}

func main() {
	oracleEncoder = json.NewEncoder(os.Stdout)
	oracleEncoder.SetEscapeHTML(false)
	emitPackageRoots()
	emitPackageNames()
	emitPatternKeyOrder()
	emitJsExtensions()
	emitResolutionDiagnostics()
	emitConditionsAndFeatures()
	emitPatterns()
	emitCandidates()
	emitValueTypes()
	emitStaticResolver()
}
