// Apache-2.0 modifications
// Ported from microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// internal/ast/diagnostic.go.

using TypeScriptCS.Core;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.SpanMap;
using TypeScriptCS.TsPath;

namespace TypeScriptCS.Ast;

/// <summary>Indicates how a diagnostic chain entry is recomputed during incremental builds.</summary>
internal enum RepopulateDiagnosticKind : int
{
    /// <summary>The resolution mode changed.</summary>
    ModeMismatch = 1,

    /// <summary>The referenced module was not found.</summary>
    ModuleNotFound = 2,
}

/// <summary>Stores the inputs needed to recompute a diagnostic chain entry during incremental builds.</summary>
internal sealed class RepopulateDiagnosticInfo
{
    /// <summary>Gets or sets the kind of repopulation to perform.</summary>
    public RepopulateDiagnosticKind Kind { get; set; }

    /// <summary>Gets or sets the module reference text.</summary>
    public string ModuleReference { get; set; } = string.Empty;

    /// <summary>Gets or sets the resolution mode; upstream <c>core.ResolutionMode</c> is an alias of <see cref="ModuleKind"/>.</summary>
    public ModuleKind Mode { get; set; }

    /// <summary>Gets or sets the package name.</summary>
    public string PackageName { get; set; } = string.Empty;
}

/// <summary>
/// Represents a compiler diagnostic, including its UTF-8 byte range, message identity,
/// message chain, related information, and incremental-build repopulation metadata.
/// </summary>
/// <remarks>
/// File association, path ordering, message chains, related information, and collection behavior
/// use the shared SourceFile contract. Nil and non-nil slices remain distinct. Content-mapper alias
/// spans display their original text without mutating stored arguments.
/// </remarks>
internal sealed partial class Diagnostic
{
    // Upstream fields are package-private; internal models Go package visibility in C#.
    internal SourceFile? _file;
    internal TextRange _loc;
    internal int _code;
    internal Category _category;
    internal Message? _message;
    internal string _source = string.Empty;
    internal string _messageText = string.Empty;
    internal Key _messageKey;
    internal string[]? _messageArgs;
    internal Diagnostic[]? _messageChain;
    internal Diagnostic[]? _relatedInformation;
    internal bool _reportsUnnecessary;
    internal bool _reportsDeprecated;
    internal bool _skippedOnNoEmit;
    internal RepopulateDiagnosticInfo? _repopulateInfo;

    /// <summary>Gets the associated source file, or <see langword="null"/> for a global diagnostic.</summary>
    public SourceFile? File() => _file;

    /// <summary>Gets the inclusive start UTF-8 byte offset.</summary>
    public int Pos() => _loc.Pos;

    /// <summary>Gets the exclusive end UTF-8 byte offset.</summary>
    public int End() => _loc.End;

    /// <summary>Gets the byte length using the upstream 32-bit TextPos subtraction.</summary>
    public int Len() => _loc.Len();

    /// <summary>Gets the diagnostic's UTF-8 byte range.</summary>
    public TextRange Loc() => _loc;

    /// <summary>Gets the numeric diagnostic code.</summary>
    public int Code() => _code;

    /// <summary>Gets the diagnostic category.</summary>
    public Category Category() => _category;

    /// <summary>Gets the custom source prefix, or the empty string when the diagnostic uses the default prefix.</summary>
    public string Source() => _source;

    /// <summary>Gets the pre-localized message text used for external diagnostics.</summary>
    public string MessageText() => _messageText;

    /// <summary>Gets the stable message key.</summary>
    public Key MessageKey() => _messageKey;

    /// <summary>Gets the stringified message arguments, preserving nil versus empty.</summary>
    public string[]? MessageArgs() => _messageArgs;

    /// <summary>Gets the message chain, preserving nil versus empty.</summary>
    public Diagnostic[]? MessageChain() => _messageChain;

    /// <summary>Gets related diagnostics, preserving nil versus empty.</summary>
    public Diagnostic[]? RelatedInformation() => _relatedInformation;

    /// <summary>Gets whether the diagnostic reports unnecessary code.</summary>
    public bool ReportsUnnecessary() => _reportsUnnecessary;

    /// <summary>Gets whether the diagnostic reports deprecated code.</summary>
    public bool ReportsDeprecated() => _reportsDeprecated;

    /// <summary>Gets whether the diagnostic is skipped when no files are emitted.</summary>
    public bool SkippedOnNoEmit() => _skippedOnNoEmit;

    /// <summary>Gets incremental-build repopulation metadata, or <see langword="null"/> when absent.</summary>
    public RepopulateDiagnosticInfo? RepopulateInfo() => _repopulateInfo;

    /// <summary>Associates the diagnostic with a source file.</summary>
    public void SetFile(SourceFile? file) => _file = file;

    /// <summary>Sets the diagnostic's UTF-8 byte range.</summary>
    public void SetLocation(TextRange loc) => _loc = loc;

    /// <summary>Sets the diagnostic category.</summary>
    public void SetCategory(Category category) => _category = category;

    /// <summary>Marks the diagnostic as skipped when no files are emitted.</summary>
    public void SetSkippedOnNoEmit() => _skippedOnNoEmit = true;

    /// <summary>Sets incremental-build repopulation metadata.</summary>
    public void SetRepopulateInfo(RepopulateDiagnosticInfo? info) => _repopulateInfo = info;

    /// <summary>Sets the external source prefix and pre-localized message text.</summary>
    public Diagnostic SetExternalData(string source, string messageText)
    {
        _source = source;
        _messageText = messageText;
        return this;
    }

    /// <summary>Replaces the message chain.</summary>
    public Diagnostic SetMessageChain(Diagnostic[]? messageChain)
    {
        _messageChain = messageChain;
        return this;
    }

    /// <summary>Appends one non-null diagnostic to the message chain and returns this diagnostic.</summary>
    public Diagnostic AddMessageChain(Diagnostic? messageChain)
    {
        if (messageChain is not null)
        {
            _messageChain = Append(_messageChain, messageChain);
        }

        return this;
    }

    /// <summary>Replaces related diagnostics.</summary>
    public Diagnostic SetRelatedInfo(Diagnostic[]? relatedInformation)
    {
        _relatedInformation = relatedInformation;
        return this;
    }

    /// <summary>Appends one non-null related diagnostic and returns this diagnostic.</summary>
    public Diagnostic AddRelatedInfo(Diagnostic? relatedInformation)
    {
        if (relatedInformation is not null)
        {
            _relatedInformation = Append(_relatedInformation, relatedInformation);
        }

        return this;
    }

    /// <summary>Creates a shallow memberwise copy, matching Go's struct copy semantics.</summary>
    public Diagnostic Clone()
    {
        return new Diagnostic
        {
            _file = _file,
            _loc = _loc,
            _code = _code,
            _category = _category,
            _message = _message,
            _source = _source,
            _messageText = _messageText,
            _messageKey = _messageKey,
            _messageArgs = _messageArgs,
            _messageChain = _messageChain,
            _relatedInformation = _relatedInformation,
            _reportsUnnecessary = _reportsUnnecessary,
            _reportsDeprecated = _reportsDeprecated,
            _skippedOnNoEmit = _skippedOnNoEmit,
            _repopulateInfo = _repopulateInfo,
        };
    }

    /// <summary>Returns the localized diagnostic message for the supplied locale identifier.</summary>
    public string Localize(string? locale)
    {
        if (_message is null && _messageText.Length != 0)
        {
            return _messageText;
        }

        return DiagnosticMessages.Localize(locale, _message, _messageKey, DisplayMessageArgs());
    }

    /// <summary>Returns the English diagnostic message for debugging.</summary>
    public override string ToString()
    {
        if (_message is null && _messageText.Length != 0)
        {
            return _messageText;
        }

        return DiagnosticMessages.Localize(null, _message, _messageKey, DisplayMessageArgs());
    }

    private string[]? DisplayMessageArgs()
    {
        if (_file is null || _source.Length != 0)
        {
            return _messageArgs;
        }

        (Segment segment, bool ok) = _file.SpanMap().AliasForVirtualSpan(_loc);
        if (!ok)
        {
            return _messageArgs;
        }

        string virtualText = _file.Text;
        string originalText = _file.OriginalText();
        if (segment.VirtualStart.Value < 0 ||
            segment.VirtualEnd.Value > PathText.ByteLength(virtualText) ||
            segment.OriginalStart.Value < 0 ||
            segment.OriginalEnd.Value > PathText.ByteLength(originalText))
        {
            return _messageArgs;
        }

        string virtualName = PathText.SliceUtf8(
            virtualText,
            segment.VirtualStart.Value,
            segment.VirtualEnd.Value);
        string originalName = PathText.SliceUtf8(
            originalText,
            segment.OriginalStart.Value,
            segment.OriginalEnd.Value);
        string[]? result = null;
        if (_messageArgs is not null)
        {
            for (int i = 0; i < _messageArgs.Length; i++)
            {
                if (!string.Equals(_messageArgs[i], virtualName, StringComparison.Ordinal))
                {
                    continue;
                }

                result ??= (string[])_messageArgs.Clone();
                result[i] = originalName;
            }
        }

        return result ?? _messageArgs;
    }

    private static T[] Append<T>(T[]? values, T value)
    {
        if (values is null)
        {
            return [value];
        }

        var result = new T[values.Length + 1];
        Array.Copy(values, result, values.Length);
        result[^1] = value;
        return result;
    }
}

internal static partial class Ast
{
    /// <summary>Creates a diagnostic from serialized fields.</summary>
    internal static Diagnostic NewDiagnosticFromSerialized(
        SourceFile? file,
        TextRange loc,
        int code,
        Category category,
        Key messageKey,
        string[]? messageArgs,
        Diagnostic[]? messageChain,
        Diagnostic[]? relatedInformation,
        bool reportsUnnecessary,
        bool reportsDeprecated,
        bool skippedOnNoEmit)
    {
        return new Diagnostic
        {
            _file = file,
            _loc = loc,
            _code = code,
            _category = category,
            _messageKey = messageKey,
            _messageArgs = messageArgs,
            _messageChain = messageChain,
            _relatedInformation = relatedInformation,
            _reportsUnnecessary = reportsUnnecessary,
            _reportsDeprecated = reportsDeprecated,
            _skippedOnNoEmit = skippedOnNoEmit,
        };
    }

    /// <summary>Creates a fileless diagnostic from serialized fields.</summary>
    internal static Diagnostic NewDiagnosticFromSerialized(
        TextRange loc,
        int code,
        Category category,
        Key messageKey,
        string[]? messageArgs,
        Diagnostic[]? messageChain,
        Diagnostic[]? relatedInformation,
        bool reportsUnnecessary,
        bool reportsDeprecated,
        bool skippedOnNoEmit)
    {
        return NewDiagnosticFromSerialized(
            null,
            loc,
            code,
            category,
            messageKey,
            messageArgs,
            messageChain,
            relatedInformation,
            reportsUnnecessary,
            reportsDeprecated,
            skippedOnNoEmit);
    }

    /// <summary>Creates a diagnostic that uses an ad hoc message as its template.</summary>
    internal static Diagnostic NewDiagnosticFromText(
        SourceFile? file,
        TextRange loc,
        int code,
        Category category,
        string text,
        Diagnostic[]? messageChain,
        Diagnostic[]? relatedInformation,
        bool reportsUnnecessary,
        bool reportsDeprecated)
    {
        return new Diagnostic
        {
            _file = file,
            _loc = loc,
            _code = code,
            _category = category,
            _message = DiagnosticMessages.NewAdHocMessage(text),
            _messageChain = messageChain,
            _relatedInformation = relatedInformation,
            _reportsUnnecessary = reportsUnnecessary,
            _reportsDeprecated = reportsDeprecated,
        };
    }

    /// <summary>Creates a fileless diagnostic that uses an ad hoc message as its template.</summary>
    internal static Diagnostic NewDiagnosticFromText(
        TextRange loc,
        int code,
        Category category,
        string text,
        Diagnostic[]? messageChain,
        Diagnostic[]? relatedInformation,
        bool reportsUnnecessary,
        bool reportsDeprecated)
    {
        return NewDiagnosticFromText(
            null,
            loc,
            code,
            category,
            text,
            messageChain,
            relatedInformation,
            reportsUnnecessary,
            reportsDeprecated);
    }

    /// <summary>Creates a diagnostic from a generated diagnostic message and arguments.</summary>
    internal static Diagnostic NewDiagnostic(
        SourceFile? file,
        TextRange loc,
        Message message,
        params object?[]? args)
    {
        return new Diagnostic
        {
            _file = file,
            _loc = loc,
            _code = message.Code,
            _category = message.Category,
            _message = message,
            _messageKey = message.Key,
            _messageArgs = DiagnosticMessages.StringifyArgs(args),
            _reportsUnnecessary = message.ReportsUnnecessary,
            _reportsDeprecated = message.ReportsDeprecated,
        };
    }

    /// <summary>Creates a fileless diagnostic from a generated diagnostic message and arguments.</summary>
    internal static Diagnostic NewDiagnostic(
        TextRange loc,
        Message message,
        params object?[]? args)
    {
        return NewDiagnostic(null, loc, message, args);
    }

    /// <summary>Creates a diagnostic that prepends a message before an existing chain.</summary>
    internal static Diagnostic NewDiagnosticChain(Diagnostic? chain, Message message, params object?[]? args)
    {
        if (chain is not null)
        {
            return NewDiagnostic(chain._file, chain._loc, message, args)
                .AddMessageChain(chain)
                .SetRelatedInfo(chain._relatedInformation);
        }

        return NewDiagnostic(null, default, message, args);
    }

    /// <summary>Creates a fileless compiler diagnostic with the undefined range (-1, -1).</summary>
    internal static Diagnostic NewCompilerDiagnostic(Message message, params object?[]? args)
    {
        return NewDiagnostic(null, TextRange.UndefinedTextRange(), message, args);
    }

    /// <summary>Creates a diagnostic from external pre-localized data.</summary>
    internal static Diagnostic NewExternalDiagnostic(
        SourceFile? file,
        TextRange loc,
        string source,
        Category category,
        int code,
        string messageText)
    {
        return new Diagnostic
        {
            _file = file,
            _loc = loc,
            _code = code,
            _category = category,
            _source = source,
            _messageText = messageText,
        };
    }

    /// <summary>Creates a fileless diagnostic from external pre-localized data.</summary>
    internal static Diagnostic NewExternalDiagnostic(
        TextRange loc,
        string source,
        Category category,
        int code,
        string messageText)
    {
        return NewExternalDiagnostic(null, loc, source, category, code, messageText);
    }
}
