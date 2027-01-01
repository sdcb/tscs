// Apache-2.0 modifications for the TypeScriptCS port.
// Small, dependency-free lexer and parser for the generated Go option declarations.

using System.Globalization;
using System.Text;

namespace TypeScriptCS.Generators.Options;

internal enum GoTokenKind
{
    Identifier,
    String,
    RawString,
    Number,
    Punctuation,
    End,
}

internal readonly record struct GoToken(GoTokenKind Kind, string Text, int Position);

internal abstract record GoExpr;

internal sealed record GoLiteralExpr(object Value) : GoExpr;

internal sealed record GoSymbolExpr(string Name) : GoExpr;

internal sealed record GoAddressExpr(GoExpr Operand) : GoExpr;

internal sealed record GoFieldExpr(string Name, GoExpr Value);

internal sealed record GoCompositeExpr(string? TypeName, IReadOnlyList<GoFieldExpr> Fields) : GoExpr;

internal sealed record GoSliceExpr(IReadOnlyList<GoExpr> Items) : GoExpr;

internal sealed record GoMapEntryExpr(GoExpr Key, GoExpr Value);

internal sealed record GoMapExpr(IReadOnlyList<GoMapEntryExpr> Entries) : GoExpr;

internal sealed record GoCallExpr(string Name, IReadOnlyList<GoExpr> Args) : GoExpr;

internal sealed record GoVarDecl(string Name, GoExpr Value);

internal sealed class GoLexer
{
    private readonly string _source;
    private readonly List<GoToken> _tokens = [];
    private int _position;

    internal GoLexer(string source)
    {
        _source = source;
    }

    internal IReadOnlyList<GoToken> Lex()
    {
        while (_position < _source.Length)
        {
            var current = _source[_position];
            if (char.IsWhiteSpace(current))
            {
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

            if (current == '"')
            {
                LexQuotedString();
                continue;
            }

            if (current == '`')
            {
                LexRawString();
                continue;
            }

            if (IsIdentifierStart(current))
            {
                LexIdentifier();
                continue;
            }

            if (char.IsAsciiDigit(current))
            {
                LexNumber();
                continue;
            }

            _tokens.Add(new GoToken(GoTokenKind.Punctuation, current.ToString(), _position));
            _position++;
        }

        _tokens.Add(new GoToken(GoTokenKind.End, string.Empty, _position));
        return _tokens;
    }

    private char Peek(int offset)
    {
        var index = _position + offset;
        return index < _source.Length ? _source[index] : '\0';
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
        _position += 2;
        while (_position + 1 < _source.Length)
        {
            if (_source[_position] == '*' && _source[_position + 1] == '/')
            {
                _position += 2;
                return;
            }

            _position++;
        }

        throw new InvalidDataException("Unterminated Go block comment.");
    }

    private void LexQuotedString()
    {
        var start = _position++;
        while (_position < _source.Length)
        {
            var current = _source[_position++];
            if (current == '\\')
            {
                if (_position >= _source.Length)
                {
                    throw new InvalidDataException("Unterminated escape in Go string literal.");
                }

                _position++;
                continue;
            }

            if (current == '"')
            {
                _tokens.Add(new GoToken(GoTokenKind.String, _source[start.._position], start));
                return;
            }
        }

        throw new InvalidDataException("Unterminated Go string literal.");
    }

    private void LexRawString()
    {
        var start = _position++;
        while (_position < _source.Length)
        {
            if (_source[_position++] == '`')
            {
                _tokens.Add(new GoToken(GoTokenKind.RawString, _source[start.._position], start));
                return;
            }
        }

        throw new InvalidDataException("Unterminated Go raw string literal.");
    }

    private void LexIdentifier()
    {
        var start = _position++;
        while (_position < _source.Length && IsIdentifierPart(_source[_position]))
        {
            _position++;
        }

        _tokens.Add(new GoToken(GoTokenKind.Identifier, _source[start.._position], start));
    }

    private void LexNumber()
    {
        var start = _position++;
        while (_position < _source.Length &&
               (char.IsAsciiDigit(_source[_position]) || _source[_position] == '_'))
        {
            _position++;
        }

        _tokens.Add(new GoToken(GoTokenKind.Number, _source[start.._position], start));
    }

    private static bool IsIdentifierStart(char value) =>
        value == '_' || char.IsAsciiLetter(value);

    private static bool IsIdentifierPart(char value) =>
        value == '_' || char.IsAsciiLetterOrDigit(value);
}

internal sealed class GoDeclarationsParser
{
    private readonly IReadOnlyList<GoToken> _tokens;
    private int _index;

    internal GoDeclarationsParser(string source)
    {
        _tokens = new GoLexer(source).Lex();
    }

    internal IReadOnlyList<GoVarDecl> ParseTopLevelVars()
    {
        var declarations = new List<GoVarDecl>();
        var sawFirstVariable = false;
        while (Current.Kind != GoTokenKind.End)
        {
            if (Current.Kind == GoTokenKind.Identifier && Current.Text == "var")
            {
                sawFirstVariable = true;
                _index++;
                var name = ExpectAnyIdentifier();
                ExpectPunctuation("=");
                declarations.Add(new GoVarDecl(name, ParseExpr()));
                if (Current.Text == ";")
                {
                    _index++;
                }

                continue;
            }

            if (sawFirstVariable)
            {
                throw Error($"Expected 'var' at {Current.Position}.");
            }

            // Skip the generated file's package and import header before the first variable.
            _index++;
        }

        return declarations;
    }

    private GoExpr ParseExpr()
    {
        var token = Current;
        switch (token.Kind)
        {
            case GoTokenKind.String:
                _index++;
                return new GoLiteralExpr(GoStringDecoder.DecodeQuoted(token.Text));
            case GoTokenKind.RawString:
                _index++;
                return new GoLiteralExpr(GoStringDecoder.DecodeRaw(token.Text));
            case GoTokenKind.Number:
                _index++;
                return new GoLiteralExpr(long.Parse(
                    token.Text.Replace("_", string.Empty, StringComparison.Ordinal),
                    NumberStyles.None,
                    CultureInfo.InvariantCulture));
        }

        if (token.Kind == GoTokenKind.Punctuation)
        {
            if (token.Text == "&")
            {
                _index++;
                return new GoAddressExpr(ParseExpr());
            }

            if (token.Text == "-")
            {
                _index++;
                var numberToken = Current;
                if (numberToken.Kind != GoTokenKind.Number)
                {
                    throw Error($"Expected number after '-' at {token.Position}.");
                }

                _index++;
                return new GoLiteralExpr(-long.Parse(
                    numberToken.Text.Replace("_", string.Empty, StringComparison.Ordinal),
                    NumberStyles.None,
                    CultureInfo.InvariantCulture));
            }

            if (token.Text == "[")
            {
                return ParseSlice();
            }

            if (token.Text == "{")
            {
                return ParseCompositeFields(null);
            }

            if (token.Text == "(")
            {
                _index++;
                var inner = ParseExpr();
                ExpectPunctuation(")");
                return inner;
            }
        }

        if (token.Kind == GoTokenKind.Identifier && token.Text == "map" && Peek(1).Text == "[")
        {
            return ParseMap();
        }

        if (token.Kind != GoTokenKind.Identifier)
        {
            throw Error($"Unexpected token '{token.Text}' at {token.Position}.");
        }

        var name = ParseQualifiedIdentifier();
        if (Current.Text == "{")
        {
            return ParseCompositeFields(name);
        }

        if (Current.Text == "(")
        {
            return ParseCall(name);
        }

        if (name == "true")
        {
            return new GoLiteralExpr(true);
        }

        if (name == "false")
        {
            return new GoLiteralExpr(false);
        }

        if (name == "nil")
        {
            return new GoLiteralExpr(null!);
        }

        return new GoSymbolExpr(name);
    }

    private GoExpr ParseSlice()
    {
        ExpectPunctuation("[");
        ExpectPunctuation("]");
        SkipTypeUntilBrace();
        ExpectPunctuation("{");
        var items = new List<GoExpr>();
        while (Current.Text != "}")
        {
            items.Add(ParseExpr());
            ConsumeOptionalComma();
        }

        ExpectPunctuation("}");
        return new GoSliceExpr(items);
    }

    private GoExpr ParseMap()
    {
        ExpectIdentifier("map");
        SkipTypeUntilBrace();
        ExpectPunctuation("{");
        var entries = new List<GoMapEntryExpr>();
        while (Current.Text != "}")
        {
            var key = ParseExpr();
            ExpectPunctuation(":");
            var value = ParseExpr();
            entries.Add(new GoMapEntryExpr(key, value));
            ConsumeOptionalComma();
        }

        ExpectPunctuation("}");
        return new GoMapExpr(entries);
    }

    private GoCompositeExpr ParseCompositeFields(string? typeName)
    {
        ExpectPunctuation("{");
        var fields = new List<GoFieldExpr>();
        while (Current.Text != "}")
        {
            var fieldName = ExpectAnyIdentifier();
            ExpectPunctuation(":");
            var value = ParseExpr();
            fields.Add(new GoFieldExpr(fieldName, value));
            ConsumeOptionalComma();
        }

        ExpectPunctuation("}");
        return new GoCompositeExpr(typeName, fields);
    }

    private GoCallExpr ParseCall(string name)
    {
        ExpectPunctuation("(");
        var args = new List<GoExpr>();
        while (Current.Text != ")")
        {
            args.Add(ParseExpr());
            ConsumeOptionalComma();
        }

        ExpectPunctuation(")");
        return new GoCallExpr(name, args);
    }

    private string ParseQualifiedIdentifier()
    {
        var builder = new StringBuilder(ExpectAnyIdentifier());
        while (Current.Text == ".")
        {
            _index++;
            builder.Append('.');
            builder.Append(ExpectAnyIdentifier());
        }

        return builder.ToString();
    }

    private void SkipTypeUntilBrace()
    {
        var bracketDepth = 0;
        while (true)
        {
            if (Current.Kind == GoTokenKind.End)
            {
                throw Error("Unexpected end of file while reading a Go composite literal type.");
            }

            if (Current.Text == "[")
            {
                bracketDepth++;
            }
            else if (Current.Text == "]")
            {
                bracketDepth--;
            }
            else if (Current.Text == "{" && bracketDepth == 0)
            {
                return;
            }

            _index++;
        }
    }

    private void ConsumeOptionalComma()
    {
        if (Current.Text == ",")
        {
            _index++;
        }
    }

    private void ExpectIdentifier(string expected)
    {
        if (Current.Kind != GoTokenKind.Identifier || Current.Text != expected)
        {
            throw Error($"Expected '{expected}' at {Current.Position}.");
        }

        _index++;
    }

    private string ExpectAnyIdentifier()
    {
        if (Current.Kind != GoTokenKind.Identifier)
        {
            throw Error($"Expected identifier at {Current.Position}.");
        }

        return _tokens[_index++].Text;
    }

    private void ExpectPunctuation(string expected)
    {
        if (Current.Text != expected)
        {
            throw Error($"Expected '{expected}' at {Current.Position}.");
        }

        _index++;
    }

    private GoToken Current => _tokens[_index];

    private GoToken Peek(int offset)
    {
        var target = _index + offset;
        return target < _tokens.Count ? _tokens[target] : _tokens[^1];
    }

    private InvalidDataException Error(string message) => new(message);
}

internal static class GoStringDecoder
{
    internal static string DecodeQuoted(string literal)
    {
        if (literal.Length < 2 || literal[0] != '"' || literal[^1] != '"')
        {
            throw new InvalidDataException($"Invalid Go quoted string: {literal}");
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
                throw new InvalidDataException("Incomplete escape in Go string literal.");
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
                case '"': builder.Append('"'); break;
                case '\'': builder.Append('\''); break;
                case 'x':
                    builder.Append((char)ParseHex(literal, ref index, 2));
                    break;
                case 'u':
                    AppendCodePoint(builder, ParseHex(literal, ref index, 4));
                    break;
                case 'U':
                    AppendCodePoint(builder, ParseHex(literal, ref index, 8));
                    break;
                default:
                    if (current is >= '0' and <= '7')
                    {
                        var start = index;
                        while (index + 1 < literal.Length - 1 && index - start < 2 &&
                               literal[index + 1] is >= '0' and <= '7')
                        {
                            index++;
                        }

                        builder.Append((char)Convert.ToInt32(literal[start..(index + 1)], 8));
                        break;
                    }

                    throw new InvalidDataException($"Unsupported Go escape \\{current}.");
            }
        }

        return builder.ToString();
    }

    internal static string DecodeRaw(string literal)
    {
        if (literal.Length < 2 || literal[0] != '`' || literal[^1] != '`')
        {
            throw new InvalidDataException("Invalid Go raw string literal.");
        }

        return literal[1..^1].Replace("\r", string.Empty, StringComparison.Ordinal);
    }

    private static int ParseHex(string literal, ref int index, int digits)
    {
        var start = index + 1;
        var end = start + digits;
        if (end > literal.Length - 1)
        {
            throw new InvalidDataException("Incomplete hexadecimal Go escape.");
        }

        index = end - 1;
        return int.Parse(literal.AsSpan(start, digits), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
    }

    private static void AppendCodePoint(StringBuilder builder, int value)
    {
        if (value is < 0 or > 0x10FFFF)
        {
            throw new InvalidDataException($"Invalid Unicode code point 0x{value:X}.");
        }

        builder.Append(char.ConvertFromUtf32(value));
    }
}
