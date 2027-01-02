// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream file: tsc/internal/scanner/scanner.go.
// Apache-2.0 modifications: ported JSDoc token scanning with bounded raw-byte views and string-literal source offset lookup to C#.

using TypeScriptCS.Ast;
using StringUtilities = TypeScriptCS.StringUtil.StringUtil;
using TokenFlagSet = TypeScriptCS.Ast.TokenFlags;

namespace TypeScriptCS.Scanner;

public partial class Scanner
{
    /// <summary>Scans JSDoc comment text, or delegates to JSDoc token scanning at a delimiter.</summary>
    public Kind ScanJSDocCommentTextToken(bool inBackticks)
    {
        _state.FullStartPos = _state.Pos;
        _state.TokenFlags = TokenFlagSet.None;
        if (_state.Pos >= _end)
        {
            _state.Token = Kind.EndOfFile;
            return _state.Token;
        }

        _state.TokenStart = _state.Pos;
        (int ch, int size) = CharAndSize();
        while (_state.Pos < _end && !StringUtilities.IsLineBreak(ch) && ch != '`')
        {
            if (!inBackticks)
            {
                if (ch == '{')
                {
                    break;
                }
                if (ch == '@')
                {
                    // @ starts a tag only outside backticks, after whitespace, and before an identifier.
                    (int previous, _) = ScannerUTF8.DecodeLastRune(_utf8Text.AsSpan(0, _state.Pos));
                    if (StringUtilities.IsWhiteSpaceSingleLine(previous))
                    {
                        int nextStart = _state.Pos + size;
                        (int next, _) = ScannerUTF8.DecodeRune(_utf8Text.AsSpan(nextStart, _end - nextStart));
                        if (IsIdentifierStart(next))
                        {
                            break;
                        }
                    }
                }
            }
            _state.Pos += size;
            (ch, size) = CharAndSize();
        }

        if (_state.Pos == _state.TokenStart)
        {
            return ScanJSDocToken();
        }
        _state.TokenValue = TextSlice(_state.TokenStart, _state.Pos);
        _state.Token = Kind.JSDocCommentTextToken;
        return _state.Token;
    }

    /// <summary>Returns whether a JSDoc tag can follow the current position after an at sign.</summary>
    public bool CanFollowJSDocAt()
    {
        if (_state.Pos >= _end)
        {
            return true;
        }
        (int ch, _) = ScannerUTF8.DecodeRune(_utf8Text.AsSpan(_state.Pos, _end - _state.Pos));
        return IsIdentifierStart(ch) ||
            StringUtilities.IsWhiteSpaceSingleLine(ch) ||
            StringUtilities.IsLineBreak(ch);
    }

    /// <summary>Scans a single JSDoc token.</summary>
    public Kind ScanJSDocToken()
    {
        _state.FullStartPos = _state.Pos;
        _state.TokenFlags = TokenFlagSet.None;
        if (_state.Pos >= _end)
        {
            _state.Token = Kind.EndOfFile;
            return _state.Token;
        }

        _state.TokenStart = _state.Pos;
        (int ch, int size) = CharAndSize();
        _state.Pos += size;
        switch (ch)
        {
            case '\t':
            case '\v':
            case '\f':
            case ' ':
                while (true)
                {
                    (int ch2, int size2) = CharAndSize();
                    if (size2 <= 0 || !StringUtilities.IsWhiteSpaceSingleLine(ch2))
                    {
                        break;
                    }
                    _state.Pos += size2;
                }
                _state.Token = Kind.WhitespaceTrivia;
                return _state.Token;
            case '@':
                _state.Token = Kind.AtToken;
                return _state.Token;
            case '\r':
                if (Char() == '\n')
                {
                    _state.Pos++;
                }
                _state.TokenFlags |= TokenFlagSet.PrecedingLineBreak;
                _state.Token = Kind.NewLineTrivia;
                return _state.Token;
            case '\n':
                _state.TokenFlags |= TokenFlagSet.PrecedingLineBreak;
                _state.Token = Kind.NewLineTrivia;
                return _state.Token;
            case '*':
                _state.Token = Kind.AsteriskToken;
                return _state.Token;
            case '{':
                _state.Token = Kind.OpenBraceToken;
                return _state.Token;
            case '}':
                _state.Token = Kind.CloseBraceToken;
                return _state.Token;
            case '[':
                _state.Token = Kind.OpenBracketToken;
                return _state.Token;
            case ']':
                _state.Token = Kind.CloseBracketToken;
                return _state.Token;
            case '(':
                _state.Token = Kind.OpenParenToken;
                return _state.Token;
            case ')':
                _state.Token = Kind.CloseParenToken;
                return _state.Token;
            case '<':
                _state.Token = Kind.LessThanToken;
                return _state.Token;
            case '>':
                _state.Token = Kind.GreaterThanToken;
                return _state.Token;
            case '=':
                _state.Token = Kind.EqualsToken;
                return _state.Token;
            case ',':
                _state.Token = Kind.CommaToken;
                return _state.Token;
            case '.':
                _state.Token = Kind.DotToken;
                return _state.Token;
            case '`':
                _state.Token = Kind.BacktickToken;
                return _state.Token;
            case '#':
                _state.Token = Kind.HashToken;
                return _state.Token;
        }

        _state.Pos = _state.TokenStart;
        if (ScanIdentifier(0, IdentifierVariant.JSX))
        {
            _state.Token = GetIdentifierToken(_state.TokenValue ?? string.Empty);
            return _state.Token;
        }
        _state.Pos = _state.TokenStart + size;
        _state.Token = Kind.Unknown;
        return _state.Token;
    }

    /// <summary>
    /// Returns the source UTF-8 byte offset at which the first valueOffset bytes of a string
    /// or no-substitution template value end, or -1 when inside an escape or past the value.
    /// </summary>
    public static int GetStringLiteralSourceOffset(string contents, int valueOffset, bool isTemplate)
    {
        Scanner scanner = NewScanner();
        scanner.SetText(contents);
        int value = 0;
        while (value < valueOffset && scanner._state.Pos < scanner._end)
        {
            if (scanner._utf8Text[scanner._state.Pos] == '\\')
            {
                string escaped = scanner.ScanEscapeSequence(
                    EscapeSequenceScanningFlags.String | EscapeSequenceScanningFlags.ReportErrors);
                value += ScannerUTF8.Encode(escaped).Length;
            }
            else if (isTemplate && scanner._utf8Text[scanner._state.Pos] == '\r')
            {
                scanner._state.Pos++;
                if (scanner.Char() == '\n')
                {
                    scanner._state.Pos++;
                }
                value++;
            }
            else
            {
                scanner._state.Pos++;
                value++;
            }
        }
        return value != valueOffset ? -1 : scanner._state.Pos;
    }
}
