// Apache-2.0 modifications: standalone verifier harness that invokes the read-only
// microsoft/TypeScript v7.1.2 Go parser at commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7
// to obtain reference SourceFile metadata for the C# Parser.Source slice.

using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace ParseSourceVerifier;

internal sealed record OracleFixture(
    string Name,
    string Text,
    int ScriptKind,
    string FileName,
    bool Force,
    bool Jsx);

internal static class UpstreamOracle
{
    private const string GoProgram = """
package main

import (
	"encoding/json"
	"fmt"
	"os"
	"sort"

	"github.com/microsoft/TypeScript/tsc/internal/ast"
	"github.com/microsoft/TypeScript/tsc/internal/core"
	"github.com/microsoft/TypeScript/tsc/internal/parser"
	"github.com/microsoft/TypeScript/tsc/internal/tspath"
)

type oracleInput struct {
	Text       string `json:"text"`
	ScriptKind int    `json:"scriptKind"`
	FileName   string `json:"fileName"`
	Force      bool   `json:"force"`
	JSX        bool   `json:"jsx"`
}

type oracleNode struct {
	Kind          int    `json:"kind"`
	Pos           int    `json:"pos"`
	End           int    `json:"end"`
	Flags         uint32 `json:"flags"`
	TokenFlags    int    `json:"tokenFlags"`
	TemplateFlags int    `json:"templateFlags"`
	RawText       string `json:"rawText"`
	Text          string `json:"text"`
	Depth         int    `json:"depth"`
}

type oracleDirective struct {
	Pos  int `json:"pos"`
	End  int `json:"end"`
	Kind int `json:"kind"`
}

type oraclePragmaArg struct {
	Pos   int    `json:"pos"`
	End   int    `json:"end"`
	Name  string `json:"name"`
	Value string `json:"value"`
}

type oraclePragma struct {
	Pos                int                         `json:"pos"`
	End                int                         `json:"end"`
	Kind               int                         `json:"kind"`
	HasTrailingNewLine bool                        `json:"hasTrailingNewLine"`
	Name               string                      `json:"name"`
	Args               map[string]oraclePragmaArg `json:"args"`
}

type oracleFileReference struct {
	Pos            int    `json:"pos"`
	End            int    `json:"end"`
	FileName       string `json:"fileName"`
	ResolutionMode int    `json:"resolutionMode"`
	Preserve       bool   `json:"preserve"`
}

type oracleCheckJs struct {
	Enabled            bool `json:"enabled"`
	Pos                int  `json:"pos"`
	End                int  `json:"end"`
	Kind               int  `json:"kind"`
	HasTrailingNewLine bool `json:"hasTrailingNewLine"`
}

type oracleDiagnostic struct {
	Code        int      `json:"code"`
	Category    int      `json:"category"`
	Pos         int      `json:"pos"`
	End         int      `json:"end"`
	Source      string   `json:"source"`
	MessageKey  string   `json:"messageKey"`
	MessageArgs []string `json:"messageArgs"`
	File        *string  `json:"file"`
}

type oracleOutput struct {
	Kind                        int                       `json:"kind"`
	Pos                         int                       `json:"pos"`
	End                         int                       `json:"end"`
	Flags                       uint32                    `json:"flags"`
	NodeCount                   int                       `json:"nodeCount"`
	TextCount                   int                       `json:"textCount"`
	IdentifierCount             int                       `json:"identifierCount"`
	IsDeclarationFile           bool                      `json:"isDeclarationFile"`
	ScriptKind                  int                       `json:"scriptKind"`
	LanguageVariant             int                       `json:"languageVariant"`
	StatementsPos               int                       `json:"statementsPos"`
	StatementsEnd               int                       `json:"statementsEnd"`
	StatementCount              int                       `json:"statementCount"`
	Eof                         *oracleNode               `json:"eof"`
	ExternalModuleIndicator     *oracleNode               `json:"externalModuleIndicator"`
	CommonJSModuleIndicator     *oracleNode               `json:"commonJSModuleIndicator"`
	UsesUriStyleNodeCoreModules int                       `json:"usesUriStyleNodeCoreModules"`
	CommentDirectives           []oracleDirective         `json:"commentDirectives"`
	Pragmas                     []oraclePragma            `json:"pragmas"`
	ReferencedFiles             []oracleFileReference     `json:"referencedFiles"`
	TypeReferenceDirectives     []oracleFileReference     `json:"typeReferenceDirectives"`
	LibReferenceDirectives      []oracleFileReference     `json:"libReferenceDirectives"`
	CheckJsDirective            *oracleCheckJs            `json:"checkJsDirective"`
	Diagnostics                 []oracleDiagnostic        `json:"diagnostics"`
	JSDiagnostics               []oracleDiagnostic        `json:"jsDiagnostics"`
	JSDocDiagnostics            []oracleDiagnostic        `json:"jsdocDiagnostics"`
	Nodes                       []oracleNode              `json:"nodes"`
}

func main() {
	var inputs []oracleInput
	if err := json.NewDecoder(os.Stdin).Decode(&inputs); err != nil {
		fatalf("decode input: %v", err)
	}
	outputs := make([]oracleOutput, 0, len(inputs))
	for _, input := range inputs {
		fileName := tspath.RootedFilePathFromNormalized(input.FileName)
		opts := ast.SourceFileParseOptions{
			FileName: fileName,
			PathKey:  tspath.CaseSensitive.PathKey(fileName.AsPath()),
			ExternalModuleIndicatorOptions: ast.ExternalModuleIndicatorOptions{
				Force: input.Force,
				JSX:   input.JSX,
			},
		}
		source := parser.ParseSourceFile(opts, input.Text, core.ScriptKind(input.ScriptKind))
		outputs = append(outputs, buildOutput(source))
	}
	if err := json.NewEncoder(os.Stdout).Encode(outputs); err != nil {
		fatalf("encode output: %v", err)
	}
}

func buildOutput(source *ast.SourceFile) oracleOutput {
	result := oracleOutput{
		Kind:                        int(source.Kind),
		Pos:                         source.Pos(),
		End:                         source.End(),
		Flags:                       uint32(source.Flags),
		NodeCount:                   source.NodeCount,
		TextCount:                   source.TextCount,
		IdentifierCount:             source.IdentifierCount,
		IsDeclarationFile:           source.IsDeclarationFile,
		ScriptKind:                  int(source.ScriptKind),
		LanguageVariant:             int(source.LanguageVariant),
		StatementsPos:               -1,
		StatementsEnd:               -1,
		UsesUriStyleNodeCoreModules: int(source.UsesUriStyleNodeCoreModules),
		CommentDirectives:           buildDirectives(source.CommentDirectives),
		Pragmas:                     buildPragmas(source.Pragmas),
		ReferencedFiles:             buildFileReferences(source.ReferencedFiles),
		TypeReferenceDirectives:     buildFileReferences(source.TypeReferenceDirectives),
		LibReferenceDirectives:      buildFileReferences(source.LibReferenceDirectives),
		Diagnostics:                 buildDiagnostics(source.Diagnostics()),
		JSDiagnostics:               buildDiagnostics(source.JSDiagnostics()),
		JSDocDiagnostics:            buildDiagnostics(source.JSDocDiagnostics()),
	}
	if source.Statements != nil {
		result.StatementsPos = source.Statements.Pos()
		result.StatementsEnd = source.Statements.End()
		result.StatementCount = len(source.Statements.Nodes)
	}
	if source.EndOfFileToken != nil {
		info := buildNode(source.EndOfFileToken.AsNode())
		info.Depth = 0
		result.Eof = &info
	}
	if source.ExternalModuleIndicator != nil {
		info := buildNode(source.ExternalModuleIndicator)
		result.ExternalModuleIndicator = &info
	}
	if source.CommonJSModuleIndicator != nil {
		info := buildNode(source.CommonJSModuleIndicator)
		result.CommonJSModuleIndicator = &info
	}
	if source.CheckJsDirective != nil {
		result.CheckJsDirective = &oracleCheckJs{
			Enabled:            source.CheckJsDirective.Enabled,
			Pos:                source.CheckJsDirective.Range.TextRange.Pos(),
			End:                source.CheckJsDirective.Range.TextRange.End(),
			Kind:               int(source.CheckJsDirective.Range.Kind),
			HasTrailingNewLine: source.CheckJsDirective.Range.HasTrailingNewLine,
		}
	}
	result.Nodes = make([]oracleNode, 0, 16)
	walk(source.AsNode(), 0, &result.Nodes)
	return result
}

func buildNode(node *ast.Node) oracleNode {
	result := oracleNode{
		Kind:  int(node.Kind),
		Pos:   node.Pos(),
		End:   node.End(),
		Flags: uint32(node.Flags),
	}
	if literal := node.LiteralLikeData(); literal != nil {
		result.Text = literal.Text
		result.TokenFlags = int(literal.TokenFlags)
	}
	if template := node.TemplateLiteralLikeData(); template != nil {
		result.RawText = template.RawText
		result.TemplateFlags = int(template.TemplateFlags)
	}
	switch node.Kind {
	case ast.KindIdentifier, ast.KindPrivateIdentifier, ast.KindMetaProperty,
		ast.KindJsxNamespacedName, ast.KindJSDocText, ast.KindJSDocLink,
		ast.KindJSDocLinkCode, ast.KindJSDocLinkPlain:
		result.Text = node.Text()
	}
	return result
}

func walk(node *ast.Node, depth int, nodes *[]oracleNode) {
	info := buildNode(node)
	info.Depth = depth
	*nodes = append(*nodes, info)
	node.ForEachChild(func(child *ast.Node) bool {
		walk(child, depth+1, nodes)
		return false
	})
}

func buildDirectives(items []ast.CommentDirective) []oracleDirective {
	if items == nil {
		return nil
	}
	result := make([]oracleDirective, 0, len(items))
	for _, item := range items {
		result = append(result, oracleDirective{
			Pos:  item.Loc.Pos(),
			End:  item.Loc.End(),
			Kind: int(item.Kind),
		})
	}
	return result
}

func buildPragmas(items []ast.Pragma) []oraclePragma {
	if items == nil {
		return nil
	}
	result := make([]oraclePragma, 0, len(items))
	for _, item := range items {
		pragma := oraclePragma{
			Pos:                item.CommentRange.TextRange.Pos(),
			End:                item.CommentRange.TextRange.End(),
			Kind:               int(item.CommentRange.Kind),
			HasTrailingNewLine: item.CommentRange.HasTrailingNewLine,
			Name:               item.Name,
		}
		if item.Args != nil {
			pragma.Args = make(map[string]oraclePragmaArg, len(item.Args))
			keys := make([]string, 0, len(item.Args))
			for key := range item.Args {
				keys = append(keys, key)
			}
			sort.Strings(keys)
			for _, key := range keys {
				arg := item.Args[key]
				pragma.Args[key] = oraclePragmaArg{
					Pos:   arg.TextRange.Pos(),
					End:   arg.TextRange.End(),
					Name:  arg.Name,
					Value: arg.Value,
				}
			}
		}
		result = append(result, pragma)
	}
	return result
}

func buildFileReferences(items []*ast.FileReference) []oracleFileReference {
	if items == nil {
		return nil
	}
	result := make([]oracleFileReference, 0, len(items))
	for _, item := range items {
		result = append(result, oracleFileReference{
			Pos:            item.TextRange.Pos(),
			End:            item.TextRange.End(),
			FileName:       item.FileName,
			ResolutionMode: int(item.ResolutionMode),
			Preserve:       item.Preserve,
		})
	}
	return result
}

func buildDiagnostics(items []*ast.Diagnostic) []oracleDiagnostic {
	if items == nil {
		return nil
	}
	result := make([]oracleDiagnostic, 0, len(items))
	for _, item := range items {
		var file *string
		if item.File() != nil {
			name := item.File().FileName().AsString()
			file = &name
		}
		result = append(result, oracleDiagnostic{
			Code:        int(item.Code()),
			Category:    int(item.Category()),
			Pos:         item.Pos(),
			End:         item.End(),
			Source:      item.Source(),
			MessageKey:  string(item.MessageKey()),
			MessageArgs: item.MessageArgs(),
			File:        file,
		})
	}
	return result
}

func fatalf(format string, args ...any) {
	fmt.Fprintf(os.Stderr, "upstream-parsesource-oracle: "+format+"\n", args...)
	os.Exit(2)
}

""";

    internal static string ResolveUpstreamInternal(string[] args)
    {
        string? internalDirectory = null;
        for (int index = 0; index < args.Length; index++)
        {
            if (args[index] == "--upstream" && index + 1 < args.Length)
            {
                internalDirectory = args[++index];
            }
            else
            {
                throw new ArgumentException($"Unknown argument '{args[index]}'. Usage: --upstream <tsc/internal>");
            }
        }

        internalDirectory ??= Path.Combine(Directory.GetCurrentDirectory(), ".reference", "TypeScript", "tsc", "internal");
        internalDirectory = Path.GetFullPath(internalDirectory);
        string parserPath = Path.Combine(internalDirectory, "parser", "parser.go");
        if (!File.Exists(parserPath))
        {
            throw new FileNotFoundException($"Upstream parser not found: {parserPath}");
        }

        return internalDirectory;
    }

    internal static async Task<string[]> RunAsync(
        IReadOnlyList<OracleFixture> fixtures,
        string upstreamInternal,
        CancellationToken cancellationToken)
    {
        string tscRoot = Path.GetDirectoryName(upstreamInternal)
            ?? throw new InvalidOperationException("Could not resolve the upstream tsc module root.");
        string goExecutable = ResolveGo1274Executable();
        string temporaryDirectory = Path.Combine(
            Path.GetTempPath(),
            "tscs-parsesource-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
        Directory.CreateDirectory(temporaryDirectory);
        try
        {
            var utf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
            string moduleRoot = tscRoot.Replace('\\', '/');
            string goMod =
                "module github.com/microsoft/TypeScript/tsc/oracleprobe\n\n" +
                "go 1.27\n\n" +
                "require github.com/microsoft/TypeScript/tsc v0.0.0\n\n" +
                $"replace github.com/microsoft/TypeScript/tsc => {moduleRoot}\n";
            await File.WriteAllTextAsync(Path.Combine(temporaryDirectory, "go.mod"), goMod, utf8, cancellationToken);
            await File.WriteAllTextAsync(Path.Combine(temporaryDirectory, "main.go"), GoProgram, utf8, cancellationToken);

            string input = JsonSerializer.Serialize(
                fixtures.Select(fixture => new
                {
                    text = fixture.Text,
                    scriptKind = fixture.ScriptKind,
                    fileName = fixture.FileName,
                    force = fixture.Force,
                    jsx = fixture.Jsx,
                }).ToArray());

            var startInfo = new ProcessStartInfo
            {
                FileName = goExecutable,
                WorkingDirectory = temporaryDirectory,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            startInfo.ArgumentList.Add("run");
            startInfo.ArgumentList.Add("-mod=mod");
            startInfo.ArgumentList.Add(".");
            startInfo.Environment["GOTOOLCHAIN"] = "local";
            startInfo.Environment["GOWORK"] = "off";
            startInfo.Environment["GOPROXY"] = "off";
            startInfo.Environment["GOSUMDB"] = "off";

            using Process process = Process.Start(startInfo)
                ?? throw new InvalidOperationException("Could not start the upstream Go oracle.");
            Task<string> stderrTask = process.StandardError.ReadToEndAsync(cancellationToken);
            await process.StandardInput.WriteAsync(input.AsMemory(), cancellationToken);
            process.StandardInput.Close();
            string stdout = await process.StandardOutput.ReadToEndAsync(cancellationToken);
            await process.WaitForExitAsync(cancellationToken);
            string stderr = await stderrTask;
            if (process.ExitCode != 0)
            {
                throw new InvalidOperationException(
                    $"Upstream Go source-file oracle failed with exit code {process.ExitCode}:{Environment.NewLine}{stderr}");
            }

            var results = new List<string>();
            using JsonDocument document = JsonDocument.Parse(stdout);
            if (document.RootElement.ValueKind != JsonValueKind.Array ||
                document.RootElement.GetArrayLength() != fixtures.Count)
            {
                throw new InvalidDataException("The upstream Go oracle returned an unexpected result count.");
            }

            foreach (JsonElement element in document.RootElement.EnumerateArray())
            {
                results.Add(element.GetRawText());
            }

            return results.ToArray();
        }
        finally
        {
            Directory.Delete(temporaryDirectory, recursive: true);
        }
    }

    private static string ResolveGo1274Executable()
    {
        string? configured = Environment.GetEnvironmentVariable("TSCS_GO1274");
        if (!string.IsNullOrEmpty(configured) && File.Exists(configured))
        {
            return configured;
        }

        string goOs = OperatingSystem.IsWindows() ? "windows" : OperatingSystem.IsMacOS() ? "darwin" : "linux";
        string goArch = RuntimeInformation.ProcessArchitecture switch
        {
            Architecture.X64 => "amd64",
            Architecture.Arm64 => "arm64",
            Architecture.X86 => "386",
            Architecture.Arm => "arm",
            _ => RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant(),
        };
        string executableName = OperatingSystem.IsWindows() ? "go.exe" : "go";
        string toolchainRelative = Path.Combine(
            "golang.org",
            $"toolchain@v0.0.1-go1.27.4.{goOs}-{goArch}",
            "bin",
            executableName);
        var moduleCaches = new List<string>();
        string? configuredCache = Environment.GetEnvironmentVariable("GOMODCACHE");
        if (!string.IsNullOrEmpty(configuredCache))
        {
            moduleCaches.Add(configuredCache);
        }

        string? goPath = Environment.GetEnvironmentVariable("GOPATH");
        if (!string.IsNullOrEmpty(goPath))
        {
            foreach (string root in goPath.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            {
                moduleCaches.Add(Path.Combine(root, "pkg", "mod"));
            }
        }

        string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrEmpty(userProfile))
        {
            moduleCaches.Add(Path.Combine(userProfile, "go", "pkg", "mod"));
        }

        foreach (string cache in moduleCaches)
        {
            string candidate = Path.Combine(cache, toolchainRelative);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return "go";
    }
}
