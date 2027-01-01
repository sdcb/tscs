// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/ast/symbol.go and internal/ast/utilities.go (symbol metadata helpers).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated from Go to C# for TypeScriptCS; reference identity and atomic IDs are preserved.

using System.Threading;

namespace TypeScriptCS.Ast;

/// <summary>
/// Stores flags, check flags, and an ID uniquely for each symbol instance while allowing
/// several symbols to share one <see cref="SymbolData"/> instance.
/// </summary>
/// <remarks>
/// Every symbol must receive data through <see cref="SymbolWithData.Initialize"/> or the
/// static <see cref="NewSymbol"/> factory. Use <see cref="SetSymbolData"/> to share data
/// owned by another symbol.
/// </remarks>
internal sealed class Symbol
{
    private SymbolFlags _flags;
    private CheckFlags _checkFlags;
    private ulong _id;
    private SymbolData? _data;

    // Symbol construction is intentionally separate from data binding to mirror the
    // upstream Symbol/SymbolWithData split. NewSymbol and SymbolWithData initialize data.
    internal Symbol()
    {
    }

    /// <summary>Returns the symbol's unique flags.</summary>
    internal SymbolFlags Flags() => _flags;

    /// <summary>Returns checker-only flags on this symbol instance.</summary>
    internal CheckFlags CheckFlags() => _checkFlags;

    /// <summary>Returns the name stored in the shared symbol data.</summary>
    internal string Name() => _data!.Name;

    /// <summary>Returns the declarations stored in the shared symbol data, or null for a nil slice.</summary>
    internal Node[]? Declarations() => _data!.Declarations;

    /// <summary>Returns the value declaration stored in the shared symbol data.</summary>
    internal Node? ValueDeclaration() => _data!.ValueDeclaration;

    /// <summary>Returns the parent stored in the shared symbol data.</summary>
    internal Symbol? Parent() => _data!.Parent;

    /// <summary>Returns lazily allocated members without allocating optional metadata.</summary>
    internal SymbolTable? Members()
    {
        if (_data!.Extra is null)
        {
            return null;
        }

        return _data.Extra.Members;
    }

    /// <summary>Returns lazily allocated exports without allocating optional metadata.</summary>
    internal SymbolTable? Exports()
    {
        if (_data!.Extra is null)
        {
            return null;
        }

        return _data.Extra.Exports;
    }

    /// <summary>Returns the lazily allocated export symbol.</summary>
    internal Symbol? ExportSymbol()
    {
        if (_data!.Extra is null)
        {
            return null;
        }

        return _data.Extra.ExportSymbol;
    }

    /// <summary>Sets the symbol's unique flags.</summary>
    internal void SetFlags(SymbolFlags value) => _flags = value;

    /// <summary>Sets checker-only flags on this symbol instance.</summary>
    internal void SetCheckFlags(CheckFlags value) => _checkFlags = value;

    /// <summary>Sets the name in the shared symbol data.</summary>
    internal void SetName(string value) => _data!.Name = value;

    /// <summary>Sets the declarations in the shared symbol data, preserving null versus empty arrays.</summary>
    internal void SetDeclarations(Node[]? value) => _data!.Declarations = value;

    /// <summary>Sets the value declaration in the shared symbol data.</summary>
    internal void SetValueDeclaration(Node? value) => _data!.ValueDeclaration = value;

    /// <summary>Sets the parent in the shared symbol data.</summary>
    internal void SetParent(Symbol? value) => _data!.Parent = value;

    /// <summary>Allocates optional metadata only when a value is supplied or metadata already exists.</summary>
    internal SymbolExtra EnsureExtra(SymbolExtraArena arena)
    {
        var data = _data!;
        if (data.Extra is null)
        {
            data.Extra = arena.New();
        }

        return data.Extra;
    }

    /// <summary>Sets members and avoids allocating optional metadata for a null value.</summary>
    internal void SetMembers(SymbolTable? value, SymbolExtraArena arena)
    {
        if (value is not null || _data!.Extra is not null)
        {
            EnsureExtra(arena).Members = value;
        }
    }

    /// <summary>Sets exports and avoids allocating optional metadata for a null value.</summary>
    internal void SetExports(SymbolTable? value, SymbolExtraArena arena)
    {
        if (value is not null || _data!.Extra is not null)
        {
            EnsureExtra(arena).Exports = value;
        }
    }

    /// <summary>Sets the export symbol and avoids allocating optional metadata for a null value.</summary>
    internal void SetExportSymbol(Symbol? value, SymbolExtraArena arena)
    {
        if (value is not null || _data!.Extra is not null)
        {
            EnsureExtra(arena).ExportSymbol = value;
        }
    }

    /// <summary>Initializes the shared-data pointer for a <see cref="SymbolWithData"/> owner.</summary>
    internal void BindSymbolData(SymbolData data)
    {
        _data = data;
    }

    /// <summary>Creates a symbol with freshly initialized shared data.</summary>
    internal static Symbol NewSymbol()
    {
        return new SymbolWithData().Initialize();
    }

    /// <summary>Shares the underlying data owned by another symbol.</summary>
    internal void SetSymbolData(Symbol other)
    {
        _data = other._data;
    }

    /// <summary>Returns true when the symbol is a module whose name denotes an ambient module.</summary>
    internal bool IsExternalModule()
    {
        return (Flags() & SymbolFlags.Module) != 0 && Ast.IsAmbientModuleSymbolName(Name());
    }

    /// <summary>Returns true when the symbol's value declaration carries the static modifier.</summary>
    internal bool IsStatic()
    {
        var valueDeclaration = ValueDeclaration();
        if (valueDeclaration is null)
        {
            return false;
        }

        return (valueDeclaration.ModifierFlags() & ModifierFlags.Static) != 0;
    }

    /// <summary>Returns the cached atomic ID without allocating one.</summary>
    internal ulong GetCachedId() => Volatile.Read(ref _id);

    /// <summary>Claims the zero ID slot once for concurrent ID assignment.</summary>
    internal bool TrySetCachedId(ulong value) =>
        Interlocked.CompareExchange(ref _id, value, 0) == 0;

    /// <summary>Combines this symbol's flags with the flags of its export symbol when present.</summary>
    internal SymbolFlags CombinedLocalAndExportSymbolFlags()
    {
        if (ExportSymbol() is not null)
        {
            return Flags() | ExportSymbol()!.Flags();
        }

        return Flags();
    }
}

internal static partial class Ast
{
    /// <summary>
    /// Returns the owning file of a published binder symbol, or null for a non-file-owned
    /// symbol even when it borrows declarations from a file. Only the first declaration's
    /// AST parents are searched when recovering ownership.
    /// </summary>
    internal static SourceFile? GetSourceFileOfSymbol(Symbol symbol)
    {
        DebugAssert(symbol is not null, "Expected a symbol");
        if ((symbol.Flags() & SymbolFlags.Transient) != 0)
        {
            return null;
        }

        var declarations = symbol.Declarations();
        if (declarations is null || declarations.Length == 0)
        {
            // A class's implicit prototype has no declaration of its own.
            DebugAssert((symbol.Flags() & SymbolFlags.Prototype) != 0, "File-bound symbol has no declarations");
            var parent = symbol.Parent();
            DebugAssert(parent is not null && (parent.Flags() & SymbolFlags.Class) != 0, "Prototype has no declaring class");
            symbol = parent!;
            DebugAssert((symbol.Flags() & SymbolFlags.Transient) == 0, "Prototype parent is not file-bound");
            declarations = symbol.Declarations();
            DebugAssert(declarations is not null && declarations.Length != 0, "Prototype parent has no declarations");
        }

        var file = GetSourceFileOfNode(declarations![0]);
        DebugAssert(file is not null, "File-bound declaration has no source file");
        return file!;
    }

    /// <summary>Returns a symbol's private-identifier declaration name or its stored symbol name.</summary>
    internal static string SymbolName(Symbol symbol)
    {
        var valueDeclaration = symbol.ValueDeclaration();
        if (valueDeclaration is not null && IsPrivateIdentifierClassElementDeclaration(valueDeclaration))
        {
            return ((PrivateIdentifier)((INamedMemberBase)valueDeclaration).Name!).Text;
        }

        return symbol.Name();
    }
}

/// <summary>Contains data that may be shared by several symbol instances.</summary>
internal sealed class SymbolData
{
    internal string Name = string.Empty;
    internal Node[]? Declarations;
    internal Node? ValueDeclaration;
    internal Symbol? Parent;
    internal SymbolExtra? Extra;
}

/// <summary>Contains optional metadata allocated lazily for shared symbol data.</summary>
internal sealed class SymbolExtra
{
    internal SymbolTable? Members;
    internal SymbolTable? Exports;
    internal Symbol? ExportSymbol;
}

/// <summary>
/// Collects optional symbol metadata so allocations occur only when optional fields are used.
/// References held by <see cref="SymbolData"/> keep allocated entries alive independently of resetting the arena.
/// </summary>
internal sealed class SymbolExtraArena
{
    private List<SymbolExtra>? _items;

    /// <summary>Allocates one optional-metadata record on demand.</summary>
    internal SymbolExtra New()
    {
        var extra = new SymbolExtra();
        (_items ??= new List<SymbolExtra>()).Add(extra);
        return extra;
    }
}

/// <summary>Owns one symbol together with the shared data that initially backs it.</summary>
internal sealed class SymbolWithData
{
    private readonly Symbol _s = new();
    private readonly SymbolData _d = new();

    /// <summary>Binds the embedded symbol to its data and returns that symbol reference.</summary>
    internal Symbol Initialize()
    {
        _s.BindSymbolData(_d);
        return _s;
    }
}

internal static partial class Ast
{
    /// <summary>
    /// Prefix for internal symbol names. Upstream uses invalid UTF-8 byte 0xFE; C# strings
    /// store UTF-16 code units, so U+00FE preserves the same numeric value in string form.
    /// </summary>
    internal const string InternalSymbolNamePrefix = "\u00FE";

    internal const string InternalSymbolNameCall = InternalSymbolNamePrefix + "call";
    internal const string InternalSymbolNameConstructor = InternalSymbolNamePrefix + "constructor";
    internal const string InternalSymbolNameNew = InternalSymbolNamePrefix + "new";
    internal const string InternalSymbolNameIndex = InternalSymbolNamePrefix + "index";
    internal const string InternalSymbolNameExportStar = InternalSymbolNamePrefix + "export";
    internal const string InternalSymbolNameGlobal = InternalSymbolNamePrefix + "global";
    internal const string InternalSymbolNameMissing = InternalSymbolNamePrefix + "missing";
    internal const string InternalSymbolNameType = InternalSymbolNamePrefix + "type";
    internal const string InternalSymbolNameObject = InternalSymbolNamePrefix + "object";
    internal const string InternalSymbolNameJSXAttributes = InternalSymbolNamePrefix + "jsxAttributes";
    internal const string InternalSymbolNameClass = InternalSymbolNamePrefix + "class";
    internal const string InternalSymbolNameFunction = InternalSymbolNamePrefix + "function";
    internal const string InternalSymbolNameComputed = InternalSymbolNamePrefix + "computed";
    internal const string InternalSymbolNameAssignmentDeclaration = InternalSymbolNamePrefix + "assignment";
    internal const string InternalSymbolNameInstantiationExpression = InternalSymbolNamePrefix + "instantiationExpression";
    internal const string InternalSymbolNameImportAttributes = InternalSymbolNamePrefix + "importAttributes";
    internal const string InternalSymbolNameExportEquals = "export=";
    internal const string InternalSymbolNameDefault = "default";
    internal const string InternalSymbolNameThis = "this";
    internal const string InternalSymbolNameModuleExports = "module.exports";

    /// <summary>Replaces every internal symbol name marker with double underscores.</summary>
    internal static string EscapeAllInternalSymbolNames(string name)
    {
        return name.Replace(InternalSymbolNamePrefix, "__", StringComparison.Ordinal);
    }

    /// <summary>Replaces a leading internal symbol name marker with double underscores.</summary>
    internal static string EscapeInternalSymbolName(string name)
    {
        if (name.StartsWith(InternalSymbolNamePrefix, StringComparison.Ordinal))
        {
            return "__" + name[InternalSymbolNamePrefix.Length..];
        }

        return name;
    }

    /// <summary>
    /// Converts a binder symbol name into escaped <c>__</c> form. Internal names gain two
    /// leading underscores, while user names already beginning with <c>__</c> gain one.
    /// </summary>
    internal static string EscapeSymbolName(string name)
    {
        if (name.StartsWith(InternalSymbolNamePrefix, StringComparison.Ordinal))
        {
            return "__" + name[InternalSymbolNamePrefix.Length..];
        }

        if (name.Length >= 2 && name[0] == '_' && name[1] == '_')
        {
            return "_" + name;
        }

        return name;
    }
}
