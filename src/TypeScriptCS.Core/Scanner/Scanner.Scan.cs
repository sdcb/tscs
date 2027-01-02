// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream file: tsc/internal/scanner/scanner.go.
// Apache-2.0 modifications: ported the main Scan loop, strings, templates, escapes, numbers, and bounded invalid-byte fallback to C#.

using System.Globalization;
using System.Text;
using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.JsNum;
using StringUtilities = TypeScriptCS.StringUtil.StringUtil;
using JsNumberValue = TypeScriptCS.JsNum.Number;
using TokenFlagSet = TypeScriptCS.Ast.TokenFlags;

namespace TypeScriptCS.Scanner;

public partial class Scanner
{
    /// <summary>Scans and returns the next token, skipping trivia when configured to do so.</summary>
    public Kind Scan()
    {
        _state.FullStartPos = _state.Pos;
        _state.TokenFlags = TokenFlagSet.None;
        while (true)
        {
            int ch = Char();
            _state.TokenStart = _state.Pos;

            switch (ch)
            {
                case '\t':
                case '\v':
                case '\f':
                case ' ':
                    _state.Pos++;
                    if (_skipTrivia)
                    {
                        continue;
                    }
                    while (true)
                    {
                        (ch, int size) = CharAndSize();
                        if (!StringUtilities.IsWhiteSpaceSingleLine(ch))
                        {
                            break;
                        }
                        _state.Pos += size;
                    }
                    _state.Token = Kind.WhitespaceTrivia;
                    break;
                case '\n':
                case '\r':
                    _state.TokenFlags |= TokenFlagSet.PrecedingLineBreak;
                    if (_skipTrivia)
                    {
                        _state.Pos++;
                        ScanASCIIWhile(b => b == ' ' || b >= '\t' && b <= '\r');
                        continue;
                    }
                    if (ch == '\r' && CharAt(1) == '\n')
                    {
                        _state.Pos += 2;
                    }
                    else
                    {
                        _state.Pos++;
                    }
                    _state.Token = Kind.NewLineTrivia;
                    break;
                case '!':
                    if (CharAt(1) == '=')
                    {
                        if (CharAt(2) == '=')
                        {
                            _state.Pos += 3;
                            _state.Token = Kind.ExclamationEqualsEqualsToken;
                        }
                        else
                        {
                            _state.Pos += 2;
                            _state.Token = Kind.ExclamationEqualsToken;
                        }
                    }
                    else
                    {
                        _state.Pos++;
                        _state.Token = Kind.ExclamationToken;
                    }
                    break;
                case '"':
                case '\'':
                    _state.TokenValue = ScanString(false);
                    _state.Token = Kind.StringLiteral;
                    break;
                case '`':
                    _state.Token = ScanTemplateAndSetTokenValue(false);
                    break;
                case '%':
                    if (CharAt(1) == '=')
                    {
                        _state.Pos += 2;
                        _state.Token = Kind.PercentEqualsToken;
                    }
                    else
                    {
                        _state.Pos++;
                        _state.Token = Kind.PercentToken;
                    }
                    break;
                case '&':
                    {
                        int next = CharAt(1);
                        if (next == '&')
                        {
                            if (CharAt(2) == '=')
                            {
                                _state.Pos += 3;
                                _state.Token = Kind.AmpersandAmpersandEqualsToken;
                            }
                            else
                            {
                                _state.Pos += 2;
                                _state.Token = Kind.AmpersandAmpersandToken;
                            }
                        }
                        else if (next == '=')
                        {
                            _state.Pos += 2;
                            _state.Token = Kind.AmpersandEqualsToken;
                        }
                        else
                        {
                            _state.Pos++;
                            _state.Token = Kind.AmpersandToken;
                        }
                        break;
                    }
                case '(':
                    _state.Pos++;
                    _state.Token = Kind.OpenParenToken;
                    break;
                case ')':
                    _state.Pos++;
                    _state.Token = Kind.CloseParenToken;
                    break;
                case '*':
                    {
                        int next = CharAt(1);
                        if (next == '=')
                        {
                            _state.Pos += 2;
                            _state.Token = Kind.AsteriskEqualsToken;
                        }
                        else if (next == '*')
                        {
                            if (CharAt(2) == '=')
                            {
                                _state.Pos += 3;
                                _state.Token = Kind.AsteriskAsteriskEqualsToken;
                            }
                            else
                            {
                                _state.Pos += 2;
                                _state.Token = Kind.AsteriskAsteriskToken;
                            }
                        }
                        else
                        {
                            _state.Pos++;
                            if (_state.SkipJSDocLeadingAsterisks != 0 &&
                                (_state.TokenFlags & TokenFlagSet.PrecedingJSDocLeadingAsterisks) == 0 &&
                                (_state.TokenFlags & TokenFlagSet.PrecedingLineBreak) != 0)
                            {
                                _state.TokenFlags |= TokenFlagSet.PrecedingJSDocLeadingAsterisks;
                                continue;
                            }
                            _state.Token = Kind.AsteriskToken;
                        }
                        break;
                    }
                case '+':
                    {
                        int next = CharAt(1);
                        if (next == '=')
                        {
                            _state.Pos += 2;
                            _state.Token = Kind.PlusEqualsToken;
                        }
                        else if (next == '+')
                        {
                            _state.Pos += 2;
                            _state.Token = Kind.PlusPlusToken;
                        }
                        else
                        {
                            _state.Pos++;
                            _state.Token = Kind.PlusToken;
                        }
                        break;
                    }
                case ',':
                    _state.Pos++;
                    _state.Token = Kind.CommaToken;
                    break;
                case '-':
                    {
                        int next = CharAt(1);
                        if (next == '=')
                        {
                            _state.Pos += 2;
                            _state.Token = Kind.MinusEqualsToken;
                        }
                        else if (next == '-')
                        {
                            _state.Pos += 2;
                            _state.Token = Kind.MinusMinusToken;
                        }
                        else
                        {
                            _state.Pos++;
                            _state.Token = Kind.MinusToken;
                        }
                        break;
                    }
                case '.':
                    {
                        int next = CharAt(1);
                        if (StringUtilities.IsDigit(next))
                        {
                            _state.Token = ScanNumber();
                        }
                        else if (next == '.' && CharAt(2) == '.')
                        {
                            _state.Pos += 3;
                            _state.Token = Kind.DotDotDotToken;
                        }
                        else
                        {
                            _state.Pos++;
                            _state.Token = Kind.DotToken;
                        }
                        break;
                    }
                case '/':
                    if (CharAt(1) == '/')
                    {
                        _state.Pos += 2;
                        while (true)
                        {
                            ScanASCIIWhile(b => b != '\n' && b != '\r');
                            (int ch1, int size) = CharAndSize();
                            if (size == 0 || StringUtilities.IsLineBreak(ch1))
                            {
                                break;
                            }
                            _state.Pos += size;
                        }
                        ProcessCommentDirective(_state.TokenStart, _state.Pos, false);
                        if (_skipTrivia)
                        {
                            continue;
                        }
                        _state.Token = Kind.SingleLineCommentTrivia;
                        return _state.Token;
                    }
                    if (CharAt(1) == '*')
                    {
                        _state.Pos += 2;
                        bool isJSDoc = Char() == '*' && CharAt(1) != '/';
                        bool commentClosed = false;
                        int lastLineStart = _state.TokenStart;
                        while (true)
                        {
                            ScanASCIIWhile(b => b != '*' && b != '\n' && b != '\r');
                            (int ch1, int size) = CharAndSize();
                            if (size == 0)
                            {
                                break;
                            }
                            if (ch1 == '*' && CharAt(1) == '/')
                            {
                                _state.Pos += 2;
                                commentClosed = true;
                                break;
                            }
                            _state.Pos += size;
                            if (StringUtilities.IsLineBreak(ch1))
                            {
                                lastLineStart = _state.Pos;
                                _state.TokenFlags |= TokenFlagSet.PrecedingLineBreak;
                            }
                        }
                        if (isJSDoc)
                        {
                            _state.TokenFlags |= TokenFlagSet.PrecedingJSDocComment;
                            ScanJSDocCommentForTags(SourceBytes().Slice(_state.TokenStart, _state.Pos - _state.TokenStart));
                        }
                        ProcessCommentDirective(lastLineStart, _state.Pos, true);
                        if (!commentClosed)
                        {
                            Error(DiagnosticMessages.AsteriskSlashExpected);
                        }
                        if (_skipTrivia)
                        {
                            continue;
                        }
                        if (!commentClosed)
                        {
                            _state.TokenFlags |= TokenFlagSet.Unterminated;
                        }
                        _state.Token = Kind.MultiLineCommentTrivia;
                        return _state.Token;
                    }
                    if (CharAt(1) == '=')
                    {
                        _state.Pos += 2;
                        _state.Token = Kind.SlashEqualsToken;
                    }
                    else
                    {
                        _state.Pos++;
                        _state.Token = Kind.SlashToken;
                    }
                    break;
                case '0':
                    if (CharAt(1) == 'X' || CharAt(1) == 'x')
                    {
                        int start = _state.Pos;
                        _state.Pos += 2;
                        string digits = ScanHexDigits(1, true, true);
                        if (digits.Length == 0)
                        {
                            Error(DiagnosticMessages.HexadecimalDigitExpected);
                            digits = "0";
                        }
                        if (_hexNumberCache.TryGetValue(digits, out string? cachedValue))
                        {
                            _state.TokenValue = cachedValue;
                        }
                        else
                        {
                            string rawText = TextSlice(start, _state.Pos);
                            _state.TokenValue = rawText.StartsWith("0x", StringComparison.Ordinal) && rawText[2..] == digits
                                ? rawText
                                : "0x" + digits;
                            _hexNumberCache[digits] = _state.TokenValue;
                        }
                        _state.TokenFlags |= TokenFlagSet.HexSpecifier;
                        _state.Token = ScanBigIntSuffix();
                        break;
                    }
                    if (CharAt(1) == 'B' || CharAt(1) == 'b')
                    {
                        _state.Pos += 2;
                        string digits = ScanBinaryOrOctalDigits(2);
                        if (digits.Length == 0)
                        {
                            Error(DiagnosticMessages.BinaryDigitExpected);
                            digits = "0";
                        }
                        _state.TokenValue = "0b" + digits;
                        _state.TokenFlags |= TokenFlagSet.BinarySpecifier;
                        _state.Token = ScanBigIntSuffix();
                        break;
                    }
                    if (CharAt(1) == 'O' || CharAt(1) == 'o')
                    {
                        _state.Pos += 2;
                        string digits = ScanBinaryOrOctalDigits(8);
                        if (digits.Length == 0)
                        {
                            Error(DiagnosticMessages.OctalDigitExpected);
                            digits = "0";
                        }
                        _state.TokenValue = "0o" + digits;
                        _state.TokenFlags |= TokenFlagSet.OctalSpecifier;
                        _state.Token = ScanBigIntSuffix();
                        break;
                    }
                    goto case '1';
                case '1':
                case '2':
                case '3':
                case '4':
                case '5':
                case '6':
                case '7':
                case '8':
                case '9':
                    _state.Token = ScanNumber();
                    break;
                case ':':
                    _state.Pos++;
                    _state.Token = Kind.ColonToken;
                    break;
                case ';':
                    _state.Pos++;
                    _state.Token = Kind.SemicolonToken;
                    break;
                case '<':
                    if (CharAt(1) == '<' && IsConflictMarkerTrivia(_utf8Text, _state.Pos))
                    {
                        _state.Pos = ScanConflictMarkerTrivia(_utf8Text, _state.Pos, ErrorAt);
                        if (_skipTrivia)
                        {
                            continue;
                        }
                        _state.Token = Kind.ConflictMarkerTrivia;
                        return _state.Token;
                    }
                    if (CharAt(1) == '<')
                    {
                        if (CharAt(2) == '=')
                        {
                            _state.Pos += 3;
                            _state.Token = Kind.LessThanLessThanEqualsToken;
                        }
                        else
                        {
                            _state.Pos += 2;
                            _state.Token = Kind.LessThanLessThanToken;
                        }
                    }
                    else if (CharAt(1) == '=')
                    {
                        _state.Pos += 2;
                        _state.Token = Kind.LessThanEqualsToken;
                    }
                    else if (_languageVariant == LanguageVariant.JSX && CharAt(1) == '/' && CharAt(2) != '*')
                    {
                        _state.Pos += 2;
                        _state.Token = Kind.LessThanSlashToken;
                    }
                    else
                    {
                        _state.Pos++;
                        _state.Token = Kind.LessThanToken;
                    }
                    break;
                case '=':
                    if (CharAt(1) == '=' && IsConflictMarkerTrivia(_utf8Text, _state.Pos))
                    {
                        _state.Pos = ScanConflictMarkerTrivia(_utf8Text, _state.Pos, ErrorAt);
                        if (_skipTrivia)
                        {
                            continue;
                        }
                        _state.Token = Kind.ConflictMarkerTrivia;
                        return _state.Token;
                    }
                    if (CharAt(1) == '=')
                    {
                        if (CharAt(2) == '=')
                        {
                            _state.Pos += 3;
                            _state.Token = Kind.EqualsEqualsEqualsToken;
                        }
                        else
                        {
                            _state.Pos += 2;
                            _state.Token = Kind.EqualsEqualsToken;
                        }
                    }
                    else if (CharAt(1) == '>')
                    {
                        _state.Pos += 2;
                        _state.Token = Kind.EqualsGreaterThanToken;
                    }
                    else
                    {
                        _state.Pos++;
                        _state.Token = Kind.EqualsToken;
                    }
                    break;
                case '>':
                    if (CharAt(1) == '>' && IsConflictMarkerTrivia(_utf8Text, _state.Pos))
                    {
                        _state.Pos = ScanConflictMarkerTrivia(_utf8Text, _state.Pos, ErrorAt);
                        if (_skipTrivia)
                        {
                            continue;
                        }
                        _state.Token = Kind.ConflictMarkerTrivia;
                        return _state.Token;
                    }
                    _state.Pos++;
                    _state.Token = Kind.GreaterThanToken;
                    break;
                case '?':
                    if (CharAt(1) == '.' && !StringUtilities.IsDigit(CharAt(2)))
                    {
                        _state.Pos += 2;
                        _state.Token = Kind.QuestionDotToken;
                    }
                    else if (CharAt(1) == '?')
                    {
                        if (CharAt(2) == '=')
                        {
                            _state.Pos += 3;
                            _state.Token = Kind.QuestionQuestionEqualsToken;
                        }
                        else
                        {
                            _state.Pos += 2;
                            _state.Token = Kind.QuestionQuestionToken;
                        }
                    }
                    else
                    {
                        _state.Pos++;
                        _state.Token = Kind.QuestionToken;
                    }
                    break;
                case '[':
                    _state.Pos++;
                    _state.Token = Kind.OpenBracketToken;
                    break;
                case ']':
                    _state.Pos++;
                    _state.Token = Kind.CloseBracketToken;
                    break;
                case '^':
                    if (CharAt(1) == '=')
                    {
                        _state.Pos += 2;
                        _state.Token = Kind.CaretEqualsToken;
                    }
                    else
                    {
                        _state.Pos++;
                        _state.Token = Kind.CaretToken;
                    }
                    break;
                case '{':
                    _state.Pos++;
                    _state.Token = Kind.OpenBraceToken;
                    break;
                case '|':
                    if (CharAt(1) == '|' && IsConflictMarkerTrivia(_utf8Text, _state.Pos))
                    {
                        _state.Pos = ScanConflictMarkerTrivia(_utf8Text, _state.Pos, ErrorAt);
                        if (_skipTrivia)
                        {
                            continue;
                        }
                        _state.Token = Kind.ConflictMarkerTrivia;
                        return _state.Token;
                    }
                    if (CharAt(1) == '|')
                    {
                        if (CharAt(2) == '=')
                        {
                            _state.Pos += 3;
                            _state.Token = Kind.BarBarEqualsToken;
                        }
                        else
                        {
                            _state.Pos += 2;
                            _state.Token = Kind.BarBarToken;
                        }
                    }
                    else if (CharAt(1) == '=')
                    {
                        _state.Pos += 2;
                        _state.Token = Kind.BarEqualsToken;
                    }
                    else
                    {
                        _state.Pos++;
                        _state.Token = Kind.BarToken;
                    }
                    break;
                case '}':
                    _state.Pos++;
                    _state.Token = Kind.CloseBraceToken;
                    break;
                case '~':
                    _state.Pos++;
                    _state.Token = Kind.TildeToken;
                    break;
                case '@':
                    _state.Pos++;
                    _state.Token = Kind.AtToken;
                    break;
                case '\\':
                    if (ScanIdentifier(0, IdentifierVariant.Standard))
                    {
                        _state.Token = GetIdentifierToken(_state.TokenValue ?? string.Empty);
                    }
                    else
                    {
                        ScanInvalidCharacter();
                    }
                    break;
                case '#':
                    if (CharAt(1) == '!')
                    {
                        if (_state.Pos == 0)
                        {
                            _state.Pos += 2;
                            while (true)
                            {
                                (int shebangCh, int size) = CharAndSize();
                                if (size <= 0 || StringUtilities.IsLineBreak(shebangCh))
                                {
                                    break;
                                }
                                _state.Pos += size;
                            }
                            continue;
                        }
                        ErrorAt(DiagnosticMessages.XCanOnlyBeUsedAtTheStartOfAFile, _state.Pos, 2);
                        _state.Pos += 2;
                        _state.Token = Kind.Unknown;
                        break;
                    }
                    if (!ScanIdentifier(1, IdentifierVariant.Standard))
                    {
                        ErrorAt(DiagnosticMessages.InvalidCharacter, _state.Pos - 1, 1);
                        _state.TokenValue = "#";
                    }
                    _state.Token = Kind.PrivateIdentifier;
                    break;
                default:
                    if (ch < 0)
                    {
                        _state.Token = Kind.EndOfFile;
                        break;
                    }
                    if (ScanIdentifier(0, IdentifierVariant.Standard, out Kind identifierKind))
                    {
                        _state.Token = identifierKind != Kind.Unknown
                            ? identifierKind
                            : GetIdentifierToken(_state.TokenValue ?? string.Empty);
                        break;
                    }
                    (ch, int charSize) = CharAndSize();
                    if (ch == ScannerUTF8.RuneError)
                    {
                        ErrorAt(DiagnosticMessages.FileAppearsToBeBinary, 0, 0);
                        _state.Pos = _end;
                        _state.Token = Kind.NonTextFileMarkerTrivia;
                        break;
                    }
                    if (StringUtilities.IsWhiteSpaceSingleLine(ch))
                    {
                        _state.Pos += charSize;
                        if (ch == 0x0085 || _skipTrivia)
                        {
                            continue;
                        }
                        while (true)
                        {
                            (ch, charSize) = CharAndSize();
                            if (!StringUtilities.IsWhiteSpaceSingleLine(ch))
                            {
                                break;
                            }
                            _state.Pos += charSize;
                        }
                        _state.Token = Kind.WhitespaceTrivia;
                        return _state.Token;
                    }
                    if (StringUtilities.IsLineBreak(ch))
                    {
                        _state.TokenFlags |= TokenFlagSet.PrecedingLineBreak;
                        _state.Pos += charSize;
                        continue;
                    }
                    ScanInvalidCharacter();
                    break;
            }
            return _state.Token;
        }
    }

    internal string ScanString(bool jsxAttributeString)
    {
        int quote = Char();
        if (quote == '\'')
        {
            _state.TokenFlags |= TokenFlagSet.SingleQuote;
        }
        _state.Pos++;

        int stringStart = _state.Pos;
        int closeIndex = Array.IndexOf(_utf8Text, (byte)quote, _state.Pos, _end - _state.Pos);
        int stringLength = closeIndex < 0 ? -1 : closeIndex - _state.Pos;
        if (stringLength == 0)
        {
            _state.Pos++;
            return string.Empty;
        }
        if (stringLength > 0)
        {
            ReadOnlySpan<byte> candidate = _utf8Text.AsSpan(_state.Pos, stringLength);
            if (jsxAttributeString || candidate.IndexOf((byte)'\\') < 0 && candidate.IndexOf((byte)'\r') < 0 && candidate.IndexOf((byte)'\n') < 0)
            {
                _state.Pos += stringLength + 1;
                return TextSlice(stringStart, stringStart + stringLength);
            }
        }

        StringBuilder builder = new();
        int start = _state.Pos;
        while (true)
        {
            int ch = Char();
            if (ch < 0)
            {
                builder.Append(TextSlice(start, _state.Pos));
                _state.TokenFlags |= TokenFlagSet.Unterminated;
                Error(DiagnosticMessages.UnterminatedStringLiteral);
                break;
            }
            if (ch == quote)
            {
                builder.Append(TextSlice(start, _state.Pos));
                _state.Pos++;
                break;
            }
            if (ch == '\\' && !jsxAttributeString)
            {
                builder.Append(TextSlice(start, _state.Pos));
                builder.Append(ScanEscapeSequence(EscapeSequenceScanningFlags.String | EscapeSequenceScanningFlags.ReportErrors));
                start = _state.Pos;
                continue;
            }
            if ((ch == '\n' || ch == '\r') && !jsxAttributeString)
            {
                builder.Append(TextSlice(start, _state.Pos));
                _state.TokenFlags |= TokenFlagSet.Unterminated;
                Error(DiagnosticMessages.UnterminatedStringLiteral);
                break;
            }
            _state.Pos++;
        }
        return builder.ToString();
    }

    internal Kind ScanTemplateAndSetTokenValue(bool shouldEmitInvalidEscapeError)
    {
        bool startedWithBacktick = Char() == '`';
        _state.Pos++;
        int start = _state.Pos;
        List<string> parts = new(4);
        Kind token;
        while (true)
        {
            ScanASCIIWhile(b => b != '`' && b != '$' && b != '\\' && b != '\r');
            int ch = Char();
            if (ch < 0 || ch == '`')
            {
                parts.Add(TextSlice(start, _state.Pos));
                if (ch == '`')
                {
                    _state.Pos++;
                }
                else
                {
                    _state.TokenFlags |= TokenFlagSet.Unterminated;
                    Error(DiagnosticMessages.UnterminatedTemplateLiteral);
                }
                token = startedWithBacktick ? Kind.NoSubstitutionTemplateLiteral : Kind.TemplateTail;
                break;
            }
            if (ch == '$' && CharAt(1) == '{')
            {
                parts.Add(TextSlice(start, _state.Pos));
                _state.Pos += 2;
                token = startedWithBacktick ? Kind.TemplateHead : Kind.TemplateMiddle;
                break;
            }
            if (ch == '\\')
            {
                parts.Add(TextSlice(start, _state.Pos));
                parts.Add(ScanEscapeSequence(
                    EscapeSequenceScanningFlags.String |
                    (shouldEmitInvalidEscapeError ? EscapeSequenceScanningFlags.ReportErrors : 0)));
                start = _state.Pos;
                continue;
            }
            if (ch == '\r')
            {
                parts.Add(TextSlice(start, _state.Pos));
                _state.Pos++;
                if (Char() == '\n')
                {
                    _state.Pos++;
                }
                parts.Add("\n");
                start = _state.Pos;
                continue;
            }
            _state.Pos++;
        }
        _state.TokenValue = string.Join(string.Empty, parts);
        return token;
    }

    internal string ScanEscapeSequence(EscapeSequenceScanningFlags flags)
    {
        int start = _state.Pos;
        _state.Pos++;
        int ch = Char();
        if (ch < 0)
        {
            Error(DiagnosticMessages.UnexpectedEndOfText);
            return string.Empty;
        }
        _state.Pos++;
        switch (ch)
        {
            case '0':
                if (!StringUtilities.IsDigit(Char()))
                {
                    return "\0";
                }
                goto case '1';
            case '1':
            case '2':
            case '3':
                if (StringUtilities.IsOctalDigit(Char()))
                {
                    _state.Pos++;
                }
                goto case '4';
            case '4':
            case '5':
            case '6':
            case '7':
                if (StringUtilities.IsOctalDigit(Char()))
                {
                    _state.Pos++;
                }
                _state.TokenFlags |= TokenFlagSet.ContainsInvalidEscape;
                if ((flags & EscapeSequenceScanningFlags.ReportInvalidEscapeErrors) != 0)
                {
                    int code = ParseOctalInt32(TextSlice(start + 1, _state.Pos));
                    string replacement = $"\\x{code:x2}";
                    if ((flags & EscapeSequenceScanningFlags.RegularExpression) != 0 &&
                        (flags & EscapeSequenceScanningFlags.AtomEscape) == 0 && ch != '0')
                    {
                        ErrorAt(
                            DiagnosticMessages.OctalEscapeSequencesAndBackreferencesAreNotAllowedInACharacterClassIfThisWasIntendedAsAnEscapeSequenceUseTheSyntax0Instead,
                            start,
                            _state.Pos - start,
                            replacement);
                    }
                    else
                    {
                        ErrorAt(
                            DiagnosticMessages.OctalEscapeSequencesAreNotAllowedUseTheSyntax0,
                            start,
                            _state.Pos - start,
                            replacement);
                    }
                    return ScannerUTF8.DecodeCodePoint(code);
                }
                return TextSlice(start, _state.Pos);
            case '8':
            case '9':
                _state.TokenFlags |= TokenFlagSet.ContainsInvalidEscape;
                if ((flags & EscapeSequenceScanningFlags.ReportInvalidEscapeErrors) != 0)
                {
                    if ((flags & EscapeSequenceScanningFlags.RegularExpression) != 0 &&
                        (flags & EscapeSequenceScanningFlags.AtomEscape) == 0)
                    {
                        ErrorAt(
                            DiagnosticMessages.DecimalEscapeSequencesAndBackreferencesAreNotAllowedInACharacterClass,
                            start,
                            _state.Pos - start);
                    }
                    else
                    {
                        ErrorAt(
                            DiagnosticMessages.EscapeSequence0IsNotAllowed,
                            start,
                            _state.Pos - start,
                            TextSlice(start, _state.Pos));
                    }
                    return ((char)ch).ToString();
                }
                return TextSlice(start, _state.Pos);
            case 'b':
                return "\b";
            case 't':
                return "\t";
            case 'n':
                return "\n";
            case 'v':
                return "\v";
            case 'f':
                return "\f";
            case 'r':
                return "\r";
            case '\'':
                return "'";
            case '"':
                return "\"";
            case 'u':
                {
                    bool extended = Char() == '{';
                    _state.Pos -= 2;
                    int codePoint = ScanUnicodeEscape((flags & EscapeSequenceScanningFlags.ReportInvalidEscapeErrors) != 0);
                    if (extended)
                    {
                        if ((flags & EscapeSequenceScanningFlags.AllowExtendedUnicodeEscape) == 0)
                        {
                            _state.TokenFlags |= TokenFlagSet.ContainsInvalidEscape;
                            if ((flags & EscapeSequenceScanningFlags.ReportInvalidEscapeErrors) != 0)
                            {
                                ErrorAt(
                                    DiagnosticMessages.UnicodeEscapeSequencesAreOnlyAvailableWhenTheUnicodeUFlagOrTheUnicodeSetsVFlagIsSet,
                                    start,
                                    _state.Pos - start);
                            }
                        }
                        if (codePoint < 0)
                        {
                            return TextSlice(start, _state.Pos);
                        }
                        if ((flags & EscapeSequenceScanningFlags.RegularExpression) == 0 && StringUtilities.IsHighSurrogate(codePoint))
                        {
                            (int combined, bool ok) = ScanLowSurrogateEscape(codePoint);
                            if (ok)
                            {
                                return ScannerUTF8.DecodeCodePoint(combined);
                            }
                        }
                        return StringUtilities.EncodeJSStringRune(codePoint);
                    }
                    if (codePoint < 0)
                    {
                        return TextSlice(start, _state.Pos);
                    }
                    if (StringUtilities.IsHighSurrogate(codePoint))
                    {
                        if ((flags & EscapeSequenceScanningFlags.RegularExpression) == 0)
                        {
                            (int combined, bool ok) = ScanLowSurrogateEscape(codePoint);
                            if (ok)
                            {
                                return ScannerUTF8.DecodeCodePoint(combined);
                            }
                        }
                        else if ((flags & EscapeSequenceScanningFlags.AnyUnicodeMode) != 0 &&
                            Char() == '\\' && CharAt(1) == 'u' && CharAt(2) != '{')
                        {
                            int savedPos = _state.Pos;
                            int nextCodePoint = ScanUnicodeEscape((flags & EscapeSequenceScanningFlags.ReportInvalidEscapeErrors) != 0);
                            if (StringUtilities.IsLowSurrogate(nextCodePoint))
                            {
                                return ScannerUTF8.DecodeCodePoint(
                                    StringUtilities.SurrogatePairToCodePoint(codePoint, nextCodePoint));
                            }
                            _state.Pos = savedPos;
                        }
                    }
                    return StringUtilities.EncodeJSStringRune(codePoint);
                }
            case 'x':
                while (_state.Pos < start + 4)
                {
                    if (!StringUtilities.IsHexDigit(Char()))
                    {
                        _state.TokenFlags |= TokenFlagSet.ContainsInvalidEscape;
                        if ((flags & EscapeSequenceScanningFlags.ReportInvalidEscapeErrors) != 0)
                        {
                            Error(DiagnosticMessages.HexadecimalDigitExpected);
                        }
                        return TextSlice(start, _state.Pos);
                    }
                    _state.Pos++;
                }
                _state.TokenFlags |= TokenFlagSet.HexEscape;
                return ScannerUTF8.DecodeCodePoint(ParseHexInt32(TextSlice(start + 2, _state.Pos)));
            case '\r':
                if (Char() == '\n')
                {
                    _state.Pos++;
                }
                return string.Empty;
            case '\n':
                return string.Empty;
            default:
                if (ch >= ScannerUTF8.RuneSelf)
                {
                    _state.Pos--;
                    (ch, int size) = CharAndSize();
                    _state.Pos += size;
                }
                if (ch == 0x2028 || ch == 0x2029)
                {
                    return string.Empty;
                }
                if ((flags & EscapeSequenceScanningFlags.AnyUnicodeMode) != 0 ||
                    (flags & EscapeSequenceScanningFlags.RegularExpression) != 0 &&
                    (flags & EscapeSequenceScanningFlags.AnnexB) == 0 && IsIdentifierPart(ch))
                {
                    ErrorAt(
                        DiagnosticMessages.ThisCharacterCannotBeEscapedInARegularExpression,
                        start,
                        _state.Pos - start);
                }
                return ScannerUTF8.DecodeCodePoint(ch);
        }
    }

    internal Kind ScanNumber()
    {
        int start = _state.Pos;
        string fixedPart;
        if (Char() == '0')
        {
            _state.Pos++;
            if (Char() == '_')
            {
                _state.TokenFlags |= TokenFlagSet.ContainsSeparator | TokenFlagSet.ContainsInvalidSeparator;
                ErrorAt(DiagnosticMessages.NumericSeparatorsAreNotAllowedHere, _state.Pos, 1);
                _state.Pos = start;
                fixedPart = ScanNumberFragment();
            }
            else
            {
                (string digits, bool isOctal) = ScanDigits();
                if (digits.Length == 0)
                {
                    fixedPart = "0";
                }
                else if (!isOctal)
                {
                    _state.TokenFlags |= TokenFlagSet.ContainsLeadingZero;
                    fixedPart = digits;
                }
                else
                {
                    long value = ParseOctalInt64(digits);
                    _state.TokenValue = value.ToString(CultureInfo.InvariantCulture);
                    _state.TokenFlags |= TokenFlagSet.Octal;
                    bool withMinus = _state.Token == Kind.MinusToken;
                    string literal = (withMinus ? "-" : string.Empty) + "0o" + Convert.ToString(value, 8);
                    if (withMinus)
                    {
                        start--;
                    }
                    ErrorAt(
                        DiagnosticMessages.OctalLiteralsAreNotAllowedUseTheSyntax0,
                        start,
                        _state.Pos - start,
                        literal);
                    return Kind.NumericLiteral;
                }
            }
        }
        else
        {
            fixedPart = ScanNumberFragment();
        }

        int fixedPartEnd = _state.Pos;
        string fractionalPart = string.Empty;
        string exponentPreamble = string.Empty;
        string exponentPart = string.Empty;
        if (Char() == '.')
        {
            _state.Pos++;
            fractionalPart = ScanNumberFragment();
        }
        int end = _state.Pos;
        if (Char() == 'E' || Char() == 'e')
        {
            _state.Pos++;
            _state.TokenFlags |= TokenFlagSet.Scientific;
            if (Char() == '+' || Char() == '-')
            {
                _state.Pos++;
            }
            int startNumericPart = _state.Pos;
            exponentPart = ScanNumberFragment();
            if (exponentPart.Length == 0)
            {
                Error(DiagnosticMessages.DigitExpected);
            }
            else
            {
                exponentPreamble = TextSlice(end, startNumericPart);
                end = _state.Pos;
            }
        }
        if ((_state.TokenFlags & TokenFlagSet.ContainsSeparator) != 0)
        {
            _state.TokenValue = fixedPart;
            if (fractionalPart.Length != 0)
            {
                _state.TokenValue += "." + fractionalPart;
            }
            if (exponentPart.Length != 0)
            {
                _state.TokenValue += exponentPreamble + exponentPart;
            }
        }
        else
        {
            _state.TokenValue = TextSlice(start, end);
        }
        if ((_state.TokenFlags & TokenFlagSet.ContainsLeadingZero) != 0)
        {
            ErrorAt(DiagnosticMessages.DecimalsWithLeadingZerosAreNotAllowed, start, _state.Pos - start);
            _state.TokenValue = JsNumberValue.FromString(_state.TokenValue).ToString();
            return Kind.NumericLiteral;
        }

        Kind result;
        if (fixedPartEnd == _state.Pos)
        {
            result = ScanBigIntSuffix();
        }
        else
        {
            _state.TokenValue = JsNumberValue.FromString(_state.TokenValue).ToString();
            result = Kind.NumericLiteral;
        }
        (int ch, _) = CharAndSize();
        if (IsIdentifierStart(ch))
        {
            int idStart = _state.Pos;
            string id = ScanIdentifierParts(IdentifierVariant.Standard);
            if (result != Kind.BigIntLiteral && id.Length == 1 && _utf8Text[idStart] == 'n')
            {
                if ((_state.TokenFlags & TokenFlagSet.Scientific) != 0)
                {
                    ErrorAt(
                        DiagnosticMessages.ABigintLiteralCannotUseExponentialNotation,
                        start,
                        _state.Pos - start);
                    return result;
                }
                if (fixedPartEnd < idStart)
                {
                    ErrorAt(
                        DiagnosticMessages.ABigintLiteralMustBeAnInteger,
                        start,
                        _state.Pos - start);
                    return result;
                }
            }
            ErrorAt(
                DiagnosticMessages.AnIdentifierOrKeywordCannotImmediatelyFollowANumericLiteral,
                idStart,
                _state.Pos - idStart);
            _state.Pos = idStart;
        }
        return result;
    }

    internal string ScanNumberFragment()
    {
        int start = _state.Pos;
        bool allowSeparator = false;
        bool isPreviousTokenSeparator = false;
        StringBuilder builder = new();
        while (true)
        {
            int before = _state.Pos;
            ScanASCIIWhile(b => b >= '0' && b <= '9');
            if (_state.Pos > before)
            {
                allowSeparator = true;
                isPreviousTokenSeparator = false;
            }
            int ch = Char();
            if (ch == '_')
            {
                _state.TokenFlags |= TokenFlagSet.ContainsSeparator;
                if (allowSeparator)
                {
                    allowSeparator = false;
                    isPreviousTokenSeparator = true;
                    builder.Append(TextSlice(start, _state.Pos));
                }
                else
                {
                    _state.TokenFlags |= TokenFlagSet.ContainsInvalidSeparator;
                    if (isPreviousTokenSeparator)
                    {
                        ErrorAt(DiagnosticMessages.MultipleConsecutiveNumericSeparatorsAreNotPermitted, _state.Pos, 1);
                    }
                    else
                    {
                        ErrorAt(DiagnosticMessages.NumericSeparatorsAreNotAllowedHere, _state.Pos, 1);
                    }
                }
                _state.Pos++;
                start = _state.Pos;
                continue;
            }
            break;
        }
        if (isPreviousTokenSeparator)
        {
            _state.TokenFlags |= TokenFlagSet.ContainsInvalidSeparator;
            ErrorAt(DiagnosticMessages.NumericSeparatorsAreNotAllowedHere, _state.Pos - 1, 1);
        }
        if (builder.Length == 0)
        {
            return TextSlice(start, _state.Pos);
        }
        builder.Append(TextSlice(start, _state.Pos));
        return builder.ToString();
    }

    internal (string Digits, bool IsOctal) ScanDigits()
    {
        int start = _state.Pos;
        bool isOctal = true;
        while (StringUtilities.IsDigit(Char()))
        {
            if (!StringUtilities.IsOctalDigit(Char()))
            {
                isOctal = false;
            }
            _state.Pos++;
        }
        return (TextSlice(start, _state.Pos), isOctal);
    }

    internal string ScanBinaryOrOctalDigits(int radix)
    {
        StringBuilder builder = new();
        bool allowSeparator = false;
        bool isPreviousTokenSeparator = false;
        while (true)
        {
            int ch = Char();
            if (StringUtilities.IsDigit(ch) && ch - '0' < radix)
            {
                builder.Append((char)ch);
                allowSeparator = true;
                isPreviousTokenSeparator = false;
            }
            else if (ch == '_')
            {
                _state.TokenFlags |= TokenFlagSet.ContainsSeparator;
                if (allowSeparator)
                {
                    allowSeparator = false;
                    isPreviousTokenSeparator = true;
                }
                else if (isPreviousTokenSeparator)
                {
                    ErrorAt(DiagnosticMessages.MultipleConsecutiveNumericSeparatorsAreNotPermitted, _state.Pos, 1);
                }
                else
                {
                    ErrorAt(DiagnosticMessages.NumericSeparatorsAreNotAllowedHere, _state.Pos, 1);
                }
            }
            else
            {
                break;
            }
            _state.Pos++;
        }
        if (isPreviousTokenSeparator)
        {
            ErrorAt(DiagnosticMessages.NumericSeparatorsAreNotAllowedHere, _state.Pos - 1, 1);
        }
        return builder.ToString();
    }

    internal Kind ScanBigIntSuffix()
    {
        if (Char() == 'n')
        {
            _state.TokenValue = (_state.TokenValue ?? string.Empty) + "n";
            if ((_state.TokenFlags & TokenFlagSet.BinaryOrOctalSpecifier) != 0)
            {
                _state.TokenValue = PseudoBigInt.ParsePseudoBigInt(_state.TokenValue) + "n";
            }
            _state.Pos++;
            return Kind.BigIntLiteral;
        }
        string input = _state.TokenValue ?? string.Empty;
        if (_numberCache.TryGetValue(input, out string? cached))
        {
            _state.TokenValue = cached;
        }
        else
        {
            string tokenValue = JsNumberValue.FromString(input).ToString();
            if (tokenValue == input)
            {
                tokenValue = input;
            }
            _numberCache[input] = tokenValue;
            _state.TokenValue = tokenValue;
        }
        return Kind.NumericLiteral;
    }

    internal void ScanInvalidCharacter()
    {
        (_, int size) = CharAndSize();
        ErrorAt(DiagnosticMessages.InvalidCharacter, _state.Pos, size);
        _state.Pos += size;
        _state.Token = Kind.Unknown;
    }

    private static int ParseOctalInt32(string digits)
    {
        int value = 0;
        foreach (char ch in digits)
        {
            value = (value << 3) | (ch - '0');
        }
        return value;
    }

    private static long ParseOctalInt64(string digits)
    {
        long value = 0;
        foreach (char ch in digits)
        {
            int digit = ch - '0';
            if (value > (long.MaxValue - digit) / 8)
            {
                return long.MaxValue;
            }
            value = value * 8 + digit;
        }
        return value;
    }
}
