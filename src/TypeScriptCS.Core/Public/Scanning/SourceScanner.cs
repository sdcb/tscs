// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/scanner/scanner.go.
// Apache-2.0 modifications: public lifecycle-safe facade over the migrated UTF-8 scanner.

using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.Diagnostics;
using InternalScanner = TypeScriptCS.Scanner.Scanner;
using ScannerErrorCallback = TypeScriptCS.Scanner.ErrorCallback;

namespace TypeScriptCS.Public.Scanning;

/// <summary>
/// Scans JavaScript and TypeScript source text into lexical tokens with UTF-8 byte offsets.
/// </summary>
/// <remarks>
/// <para>
/// This type is a thin public facade over the migrated TypeScript scanner. It reports lexical tokens and scanner
/// diagnostics only; it does not parse, bind, type-check, or compile source text.
/// </para>
/// <para>
/// Constructor and <see cref="Reset(ReadOnlySpan{byte}, ScanOptions)"/> calls copy the input before returning.
/// Each <see cref="ScanToken"/> owns its text and diagnostics. Instances are not thread-safe: callers must synchronize
/// access to one scanner. Disposing a scanner releases its source buffers and rejects further operations with
/// <see cref="ObjectDisposedException"/>.
/// </para>
/// </remarks>
public sealed class SourceScanner : IDisposable
{
    private readonly InternalScanner _scanner;
    private readonly List<ScanDiagnostic> _pendingDiagnostics;
    private readonly ScannerErrorCallback _onError;
    private ScanToken _endOfFileToken;
    private bool _completed;
    private bool _disposed;

    /// <summary>
    /// Initializes a scanner from raw UTF-8 source bytes.
    /// </summary>
    /// <param name="utf8Source">
    /// The source bytes. The bytes are copied during construction, and offsets are measured against these original bytes.
    /// </param>
    /// <param name="options">The lexical scanning options.</param>
    public SourceScanner(ReadOnlySpan<byte> utf8Source, ScanOptions options = default)
    {
        _scanner = new InternalScanner();
        _pendingDiagnostics = new List<ScanDiagnostic>();
        _onError = CaptureDiagnostic;
        Reset(utf8Source, options);
    }

    /// <summary>
    /// Initializes a scanner from source text encoded as UTF-8.
    /// </summary>
    /// <param name="sourceText">The source text to encode as UTF-8 before scanning.</param>
    /// <param name="options">The lexical scanning options.</param>
    /// <exception cref="ArgumentNullException"><paramref name="sourceText"/> is <see langword="null"/>.</exception>
    public SourceScanner(string sourceText, ScanOptions options = default)
    {
        ArgumentNullException.ThrowIfNull(sourceText);
        _scanner = new InternalScanner();
        _pendingDiagnostics = new List<ScanDiagnostic>();
        _onError = CaptureDiagnostic;
        Reset(sourceText, options);
    }

    /// <summary>
    /// Replaces the source and scanning options, discarding the previous input and token state.
    /// </summary>
    /// <param name="utf8Source">
    /// The source bytes. The bytes are copied before this method returns, and offsets are measured against these
    /// original bytes.
    /// </param>
    /// <param name="options">The lexical scanning options.</param>
    /// <exception cref="ObjectDisposedException">The scanner has been disposed.</exception>
    public void Reset(ReadOnlySpan<byte> utf8Source, ScanOptions options = default)
    {
        PrepareReset(options);
        _scanner.SetTextBytes(utf8Source);
    }

    /// <summary>
    /// Replaces the source and scanning options, discarding the previous input and token state.
    /// </summary>
    /// <param name="sourceText">The source text to encode as UTF-8 before scanning.</param>
    /// <param name="options">The lexical scanning options.</param>
    /// <exception cref="ArgumentNullException"><paramref name="sourceText"/> is <see langword="null"/>.</exception>
    /// <exception cref="ObjectDisposedException">The scanner has been disposed.</exception>
    public void Reset(string sourceText, ScanOptions options = default)
    {
        ArgumentNullException.ThrowIfNull(sourceText);
        PrepareReset(options);
        _scanner.SetText(sourceText);
    }

    /// <summary>
    /// Scans and returns the next lexical token.
    /// </summary>
    /// <returns>
    /// The next token in source order. The <see cref="Kind.EndOfFile"/> token is returned when the end of input is
    /// reached, and subsequent calls return that same terminal token until the scanner is reset or disposed.
    /// </returns>
    /// <exception cref="ObjectDisposedException">The scanner has been disposed.</exception>
    public ScanToken NextToken()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_completed)
        {
            return _endOfFileToken;
        }

        _pendingDiagnostics.Clear();
        Kind kind = _scanner.Scan();
        ScanDiagnostic[]? diagnostics = _pendingDiagnostics.Count == 0 ? null : _pendingDiagnostics.ToArray();
        if (diagnostics is not null)
        {
            _pendingDiagnostics.Clear();
        }

        var token = new ScanToken(kind, _scanner.TokenRange(), _scanner.TokenText(), diagnostics);
        if (kind == Kind.EndOfFile)
        {
            _completed = true;
            _endOfFileToken = token;
        }

        return token;
    }

    /// <summary>
    /// Releases the source buffers and token state held by this scanner.
    /// </summary>
    /// <remarks>
    /// Tokens returned before disposal remain valid. Calling this method more than once has no effect.
    /// </remarks>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _scanner.Reset();
        _pendingDiagnostics.Clear();
        _endOfFileToken = default;
        _completed = false;
        _disposed = true;
    }

    private void PrepareReset(ScanOptions options)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _scanner.Reset();
        _pendingDiagnostics.Clear();
        _endOfFileToken = default;
        _completed = false;

        _scanner.SetLanguageVariant(options.LanguageVariant);
        _scanner.SetScriptTarget(options.ScriptTarget);
        _scanner.SetSkipTrivia(!options.IncludeTrivia);
        _scanner.SetOnError(_onError);
    }

    private void CaptureDiagnostic(Message diagnostic, int start, int length, params object?[]? args)
    {
        int end = unchecked(start + length);
        string message = args is { Length: > 0 } ? diagnostic.Format(args) : diagnostic.Text;
        _pendingDiagnostics.Add(new ScanDiagnostic(
            diagnostic.Code,
            diagnostic.Category,
            new TextRange(start, end),
            message));
    }
}
