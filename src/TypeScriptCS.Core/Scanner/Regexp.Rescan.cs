// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7), .reference/TypeScript/tsc/internal/scanner/scanner.go.
// Apache-2.0 modifications: translated ReScanSlashToken lexical scanning, flag validation, parser invocation, unterminated-literal recovery, and UTF-8 byte positions to C#.

using TypeScriptCS.Ast;
using TypeScriptCS.Diagnostics;
using StringUtilities = TypeScriptCS.StringUtil.StringUtil;
using TokenFlagSet = TypeScriptCS.Ast.TokenFlags;

namespace TypeScriptCS.Scanner;

public partial class Scanner
{
    /// <summary>Rescans a slash or slash-equals token as a regular-expression literal using the upstream lexical rules.</summary>
    /// <param name="reportErrors">Whether to validate regular-expression flags and patterns using the upstream parser.</param>
    public Kind ReScanSlashToken(bool reportErrors = false)
    {
        if (_state.Token != Kind.SlashToken && _state.Token != Kind.SlashEqualsToken)
        {
            return _state.Token;
        }

        int startOfRegExpBody = _state.TokenStart + 1;
        int p = startOfRegExpBody;
        bool inEscape = false;
        bool namedCaptureGroups = false;
        bool inCharacterClass = false;

        while (true)
        {
            if (p >= _end)
            {
                _state.TokenFlags |= TokenFlagSet.Unterminated;
                break;
            }

            // Match the upstream byte-indexed first pass: ch is one UTF-8 byte rather than a decoded rune.
            int ch = _utf8Text[p];
            if (StringUtilities.IsLineBreak(ch))
            {
                _state.TokenFlags |= TokenFlagSet.Unterminated;
                break;
            }

            if (inEscape)
            {
                inEscape = false;
            }
            else if (ch == '/' && !inCharacterClass)
            {
                break;
            }
            else if (ch == '[')
            {
                inCharacterClass = true;
            }
            else if (ch == '\\')
            {
                inEscape = true;
            }
            else if (ch == ']')
            {
                inCharacterClass = false;
            }
            else if (!inCharacterClass && ch == '(' &&
                     p + 1 < _end && _utf8Text[p + 1] == '?' &&
                     p + 2 < _end && _utf8Text[p + 2] == '<' &&
                     (p + 3 >= _end || (_utf8Text[p + 3] != '=' && _utf8Text[p + 3] != '!')))
            {
                namedCaptureGroups = true;
            }

            p++;
        }

        int endOfRegExpBody = p;
        if ((_state.TokenFlags & TokenFlagSet.Unterminated) != 0)
        {
            // Search for the nearest unbalanced bracket for recovery, respecting nested square brackets.
            p = startOfRegExpBody;
            inEscape = false;
            int characterClassDepth = 0;
            bool inDecimalQuantifier = false;
            int groupDepth = 0;
            while (p < endOfRegExpBody)
            {
                int ch = _utf8Text[p];
                if (inEscape)
                {
                    inEscape = false;
                }
                else if (ch == '\\')
                {
                    inEscape = true;
                }
                else if (ch == '[')
                {
                    characterClassDepth++;
                }
                else if (ch == ']' && characterClassDepth != 0)
                {
                    characterClassDepth--;
                }
                else if (characterClassDepth == 0)
                {
                    if (ch == '{')
                    {
                        inDecimalQuantifier = true;
                    }
                    else if (ch == '}' && inDecimalQuantifier)
                    {
                        inDecimalQuantifier = false;
                    }
                    else if (!inDecimalQuantifier)
                    {
                        if (ch == '(')
                        {
                            groupDepth++;
                        }
                        else if (ch == ')' && groupDepth != 0)
                        {
                            groupDepth--;
                        }
                        else if (ch == ')' || ch == ']' || ch == '}')
                        {
                            // Treat this unbalanced bracket as the end of the recovered regex.
                            break;
                        }
                    }
                }

                p++;
            }

            // Trailing whitespace and semicolons are unlikely to belong to the regular expression.
            while (p > startOfRegExpBody)
            {
                (int ch, int size) = ScannerUTF8.DecodeLastRune(_utf8Text.AsSpan(0, p));
                if (StringUtilities.IsWhiteSpaceLike(ch) || ch == ';')
                {
                    p -= size;
                }
                else
                {
                    break;
                }
            }

            ErrorAt(DiagnosticMessages.UnterminatedRegularExpressionLiteral, _state.TokenStart, p - _state.TokenStart);
        }
        else
        {
            // Consume the closing slash, then consume identifier-part runes as flags.
            p++;
            RegularExpressionFlags regExpFlags = RegularExpressionFlags.None;
            while (p < _end)
            {
                (int ch, int size) = ScannerUTF8.DecodeRune(_utf8Text.AsSpan(p));
                if (ch == ScannerUTF8.RuneError || !IsIdentifierPart(ch))
                {
                    break;
                }

                if (reportErrors)
                {
                    if (!Regexp.TryGetRegularExpressionFlag(ch, out RegularExpressionFlags flag))
                    {
                        ErrorAt(DiagnosticMessages.UnknownRegularExpressionFlag, p, size);
                    }
                    else if ((regExpFlags & flag) != 0)
                    {
                        ErrorAt(DiagnosticMessages.DuplicateRegularExpressionFlag, p, size);
                    }
                    else if (((regExpFlags | flag) & RegularExpressionFlags.AnyUnicodeMode) == RegularExpressionFlags.AnyUnicodeMode)
                    {
                        ErrorAt(DiagnosticMessages.TheUnicodeUFlagAndTheUnicodeSetsVFlagCannotBeSetSimultaneously, p, size);
                    }
                    else
                    {
                        regExpFlags |= flag;
                        CheckRegularExpressionFlagAvailability(flag, p, size);
                    }
                }

                p += size;
            }

            if (reportErrors)
            {
                _state.Pos = startOfRegExpBody;
                int saveEnd = _end;
                int saveTokenPos = _state.TokenStart;
                TokenFlagSet saveTokenFlags = _state.TokenFlags;
                _end = endOfRegExpBody;
                var parser = new RegExpParser(
                    this,
                    endOfRegExpBody,
                    anyUnicodeMode: (regExpFlags & RegularExpressionFlags.AnyUnicodeMode) != 0,
                    unicodeSetsMode: (regExpFlags & RegularExpressionFlags.UnicodeSets) != 0,
                    annexB: true,
                    namedCaptureGroups: namedCaptureGroups);
                parser.Run();
                _end = saveEnd;
                _state.Pos = p;
                _state.TokenStart = saveTokenPos;
                _state.TokenFlags = saveTokenFlags;
            }
            else
            {
                _state.Pos = p;
            }
        }

        _state.Pos = p;
        _state.TokenValue = TextSlice(_state.TokenStart, _state.Pos);
        _state.Token = Kind.RegularExpressionLiteral;
        return _state.Token;
    }
}
