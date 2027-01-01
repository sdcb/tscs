// Apache-2.0 modifications: grants the parse-corpus differential probe access
// to the internal parser and AST contracts used by its verification entry point.

using System.Runtime.CompilerServices;

[assembly: InternalsVisibleTo("ParseCorpusProbe")]
