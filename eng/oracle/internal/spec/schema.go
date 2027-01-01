// Apache-2.0 modifications: original differential-test schema for the locked
// microsoft/TypeScript Go oracle. No upstream implementation is copied here.
package spec

const (
	SchemaVersion = 1
	OffsetUnit    = "utf8-byte"
)

// Options records the inputs that affect a raw Scanner.Scan() sequence.
type Options struct {
	Variant    string `json:"variant"`
	Target     string `json:"target"`
	SkipTrivia bool   `json:"skipTrivia"`
}

// Diagnostic is the stable, locale-independent part of an onError callback.
type Diagnostic struct {
	Code   int `json:"code"`
	Pos    int `json:"pos"`
	Length int `json:"length"`
}

// Token mirrors the externally comparable state after one Scanner.Scan call.
// Pos and End are UTF-8 byte offsets. Hex fields preserve non-UTF-8 input bytes.
type Token struct {
	Index       int          `json:"index"`
	FullStart   int          `json:"fullStart"`
	Pos         int          `json:"pos"`
	End         int          `json:"end"`
	Kind        int          `json:"kind"`
	KindName    string       `json:"kindName"`
	Flags       int          `json:"flags"`
	Text        string       `json:"text"`
	TextHex     string       `json:"textHex"`
	Value       string       `json:"value"`
	ValueHex    string       `json:"valueHex"`
	Diagnostics []Diagnostic `json:"diagnostics"`
}

// ScannerDocument is the canonical output of scanner-oracle for one input.
type ScannerDocument struct {
	SchemaVersion int     `json:"schemaVersion"`
	OffsetUnit    string  `json:"offsetUnit"`
	InputName     string  `json:"inputName"`
	InputSha256   string  `json:"inputSha256"`
	Options       Options `json:"options"`
	Tokens        []Token `json:"tokens"`
}

// ParserOptions records the inputs that select parser behavior.
type ParserOptions struct {
	ScriptKind      string `json:"scriptKind"`
	LanguageVariant string `json:"languageVariant"`
	FileName        string `json:"fileName"`
}

// ParserNode is a deterministic pre-order view of the source-file AST.
// Children follow ast.Node.ForEachChild order. Pos and End are UTF-8 byte
// offsets. Optional fields are omitted when the Go node has no such payload.
type ParserNode struct {
	Kind                          int          `json:"kind"`
	KindName                      string       `json:"kindName"`
	Pos                           int          `json:"pos"`
	End                           int          `json:"end"`
	Flags                         int          `json:"flags"`
	ModifierFlags                 int          `json:"modifierFlags,omitempty"`
	TokenFlags                    int          `json:"tokenFlags,omitempty"`
	TemplateFlags                 int          `json:"templateFlags,omitempty"`
	Text                          *string      `json:"text,omitempty"`
	TextHex                       *string      `json:"textHex,omitempty"`
	RawText                       *string      `json:"rawText,omitempty"`
	RawTextHex                    *string      `json:"rawTextHex,omitempty"`
	OperatorKind                  int          `json:"operatorKind,omitempty"`
	OperatorKindName              string       `json:"operatorKindName,omitempty"`
	ContainsOnlyTriviaWhiteSpaces *bool        `json:"containsOnlyTriviaWhiteSpaces,omitempty"`
	Children                      []ParserNode `json:"children"`
}

// ParserDiagnostic is the stable, English-default view of one parse diagnostic.
type ParserDiagnostic struct {
	Code         int    `json:"code"`
	Category     int    `json:"category"`
	CategoryName string `json:"categoryName"`
	Pos          int    `json:"pos"`
	End          int    `json:"end"`
	Message      string `json:"message"`
}

// ParserDocument is the canonical output of parser-oracle for one input.
type ParserDocument struct {
	SchemaVersion int                `json:"schemaVersion"`
	OffsetUnit    string             `json:"offsetUnit"`
	InputName     string             `json:"inputName"`
	InputSha256   string             `json:"inputSha256"`
	Options       ParserOptions      `json:"options"`
	SourceFile    ParserNode         `json:"sourceFile"`
	Diagnostics   []ParserDiagnostic `json:"diagnostics"`
}

// InputFile records a generated CLI input without depending on its absolute path.
type InputFile struct {
	Path   string `json:"path"`
	Size   int    `json:"size"`
	Sha256 string `json:"sha256"`
}

// CLIFile records an exact emitted file plus a readable UTF-8 rendering.
type CLIFile struct {
	Path        string `json:"path"`
	Size        int    `json:"size"`
	Sha256      string `json:"sha256"`
	Text        string `json:"text"`
	BytesBase64 string `json:"bytesBase64"`
}

// CLIDocument is the canonical output of one tsc command-line case.
type CLIDocument struct {
	SchemaVersion int         `json:"schemaVersion"`
	Case          string      `json:"case"`
	Args          []string    `json:"args"`
	Inputs        []InputFile `json:"inputs"`
	ExitCode      int         `json:"exitCode"`
	Stdout        string      `json:"stdout"`
	StdoutSha256  string      `json:"stdoutSha256"`
	Stderr        string      `json:"stderr"`
	StderrSha256  string      `json:"stderrSha256"`
	Emitted       []CLIFile   `json:"emitted"`
}
