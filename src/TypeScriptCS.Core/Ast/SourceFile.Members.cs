// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/ast/ast.go and tsc/internal/ast/utilities.go (IsSourceFileJS).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated the compilable SourceFile members, caches, token creation, clone, and update paths for TypeScriptCS.

using System.Runtime.CompilerServices;
using System.Text;
using TypeScriptCS.Core;
using TypeScriptCS.TsPath;

namespace TypeScriptCS.Ast;

internal interface HasFileName
{
    RootedFilePath FileName { get; }

    PathKey PathKey { get; }
}

internal interface SourceFileLike
{
    string Text { get; }

    ECMALineStarts ECMALineMap();
}

internal sealed partial class SourceFile : HasFileName, SourceFileLike
{
    private readonly object _ecmaLineMapMu = new();
    private ECMALineStarts? _ecmaLineMap;
    private readonly object _positionMapMu = new();
    private PositionMap? _positionMap;
    private readonly object _bindOnceMu = new();
    private bool _bindOnceDone;
    private bool _isBound;
    private readonly object _tokenCacheMu = new();
    private Dictionary<TokenCacheKey, Node>? _tokenCache;
    private NodeFactory? _tokenFactory;

    /// <summary>Gets the canonical path key of the source file.</summary>
    public PathKey PathKey => ParseOptions.PathKey;

    /// <summary>Returns whether the source file has a JavaScript or JSX script kind.</summary>
    public bool IsJS()
    {
        return Ast.IsSourceFileJS(this);
    }

    /// <summary>Gets or sets the parser-assigned language variant.</summary>
    public LanguageVariant LanguageVariant { get; set; }

    /// <summary>Gets or sets the parser-assigned script kind.</summary>
    public ScriptKind ScriptKind { get; set; }

    /// <summary>Gets or sets whether this source file is a declaration file.</summary>
    public bool IsDeclarationFile { get; set; }

    /// <summary>Gets or sets whether URI-style node core modules are used.</summary>
    public Tristate UsesUriStyleNodeCoreModules { get; set; }

    /// <summary>Gets or sets the number of identifiers encountered by the parser.</summary>
    public int IdentifierCount { get; set; }

    /// <summary>Gets or sets the literal-like module imports collected for the file.</summary>
    public Node[]? Imports { get; set; }

    /// <summary>Gets or sets the module augmentation names collected for the file.</summary>
    public Node[]? ModuleAugmentations { get; set; }

    /// <summary>Gets or sets the ambient module names collected for the file.</summary>
    public string[]? AmbientModuleNames { get; set; }

    /// <summary>Gets or sets the scanner comment directives.</summary>
    public CommentDirective[]? CommentDirectives { get; set; }

    /// <summary>Gets or sets the parsed source comment pragmas.</summary>
    public Pragma[]? Pragmas { get; set; }

    /// <summary>Gets or sets the referenced files parsed from pragmas.</summary>
    public FileReference[]? ReferencedFiles { get; set; }

    /// <summary>Gets or sets the type-reference directives parsed from pragmas.</summary>
    public FileReference[]? TypeReferenceDirectives { get; set; }

    /// <summary>Gets or sets the lib-reference directives parsed from pragmas.</summary>
    public FileReference[]? LibReferenceDirectives { get; set; }

    /// <summary>Gets or sets the parsed @ts-check or @ts-nocheck directive.</summary>
    public CheckJsDirective? CheckJsDirective { get; set; }

    /// <summary>Gets or sets the parser factory's node count snapshot.</summary>
    public int NodeCount { get; set; }

    /// <summary>Gets or sets the parser factory's text count snapshot.</summary>
    public int TextCount { get; set; }

    /// <summary>Gets or sets the first CommonJS module indicator.</summary>
    public Node? CommonJSModuleIndicator { get; set; }

    /// <summary>Gets or sets the node that marks this file as an external module.</summary>
    public Node? ExternalModuleIndicator { get; set; }

    /// <summary>Gets or sets the reparsed clones retained in source order.</summary>
    public Node[]? ReparsedClones { get; set; }

    /// <summary>Gets or sets the binder symbol count snapshot.</summary>
    public int SymbolCount { get; set; }

    /// <summary>Returns the cached ECMAScript line map, computing it lazily.</summary>
    public ECMALineStarts ECMALineMap()
    {
        lock (_ecmaLineMapMu)
        {
            _ecmaLineMap ??= ECMALineStarts.ComputeECMALineStarts(Text);
            return _ecmaLineMap.Value;
        }
    }

    /// <summary>Returns the cached UTF-8 to UTF-16 position map, computing it lazily.</summary>
    public PositionMap GetPositionMap()
    {
        lock (_positionMapMu)
        {
            _positionMap ??= PositionMap.ComputePositionMap(Text);
            return _positionMap;
        }
    }

    /// <summary>Returns whether the source file has completed the bind-once callback.</summary>
    public bool IsBound()
    {
        return Volatile.Read(ref _isBound);
    }

    /// <summary>Runs the supplied bind callback at most once and marks the file bound on success.</summary>
    public void BindOnce(Action bind)
    {
        lock (_bindOnceMu)
        {
            if (_bindOnceDone)
            {
                return;
            }

            try
            {
                bind();
                Volatile.Write(ref _isBound, true);
            }
            finally
            {
                _bindOnceDone = true;
            }
        }
    }

    internal void CopyFrom(SourceFile other)
    {
        // Do not copy fields set by NewSourceFile (Text, FileName, PathKey, Statements, or EndOfFileToken).
        if (other._contentMapperInfo is not null)
        {
            SetContentMapperInfo(other._contentMapperInfo);
        }
        LanguageVariant = other.LanguageVariant;
        ScriptKind = other.ScriptKind;
        IsDeclarationFile = other.IsDeclarationFile;
        UsesUriStyleNodeCoreModules = other.UsesUriStyleNodeCoreModules;
        Imports = other.Imports;
        ModuleAugmentations = other.ModuleAugmentations;
        AmbientModuleNames = other.AmbientModuleNames;
        CommentDirectives = other.CommentDirectives;
        Pragmas = other.Pragmas;
        ReferencedFiles = other.ReferencedFiles;
        TypeReferenceDirectives = other.TypeReferenceDirectives;
        LibReferenceDirectives = other.LibReferenceDirectives;
        CommonJSModuleIndicator = other.CommonJSModuleIndicator;
        ExternalModuleIndicator = other.ExternalModuleIndicator;
        Flags |= other.Flags;
    }

    /// <summary>Clones this source file with the supplied factory.</summary>
    public override Node Clone(NodeFactoryCoercible f)
    {
        Node updated = f.AsNodeFactory().NewSourceFile(
            ParseOptions,
            Text,
            Statements,
            EndOfFileToken);
        SourceFile newFile = updated.AsSourceFile();
        newFile.CopyFrom(this);
        return NodeFactory.CloneNode(updated, this, f.AsNodeFactory().Hooks);
    }

    /// <summary>Gets a cached token for the supplied range or creates and caches it.</summary>
    public Node GetOrCreateToken(
        Kind kind,
        int pos,
        int end,
        Node parent,
        TokenFlags flags)
    {
        lock (_tokenCacheMu)
        {
            TextRange loc = new(pos, end);
            var key = new TokenCacheKey(parent, loc);
            if (_tokenCache is not null && _tokenCache.TryGetValue(key, out Node? token))
            {
                if (token.Kind != kind)
                {
                    throw new InvalidOperationException(
                        $"Token cache mismatch: {token.KindString()} != {kind.ToGoString()}");
                }

                return token;
            }

            if ((parent.Flags & NodeFlags.Reparsed) != 0)
            {
                throw new InvalidOperationException(
                    $"Cannot create token from reparsed node of kind {parent.KindString()}");
            }

            _tokenCache ??= new Dictionary<TokenCacheKey, Node>();
            Node created = CreateToken(kind, this, pos, end, flags);
            created.Loc = loc;
            created.Parent = parent;
            _tokenCache[key] = created;
            return created;
        }
    }

    private static Node CreateToken(
        Kind kind,
        SourceFile file,
        int pos,
        int end,
        TokenFlags flags)
    {
        file._tokenFactory ??= new NodeFactory();
        string text = SliceUTF8(file.Text, pos, end);
        switch (kind)
        {
            case Kind.NumericLiteral:
                return file._tokenFactory.NewNumericLiteral(text, flags);
            case Kind.BigIntLiteral:
                return file._tokenFactory.NewBigIntLiteral(text, flags);
            case Kind.StringLiteral:
                return file._tokenFactory.NewStringLiteral(text, flags);
            case Kind.JsxText:
            case Kind.JsxTextAllWhiteSpaces:
                return file._tokenFactory.NewJsxText(text, kind == Kind.JsxTextAllWhiteSpaces);
            case Kind.RegularExpressionLiteral:
                return file._tokenFactory.NewRegularExpressionLiteral(text, flags);
            case Kind.NoSubstitutionTemplateLiteral:
                return file._tokenFactory.NewNoSubstitutionTemplateLiteral(text, flags);
            case Kind.TemplateHead:
                return file._tokenFactory.NewTemplateHead(text, string.Empty, flags);
            case Kind.TemplateMiddle:
                return file._tokenFactory.NewTemplateMiddle(text, string.Empty, flags);
            case Kind.TemplateTail:
                return file._tokenFactory.NewTemplateTail(text, string.Empty, flags);
            case Kind.Identifier:
                return file._tokenFactory.NewIdentifier(text);
            case Kind.PrivateIdentifier:
                return file._tokenFactory.NewPrivateIdentifier(text);
            default:
                return file._tokenFactory.NewToken(kind);
        }
    }

    private static string SliceUTF8(string text, int pos, int end)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(text);
        if (pos < 0 || end < pos || end > bytes.Length)
        {
            throw new ArgumentOutOfRangeException(
                nameof(pos),
                $"Slice bounds out of range [{pos}:{end}] with length {bytes.Length}.");
        }

        return Encoding.UTF8.GetString(bytes, pos, end - pos);
    }

    private readonly struct TokenCacheKey : IEquatable<TokenCacheKey>
    {
        internal TokenCacheKey(Node parent, TextRange loc)
        {
            Parent = parent;
            Loc = loc;
        }

        internal Node Parent { get; }

        internal TextRange Loc { get; }

        public bool Equals(TokenCacheKey other)
        {
            return ReferenceEquals(Parent, other.Parent) && Loc == other.Loc;
        }

        public override bool Equals(object? obj)
        {
            return obj is TokenCacheKey other && Equals(other);
        }

        public override int GetHashCode()
        {
            return HashCode.Combine(RuntimeHelpers.GetHashCode(Parent), Loc);
        }
    }
}

internal sealed partial class NodeFactory
{
    /// <summary>Updates a source file while preserving identity when both children are unchanged.</summary>
    public Node UpdateSourceFile(
        SourceFile node,
        NodeList? statements,
        Node? endOfFileToken)
    {
        if (!ReferenceEquals(statements, node.Statements) ||
            !ReferenceEquals(endOfFileToken, node.EndOfFileToken))
        {
            Node updated = NewSourceFile(node.ParseOptions, node.Text, statements, endOfFileToken);
            SourceFile updatedFile = updated.AsSourceFile();
            updatedFile.CopyFrom(node);
            return UpdateNode(updatedFile.AsNode(), node.AsNode(), Hooks);
        }

        return node.AsNode();
    }
}

internal static partial class Ast
{
    /// <summary>Determines whether a source file is JavaScript or JSX.</summary>
    internal static bool IsSourceFileJS(SourceFile file)
    {
        return file.ScriptKind == ScriptKind.JS || file.ScriptKind == ScriptKind.JSX;
    }
}
