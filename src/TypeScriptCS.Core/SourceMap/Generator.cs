// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7), internal/sourcemap/generator.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated from Go to C# for TypeScriptCS.

using System.Text;
using TypeScriptCS.Core;

namespace TypeScriptCS.SourceMap;

/// <summary>Represents a version 3 source map object.</summary>
internal sealed class RawSourceMap
{
    /// <summary>Gets or sets the source map format version.</summary>
    internal int Version { get; set; }

    /// <summary>Gets or sets the generated file name.</summary>
    internal string File { get; set; } = string.Empty;

    /// <summary>Gets or sets the source root.</summary>
    internal string SourceRoot { get; set; } = string.Empty;

    /// <summary>Gets or sets the source paths.</summary>
    internal string[] Sources { get; set; } = [];

    /// <summary>Gets or sets the identifier names.</summary>
    internal string[] Names { get; set; } = [];

    /// <summary>Gets or sets the encoded mappings string.</summary>
    internal string Mappings { get; set; } = string.Empty;

    /// <summary>Gets or sets the optional inline source contents.</summary>
    internal string?[]? SourcesContent { get; set; }
}

/// <summary>Builds version 3 source map mappings.</summary>
internal sealed partial class Generator
{
    private static readonly SourceIndex SourceIndexNotSet = new(-1);
    private static readonly NameIndex NameIndexNotSet = new(-1);
    private const int NotSet = -1;
    private static readonly UTF16Offset NotSetUTF16 = new(-1);

    private readonly List<string> _sources = [];
    private readonly List<string?> _sourcesContent = [];
    private readonly List<string> _names = [];
    private readonly Dictionary<string, NameIndex> _nameToNameIndexMap = [];
    private readonly StringBuilder _mappings = new();
    private string _file = string.Empty;
    private string _sourceRoot = string.Empty;
    private int _lastGeneratedLine;
    private UTF16Offset _lastGeneratedCharacter;
    private SourceIndex _lastSourceIndex;
    private int _lastSourceLine;
    private UTF16Offset _lastSourceCharacter;
    private NameIndex _lastNameIndex;
    private bool _hasLast;
    private int _pendingGeneratedLine;
    private UTF16Offset _pendingGeneratedCharacter;
    private SourceIndex _pendingSourceIndex;
    private int _pendingSourceLine;
    private UTF16Offset _pendingSourceCharacter;
    private NameIndex _pendingNameIndex;
    private bool _hasPending;
    private bool _hasPendingSource;
    private bool _hasPendingName;

    /// <summary>Sets the content for a previously registered source.</summary>
    internal Exception? SetSourceContent(SourceIndex sourceIndex, string content)
    {
        if (sourceIndex.Value < 0 || sourceIndex.Value >= _sources.Count)
        {
            return new InvalidOperationException("sourceIndex is out of range");
        }
        while (_sourcesContent.Count <= sourceIndex.Value)
        {
            _sourcesContent.Add(null);
        }
        _sourcesContent[sourceIndex.Value] = content;
        return null;
    }

    /// <summary>Declares a name and returns its existing or newly assigned index.</summary>
    internal NameIndex AddName(string name)
    {
        if (!_nameToNameIndexMap.TryGetValue(name, out NameIndex nameIndex))
        {
            nameIndex = new NameIndex(_names.Count);
            _names.Add(name);
            _nameToNameIndexMap[name] = nameIndex;
        }
        return nameIndex;
    }

    private bool IsNewGeneratedPosition(int generatedLine, UTF16Offset generatedCharacter)
    {
        return !_hasPending ||
            _pendingGeneratedLine != generatedLine ||
            !_pendingGeneratedCharacter.Equals(generatedCharacter);
    }

    private bool IsBacktrackingSourcePosition(
        SourceIndex sourceIndex,
        int sourceLine,
        UTF16Offset sourceCharacter)
    {
        return sourceIndex != SourceIndexNotSet &&
            sourceLine != NotSet &&
            !sourceCharacter.Equals(NotSetUTF16) &&
            _pendingSourceIndex == sourceIndex &&
            (_pendingSourceLine > sourceLine ||
                _pendingSourceLine == sourceLine &&
                _pendingSourceCharacter.Value > sourceCharacter.Value);
    }

    private bool ShouldCommitMapping()
    {
        return _hasPending && (!_hasLast ||
            _lastGeneratedLine != _pendingGeneratedLine ||
            !_lastGeneratedCharacter.Equals(_pendingGeneratedCharacter) ||
            _lastSourceIndex != _pendingSourceIndex ||
            _lastSourceLine != _pendingSourceLine ||
            !_lastSourceCharacter.Equals(_pendingSourceCharacter) ||
            _lastNameIndex != _pendingNameIndex);
    }

    private void AppendMappingCharCode(char charCode)
    {
        _mappings.Append(charCode);
    }

    private void AppendBase64VLQ(long inValue)
    {
        // Add a least significant sign bit: negative values get 1 and positive values get 0.
        // For example, -1 becomes binary 11 (3), and +1 becomes binary 10 (2).
        if (inValue < 0)
        {
            inValue = unchecked(((-inValue) << 1) + 1);
        }
        else
        {
            inValue = unchecked(inValue << 1);
        }

        // Encode five bits at a time, starting from the least significant bits.
        while (true)
        {
            long currentDigit = inValue & 31;
            inValue >>= 5;
            if (inValue > 0)
            {
                // More digits follow, so set the sixth (continuation) bit.
                currentDigit |= 32;
            }
            AppendMappingCharCode(Base64FormatEncode((int)currentDigit));
            if (inValue <= 0)
            {
                break;
            }
        }
    }

    private void CommitPendingMapping()
    {
        if (!ShouldCommitMapping())
        {
            return;
        }

        // Emit line or comma delimiters.
        if (_lastGeneratedLine < _pendingGeneratedLine)
        {
            while (true)
            {
                AppendMappingCharCode(';');
                _lastGeneratedLine = unchecked(_lastGeneratedLine + 1);
                if (_lastGeneratedLine >= _pendingGeneratedLine)
                {
                    break;
                }
            }
            // The generated character resets only once after advancing lines.
            _lastGeneratedCharacter = new UTF16Offset(0);
        }
        else
        {
            if (_lastGeneratedLine != _pendingGeneratedLine)
            {
                // This is an invariant violation and mirrors the upstream panic.
                throw new InvalidOperationException("generatedLine cannot backtrack");
            }
            if (_hasLast)
            {
                AppendMappingCharCode(',');
            }
        }

        // 1. Relative generated character.
        AppendBase64VLQ((long)_pendingGeneratedCharacter.Value - _lastGeneratedCharacter.Value);
        _lastGeneratedCharacter = _pendingGeneratedCharacter;

        if (_hasPendingSource)
        {
            // 2. Relative source index.
            AppendBase64VLQ((long)_pendingSourceIndex.Value - _lastSourceIndex.Value);
            _lastSourceIndex = _pendingSourceIndex;

            // 3. Relative source line.
            AppendBase64VLQ((long)_pendingSourceLine - _lastSourceLine);
            _lastSourceLine = _pendingSourceLine;

            // 4. Relative source character.
            AppendBase64VLQ((long)_pendingSourceCharacter.Value - _lastSourceCharacter.Value);
            _lastSourceCharacter = _pendingSourceCharacter;

            if (_hasPendingName)
            {
                // 5. Relative name index.
                AppendBase64VLQ((long)_pendingNameIndex.Value - _lastNameIndex.Value);
                _lastNameIndex = _pendingNameIndex;
            }
        }

        _hasLast = true;
    }

    private void AddMapping(
        int generatedLine,
        UTF16Offset generatedCharacter,
        SourceIndex sourceIndex,
        int sourceLine,
        UTF16Offset sourceCharacter,
        NameIndex nameIndex)
    {
        if (IsNewGeneratedPosition(generatedLine, generatedCharacter) ||
            IsBacktrackingSourcePosition(sourceIndex, sourceLine, sourceCharacter))
        {
            CommitPendingMapping();
            _pendingGeneratedLine = generatedLine;
            _pendingGeneratedCharacter = generatedCharacter;
            _hasPendingSource = false;
            _hasPendingName = false;
            _hasPending = true;
        }

        if (sourceIndex != SourceIndexNotSet &&
            sourceLine != NotSet &&
            !sourceCharacter.Equals(NotSetUTF16))
        {
            _pendingSourceIndex = sourceIndex;
            _pendingSourceLine = sourceLine;
            _pendingSourceCharacter = sourceCharacter;
            _hasPendingSource = true;
            if (nameIndex != NameIndexNotSet)
            {
                _pendingNameIndex = nameIndex;
                _hasPendingName = true;
            }
        }
    }

    /// <summary>Adds a mapping without source information.</summary>
    internal Exception? AddGeneratedMapping(int generatedLine, UTF16Offset generatedCharacter)
    {
        if (generatedLine < _pendingGeneratedLine)
        {
            return new InvalidOperationException("generatedLine cannot backtrack");
        }
        if (generatedCharacter.Value < 0)
        {
            return new InvalidOperationException("generatedCharacter cannot be negative");
        }
        AddMapping(
            generatedLine,
            generatedCharacter,
            SourceIndexNotSet,
            NotSet,
            NotSetUTF16,
            NameIndexNotSet);
        _hasPendingSource = false;
        _hasPendingName = false;
        return null;
    }

    /// <summary>Adds a mapping with source information.</summary>
    internal Exception? AddSourceMapping(
        int generatedLine,
        UTF16Offset generatedCharacter,
        SourceIndex sourceIndex,
        int sourceLine,
        UTF16Offset sourceCharacter)
    {
        if (generatedLine < _pendingGeneratedLine)
        {
            return new InvalidOperationException("generatedLine cannot backtrack");
        }
        if (generatedCharacter.Value < 0)
        {
            return new InvalidOperationException("generatedCharacter cannot be negative");
        }
        if (sourceIndex.Value < 0 || sourceIndex.Value >= _sources.Count)
        {
            return new InvalidOperationException("sourceIndex is out of range");
        }
        if (sourceLine < 0)
        {
            return new InvalidOperationException("sourceLine cannot be negative");
        }
        if (sourceCharacter.Value < 0)
        {
            return new InvalidOperationException("sourceCharacter cannot be negative");
        }
        if (_hasPending &&
            !IsNewGeneratedPosition(generatedLine, generatedCharacter) &&
            !_hasPendingSource)
        {
            return null;
        }
        AddMapping(
            generatedLine,
            generatedCharacter,
            sourceIndex,
            sourceLine,
            sourceCharacter,
            NameIndexNotSet);
        return null;
    }

    /// <summary>Adds a mapping with source and name information.</summary>
    internal Exception? AddNamedSourceMapping(
        int generatedLine,
        UTF16Offset generatedCharacter,
        SourceIndex sourceIndex,
        int sourceLine,
        UTF16Offset sourceCharacter,
        NameIndex nameIndex)
    {
        if (generatedLine < _pendingGeneratedLine)
        {
            return new InvalidOperationException("generatedLine cannot backtrack");
        }
        if (generatedCharacter.Value < 0)
        {
            return new InvalidOperationException("generatedCharacter cannot be negative");
        }
        if (sourceIndex.Value < 0 || sourceIndex.Value >= _sources.Count)
        {
            return new InvalidOperationException("sourceIndex is out of range");
        }
        if (sourceLine < 0)
        {
            return new InvalidOperationException("sourceLine cannot be negative");
        }
        if (sourceCharacter.Value < 0)
        {
            return new InvalidOperationException("sourceCharacter cannot be negative");
        }
        if (nameIndex.Value < 0 || nameIndex.Value >= _names.Count)
        {
            return new InvalidOperationException("nameIndex is out of range");
        }
        if (_hasPending &&
            !IsNewGeneratedPosition(generatedLine, generatedCharacter) &&
            !_hasPendingSource)
        {
            return null;
        }
        AddMapping(
            generatedLine,
            generatedCharacter,
            sourceIndex,
            sourceLine,
            sourceCharacter,
            nameIndex);
        return null;
    }

    /// <summary>Gets the source map as a snapshot after committing any pending mapping.</summary>
    internal RawSourceMap RawSourceMap()
    {
        CommitPendingMapping();
        return new RawSourceMap
        {
            Version = 3,
            File = _file,
            SourceRoot = _sourceRoot,
            Sources = _sources.ToArray(),
            Names = _names.ToArray(),
            Mappings = _mappings.ToString(),
            SourcesContent = _sourcesContent.Count == 0 ? null : _sourcesContent.ToArray(),
        };
    }

    private static char Base64FormatEncode(int value)
    {
        return value switch
        {
            >= 0 and < 26 => (char)('A' + value),
            >= 26 and < 52 => (char)('a' + value - 26),
            >= 52 and < 62 => (char)('0' + value - 52),
            62 => '+',
            63 => '/',
            _ => throw new InvalidOperationException("not a base64 value"),
        };
    }
}
