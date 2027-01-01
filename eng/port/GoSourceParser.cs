// Licensed under the Apache License, Version 2.0.
// Original migration tooling; this file does not port an upstream function.

using System.Buffers;
using System.Globalization;
using System.Text;

namespace TypeScriptCS.Eng.Port;

internal sealed record ParsedGoFile(
    string PackageName,
    List<string> Imports,
    List<ParsedFunction> Functions,
    string? BuildConstraint,
    bool BuildIgnored,
    bool Generated);

internal sealed record ParsedFunction(
    string Name,
    string? Receiver,
    string Kind,
    int Line,
    bool Exported);

internal static class GoSourceParser
{
    private const string GeneratedPrefix = "// Code generated ";
    private const string GeneratedSuffix = " DO NOT EDIT.";

    public static ParsedGoFile Parse(string source)
    {
        var tokens = GoLexer.Lex(source);
        if (tokens.Count == 0)
        {
            throw new FormatException("Go source is empty.");
        }

        var packageIndex = SkipSemicolons(tokens, 0);
        if (packageIndex >= tokens.Count || tokens[packageIndex].Text != "package")
        {
            throw new FormatException("Go source has no package clause.");
        }

        var nameIndex = packageIndex + 1;
        if (nameIndex >= tokens.Count || !IsIdentifier(tokens[nameIndex]))
        {
            throw new FormatException("Go package clause has no package name.");
        }

        var packageName = tokens[nameIndex].Text;
        var packageLine = tokens[packageIndex].Line;
        var imports = ParseImports(tokens, nameIndex + 1);
        var functions = ParseFunctions(tokens);
        var header = ParseHeader(source, packageLine);

        return new ParsedGoFile(
            packageName,
            imports,
            functions,
            header.BuildConstraint,
            header.BuildIgnored,
            header.Generated);
    }

    private static List<string> ParseImports(List<GoToken> tokens, int startIndex)
    {
        var imports = new List<string>();
        var index = SkipSemicolons(tokens, startIndex);

        while (index < tokens.Count && tokens[index].Text == "import")
        {
            index = SkipSemicolons(tokens, index + 1);
            if (index >= tokens.Count)
            {
                break;
            }

            var token = tokens[index];
            if (token.Kind == GoTokenKind.String)
            {
                imports.Add(UnquoteGoString(token.Text));
                index++;
            }
            else if (token.Text == "(")
            {
                index++;
                var depth = 1;
                while (index < tokens.Count && depth > 0)
                {
                    var current = tokens[index];
                    if (current.Text == "(")
                    {
                        depth++;
                    }
                    else if (current.Text == ")")
                    {
                        depth--;
                    }
                    else if (depth == 1 && current.Kind == GoTokenKind.String)
                    {
                        imports.Add(UnquoteGoString(current.Text));
                    }

                    index++;
                }

                if (depth != 0)
                {
                    throw new FormatException("Unterminated Go import block.");
                }
            }
            else
            {
                if (token.Text == "." || IsIdentifier(token))
                {
                    index++;
                }

                if (index >= tokens.Count || tokens[index].Kind != GoTokenKind.String)
                {
                    throw new FormatException("Malformed Go import declaration.");
                }

                imports.Add(UnquoteGoString(tokens[index].Text));
                index++;
            }

            index = SkipSemicolons(tokens, index);
        }

        return imports;
    }

    private static List<ParsedFunction> ParseFunctions(List<GoToken> tokens)
    {
        var functions = new List<ParsedFunction>();
        var braceDepth = 0;
        var parenDepth = 0;
        var bracketDepth = 0;
        var expectDeclaration = true;

        for (var index = 0; index < tokens.Count; index++)
        {
            var token = tokens[index];
            var atTopLevel = braceDepth == 0 && parenDepth == 0 && bracketDepth == 0;

            if (token.Kind == GoTokenKind.Semicolon)
            {
                if (atTopLevel)
                {
                    expectDeclaration = true;
                }

                continue;
            }

            if (atTopLevel && expectDeclaration)
            {
                expectDeclaration = false;
                if (token.Kind == GoTokenKind.Identifier && token.Text == "func")
                {
                    var parsed = TryParseFunction(tokens, index);
                    if (parsed is not null)
                    {
                        functions.Add(parsed);
                    }
                }
            }

            switch (token.Text)
            {
                case "{":
                    braceDepth++;
                    break;
                case "}":
                    if (braceDepth > 0)
                    {
                        braceDepth--;
                    }

                    break;
                case "(":
                    parenDepth++;
                    break;
                case ")":
                    if (parenDepth > 0)
                    {
                        parenDepth--;
                    }

                    break;
                case "[":
                    bracketDepth++;
                    break;
                case "]":
                    if (bracketDepth > 0)
                    {
                        bracketDepth--;
                    }

                    break;
            }
        }

        return functions;
    }

    private static ParsedFunction? TryParseFunction(List<GoToken> tokens, int funcIndex)
    {
        var index = funcIndex + 1;
        if (index >= tokens.Count)
        {
            return null;
        }

        string? receiver = null;
        if (tokens[index].Text == "(")
        {
            var receiverStart = index + 1;
            var depth = 0;
            var closeIndex = -1;
            for (var cursor = index; cursor < tokens.Count; cursor++)
            {
                if (tokens[cursor].Text == "(")
                {
                    depth++;
                }
                else if (tokens[cursor].Text == ")")
                {
                    depth--;
                    if (depth == 0)
                    {
                        closeIndex = cursor;
                        break;
                    }
                }
            }

            if (closeIndex < 0 || closeIndex == receiverStart)
            {
                return null;
            }

            receiver = FormatReceiver(tokens, receiverStart, closeIndex);
            index = closeIndex + 1;
        }

        if (index >= tokens.Count || !IsIdentifier(tokens[index]))
        {
            return null;
        }

        var name = tokens[index].Text;
        var kind = receiver is null ? "function" : "method";
        return new ParsedFunction(name, receiver, kind, tokens[funcIndex].Line, IsExported(name));
    }

    private static string FormatReceiver(List<GoToken> tokens, int start, int end)
    {
        while (end > start)
        {
            var trailing = tokens[end - 1];
            if (trailing.Kind == GoTokenKind.Semicolon || trailing.Text == ",")
            {
                end--;
            }
            else
            {
                break;
            }
        }

        var builder = new StringBuilder();
        GoToken? previous = null;
        for (var index = start; index < end; index++)
        {
            var token = tokens[index];
            if (token.Kind == GoTokenKind.Semicolon)
            {
                continue;
            }

            if (previous is not null && NeedsSpace(previous.Value, token))
            {
                builder.Append(' ');
            }

            builder.Append(token.Text);
            previous = token;
        }

        return builder.ToString();
    }

    private static bool NeedsSpace(GoToken previous, GoToken current)
    {
        if (previous.Text == "," && current.Text != "]")
        {
            return true;
        }

        var previousWord = previous.Kind == GoTokenKind.Identifier;
        var currentWord = current.Kind == GoTokenKind.Identifier;
        if (previousWord && currentWord)
        {
            return true;
        }

        return previousWord && current.Text == "*";
    }

    private static HeaderInfo ParseHeader(string source, int packageLine)
    {
        string? buildConstraint = null;
        var generated = false;
        var line = 1;
        var lineStart = 0;

        while (lineStart <= source.Length && line < packageLine)
        {
            var newline = source.IndexOf('\n', lineStart);
            var lineEnd = newline >= 0 ? newline : source.Length;
            var length = lineEnd - lineStart;
            if (length > 0 && source[lineEnd - 1] == '\r')
            {
                length--;
            }

            var text = source.AsSpan(lineStart, length);
            if (text.StartsWith("//go:build ", StringComparison.Ordinal))
            {
                var condition = text[10..].Trim().ToString();
                if (condition.Length > 0)
                {
                    buildConstraint ??= condition;
                }
            }
            else if (text.StartsWith("// +build ", StringComparison.Ordinal))
            {
                var condition = text[9..].Trim().ToString();
                if (condition.Length > 0)
                {
                    buildConstraint ??= condition;
                }
            }

            if (text.Length > GeneratedPrefix.Length + GeneratedSuffix.Length
                && text.StartsWith(GeneratedPrefix, StringComparison.Ordinal)
                && text.EndsWith(GeneratedSuffix, StringComparison.Ordinal))
            {
                generated = true;
            }

            if (newline < 0)
            {
                break;
            }

            lineStart = newline + 1;
            line++;
        }

        return new HeaderInfo(
            buildConstraint,
            string.Equals(buildConstraint, "ignore", StringComparison.Ordinal),
            generated);
    }

    private static int SkipSemicolons(List<GoToken> tokens, int index)
    {
        while (index < tokens.Count && tokens[index].Kind == GoTokenKind.Semicolon)
        {
            index++;
        }

        return index;
    }

    private static bool IsIdentifier(GoToken token) =>
        token.Kind == GoTokenKind.Identifier && !GoKeywords.Contains(token.Text);

    private static bool IsExported(string name)
    {
        if (Rune.DecodeFromUtf16(name.AsSpan(), out var rune, out _) != OperationStatus.Done)
        {
            return false;
        }

        var category = Rune.GetUnicodeCategory(rune);
        return category is UnicodeCategory.UppercaseLetter or UnicodeCategory.TitlecaseLetter;
    }

    private static string UnquoteGoString(string literal)
    {
        if (literal.Length < 2)
        {
            throw new FormatException("Malformed Go string literal.");
        }

        if (literal[0] == '`' && literal[^1] == '`')
        {
            return literal[1..^1].Replace("\r", "", StringComparison.Ordinal);
        }

        if (literal[0] != '"' || literal[^1] != '"')
        {
            throw new FormatException("Malformed Go import string literal.");
        }

        var builder = new StringBuilder(literal.Length - 2);
        for (var index = 1; index < literal.Length - 1; index++)
        {
            var current = literal[index];
            if (current != '\\')
            {
                builder.Append(current);
                continue;
            }

            index++;
            if (index >= literal.Length - 1)
            {
                throw new FormatException("Incomplete escape in Go string literal.");
            }

            current = literal[index];
            switch (current)
            {
                case 'a': builder.Append('\a'); break;
                case 'b': builder.Append('\b'); break;
                case 'f': builder.Append('\f'); break;
                case 'n': builder.Append('\n'); break;
                case 'r': builder.Append('\r'); break;
                case 't': builder.Append('\t'); break;
                case 'v': builder.Append('\v'); break;
                case '\\': builder.Append('\\'); break;
                case '\"': builder.Append('"'); break;
                case 'x':
                    builder.Append((char)ParseDigits(literal, ref index, 2, 16));
                    break;
                case 'u':
                case 'U':
                    var digits = current == 'u' ? 4 : 8;
                    var scalar = ParseDigits(literal, ref index, digits, 16);
                    if (!Rune.IsValid(scalar))
                    {
                        throw new FormatException("Invalid Unicode escape in Go string literal.");
                    }

                    builder.Append(new Rune(scalar).ToString());
                    break;
                default:
                    if (current is >= '0' and <= '7')
                    {
                        index--;
                        builder.Append((char)ParseDigits(literal, ref index, 3, 8));
                    }
                    else
                    {
                        throw new FormatException("Invalid escape in Go string literal.");
                    }

                    break;
            }
        }

        return builder.ToString();
    }

    private static int ParseDigits(string literal, ref int index, int count, int numberBase)
    {
        if (index + count >= literal.Length)
        {
            throw new FormatException("Incomplete numeric escape in Go string literal.");
        }

        var start = index + 1;
        var value = 0;
        for (var offset = 0; offset < count; offset++)
        {
            var character = literal[start + offset];
            var digit = character switch
            {
                >= '0' and <= '9' => character - '0',
                >= 'a' and <= 'f' => character - 'a' + 10,
                >= 'A' and <= 'F' => character - 'A' + 10,
                _ => -1,
            };

            if (digit < 0 || digit >= numberBase)
            {
                throw new FormatException("Invalid numeric escape in Go string literal.");
            }

            value = (value * numberBase) + digit;
        }

        index = start + count - 1;
        return value;
    }

    private sealed record HeaderInfo(string? BuildConstraint, bool BuildIgnored, bool Generated);

    internal static readonly HashSet<string> GoKeywords = new(StringComparer.Ordinal)
    {
        "break", "default", "func", "interface", "select",
        "case", "defer", "go", "map", "struct",
        "chan", "else", "goto", "package", "switch",
        "const", "fallthrough", "if", "range", "type",
        "continue", "for", "import", "return", "var",
    };
}

internal enum GoTokenKind
{
    Identifier,
    String,
    Number,
    Punct,
    Semicolon,
}

internal readonly record struct GoToken(GoTokenKind Kind, string Text, int Line);

internal sealed class GoLexer
{
    private static readonly string[] ThreeCharacterOperators = ["...", "<<=", ">>=", "&^="];
    private static readonly string[] TwoCharacterOperators =
    [
        "&&", "||", "<-", "++", "--", "==", "!=", "<=", ">=", ":=",
        "+=", "-=", "*=", "/=", "%=", "&=", "|=", "^=", "<<", ">>", "&^",
    ];
    private static readonly HashSet<string> StatementKeywords = new(StringComparer.Ordinal)
    {
        "break", "continue", "fallthrough", "return",
    };

    private readonly string _source;
    private readonly List<GoToken> _tokens = [];
    private int _position;
    private int _line = 1;
    private bool _canInsertSemicolon;

    private GoLexer(string source)
    {
        _source = source;
    }

    public static List<GoToken> Lex(string source) => new GoLexer(source).LexCore();

    private List<GoToken> LexCore()
    {
        while (_position < _source.Length)
        {
            var current = _source[_position];
            if (current == ' ' || current == '\t' || current == '\r' || (_position == 0 && current == '\uFEFF'))
            {
                _position++;
                continue;
            }

            if (current == '\n')
            {
                InsertSemicolonAtNewline();
                _line++;
                _position++;
                continue;
            }

            if (current == '/' && Peek(1) == '/')
            {
                SkipLineComment();
                continue;
            }

            if (current == '/' && Peek(1) == '*')
            {
                SkipBlockComment();
                continue;
            }

            if (TryReadRune(out var rune) && (rune.Value == '_' || Rune.IsLetter(rune)))
            {
                ReadIdentifier();
                continue;
            }

            if (IsAsciiDigit(current))
            {
                ReadNumber();
                continue;
            }

            if (current == '\'')
            {
                ReadQuotedLiteral('\'', GoTokenKind.Number);
                continue;
            }

            if (current == '"')
            {
                ReadInterpretedString();
                continue;
            }

            if (current == '`')
            {
                ReadRawString();
                continue;
            }

            ReadOperator();
        }

        if (_canInsertSemicolon)
        {
            _tokens.Add(new GoToken(GoTokenKind.Semicolon, ";", _line));
            _canInsertSemicolon = false;
        }

        return _tokens;
    }

    private void InsertSemicolonAtNewline()
    {
        if (_canInsertSemicolon)
        {
            _tokens.Add(new GoToken(GoTokenKind.Semicolon, ";", _line));
            _canInsertSemicolon = false;
        }
    }

    private void SkipLineComment()
    {
        _position += 2;
        while (_position < _source.Length && _source[_position] != '\n')
        {
            _position++;
        }
    }

    private void SkipBlockComment()
    {
        var startLine = _line;
        _position += 2;
        var sawNewline = false;
        while (_position < _source.Length)
        {
            if (_source[_position] == '*' && Peek(1) == '/')
            {
                _position += 2;
                if (sawNewline && _canInsertSemicolon)
                {
                    _tokens.Add(new GoToken(GoTokenKind.Semicolon, ";", startLine));
                    _canInsertSemicolon = false;
                }

                return;
            }

            if (_source[_position] == '\n')
            {
                sawNewline = true;
                _line++;
            }

            _position++;
        }

        throw new FormatException($"Unterminated block comment at line {startLine}.");
    }

    private void ReadIdentifier()
    {
        var start = _position;
        var startLine = _line;
        AdvanceRune();
        while (_position < _source.Length && TryReadRune(out var rune)
            && (rune.Value == '_' || Rune.IsLetter(rune) || Rune.IsDigit(rune)))
        {
            AdvanceRune();
        }

        var text = _source[start.._position];
        var isKeyword = GoSourceParser.GoKeywords.Contains(text);
        var canEnd = !isKeyword || StatementKeywords.Contains(text);
        AddToken(GoTokenKind.Identifier, text, startLine, canEnd);
    }

    private void ReadNumber()
    {
        var start = _position;
        var startLine = _line;
        _position++;
        while (_position < _source.Length)
        {
            var current = _source[_position];
            if (char.IsAsciiLetterOrDigit(current) || current == '_')
            {
                _position++;
                continue;
            }

            if (current == '.')
            {
                _position++;
                continue;
            }

            if ((current == '+' || current == '-') && _position > start)
            {
                var previous = _source[_position - 1];
                if (previous is 'e' or 'E' or 'p' or 'P')
                {
                    _position++;
                    continue;
                }
            }

            break;
        }

        AddToken(GoTokenKind.Number, _source[start.._position], startLine, canEnd: true);
    }

    private void ReadQuotedLiteral(char quote, GoTokenKind kind)
    {
        var start = _position;
        var startLine = _line;
        _position++;
        while (_position < _source.Length)
        {
            var current = _source[_position];
            if (current == '\n' || current == '\r')
            {
                throw new FormatException($"Unterminated literal at line {startLine}.");
            }

            if (current == '\\')
            {
                _position += 2;
                continue;
            }

            _position++;
            if (current == quote)
            {
                AddToken(kind, _source[start.._position], startLine, canEnd: true);
                return;
            }
        }

        throw new FormatException($"Unterminated literal at line {startLine}.");
    }

    private void ReadInterpretedString() =>
        ReadQuotedLiteral('"', GoTokenKind.String);

    private void ReadRawString()
    {
        var start = _position;
        var startLine = _line;
        _position++;
        while (_position < _source.Length)
        {
            var current = _source[_position];
            if (current == '\n')
            {
                _line++;
            }

            _position++;
            if (current == '`')
            {
                AddToken(GoTokenKind.String, _source[start.._position], startLine, canEnd: true);
                return;
            }
        }

        throw new FormatException($"Unterminated raw string at line {startLine}.");
    }

    private void ReadOperator()
    {
        var start = _position;
        var startLine = _line;
        string? matched = null;
        if (_position + 3 <= _source.Length)
        {
            var candidate = _source.Substring(_position, 3);
            if (ThreeCharacterOperators.Contains(candidate, StringComparer.Ordinal))
            {
                matched = candidate;
            }
        }

        if (matched is null && _position + 2 <= _source.Length)
        {
            var candidate = _source.Substring(_position, 2);
            if (TwoCharacterOperators.Contains(candidate, StringComparer.Ordinal))
            {
                matched = candidate;
            }
        }

        matched ??= _source[_position].ToString();
        _position += matched.Length;
        if (matched == ";")
        {
            AddToken(GoTokenKind.Semicolon, matched, startLine, canEnd: false);
            return;
        }

        var canEnd = matched is ")" or "]" or "}" or "++" or "--";
        AddToken(GoTokenKind.Punct, matched, startLine, canEnd);
    }

    private void AddToken(GoTokenKind kind, string text, int line, bool canEnd)
    {
        _tokens.Add(new GoToken(kind, text, line));
        _canInsertSemicolon = canEnd;
    }

    private char Peek(int offset) =>
        _position + offset < _source.Length ? _source[_position + offset] : '\0';

    private bool TryReadRune(out Rune rune)
    {
        var status = Rune.DecodeFromUtf16(_source.AsSpan(_position), out rune, out _);
        return status == OperationStatus.Done;
    }

    private void AdvanceRune()
    {
        if (Rune.DecodeFromUtf16(_source.AsSpan(_position), out _, out var consumed) == OperationStatus.Done)
        {
            _position += consumed;
        }
        else
        {
            _position++;
        }
    }

    private static bool IsAsciiDigit(char value) => value is >= '0' and <= '9';

}
