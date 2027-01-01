// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7), .reference/TypeScript/tsc/internal/scanner/scanner.go.
// Apache-2.0 modifications: translated the non-validating ReScanSlashToken lexical path, unterminated-literal recovery, and UTF-8 byte positions to C#.

using TypeScriptCS.Ast;
using TypeScriptCS.Diagnostics;
using StringUtilities = TypeScriptCS.StringUtil.StringUtil;
using TokenFlagSet = TypeScriptCS.Ast.TokenFlags;

namespace TypeScriptCS.Scanner;

public partial class Scanner
{
    /// <summary>Rescans a slash or slash-equals token as a regular-expression literal using the upstream lexical rules.</summary>
    /// <param name="reportErrors">Whether to run full flag and pattern validation. Validation is not yet ported; passing true for a slash token throws <see cref="NotSupportedException"/> before changing scanner state.</param>
    public Kind ReScanSlashToken(bool reportErrors = false)
    {
        if (_state.Token != Kind.SlashToken && _state.Token != Kind.SlashEqualsToken)
        {
            return _state.Token;
        }

        if (reportErrors)
        {
            throw new NotSupportedException(
                "ReScanSlashToken validation mode (reportErrors: true) requires the unported ECMAScript regular-expression parser.");
        }

        int startOfRegExpBody = _state.TokenStart + 1;
        int p = startOfRegExpBody;
        bool inEscape = false;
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

            // The upstream first pass also detects named capture groups here for reportErrors=true validation.
            // That state is unused by the supported reportErrors=false lexical path.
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
            // Consume the closing slash, then consume all identifier-part runes as flags without validating them.
            p++;
            while (p < _end)
            {
                (int ch, int size) = ScannerUTF8.DecodeRune(_utf8Text.AsSpan(p));
                if (ch == ScannerUTF8.RuneError || !IsIdentifierPart(ch))
                {
                    break;
                }

                p += size;
            }

            _state.Pos = p;
        }

        _state.Pos = p;
        _state.TokenValue = TextSlice(_state.TokenStart, _state.Pos);
        _state.Token = Kind.RegularExpressionLiteral;
        return _state.Token;
    }
}
