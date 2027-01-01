// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream file: tsc/internal/scanner/scanner.go.
// Apache-2.0 modifications: ported rescans and JSX token/identifier/attribute scanners to C#.

using TypeScriptCS.Ast;
using TypeScriptCS.Diagnostics;
using StringUtilities = TypeScriptCS.StringUtil.StringUtil;

namespace TypeScriptCS.Scanner;

public partial class Scanner
{
    /// <summary>Rescans a &lt;&lt; token as a single &lt; token.</summary>
    public Kind ReScanLessThanToken()
    {
        if (_state.Token == Kind.LessThanLessThanToken)
        {
            _state.Pos = _state.TokenStart + 1;
            _state.Token = Kind.LessThanToken;
        }
        return _state.Token;
    }

    /// <summary>Rescans a greater-than token into the longest matching greater-than operator.</summary>
    public Kind ReScanGreaterThanToken()
    {
        if (_state.Token == Kind.GreaterThanToken)
        {
            ReScanGreaterThanTokenInner();
        }
        return _state.Token;
    }

    private void ReScanGreaterThanTokenInner()
    {
        _state.Pos = _state.TokenStart + 1;
        if (Char() == '>')
        {
            if (CharAt(1) == '>')
            {
                if (CharAt(2) == '=')
                {
                    _state.Pos += 3;
                    _state.Token = Kind.GreaterThanGreaterThanGreaterThanEqualsToken;
                }
                else
                {
                    _state.Pos += 2;
                    _state.Token = Kind.GreaterThanGreaterThanGreaterThanToken;
                }
            }
            else if (CharAt(1) == '=')
            {
                _state.Pos += 2;
                _state.Token = Kind.GreaterThanGreaterThanEqualsToken;
            }
            else
            {
                _state.Pos++;
                _state.Token = Kind.GreaterThanGreaterThanToken;
            }
        }
        else if (Char() == '=')
        {
            _state.Pos++;
            _state.Token = Kind.GreaterThanEqualsToken;
        }
    }

    /// <summary>Rescans a template token from its token start.</summary>
    public Kind ReScanTemplateToken(bool isTaggedTemplate)
    {
        _state.Pos = _state.TokenStart;
        _state.Token = ScanTemplateAndSetTokenValue(!isTaggedTemplate);
        return _state.Token;
    }

    /// <summary>Rescans a *= token as an equals token after the asterisk.</summary>
    public Kind ReScanAsteriskEqualsToken()
    {
        if (_state.Token != Kind.AsteriskEqualsToken)
        {
            throw new InvalidOperationException("'ReScanAsteriskEqualsToken' should only be called on a '*='");
        }
        _state.Pos = _state.TokenStart + 1;
        _state.Token = Kind.EqualsToken;
        return _state.Token;
    }

    /// <summary>Rescans the current token as JSX text from its full start.</summary>
    public Kind ReScanJsxToken(bool allowMultilineJsxText)
    {
        _state.Pos = _state.FullStartPos;
        _state.TokenStart = _state.FullStartPos;
        _state.Token = ScanJsxTokenEx(allowMultilineJsxText);
        return _state.Token;
    }

    /// <summary>Rescans a private identifier token as a hash token.</summary>
    public Kind ReScanHashToken()
    {
        if (_state.Token == Kind.PrivateIdentifier)
        {
            _state.Pos = _state.TokenStart + 1;
            _state.Token = Kind.HashToken;
        }
        return _state.Token;
    }

    /// <summary>Rescans a ?? token as a single ? token.</summary>
    public Kind ReScanQuestionToken()
    {
        if (_state.Token != Kind.QuestionQuestionToken)
        {
            throw new InvalidOperationException("'reScanQuestionToken' should only be called on a '??'");
        }
        _state.Pos = _state.TokenStart + 1;
        _state.Token = Kind.QuestionToken;
        return _state.Token;
    }

    /// <summary>Scans the next JSX token, allowing multiline JSX text.</summary>
    public Kind ScanJsxToken()
    {
        return ScanJsxTokenEx(true);
    }

    /// <summary>Scans the next JSX token with an explicit multiline-text policy.</summary>
    public Kind ScanJsxTokenEx(bool allowMultilineJsxText)
    {
        _state.FullStartPos = _state.Pos;
        _state.TokenStart = _state.Pos;
        int ch = Char();
        if (ch < 0)
        {
            _state.Token = Kind.EndOfFile;
        }
        else if (ch == '<')
        {
            if (CharAt(1) == '/')
            {
                _state.Pos += 2;
                _state.Token = Kind.LessThanSlashToken;
            }
            else
            {
                _state.Pos++;
                _state.Token = Kind.LessThanToken;
            }
        }
        else if (ch == '{')
        {
            _state.Pos++;
            _state.Token = Kind.OpenBraceToken;
        }
        else
        {
            int firstNonWhitespace = 0;
            while (true)
            {
                (ch, int size) = CharAndSize();
                if (size == 0 || ch == '{')
                {
                    break;
                }
                if (ch == '<')
                {
                    if (IsConflictMarkerTrivia(_utf8Text, _state.Pos))
                    {
                        _state.Pos = ScanConflictMarkerTrivia(_utf8Text, _state.Pos, ErrorAt);
                        _state.Token = Kind.ConflictMarkerTrivia;
                        return _state.Token;
                    }
                    break;
                }
                if (ch == '>')
                {
                    ErrorAt(DiagnosticMessages.UnexpectedTokenDidYouMeanOrGt, _state.Pos, 1);
                }
                else if (ch == '}')
                {
                    ErrorAt(DiagnosticMessages.UnexpectedTokenDidYouMeanOrRbrace, _state.Pos, 1);
                }
                if (StringUtilities.IsLineBreak(ch) && firstNonWhitespace == 0)
                {
                    firstNonWhitespace = -1;
                }
                else if (!allowMultilineJsxText && StringUtilities.IsLineBreak(ch) && firstNonWhitespace > 0)
                {
                    break;
                }
                else if (!StringUtilities.IsWhiteSpaceLike(ch))
                {
                    firstNonWhitespace = _state.Pos;
                }
                _state.Pos += size;
            }
            _state.TokenValue = TextSlice(_state.FullStartPos, _state.Pos);
            _state.Token = firstNonWhitespace == -1 ? Kind.JsxTextAllWhiteSpaces : Kind.JsxText;
        }
        return _state.Token;
    }

    /// <summary>Extends a scanned identifier or keyword into a JSX identifier.</summary>
    public Kind ScanJsxIdentifier()
    {
        if (_state.Token != Kind.PrivateIdentifier && TokenIsIdentifierOrKeyword(_state.Token))
        {
            _state.TokenValue = (_state.TokenValue ?? string.Empty) + ScanIdentifierParts(IdentifierVariant.JSX);
            _state.Token = GetIdentifierToken(_state.TokenValue);
        }
        return _state.Token;
    }

    /// <summary>Scans a JSX attribute value or delegates to normal token scanning.</summary>
    public Kind ScanJsxAttributeValue()
    {
        _state.FullStartPos = _state.Pos;
        while (true)
        {
            (int ch, int size) = CharAndSize();
            if (size <= 0 || !StringUtilities.IsWhiteSpaceLike(ch))
            {
                break;
            }
            _state.Pos += size;
        }
        _state.TokenStart = _state.Pos;
        return Char() switch
        {
            '"' or '\'' => ScanJsxQuotedAttributeValue(),
            _ => Scan(),
        };
    }

    private Kind ScanJsxQuotedAttributeValue()
    {
        _state.TokenValue = ScanString(true);
        _state.Token = Kind.StringLiteral;
        return _state.Token;
    }

    /// <summary>Rescans a JSX attribute value from its full start.</summary>
    public Kind ReScanJsxAttributeValue()
    {
        _state.Pos = _state.FullStartPos;
        _state.TokenStart = _state.FullStartPos;
        return ScanJsxAttributeValue();
    }
}
