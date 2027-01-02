// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/scanner/scanner.go.
// Apache-2.0 modifications for TypeScriptCS, including optimized JIT code generation
// for Rewind state restoration and bounded raw-byte source views.

using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Text;
using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.Diagnostics;
using StringUtilities = TypeScriptCS.StringUtil.StringUtil;
using TokenFlagSet = TypeScriptCS.Ast.TokenFlags;

namespace TypeScriptCS.Scanner;

/// <summary>Reports a diagnostic at a UTF-8 byte position with optional message arguments.</summary>
public delegate void ErrorCallback(Message diagnostic, int start, int length, params object?[]? args);

internal enum IdentifierVariant : int
{
    Standard = 0,
    JSX = 1,
    RegExpGroupName = 2,
}

/// <summary>Flags controlling escape-sequence scanning.</summary>
[Flags]
public enum EscapeSequenceScanningFlags : int
{
    /// <summary>Scans a string literal escape sequence.</summary>
    String = 1 << 0,

    /// <summary>Reports invalid escape sequences through the error callback.</summary>
    ReportErrors = 1 << 1,

    /// <summary>Scans a regular-expression escape sequence.</summary>
    RegularExpression = 1 << 2,

    /// <summary>Permits Annex B escape sequences.</summary>
    AnnexB = 1 << 3,

    /// <summary>Treats the escape sequence as Unicode-mode input.</summary>
    AnyUnicodeMode = 1 << 4,

    /// <summary>Scans an atom escape inside a regular expression.</summary>
    AtomEscape = 1 << 5,

    /// <summary>Reports regular-expression escape errors.</summary>
    ReportInvalidEscapeErrors = RegularExpression | ReportErrors,

    /// <summary>Allows extended Unicode escapes in string and Unicode-mode contexts.</summary>
    AllowExtendedUnicodeEscape = String | AnyUnicodeMode,
}

/// <summary>Snapshot of the scanner's current token state.</summary>
public struct ScannerState
{
    internal int Pos;
    internal int FullStartPos;
    internal int TokenStart;
    internal Kind Token;
    internal string? TokenValue;
    internal TokenFlagSet TokenFlags;
    internal CommentDirective[]? CommentDirectives;
    internal int SkipJSDocLeadingAsterisks;
}

/// <summary>Options controlling where trivia skipping stops.</summary>
public sealed class SkipTriviaOptions
{
    /// <summary>Gets or sets whether to stop immediately after consuming a line break.</summary>
    public bool StopAfterLineBreak { get; set; }

    /// <summary>Gets or sets whether to stop before comments.</summary>
    public bool StopAtComments { get; set; }

    /// <summary>Gets or sets whether the text is inside a JSDoc comment where one leading asterisk is skipped.</summary>
    public bool InJSDoc { get; set; }
}

/// <summary>Scans TypeScript source text while retaining UTF-8 byte offsets.</summary>
public partial class Scanner
{
    private const byte MaxASCIICharacter = 127;
    private const int MergeConflictMarkerLength = 7;

    private static readonly bool[] IsASCIIIdentifierPart = BuildASCIIIdentifierPartTable();

    private string _text = string.Empty;
    private byte[] _utf8Text = [];
    private int _end;
    private LanguageVariant _languageVariant;
    private ScriptTarget _scriptTarget;
    private bool _skipTrivia = true;
    private ErrorCallback? _onError;
    private ScannerState _state;
    private readonly Dictionary<string, string> _numberCache = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _hexNumberCache = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _hexDigitCache = new(StringComparer.Ordinal);

    /// <summary>Initializes a scanner with trivia skipping enabled.</summary>
    public Scanner()
    {
    }

    /// <summary>Creates a scanner with trivia skipping enabled.</summary>
    public static Scanner NewScanner()
    {
        return DefaultScanner();
    }

    private static Scanner DefaultScanner()
    {
        // Per-instance initialization mirrors defaultScanner in the Go source without shared mutable state.
        return new Scanner { _skipTrivia = true };
    }

    /// <summary>Resets all scanner configuration and token state while retaining reusable digit caches.</summary>
    public void Reset()
    {
        _numberCache.Clear();
        _hexNumberCache.Clear();
        _hexDigitCache.Clear();
        _text = string.Empty;
        _utf8Text = [];
        _end = 0;
        _languageVariant = default;
        _scriptTarget = default;
        _skipTrivia = true;
        _onError = null;
        _state = default;
    }

    /// <summary>Returns the source text supplied to SetText.</summary>
    public string Text()
    {
        return _text;
    }

    /// <summary>
    /// Returns an immutable view of the scanner's current raw UTF-8 source bytes.
    /// </summary>
    /// <remarks>
    /// The returned view keeps the immutable backing buffer alive even if the scanner
    /// later replaces or resets its source. The scanner never mutates a published buffer.
    /// </remarks>
    internal SourceTextBytes SourceBytes()
    {
        return SourceTextBytes.Wrap(_utf8Text).Slice(0, _end);
    }

    /// <summary>Returns the kind of the current token.</summary>
    public Kind Token()
    {
        return _state.Token;
    }

    /// <summary>Returns the flags associated with the current token.</summary>
    public TokenFlagSet TokenFlags()
    {
        return _state.TokenFlags;
    }

    /// <summary>Returns the UTF-8 byte position where the current token and its leading trivia begin.</summary>
    public int TokenFullStart()
    {
        return _state.FullStartPos;
    }

    /// <summary>Returns the UTF-8 byte position where the current non-trivia token begins.</summary>
    public int TokenStart()
    {
        return _state.TokenStart;
    }

    /// <summary>Returns the UTF-8 byte position immediately after the current token.</summary>
    public int TokenEnd()
    {
        return _state.Pos;
    }

    /// <summary>Returns the source text of the current token between its UTF-8 byte offsets.</summary>
    public string TokenText()
    {
        return TextSlice(_state.TokenStart, _state.Pos);
    }

    /// <summary>Returns the original bytes of the current token between its UTF-8 byte offsets.</summary>
    public ReadOnlySpan<byte> TokenTextBytes()
    {
        return _utf8Text.AsSpan(_state.TokenStart, _state.Pos - _state.TokenStart);
    }

    /// <summary>Returns the parsed value of the current token.</summary>
    public string TokenValue()
    {
        return _state.TokenValue ?? string.Empty;
    }

    /// <summary>Returns the current token's UTF-8 byte range.</summary>
    public TextRange TokenRange()
    {
        return new TextRange(_state.TokenStart, _state.Pos);
    }

    /// <summary>Returns comment directives accumulated in the current token state.</summary>
    public IReadOnlyList<CommentDirective> CommentDirectives()
    {
        return _state.CommentDirectives ?? [];
    }

    /// <summary>Captures a value snapshot of the current scanner state.</summary>
    public ScannerState Mark()
    {
        return _state;
    }

    /// <summary>Restores a state previously returned by Mark.</summary>
    // Optimized JIT code expands the whole-struct copy into two reference assignments
    // and scalar/vector moves; the Tier0 path otherwise calls the bulk write-barrier helper.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public void Rewind(ScannerState state)
    {
        _state = state;
    }

    /// <summary>Resets the scanner to a UTF-8 byte position without clearing token flags.</summary>
    public void ResetPos(int pos)
    {
        if (pos < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(pos), "Cannot reset token state to negative position");
        }
        _state.Pos = pos;
        _state.FullStartPos = pos;
        _state.TokenStart = pos;
    }

    /// <summary>Resets the scanner position, token kind, token value, and token flags.</summary>
    public void ResetTokenState(int pos)
    {
        ResetPos(pos);
        _state.Token = Kind.Unknown;
        _state.TokenValue = string.Empty;
        _state.TokenFlags = TokenFlagSet.None;
    }

    /// <summary>Adjusts the count of leading JSDoc asterisks skipped during trivia scanning.</summary>
    public void SetSkipJSDocLeadingAsterisks(bool skip)
    {
        _state.SkipJSDocLeadingAsterisks += skip ? 1 : -1;
    }

    /// <summary>Configures whether the scanner skips trivia.</summary>
    public void SetSkipTrivia(bool skip)
    {
        _skipTrivia = skip;
    }

    /// <summary>Returns whether the current token contains a Unicode escape.</summary>
    public bool HasUnicodeEscape()
    {
        return (_state.TokenFlags & TokenFlagSet.UnicodeEscape) != 0;
    }

    /// <summary>Returns whether the current token contains an extended Unicode escape.</summary>
    public bool HasExtendedUnicodeEscape()
    {
        return (_state.TokenFlags & TokenFlagSet.ExtendedUnicodeEscape) != 0;
    }

    /// <summary>Returns whether a line break precedes the current token.</summary>
    public bool HasPrecedingLineBreak()
    {
        return (_state.TokenFlags & TokenFlagSet.PrecedingLineBreak) != 0;
    }

    /// <summary>Returns whether a JSDoc comment precedes the current token.</summary>
    public bool HasPrecedingJSDocComment()
    {
        return (_state.TokenFlags & TokenFlagSet.PrecedingJSDocComment) != 0;
    }

    /// <summary>Returns whether leading JSDoc asterisks precede the current token.</summary>
    public bool HasPrecedingJSDocLeadingAsterisks()
    {
        return (_state.TokenFlags & TokenFlagSet.PrecedingJSDocLeadingAsterisks) != 0;
    }

    /// <summary>Returns whether the preceding JSDoc comment contains an @deprecated tag.</summary>
    public bool HasPrecedingJSDocWithDeprecatedTag()
    {
        return (_state.TokenFlags & TokenFlagSet.PrecedingJSDocWithDeprecated) != 0;
    }

    /// <summary>Returns whether the preceding JSDoc comment contains an @see or @link tag.</summary>
    public bool HasPrecedingJSDocWithSeeOrLink()
    {
        return (_state.TokenFlags & TokenFlagSet.PrecedingJSDocWithSeeOrLink) != 0;
    }

    // Scans a JSDoc comment for @deprecated, @see, and @link tags, setting the appropriate token flags.
    internal void ScanJSDocCommentForTags(string commentText)
    {
        ScanJSDocCommentForTags(SourceTextBytes.FromString(commentText));
    }

    // Scans raw UTF-8 comment bytes without decoding or allocating suffix substrings.
    internal void ScanJSDocCommentForTags(SourceTextBytes commentText)
    {
        while (true)
        {
            int index = commentText.IndexOf((byte)'@');
            if (index < 0)
            {
                return;
            }
            commentText = commentText.Slice(index + 1);
            if ((_state.TokenFlags & TokenFlagSet.PrecedingJSDocWithDeprecated) == 0 && HasJSDocTag(commentText, "deprecated"u8))
            {
                _state.TokenFlags |= TokenFlagSet.PrecedingJSDocWithDeprecated;
            }
            if ((_state.TokenFlags & TokenFlagSet.PrecedingJSDocWithSeeOrLink) == 0 &&
                (HasJSDocTag(commentText, "see"u8) ||
                 HasJSDocTag(commentText, "link"u8) ||
                 HasJSDocTag(commentText, "linkcode"u8) ||
                 HasJSDocTag(commentText, "linkplain"u8)))
            {
                _state.TokenFlags |= TokenFlagSet.PrecedingJSDocWithSeeOrLink;
            }
            if ((_state.TokenFlags & (TokenFlagSet.PrecedingJSDocWithDeprecated | TokenFlagSet.PrecedingJSDocWithSeeOrLink)) ==
                (TokenFlagSet.PrecedingJSDocWithDeprecated | TokenFlagSet.PrecedingJSDocWithSeeOrLink))
            {
                return;
            }
        }
    }

    private static bool HasJSDocTag(SourceTextBytes text, ReadOnlySpan<byte> tag)
    {
        if (!text.AsSpan().StartsWith(tag))
        {
            return false;
        }
        if (text.Length == tag.Length)
        {
            return true;
        }
        byte ch = text[tag.Length];
        return ch is (byte)' ' or (byte)'\t' or (byte)'\n' or (byte)'\r' or (byte)'}' or (byte)'*';
    }

    /// <summary>Sets the source text and resets token state while preserving scanner configuration.</summary>
    public void SetText(string text)
    {
        _text = text;
        SetTextBytesCore(ScannerUTF8.Encode(text));
    }

    /// <summary>Copies raw source bytes and resets token state while preserving scanner configuration.</summary>
    public void SetTextBytes(ReadOnlySpan<byte> text)
    {
        byte[] bytes = text.ToArray();
        _text = ScannerUTF8.Decode(bytes);
        SetTextBytesCore(bytes);
    }

    private void SetTextBytesCore(byte[] bytes)
    {
        _utf8Text = bytes;
        _end = bytes.Length;
        _state = default;
    }

    /// <summary>
    /// Restricts scanning to a prefix of the current raw UTF-8 source without replacing or copying its backing buffer.
    /// </summary>
    /// <remarks>
    /// Like <see cref="SetText"/>, this resets token state while preserving scanner configuration. The full immutable
    /// backing buffer and the original <see cref="Text"/> value remain intact, so a later call can restore a larger end.
    /// </remarks>
    internal void SetTextEnd(int end)
    {
        if ((uint)end > (uint)_utf8Text.Length)
        {
            throw new ArgumentOutOfRangeException(nameof(end));
        }

        _end = end;
        _state = default;
    }

    /// <summary>Sets the language variant used for JSX-sensitive scans.</summary>
    public void SetLanguageVariant(LanguageVariant languageVariant)
    {
        _languageVariant = languageVariant;
    }

    /// <summary>Sets the ECMAScript target used by the scanner.</summary>
    public void SetScriptTarget(ScriptTarget scriptTarget)
    {
        _scriptTarget = scriptTarget;
    }

    /// <summary>Sets the callback used to report scanner diagnostics.</summary>
    public void SetOnError(ErrorCallback? errorCallback)
    {
        _onError = errorCallback;
    }

    private void Error(Message diagnostic)
    {
        ErrorAt(diagnostic, _state.Pos, 0);
    }

    private void ErrorAt(Message diagnostic, int pos, int length, params object?[]? args)
    {
        _onError?.Invoke(diagnostic, pos, length, args is { Length: > 0 } ? args : null);
    }

    internal ScriptTarget LanguageVersion()
    {
        return _scriptTarget == ScriptTarget.None ? ScriptTarget.Latest : _scriptTarget;
    }

    // Even though this returns a rune-like int, it only decodes the current byte.
    // Callers must compare against ScannerUTF8.RuneSelf before assuming it is a complete character.
    internal int Char()
    {
        return _state.Pos < _end ? _utf8Text[_state.Pos] : -1;
    }

    // This returns a rune-like int, but only decodes the byte at the relative offset.
    internal int CharAt(int offset)
    {
        if (_state.Pos + offset < _end)
        {
            return _utf8Text[_state.Pos + offset];
        }
        return -1;
    }

    internal (int Rune, int Size) CharAndSize()
    {
        if (_state.Pos < _end)
        {
            byte b = _utf8Text[_state.Pos];
            if (b < ScannerUTF8.RuneSelf)
            {
                return (b, 1);
            }
            return ScannerUTF8.DecodeRune(_utf8Text.AsSpan(_state.Pos, _end - _state.Pos));
        }
        if (_state.Pos == _end)
        {
            return (ScannerUTF8.RuneError, 0);
        }
        throw new ArgumentOutOfRangeException(nameof(_state.Pos));
    }

    private static bool[] BuildASCIIIdentifierPartTable()
    {
        bool[] table = new bool[256];
        for (int b = 0; b < table.Length; b++)
        {
            table[b] = b >= 'a' && b <= 'z' || b >= 'A' && b <= 'Z' ||
                b >= '0' && b <= '9' || b == '_' || b == '$';
        }
        return table;
    }

    // Advances over the longest run of ASCII bytes satisfying pred, stopping before non-ASCII bytes.
    internal void ScanASCIIWhile(Func<byte, bool> pred)
    {
        ReadOnlySpan<byte> text = _utf8Text.AsSpan(_state.Pos, _end - _state.Pos);
        int i = 0;
        while (i < text.Length)
        {
            byte b = text[i];
            if (b >= ScannerUTF8.RuneSelf || !pred(b))
            {
                break;
            }
            i++;
        }
        _state.Pos += i;
    }

    internal void ProcessCommentDirective(int start, int end, bool multiline)
    {
        // Skip starting slashes and whitespace.
        int pos = start;
        if (multiline)
        {
            while (pos < end && (_utf8Text[pos] == ' ' || _utf8Text[pos] == '\t'))
            {
                pos++;
            }
            while (pos < end && (_utf8Text[pos] == '/' || _utf8Text[pos] == '*'))
            {
                pos++;
            }
        }
        else
        {
            pos += 2;
            while (pos < end && _utf8Text[pos] == '/')
            {
                pos++;
            }
        }
        while (pos < end && (_utf8Text[pos] == ' ' || _utf8Text[pos] == '\t'))
        {
            pos++;
        }
        if (!(pos < end && _utf8Text[pos] == '@'))
        {
            return;
        }
        pos++;

        ReadOnlySpan<byte> remaining = _utf8Text.AsSpan(pos, _end - pos);
        CommentDirectiveKind kind;
        if (ScannerUTF8.StartsWithASCII(remaining, "ts-expect-error"))
        {
            kind = CommentDirectiveKind.ExpectError;
        }
        else if (ScannerUTF8.StartsWithASCII(remaining, "ts-ignore"))
        {
            kind = CommentDirectiveKind.Ignore;
        }
        else
        {
            return;
        }

        CommentDirective[] existing = _state.CommentDirectives ?? [];
        CommentDirective[] updated = new CommentDirective[existing.Length + 1];
        Array.Copy(existing, updated, existing.Length);
        updated[^1] = new CommentDirective(new TextRange(start, end), kind);
        _state.CommentDirectives = updated;
    }

    internal bool ScanIdentifier(int prefixLength, IdentifierVariant variant)
    {
        return ScanIdentifier(prefixLength, variant, out _);
    }

    private bool ScanIdentifier(int prefixLength, IdentifierVariant variant, out Kind tokenKind)
    {
        tokenKind = Kind.Unknown;
        int start = _state.Pos;
        _state.Pos += prefixLength;
        int identifierStart = _state.Pos;
        int ch = Char();

        // Fast path for simple ASCII identifiers.
        if (variant != IdentifierVariant.JSX && (StringUtilities.IsASCIILetter(ch) || ch == '_' || ch == '$'))
        {
            _state.Pos++;
            ScanASCIIWhile(b => IsASCIIIdentifierPart[b]);
            ch = Char();
            if (ch < ScannerUTF8.RuneSelf && ch != '\\')
            {
                if (prefixLength == 0 && variant == IdentifierVariant.Standard)
                {
                    if (TryMatchASCIIKeyword(start, _state.Pos, out Kind keywordKind, out string keywordText))
                    {
                        _state.TokenValue = keywordText;
                        tokenKind = keywordKind;
                        return true;
                    }

                    _state.TokenValue = TextSlice(start, _state.Pos);
                    tokenKind = Kind.Identifier;
                    return true;
                }

                _state.TokenValue = TextSlice(start, _state.Pos);
                return true;
            }
            _state.Pos = identifierStart;
        }

        (ch, int size) = CharAndSize();
        if (IsIdentifierStart(ch))
        {
            LanguageVariant languageVariant = variant == IdentifierVariant.JSX
                ? LanguageVariant.JSX
                : LanguageVariant.Standard;
            while (true)
            {
                _state.Pos += size;
                (ch, size) = CharAndSize();
                if (!IsIdentifierPartEx(ch, languageVariant))
                {
                    break;
                }
            }
            _state.TokenValue = TextSlice(start, _state.Pos);
            if (ch == '\\')
            {
                _state.TokenValue += ScanIdentifierParts(variant);
            }
            return true;
        }

        if (ch == '\\')
        {
            (int escaped, bool ok) = ScanIdentifierEscape(
                IsIdentifierStart,
                variant == IdentifierVariant.RegExpGroupName);
            if (ok)
            {
                _state.TokenValue = TextSlice(start, identifierStart) +
                    ScannerUTF8.DecodeCodePoint(escaped) +
                    ScanIdentifierParts(variant);
                return true;
            }
        }
        return false;
    }

    /// <summary>Matches an ASCII identifier byte range against the keyword table without decoding or allocating.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private bool TryMatchASCIIKeyword(int start, int end, out Kind kind, out string text)
    {
        kind = Kind.Unknown;
        text = string.Empty;
        int length = end - start;
        if (length < MinKeywordLength || length > MaxKeywordLength)
        {
            return false;
        }

        ReadOnlySpan<byte> bytes = _utf8Text.AsSpan(start, length);
        if (bytes[0] < (byte)'a' || bytes[0] > (byte)'z')
        {
            return false;
        }

        KeywordEntry entry = KeywordTable[KeywordHash(bytes, KeywordHashMultiplier)];
        string? candidate = entry.Text;
        if (candidate is null || candidate.Length != length)
        {
            return false;
        }

        for (int index = 0; index < length; index++)
        {
            if (bytes[index] != (byte)candidate[index])
            {
                return false;
            }
        }

        kind = entry.Kind;
        text = candidate;
        return true;
    }

    internal string ScanIdentifierParts(IdentifierVariant variant)
    {
        StringBuilder builder = new();
        int start = _state.Pos;
        LanguageVariant languageVariant = variant == IdentifierVariant.JSX
            ? LanguageVariant.JSX
            : LanguageVariant.Standard;
        while (true)
        {
            (int ch, int size) = CharAndSize();
            if (IsIdentifierPartEx(ch, languageVariant))
            {
                _state.Pos += size;
                continue;
            }
            if (ch == '\\')
            {
                int escapeStart = _state.Pos;
                (int escaped, bool ok) = ScanIdentifierEscape(
                    c => IsIdentifierPartEx(c, languageVariant),
                    variant == IdentifierVariant.RegExpGroupName);
                if (ok)
                {
                    builder.Append(TextSlice(start, escapeStart));
                    ScannerUTF8.AppendRune(builder, escaped);
                    start = _state.Pos;
                    continue;
                }
            }
            break;
        }
        builder.Append(TextSlice(start, _state.Pos));
        return builder.ToString();
    }

    internal (int Escaped, bool Ok) ScanIdentifierEscape(Func<int, bool> isValid, bool allowSurrogatePairEscape)
    {
        int escaped = PeekUnicodeEscape();
        if (escaped >= 0 && isValid(escaped))
        {
            return (ScanUnicodeEscape(true), true);
        }
        if (allowSurrogatePairEscape && CharAt(2) != '{' && StringUtilities.IsHighSurrogate(escaped))
        {
            // RegExpIdentifierName accepts a surrogate pair of Unicode escapes even in non-Unicode mode.
            int savedPos = _state.Pos;
            TokenFlagSet savedTokenFlags = _state.TokenFlags;
            ScanUnicodeEscape(false);
            if (CharAt(2) != '{')
            {
                (int codePoint, bool ok) = ScanLowSurrogateEscape(escaped);
                if (ok && isValid(codePoint))
                {
                    return (codePoint, true);
                }
            }
            _state.Pos = savedPos;
            _state.TokenFlags = savedTokenFlags;
        }
        return (0, false);
    }

    // Known to be at \u.
    internal int ScanUnicodeEscape(bool shouldEmitInvalidEscapeError)
    {
        _state.Pos += 2;
        int start = _state.Pos;
        bool extended = Char() == '{';
        string hexDigits;
        if (extended)
        {
            _state.Pos++;
            hexDigits = ScanHexDigits(1, true, false);
        }
        else
        {
            _state.TokenFlags |= TokenFlagSet.UnicodeEscape;
            hexDigits = ScanHexDigits(4, false, false);
        }
        if (hexDigits.Length == 0)
        {
            _state.TokenFlags |= TokenFlagSet.ContainsInvalidEscape;
            if (shouldEmitInvalidEscapeError)
            {
                Error(DiagnosticMessages.HexadecimalDigitExpected);
            }
            return -1;
        }

        int hexValue = ParseHexInt32(hexDigits);
        if (extended)
        {
            bool isInvalidExtendedEscape = false;
            if (hexValue > 0x10FFFF)
            {
                if (shouldEmitInvalidEscapeError)
                {
                    ErrorAt(
                        DiagnosticMessages.AnExtendedUnicodeEscapeValueMustBeBetween0x0And0x10FFFFInclusive,
                        start + 1,
                        _state.Pos - start - 1);
                }
                isInvalidExtendedEscape = true;
            }
            if (_state.Pos >= _end)
            {
                if (shouldEmitInvalidEscapeError)
                {
                    Error(DiagnosticMessages.UnexpectedEndOfText);
                }
                isInvalidExtendedEscape = true;
            }
            else if (Char() == '}')
            {
                _state.Pos++;
            }
            else
            {
                if (shouldEmitInvalidEscapeError)
                {
                    Error(DiagnosticMessages.UnterminatedUnicodeEscapeSequence);
                }
                isInvalidExtendedEscape = true;
            }
            if (isInvalidExtendedEscape)
            {
                _state.TokenFlags |= TokenFlagSet.ContainsInvalidEscape;
                return -1;
            }
            _state.TokenFlags |= TokenFlagSet.ExtendedUnicodeEscape;
        }
        return hexValue;
    }

    internal (int CodePoint, bool Ok) ScanLowSurrogateEscape(int high)
    {
        if (Char() != '\\' || CharAt(1) != 'u')
        {
            return (0, false);
        }
        int savedPos = _state.Pos;
        TokenFlagSet savedTokenFlags = _state.TokenFlags;
        int low = ScanUnicodeEscape(false);
        if (StringUtilities.IsLowSurrogate(low))
        {
            return (StringUtilities.SurrogatePairToCodePoint(high, low), true);
        }
        _state.Pos = savedPos;
        _state.TokenFlags = savedTokenFlags;
        return (0, false);
    }

    // The current character is known to be a backslash. Returns the escaped code point or -1.
    internal int PeekUnicodeEscape()
    {
        if (CharAt(1) == 'u')
        {
            int savedPos = _state.Pos;
            TokenFlagSet savedTokenFlags = _state.TokenFlags;
            int codePoint = ScanUnicodeEscape(false);
            _state.Pos = savedPos;
            _state.TokenFlags = savedTokenFlags;
            return codePoint;
        }
        return -1;
    }

    internal string ScanHexDigits(int minCount, bool scanAsManyAsPossible, bool canHaveSeparators)
    {
        int digitCount = 0;
        int start = _state.Pos;
        bool allowSeparator = false;
        bool isPreviousTokenSeparator = false;
        while (digitCount < minCount || scanAsManyAsPossible)
        {
            int ch = Char();
            if (StringUtilities.IsHexDigit(ch))
            {
                allowSeparator = canHaveSeparators;
                isPreviousTokenSeparator = false;
                digitCount++;
            }
            else if (canHaveSeparators && ch == '_')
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
        if (digitCount < minCount)
        {
            return string.Empty;
        }

        string digits = TextSlice(start, _state.Pos);
        if (_hexDigitCache.TryGetValue(digits, out string? cached))
        {
            return cached;
        }
        string original = digits;
        if ((_state.TokenFlags & TokenFlagSet.ContainsSeparator) != 0)
        {
            digits = digits.Replace("_", string.Empty, StringComparison.Ordinal);
        }
        digits = digits.ToLowerInvariant();
        _hexDigitCache[original] = digits;
        return digits;
    }

    private static int ParseHexInt32(string digits)
    {
        long value = 0;
        foreach (char ch in digits)
        {
            int digit = ch <= '9' ? ch - '0' : (ch | 0x20) - 'a' + 10;
            value = (value << 4) | (uint)digit;
            if (value > int.MaxValue)
            {
                value = int.MaxValue;
            }
        }
        return (int)value;
    }

    private string TextSlice(int start, int end)
    {
        return ScannerUTF8.Decode(_utf8Text.AsSpan(start, end - start));
    }

    /// <summary>Returns a keyword kind for an identifier value, or Identifier when it is not a keyword.</summary>
    public static Kind GetIdentifierToken(string str)
    {
        Kind keyword = LookupKeyword(str);
        return keyword != Kind.Unknown ? keyword : Kind.Identifier;
    }

    /// <summary>Returns whether text is a valid ECMAScript identifier.</summary>
    public static bool IsValidIdentifier(string s)
    {
        byte[] bytes = ScannerUTF8.Encode(s);
        if (bytes.Length == 0)
        {
            return false;
        }
        (int ch, int size) = ScannerUTF8.DecodeRune(bytes);
        if (!IsIdentifierStart(ch))
        {
            return false;
        }
        for (int i = size; i < bytes.Length;)
        {
            (ch, size) = ScannerUTF8.DecodeRune(bytes.AsSpan(i));
            if (!IsIdentifierPart(ch))
            {
                return false;
            }
            i += size;
        }
        return true;
    }

    /// <summary>Returns whether a code point can start an identifier.</summary>
    public static bool IsIdentifierStart(int ch)
    {
        return StringUtilities.IsASCIILetter(ch) || ch == '_' || ch == '$' ||
            ch >= ScannerUTF8.RuneSelf && StringUtilities.IsUnicodeIdentifierStart(ch);
    }

    /// <summary>Returns whether a code point can continue a standard identifier.</summary>
    public static bool IsIdentifierPart(int ch)
    {
        return IsIdentifierPartEx(ch, LanguageVariant.Standard);
    }

    /// <summary>Returns whether a code point can continue an identifier in the given language variant.</summary>
    public static bool IsIdentifierPartEx(int ch, LanguageVariant languageVariant)
    {
        return IsWordCharacter(ch) || ch == '$' ||
            ch >= ScannerUTF8.RuneSelf && StringUtilities.IsUnicodeIdentifierPart(ch) ||
            languageVariant == LanguageVariant.JSX && ch == '-';
    }

    /// <summary>Returns whether a code point is an identifier word character.</summary>
    internal static bool IsWordCharacter(int ch)
    {
        return StringUtilities.IsASCIILetter(ch) || StringUtilities.IsDigit(ch) || ch == '_';
    }

    /// <summary>Returns the canonical token text for a token kind.</summary>
    public static string TokenToString(Kind token)
    {
        return TokenToText[(int)token];
    }

    /// <summary>Returns the token kind whose canonical text is s, or Unknown.</summary>
    public static Kind StringToToken(string s)
    {
        return TextToToken.TryGetValue(s, out Kind kind) ? kind : Kind.Unknown;
    }

    /// <summary>Returns keywords longer than two bytes that are viable spelling suggestions.</summary>
    public static string[] GetViableKeywordSuggestions()
    {
        List<string> result = new(TextToKeyword.Count);
        foreach (string text in TextToKeyword.Keys)
        {
            if (ScannerUTF8.Encode(text).Length > 2)
            {
                result.Add(text);
            }
        }
        return [.. result];
    }

    /// <summary>Returns whether text at a UTF-8 byte position can begin trivia.</summary>
    internal static bool CouldStartTrivia(string text, int pos)
    {
        return CouldStartTrivia(SourceTextBytes.FromString(text), pos);
    }

    /// <summary>Returns whether a UTF-8 byte view can begin trivia at the supplied position.</summary>
    internal static bool CouldStartTrivia(SourceTextBytes text, int pos)
    {
        byte ch = text[pos];
        return ch is (byte)'\r' or (byte)'\n' or (byte)'\t' or (byte)'\v' or (byte)'\f' or (byte)' ' or
            (byte)'/' or (byte)'<' or (byte)'|' or (byte)'=' or (byte)'>'
            ? true
            : ch == (byte)'#'
                ? pos == 0
                : ch > MaxASCIICharacter;
    }

    /// <summary>Skips whitespace and trivia starting at a UTF-8 byte position.</summary>
    public static int SkipTrivia(string text, int pos)
    {
        if (pos < 0)
        {
            return pos;
        }
        return SkipTriviaEx(SourceTextBytes.FromString(text), pos, null);
    }

    /// <summary>Skips whitespace and trivia in an immutable UTF-8 byte view.</summary>
    internal static int SkipTrivia(SourceTextBytes text, int pos)
    {
        return SkipTriviaEx(text, pos, null);
    }

    /// <summary>Skips whitespace and trivia with explicit stopping options.</summary>
    public static int SkipTriviaEx(string text, int pos, SkipTriviaOptions? options)
    {
        if (pos < 0)
        {
            return pos;
        }
        return SkipTriviaEx(SourceTextBytes.FromString(text), pos, options);
    }

    /// <summary>Skips whitespace and trivia in an immutable UTF-8 byte view with explicit stopping options.</summary>
    internal static int SkipTriviaEx(SourceTextBytes text, int pos, SkipTriviaOptions? options)
    {
        if (pos < 0)
        {
            return pos;
        }
        bool stopAfterLineBreak = options?.StopAfterLineBreak ?? false;
        bool stopAtComments = options?.StopAtComments ?? false;
        bool inJSDoc = options?.InJSDoc ?? false;
        int textLen = text.Length;
        bool canConsumeStar = false;
        while (true)
        {
            if (pos >= textLen)
            {
                return pos;
            }
            (int ch, int size) = ScannerUTF8.DecodeRune(text.AsSpan(pos));
            switch (ch)
            {
                case '\r':
                    if (pos + 1 < textLen && text[pos + 1] == '\n')
                    {
                        pos++;
                    }
                    goto case '\n';
                case '\n':
                    pos++;
                    if (stopAfterLineBreak)
                    {
                        return pos;
                    }
                    canConsumeStar = inJSDoc;
                    continue;
                case '\t':
                case '\v':
                case '\f':
                case ' ':
                    pos++;
                    continue;
                case '/':
                    if (stopAtComments)
                    {
                        return pos;
                    }
                    if (pos + 1 < textLen)
                    {
                        if (text[pos + 1] == '/')
                        {
                            pos += 2;
                            while (pos < textLen)
                            {
                                (ch, size) = ScannerUTF8.DecodeRune(text.AsSpan(pos));
                                if (StringUtilities.IsLineBreak(ch))
                                {
                                    break;
                                }
                                pos += size;
                            }
                            canConsumeStar = false;
                            continue;
                        }
                        if (text[pos + 1] == '*')
                        {
                            pos += 2;
                            while (pos < textLen)
                            {
                                if (text[pos] == '*' && pos + 1 < textLen && text[pos + 1] == '/')
                                {
                                    pos += 2;
                                    break;
                                }
                                (_, size) = ScannerUTF8.DecodeRune(text.AsSpan(pos));
                                pos += size;
                            }
                            canConsumeStar = false;
                            continue;
                        }
                    }
                    return pos;
                case '<':
                case '|':
                case '=':
                case '>':
                    if (IsConflictMarkerTrivia(text, pos))
                    {
                        pos = ScanConflictMarkerTrivia(text, pos, null);
                        canConsumeStar = false;
                        continue;
                    }
                    return pos;
                case '#':
                    if (pos == 0 && IsShebangTrivia(text, pos))
                    {
                        pos = ScanShebangTrivia(text, pos);
                        canConsumeStar = false;
                        continue;
                    }
                    return pos;
                case '*':
                    if (canConsumeStar)
                    {
                        pos++;
                        canConsumeStar = false;
                        continue;
                    }
                    return pos;
                default:
                    if (ch > MaxASCIICharacter && StringUtilities.IsWhiteSpaceLike(ch))
                    {
                        pos += size;
                        continue;
                    }
                    return pos;
            }
        }
    }

    /// <summary>Returns whether a merge conflict marker starts at a UTF-8 byte position.</summary>
    internal static bool IsConflictMarkerTrivia(string text, int pos)
    {
        return IsConflictMarkerTrivia(SourceTextBytes.FromString(text), pos);
    }

    private static bool IsConflictMarkerTrivia(byte[] text, int pos)
    {
        return IsConflictMarkerTrivia(SourceTextBytes.Wrap(text), pos);
    }

    private static bool IsConflictMarkerTrivia(SourceTextBytes text, int pos)
    {
        if (pos < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(pos), "pos < 0");
        }
        if (pos + 1 >= text.Length || text[pos + 1] != text[pos])
        {
            return false;
        }

        bool atLineStart = pos == 0 || StringUtilities.IsLineBreak(text[pos - 1]);
        if (!atLineStart && text[pos - 1] > MaxASCIICharacter)
        {
            (int prev, _) = ScannerUTF8.DecodeLastRune(text.AsSpan(0, pos));
            atLineStart = StringUtilities.IsLineBreak(prev);
        }
        if (atLineStart)
        {
            byte ch = text[pos];
            if (pos + MergeConflictMarkerLength < text.Length)
            {
                for (int i = 0; i < MergeConflictMarkerLength; i++)
                {
                    if (text[pos + i] != ch)
                    {
                        return false;
                    }
                }
                return ch == '=' || text[pos + MergeConflictMarkerLength] == ' ';
            }
        }
        return false;
    }

    /// <summary>Scans one conflict marker and returns the next UTF-8 byte position.</summary>
    internal static int ScanConflictMarkerTrivia(string text, int pos, ErrorCallback? reportError = null)
    {
        return ScanConflictMarkerTrivia(SourceTextBytes.FromString(text), pos, reportError);
    }

    private static int ScanConflictMarkerTrivia(byte[] text, int pos, ErrorCallback? reportError)
    {
        return ScanConflictMarkerTrivia(SourceTextBytes.Wrap(text), pos, reportError);
    }

    private static int ScanConflictMarkerTrivia(SourceTextBytes text, int pos, ErrorCallback? reportError)
    {
        if (reportError is not null)
        {
            reportError(DiagnosticMessages.MergeConflictMarkerEncountered, pos, MergeConflictMarkerLength);
        }
        (int ch, int size) = ScannerUTF8.DecodeRune(text.AsSpan(pos));
        int length = text.Length;
        if (ch == '<' || ch == '>')
        {
            while (pos < length && !StringUtilities.IsLineBreak(ch))
            {
                pos += size;
                (ch, size) = ScannerUTF8.DecodeRune(text.AsSpan(pos));
            }
        }
        else
        {
            if (ch != '|' && ch != '=')
            {
                throw new InvalidOperationException("Assertion failed: ch must be either '|' or '='");
            }
            // Consume through the line before the next ======= or >>>>>>> marker.
            while (pos < length)
            {
                byte currentChar = text[pos];
                if ((currentChar == '=' || currentChar == '>') && currentChar != ch && IsConflictMarkerTrivia(text, pos))
                {
                    break;
                }
                pos++;
            }
        }
        return pos;
    }

    /// <summary>Returns whether text begins with a shebang at byte position zero.</summary>
    internal static bool IsShebangTrivia(string text, int pos)
    {
        return IsShebangTrivia(SourceTextBytes.FromString(text), pos);
    }

    internal static bool IsShebangTrivia(SourceTextBytes text, int pos)
    {
        if (text.Length < 2)
        {
            return false;
        }
        if (pos != 0)
        {
            throw new InvalidOperationException("Shebangs check must only be done at the start of the file");
        }
        return text[0] == '#' && text[1] == '!';
    }

    /// <summary>Returns the UTF-8 byte position immediately after a shebang.</summary>
    internal static int ScanShebangTrivia(string text, int pos)
    {
        return ScanShebangTrivia(SourceTextBytes.FromString(text), pos);
    }

    internal static int ScanShebangTrivia(SourceTextBytes text, int pos)
    {
        pos += 2;
        while (pos < text.Length)
        {
            (int ch, int size) = ScannerUTF8.DecodeRune(text.AsSpan(pos));
            if (StringUtilities.IsLineBreak(ch))
            {
                break;
            }
            pos += size;
        }
        return pos;
    }

    /// <summary>Returns the shebang including the opening #!, or an empty string.</summary>
    public static string GetShebang(string text)
    {
        return GetShebang(SourceTextBytes.FromString(text));
    }

    internal static string GetShebang(SourceTextBytes text)
    {
        if (!IsShebangTrivia(text, 0))
        {
            return string.Empty;
        }
        int end = ScanShebangTrivia(text, 0);
        return ScannerUTF8.Decode(text.AsSpan(0, end));
    }
}
