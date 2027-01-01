// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/ast/symbol.go, symbol_test.go, ids.go, and utilities.go (symbol, source-file, and ambient-module helpers).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: standalone C# verification for symbols, tables, source-file ownership, and atomic IDs.

using TypeScriptCS.Ast;
using TypeScriptCS.TsPath;

namespace SymbolVerifier;

internal static class Program
{
    private static int Main()
    {
        try
        {
            var checks = new Checks();
            VerifySymbolAccessors(checks);
            VerifySymbolWithData(checks);
            VerifySharedSymbolData(checks);
            VerifyOptionalAllocation(checks);
            VerifySmallSymbolTable(checks);
            VerifyLargeSymbolTable(checks);
            VerifyNullSymbolTable(checks);
            VerifySymbolTableFactories(checks);
            VerifyInternalSymbolNames(checks);
            VerifyAmbientModuleSymbolNames(checks);
            VerifyModifierFlagsAndPrivateIdentifiers(checks);
            VerifySourceFileUtilities(checks);
            VerifySymbolNameAndFlags(checks);
            VerifyAtomicIds(checks);

            Console.WriteLine($"PASS {checks.Count} symbol checks");
            return 0;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine(exception.Message);
            return 1;
        }
    }

    private static void VerifySymbolAccessors(Checks checks)
    {
        var arena = new SymbolExtraArena();
        var symbol = Symbol.NewSymbol();
        checks.Equal(SymbolFlags.None, symbol.Flags(), "new symbol flags");
        checks.Equal(CheckFlags.None, symbol.CheckFlags(), "new symbol check flags");
        checks.Equal(string.Empty, symbol.Name(), "new symbol name");
        checks.True(symbol.Declarations() is null, "new symbol declarations are nil");
        checks.Null(symbol.ValueDeclaration(), "new symbol value declaration");
        checks.Null(symbol.Members(), "new symbol members");
        checks.Null(symbol.Exports(), "new symbol exports");
        checks.Null(symbol.Parent(), "new symbol parent");
        checks.Null(symbol.ExportSymbol(), "new symbol export symbol");

        var firstDeclaration = new TestNode();
        var secondDeclaration = new TestNode();
        var member = NamedSymbol("member");
        var export = NamedSymbol("export");
        var parent = NamedSymbol("parent");
        var exportSymbol = NamedSymbol("export-symbol");
        var declarations = new Node[] { firstDeclaration };
        var members = SymbolTable.SymbolTableOf("member", member);
        var exports = SymbolTable.SymbolTableOf("export", export);

        symbol.SetFlags(SymbolFlags.Class | SymbolFlags.Transient);
        symbol.SetCheckFlags(CheckFlags.Readonly);
        symbol.SetName("C");
        symbol.SetDeclarations(declarations);
        symbol.SetValueDeclaration(firstDeclaration);
        symbol.SetMembers(members, arena);
        symbol.SetExports(exports, arena);
        symbol.SetParent(parent);
        symbol.SetExportSymbol(exportSymbol, arena);

        checks.Equal(SymbolFlags.Class | SymbolFlags.Transient, symbol.Flags(), "assigned symbol flags");
        checks.Equal(CheckFlags.Readonly, symbol.CheckFlags(), "assigned check flags");
        checks.Equal("C", symbol.Name(), "assigned symbol name");
        checks.Same(firstDeclaration, symbol.Declarations()![0], "assigned declaration identity");
        checks.Same(firstDeclaration, symbol.ValueDeclaration(), "assigned value declaration identity");
        checks.Same(member, symbol.Members()!.Get("member"), "assigned member identity");
        checks.Same(export, symbol.Exports()!.Get("export"), "assigned export identity");
        checks.Same(parent, symbol.Parent(), "assigned parent identity");
        checks.Same(exportSymbol, symbol.ExportSymbol(), "assigned export symbol identity");

        declarations[0] = secondDeclaration;
        checks.Same(secondDeclaration, symbol.Declarations()![0], "declarations array is shared");
        symbol.Declarations()![0] = firstDeclaration;
        checks.Same(firstDeclaration, declarations[0], "declarations array mutates in place");
        members.Set("added", export);
        checks.Same(export, members.Get("added"), "members table is shared by reference");
        exports.Set("added", member);
        checks.Same(member, exports.Get("added"), "exports table is shared by reference");

        symbol.SetFlags(SymbolFlags.None);
        symbol.SetCheckFlags(CheckFlags.None);
        symbol.SetName(string.Empty);
        symbol.SetDeclarations(null);
        symbol.SetValueDeclaration(null);
        symbol.SetMembers(null, arena);
        symbol.SetExports(null, arena);
        symbol.SetParent(null);
        symbol.SetExportSymbol(null, arena);

        checks.Equal(SymbolFlags.None, symbol.Flags(), "cleared symbol flags");
        checks.Equal(CheckFlags.None, symbol.CheckFlags(), "cleared check flags");
        checks.Equal(string.Empty, symbol.Name(), "cleared symbol name");
        checks.True(symbol.Declarations() is null, "cleared declarations are nil");
        checks.Null(symbol.ValueDeclaration(), "cleared value declaration");
        checks.Null(symbol.Members(), "cleared members");
        checks.Null(symbol.Exports(), "cleared exports");
        checks.Null(symbol.Parent(), "cleared parent");
        checks.Null(symbol.ExportSymbol(), "cleared export symbol");

        var local = Symbol.NewSymbol();
        local.SetFlags(SymbolFlags.Interface);
        checks.Equal(SymbolFlags.Interface, local.CombinedLocalAndExportSymbolFlags(), "combined flags without export");
        var localExport = Symbol.NewSymbol();
        localExport.SetFlags(SymbolFlags.ExportValue | SymbolFlags.Alias);
        local.SetExportSymbol(localExport, arena);
        checks.Equal(
            SymbolFlags.Interface | SymbolFlags.ExportValue | SymbolFlags.Alias,
            local.CombinedLocalAndExportSymbolFlags(),
            "combined flags with export");
    }

    private static void VerifySymbolWithData(Checks checks)
    {
        var withData = new SymbolWithData();
        var symbol = withData.Initialize();
        checks.Same(symbol, withData.Initialize(), "Initialize returns the same embedded symbol");
        symbol.SetName("owner-data");

        var other = NamedSymbol("other-data");
        symbol.SetSymbolData(other);
        checks.Equal("other-data", symbol.Name(), "SetSymbolData shares another symbol's data");

        checks.Same(symbol, withData.Initialize(), "reinitializing preserves symbol identity");
        checks.Equal("owner-data", symbol.Name(), "reinitializing restores the embedded data");
    }

    private static void VerifySharedSymbolData(Checks checks)
    {
        var arena = new SymbolExtraArena();
        var otherArena = new SymbolExtraArena();
        var symbol = NamedSymbol("ignored");
        var alias = NamedSymbol("ignored");
        alias.SetSymbolData(symbol);

        symbol.SetName("shared");
        checks.Equal("shared", alias.Name(), "shared data propagates name");
        symbol.SetFlags(SymbolFlags.Class);
        alias.SetFlags(SymbolFlags.Alias);
        symbol.SetCheckFlags(CheckFlags.Mapped);
        alias.SetCheckFlags(CheckFlags.Readonly);
        checks.Equal(SymbolFlags.Class, symbol.Flags(), "symbol flags remain per instance");
        checks.Equal(SymbolFlags.Alias, alias.Flags(), "alias flags remain per instance");
        checks.Equal(CheckFlags.Mapped, symbol.CheckFlags(), "symbol check flags remain per instance");
        checks.Equal(CheckFlags.Readonly, alias.CheckFlags(), "alias check flags remain per instance");

        var declaration = new TestNode();
        symbol.SetDeclarations(new Node[] { declaration });
        checks.Same(declaration, alias.Declarations()![0], "shared declarations");
        var parent = NamedSymbol("parent");
        alias.SetParent(parent);
        checks.Same(parent, symbol.Parent(), "shared parent");

        var member = NamedSymbol("member");
        var export = NamedSymbol("export");
        var exportSymbol = NamedSymbol("export-symbol");
        alias.SetMembers(SymbolTable.SymbolTableOf("member", member), arena);
        symbol.SetExports(SymbolTable.SymbolTableOf("export", export), otherArena);
        alias.SetExportSymbol(exportSymbol, otherArena);
        checks.Same(member, symbol.Members()!.Get("member"), "members created through alias");
        checks.Same(export, alias.Exports()!.Get("export"), "exports created through symbol");
        checks.Same(exportSymbol, symbol.ExportSymbol(), "export symbol created through alias");

        symbol.SetMembers(null, otherArena);
        alias.SetExports(null, arena);
        symbol.SetExportSymbol(null, arena);
        checks.Null(alias.Members(), "shared members cleared through symbol");
        checks.Null(symbol.Exports(), "shared exports cleared through alias");
        checks.Null(alias.ExportSymbol(), "shared export symbol cleared through symbol");

        Ast.GetMembers(alias, otherArena).Set("new", export);
        Ast.GetExports(symbol, arena).Set("new", member);
        for (var i = 0; i < 1024; i++)
        {
            Symbol.NewSymbol().SetExports(SymbolTable.SymbolTableOf("export", export), arena);
        }

        arena = new SymbolExtraArena();
        otherArena = new SymbolExtraArena();
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        checks.Same(export, symbol.Members()!.Get("new"), "old members survive arena replacement");
        checks.Same(member, alias.Exports()!.Get("new"), "old exports survive arena replacement");
    }

    private static void VerifyOptionalAllocation(Checks checks)
    {
        var arena = new SymbolExtraArena();
        var symbol = Symbol.NewSymbol();
        for (var i = 0; i < 16; i++)
        {
            symbol.SetMembers(null, arena);
            symbol.SetExports(null, arena);
            symbol.SetExportSymbol(null, arena);
        }

        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 1024; i++)
        {
            symbol.SetMembers(null, arena);
            symbol.SetExports(null, arena);
            symbol.SetExportSymbol(null, arena);
        }

        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        checks.Equal(0L, allocated, "null optional setters allocate nothing");
        checks.Null(symbol.Members(), "null members stay unallocated");
        checks.Null(symbol.Exports(), "null exports stay unallocated");
        checks.Null(symbol.ExportSymbol(), "null export symbol stays unallocated");

        var members = SymbolTable.SymbolTableOf("member", NamedSymbol("member"));
        symbol.SetMembers(members, arena);
        checks.Same(members, symbol.Members(), "explicit members allocation");
        checks.Null(symbol.Exports(), "exports remain unallocated");
        var exports = Ast.GetExports(symbol, arena);
        checks.Same(exports, symbol.Exports(), "on-demand exports allocation");
        checks.Equal(0, exports.Len(), "on-demand exports table is empty");
        checks.Same(members, symbol.Members(), "members survive exports allocation");

        symbol.SetMembers(null, arena);
        checks.Null(symbol.Members(), "members cleared after allocation");
        checks.Same(exports, symbol.Exports(), "exports survive clearing members");
        var asyncMembers = Ast.GetMembers(symbol, arena);
        checks.Same(asyncMembers, Ast.GetMembers(symbol, arena), "on-demand members table identity");
        checks.Same(asyncMembers, symbol.Members(), "on-demand members assigned to symbol");
    }

    private static void VerifySmallSymbolTable(Checks checks)
    {
        var first = NamedSymbol("first-symbol");
        var second = NamedSymbol("second-symbol");
        var third = NamedSymbol("third-symbol");
        var table = SymbolTable.NewSymbolTable();
        checks.Equal(0, table.Len(), "new table length");
        checks.Equal(-1, table.Find("first"), "missing key position");
        checks.Null(table.Get("first"), "missing key value");
        var missingLookup = table.Lookup("first");
        checks.True(!missingLookup.Ok, "missing lookup flag");
        checks.Null(missingLookup.Symbol, "missing lookup value");

        table.Set("first", first);
        table.Set("second", second);
        table.Set("third", third);
        VerifyTableContents(
            checks,
            table,
            ["first", "second", "third"],
            [first, second, third],
            "basic insertion order");

        var replacement = NamedSymbol("replacement");
        table.Set("second", replacement);
        VerifyTableContents(
            checks,
            table,
            ["first", "second", "third"],
            [first, replacement, third],
            "replace preserves position");

        var fourth = NamedSymbol("fourth-symbol");
        var unused = NamedSymbol("unused");
        checks.True(table.AddIfAbsent("fourth", fourth), "AddIfAbsent reports a new key");
        checks.True(!table.AddIfAbsent("second", unused), "AddIfAbsent rejects an existing key");
        VerifyTableContents(
            checks,
            table,
            ["first", "second", "third", "fourth"],
            [first, replacement, third, fourth],
            "AddIfAbsent keeps existing value");

        table.Delete("missing");
        table.Delete("second");
        VerifyTableContents(
            checks,
            table,
            ["first", "third", "fourth"],
            [first, third, fourth],
            "delete retains relative order");
        table.Set("second", second);
        VerifyTableContents(
            checks,
            table,
            ["first", "third", "fourth", "second"],
            [first, third, fourth, second],
            "reinserted key moves to the end");

        var direct = Symbol.NewSymbol();
        direct.SetName("direct");
        var directTable = SymbolTable.NewSymbolTable();
        directTable.Set("direct", direct);
        direct.SetName("renamed");
        checks.Equal("renamed", directTable.KeyAt(0), "same-name entry stores original symbol reference");

        var original = Symbol.NewSymbol();
        original.SetName("original");
        var proxyTable = SymbolTable.NewSymbolTable();
        proxyTable.Set("alias", original);
        original.SetName("changed");
        checks.Equal("alias", proxyTable.KeyAt(0), "name proxy retains table key");
        checks.Same(original, proxyTable.SymbolAt(0), "name proxy unwraps original identity");
        checks.Same(original, proxyTable.Get("alias"), "lookup through name proxy");
    }

    private static void VerifyLargeSymbolTable(Checks checks)
    {
        var keys = new List<string>
        {
            string.Empty,
            "\0",
            "A",
            "a",
            "中文",
            "😀",
            Ast.InternalSymbolNamePrefix + "call",
            "__proto__",
            "constructor",
        };
        var symbols = new List<Symbol>();
        for (var i = 0; i < keys.Count; i++)
        {
            symbols.Add(NamedSymbol($"symbol-{i}"));
        }

        for (var i = keys.Count; i < 128; i++)
        {
            keys.Add(i == 20 ? $"symbol-{i}" : $"key-{i}");
            symbols.Add(NamedSymbol($"symbol-{i}"));
        }

        var table = SymbolTable.NewSymbolTable();
        for (var i = 0; i < keys.Count; i++)
        {
            table.Set(keys[i], symbols[i]);
            var count = i + 1;
            if (count is 16 or 17 or 24 or 25 or 48 or 49 or 96 or 97 or 128)
            {
                VerifyTableContents(
                    checks,
                    table,
                    keys.GetRange(0, count),
                    symbols.GetRange(0, count),
                    $"hash growth at {count} entries");
            }
        }

        VerifyTableContents(checks, table, keys, symbols, "large table initial contents");

        string[] deleteKeys =
        [
            keys[0],
            keys[15],
            keys[16],
            keys[17],
            keys[24],
            keys[25],
            keys[48],
            keys[49],
            keys[100],
            keys[127],
            "not-present",
        ];
        foreach (var key in deleteKeys)
        {
            table.Delete(key);
            var position = keys.IndexOf(key);
            if (position >= 0)
            {
                keys.RemoveAt(position);
                symbols.RemoveAt(position);
            }

            VerifyTableContents(checks, table, keys, symbols, $"delete and reindex {key}");
        }

        for (var i = 0; i < 40; i++)
        {
            var key = $"after-{i}";
            var symbol = NamedSymbol($"after-symbol-{i}");
            table.Set(key, symbol);
            keys.Add(key);
            symbols.Add(symbol);
        }

        VerifyTableContents(checks, table, keys, symbols, "post-delete growth");

        var clone = checks.RequireNotNull(table.Clone(), "large table clone");
        checks.True(!ReferenceEquals(table, clone), "clone has distinct map identity");
        VerifyTableContents(checks, clone, keys, symbols, "clone contents and order");

        var firstKey = keys[0];
        var firstSymbol = symbols[0];
        var cloneReplacement = NamedSymbol("clone-replacement");
        clone.Set(firstKey, cloneReplacement);
        checks.Same(cloneReplacement, clone.Get(firstKey), "clone replacement");
        checks.Same(firstSymbol, table.Get(firstKey), "original unaffected by clone replacement");

        var cloneOnly = NamedSymbol("clone-only");
        checks.True(clone.AddIfAbsent("clone-only", cloneOnly), "clone accepts a new key");
        checks.Null(table.Get("clone-only"), "new clone key absent from original");
        clone.Delete(keys[1]);
        checks.Null(clone.Get(keys[1]), "deleted clone key absent");
        checks.Same(symbols[1], table.Get(keys[1]), "original unaffected by clone deletion");

        table.Clear();
        checks.Equal(0, table.Len(), "cleared table length");
        checks.Equal(-1, table.Find(firstKey), "cleared table lookup");
        checks.True(!table.All().Any(), "cleared table enumeration");
        table.Clear();

        var reusedKeys = new List<string>();
        var reusedSymbols = new List<Symbol>();
        for (var i = 0; i < 40; i++)
        {
            var key = $"reused-{i}";
            var symbol = NamedSymbol($"reused-symbol-{i}");
            table.Set(key, symbol);
            reusedKeys.Add(key);
            reusedSymbols.Add(symbol);
        }

        VerifyTableContents(checks, table, reusedKeys, reusedSymbols, "table reuse after clear");
    }

    private static void VerifyNullSymbolTable(Checks checks)
    {
        SymbolTable? table = null;
        checks.Equal(-1, table.Find("x"), "nil table find");
        checks.Equal(0, table.Len(), "nil table length");
        checks.Null(table.Get("x"), "nil table get");
        var lookup = table.Lookup("x");
        checks.True(!lookup.Ok, "nil table lookup flag");
        checks.Null(lookup.Symbol, "nil table lookup value");
        checks.True(!table.All().Any(), "nil table All");
        checks.True(!table.Keys().Any(), "nil table Keys");
        checks.True(!table.Values().Any(), "nil table Values");
        checks.Null(table.Clone(), "nil table clone");
        checks.Throws<NullReferenceException>(() => table.KeyAt(0), "nil table KeyAt");
        checks.Throws<NullReferenceException>(() => table.SymbolAt(0), "nil table SymbolAt");
        checks.Throws<NullReferenceException>(() => table.Set("x", Symbol.NewSymbol()), "nil table Set");
        checks.Throws<NullReferenceException>(() => table.AddIfAbsent("x", Symbol.NewSymbol()), "nil table AddIfAbsent");
        table.Delete("x");
        table.Clear();

        SymbolTable? slot = null;
        var allocated = Ast.GetSymbolTable(ref slot);
        checks.Same(allocated, slot, "GetSymbolTable assigns nil slot");
        checks.Equal(0, allocated.Len(), "GetSymbolTable returns an empty table");
        checks.Same(allocated, Ast.GetSymbolTable(ref slot), "GetSymbolTable preserves existing table");
    }

    private static void VerifySymbolTableFactories(Checks checks)
    {
        foreach (var capacity in new[] { -1, 0, 1, 16, 17, 33, 100 })
        {
            var table = SymbolTable.NewSymbolTableWithCapacity(capacity);
            var keys = new List<string>();
            var symbols = new List<Symbol>();
            for (var i = 0; i < 40; i++)
            {
                var key = $"capacity-{capacity}-{i}";
                var symbol = NamedSymbol($"capacity-symbol-{capacity}-{i}");
                table.Set(key, symbol);
                keys.Add(key);
                symbols.Add(symbol);
            }

            VerifyTableContents(checks, table, keys, symbols, $"capacity {capacity} table");
        }

        var singleton = SymbolTable.SymbolTableOf("only", NamedSymbol("not-only"));
        checks.Equal(1, singleton.Len(), "SymbolTableOf length");
        checks.Equal("only", singleton.KeyAt(0), "SymbolTableOf key");
    }

    private static void VerifyInternalSymbolNames(Checks checks)
    {
        var prefix = Ast.InternalSymbolNamePrefix;
        checks.Equal("\u00FE", prefix, "internal symbol prefix");
        checks.Equal(1, prefix.Length, "internal symbol prefix width");

        (string Actual, string Suffix)[] prefixed =
        [
            (Ast.InternalSymbolNameCall, "call"),
            (Ast.InternalSymbolNameConstructor, "constructor"),
            (Ast.InternalSymbolNameNew, "new"),
            (Ast.InternalSymbolNameIndex, "index"),
            (Ast.InternalSymbolNameExportStar, "export"),
            (Ast.InternalSymbolNameGlobal, "global"),
            (Ast.InternalSymbolNameMissing, "missing"),
            (Ast.InternalSymbolNameType, "type"),
            (Ast.InternalSymbolNameObject, "object"),
            (Ast.InternalSymbolNameJSXAttributes, "jsxAttributes"),
            (Ast.InternalSymbolNameClass, "class"),
            (Ast.InternalSymbolNameFunction, "function"),
            (Ast.InternalSymbolNameComputed, "computed"),
            (Ast.InternalSymbolNameAssignmentDeclaration, "assignment"),
            (Ast.InternalSymbolNameInstantiationExpression, "instantiationExpression"),
            (Ast.InternalSymbolNameImportAttributes, "importAttributes"),
        ];
        foreach (var item in prefixed)
        {
            checks.Equal(prefix + item.Suffix, item.Actual, $"internal symbol name {item.Suffix}");
        }

        checks.Equal("export=", Ast.InternalSymbolNameExportEquals, "export equals symbol name");
        checks.Equal("default", Ast.InternalSymbolNameDefault, "default symbol name");
        checks.Equal("this", Ast.InternalSymbolNameThis, "this symbol name");
        checks.Equal("module.exports", Ast.InternalSymbolNameModuleExports, "module.exports symbol name");

        checks.Equal(string.Empty, Ast.EscapeAllInternalSymbolNames(string.Empty), "escape all empty");
        checks.Equal("plain", Ast.EscapeAllInternalSymbolNames("plain"), "escape all plain");
        checks.Equal("__call__type", Ast.EscapeAllInternalSymbolNames(prefix + "call" + prefix + "type"), "escape all multiple");
        checks.Equal("__", Ast.EscapeAllInternalSymbolNames(prefix), "escape all trailing marker");
        checks.Equal("__call" + prefix + "type", Ast.EscapeInternalSymbolName(prefix + "call" + prefix + "type"), "escape one leading marker");
        checks.Equal("x" + prefix, Ast.EscapeInternalSymbolName("x" + prefix), "escape internal keeps non-leading marker");
        checks.Equal("__type", Ast.EscapeSymbolName(prefix + "type"), "escape symbol internal");
        checks.Equal("___x", Ast.EscapeSymbolName("__x"), "escape symbol double underscore");
        checks.Equal("____x", Ast.EscapeSymbolName("___x"), "escape symbol adds one underscore");
        checks.Equal("_x", Ast.EscapeSymbolName("_x"), "escape symbol single underscore");
        checks.Equal("x", Ast.EscapeSymbolName("x"), "escape symbol plain");
        checks.Equal("__" + prefix + "x", Ast.EscapeSymbolName(prefix + prefix + "x"), "escape symbol removes one marker");
        checks.Equal("___" + prefix + "x", Ast.EscapeSymbolName("__" + prefix + "x"), "escape symbol double underscore marker");
    }

    private static void VerifyAmbientModuleSymbolNames(Checks checks)
    {
        const string quote = "\"";
        checks.True(Ast.IsAmbientModuleSymbolName(quote + "pkg" + quote), "quoted ambient module name");
        checks.True(Ast.IsAmbientModuleSymbolName(quote + "模块" + quote), "Unicode ambient module name");
        checks.True(Ast.IsAmbientModuleSymbolName(quote + quote), "empty quoted ambient module name");
        checks.True(!Ast.IsAmbientModuleSymbolName(string.Empty), "empty symbol name is not ambient");
        checks.True(!Ast.IsAmbientModuleSymbolName(quote + "unterminated"), "unterminated quote is not ambient");
        checks.True(!Ast.IsAmbientModuleSymbolName("unterminated" + quote), "leading quote is required");
        checks.True(!Ast.IsAmbientModuleSymbolName("pkg"), "plain name is not ambient");

        var quoted = Ast.TryGetAmbientModuleNameFromSymbolName(quote + "pkg" + quote);
        checks.True(quoted.Ok, "quoted ambient name extracted");
        checks.Equal("pkg", quoted.Name, "quoted ambient name text");
        var unicode = Ast.TryGetAmbientModuleNameFromSymbolName(quote + "模块" + quote);
        checks.True(unicode.Ok, "Unicode ambient name extracted");
        checks.Equal("模块", unicode.Name, "Unicode ambient name text");
        var empty = Ast.TryGetAmbientModuleNameFromSymbolName(quote + quote);
        checks.True(empty.Ok, "empty quoted ambient name accepted");
        checks.Equal(string.Empty, empty.Name, "empty quoted ambient name text");

        var missing = Ast.TryGetAmbientModuleNameFromSymbolName("pkg");
        checks.True(!missing.Ok, "plain name rejected");
        checks.Equal(string.Empty, missing.Name, "rejected name returns empty text");
        checks.Throws<ArgumentOutOfRangeException>(
            () => Ast.TryGetAmbientModuleNameFromSymbolName(quote),
            "single quote slices invalid bounds");

        var pattern = Ast.InternalSymbolNamePrefix + quote + "pkg" + quote + "pattern@123";
        checks.True(Ast.IsAmbientModuleSymbolName(pattern), "pattern ambient module name");
        var patternResult = Ast.TryGetAmbientModuleNameFromSymbolName(pattern);
        checks.True(patternResult.Ok, "pattern ambient name extracted");
        checks.Equal("pkg", patternResult.Name, "pattern ambient name text");

        var unicodePattern = Ast.InternalSymbolNamePrefix + quote + "模块" + quote + "pattern@9";
        var unicodePatternResult = Ast.TryGetAmbientModuleNameFromSymbolName(unicodePattern);
        checks.True(unicodePatternResult.Ok, "Unicode pattern ambient name extracted");
        checks.Equal("模块", unicodePatternResult.Name, "Unicode pattern ambient name text");

        var missingId = Ast.TryGetAmbientModuleNameFromSymbolName(
            Ast.InternalSymbolNamePrefix + quote + "pkg" + quote + "pattern@");
        checks.True(missingId.Ok, "pattern marker needs no trailing ID");
        checks.Equal("pkg", missingId.Name, "pattern without ID keeps module name");

        var emptyPattern = Ast.TryGetAmbientModuleNameFromSymbolName(
            Ast.InternalSymbolNamePrefix + quote + quote + "pattern@1");
        checks.True(!emptyPattern.Ok, "empty pattern module name rejected");
        checks.Equal(string.Empty, emptyPattern.Name, "empty pattern returns empty name");

        var noMarker = Ast.TryGetAmbientModuleNameFromSymbolName(
            Ast.InternalSymbolNamePrefix + quote + "pkg" + quote);
        checks.True(!noMarker.Ok, "internal quoted name without marker rejected");
        checks.Equal(string.Empty, noMarker.Name, "missing marker returns empty name");

        var noOpeningQuote = Ast.TryGetAmbientModuleNameFromSymbolName(
            Ast.InternalSymbolNamePrefix + "pkg" + quote + "pattern@1");
        checks.True(!noOpeningQuote.Ok, "pattern requires opening quote");

        var repeatedMarker = Ast.TryGetAmbientModuleNameFromSymbolName(
            Ast.InternalSymbolNamePrefix + quote + "pkg" + quote + "pattern@1" + quote + "pattern@2");
        checks.True(repeatedMarker.Ok, "repeated pattern marker accepted");
        checks.Equal("pkg" + quote + "pattern@1", repeatedMarker.Name, "last pattern marker wins");

        var quotedPattern = Ast.TryGetAmbientModuleNameFromSymbolName(
            quote + "pkg" + quote + "pattern@1" + quote);
        checks.True(quotedPattern.Ok, "fully quoted pattern-like text uses quote path");
        checks.Equal("pkg" + quote + "pattern@1", quotedPattern.Name, "quote path removes only outer quotes");
    }

    private static void VerifyModifierFlagsAndPrivateIdentifiers(Checks checks)
    {
        var factory = new NodeFactory();
        var source = checks.RequireNotNull(
            factory.NewSourceFile(default, "class C { static #secret = 1; }", null, null) as SourceFile,
            "source file factory");
        var identifier = factory.NewIdentifier("member");
        checks.Equal(ModifierFlags.None, source.ModifierFlags(), "source has no modifiers");
        checks.Equal(ModifierFlags.None, identifier.ModifierFlags(), "identifier has no modifiers");
        Node nullNode = null!;
        checks.Throws<NullReferenceException>(() => nullNode.ModifierFlags(), "nil node modifier flags");

        var propertyModifiers = new ModifierList
        {
            ModifierFlags = ModifierFlags.Public | ModifierFlags.Static | ModifierFlags.Readonly,
        };
        var privateProperty = factory.NewPropertyDeclaration(
            propertyModifiers,
            factory.NewPrivateIdentifier("#field"),
            null,
            null,
            null);
        checks.Equal(
            ModifierFlags.Public | ModifierFlags.Static | ModifierFlags.Readonly,
            privateProperty.ModifierFlags(),
            "property modifier flags");
        checks.True(!Ast.IsMethodOrAccessor(privateProperty), "property is not a method or accessor");
        checks.True(
            Ast.IsPrivateIdentifierClassElementDeclaration(privateProperty),
            "private property declaration");

        var publicProperty = factory.NewPropertyDeclaration(
            null,
            factory.NewIdentifier("field"),
            null,
            null,
            null);
        checks.True(
            !Ast.IsPrivateIdentifierClassElementDeclaration(publicProperty),
            "public property is not a private identifier declaration");

        var methodModifiers = new ModifierList { ModifierFlags = ModifierFlags.Static };
        var privateMethod = factory.NewMethodDeclaration(
            methodModifiers,
            null,
            factory.NewPrivateIdentifier("#method"),
            null,
            null,
            null,
            null,
            null,
            null);
        var privateGetter = factory.NewGetAccessorDeclaration(
            null,
            factory.NewPrivateIdentifier("#get"),
            null,
            null,
            null,
            null,
            null);
        var privateSetter = factory.NewSetAccessorDeclaration(
            null,
            factory.NewPrivateIdentifier("#set"),
            null,
            null,
            null,
            null,
            null);
        checks.True(Ast.IsMethodOrAccessor(privateMethod), "method is method or accessor");
        checks.True(Ast.IsMethodOrAccessor(privateGetter), "get accessor is method or accessor");
        checks.True(Ast.IsMethodOrAccessor(privateSetter), "set accessor is method or accessor");
        checks.True(
            Ast.IsPrivateIdentifierClassElementDeclaration(privateMethod),
            "private method declaration");
        checks.True(
            Ast.IsPrivateIdentifierClassElementDeclaration(privateGetter),
            "private get accessor declaration");
        checks.True(
            Ast.IsPrivateIdentifierClassElementDeclaration(privateSetter),
            "private set accessor declaration");
        checks.Equal(ModifierFlags.Static, privateMethod.ModifierFlags(), "method modifier flags");

        var publicMethod = factory.NewMethodDeclaration(
            null,
            null,
            factory.NewIdentifier("method"),
            null,
            null,
            null,
            null,
            null,
            null);
        checks.True(
            !Ast.IsPrivateIdentifierClassElementDeclaration(publicMethod),
            "public method is not private identifier declaration");

        var privatePropertySignature = factory.NewPropertySignatureDeclaration(
            null,
            factory.NewPrivateIdentifier("#signature"),
            null,
            null,
            null);
        var privateMethodSignature = factory.NewMethodSignatureDeclaration(
            null,
            factory.NewPrivateIdentifier("#methodSignature"),
            null,
            null,
            null,
            null);
        checks.True(
            !Ast.IsPrivateIdentifierClassElementDeclaration(privatePropertySignature),
            "property signature is excluded");
        checks.True(
            !Ast.IsPrivateIdentifierClassElementDeclaration(privateMethodSignature),
            "method signature is excluded");
        checks.True(
            !Ast.IsPrivateIdentifierClassElementDeclaration(factory.NewPrivateIdentifier("#standalone")),
            "standalone private identifier is excluded");

        var classModifiers = new ModifierList { ModifierFlags = ModifierFlags.Export | ModifierFlags.Abstract };
        var classNode = factory.NewClassDeclaration(
            classModifiers,
            factory.NewIdentifier("C"),
            null,
            null,
            null);
        checks.Equal(
            ModifierFlags.Export | ModifierFlags.Abstract,
            classNode.ModifierFlags(),
            "class modifier flags");
        checks.True(
            !Ast.IsPrivateIdentifierClassElementDeclaration(classNode),
            "class declaration is excluded");

        var moduleModifiers = new ModifierList { ModifierFlags = ModifierFlags.Ambient };
        var moduleNode = factory.NewModuleDeclaration(
            moduleModifiers,
            Kind.NamespaceKeyword,
            factory.NewIdentifier("N"),
            null,
            null);
        checks.Equal(ModifierFlags.Ambient, moduleNode.ModifierFlags(), "module modifier flags");
    }

    private static void VerifySourceFileUtilities(Checks checks)
    {
        var factory = new NodeFactory();
        var options = new SourceFileParseOptions
        {
            FileName = new RootedFilePath("/project/file.ts"),
        };
        var source = checks.RequireNotNull(
            factory.NewSourceFile(options, "class Outer { #member = 1; }", null, null) as SourceFile,
            "source file factory for ancestry");
        var className = factory.NewIdentifier("Outer");
        var classNode = factory.NewClassDeclaration(null, className, null, null, null);
        classNode.Parent = source;
        var memberName = factory.NewPrivateIdentifier("#member");
        var member = factory.NewPropertyDeclaration(null, memberName, null, null, null);
        member.Parent = classNode;
        var nestedName = factory.NewPrivateIdentifier("#nested");
        var nested = factory.NewPropertyDeclaration(null, nestedName, null, null, null);
        nested.Parent = member;
        var orphan = factory.NewIdentifier("orphan");

        checks.Null(Ast.GetSourceFileOfNode(null), "GetSourceFileOfNode nil");
        checks.Same(source, Ast.GetSourceFileOfNode(source), "source owns itself");
        checks.Same(source, Ast.GetSourceFileOfNode(classNode), "direct child source ownership");
        checks.Same(source, Ast.GetSourceFileOfNode(member), "child source ownership");
        checks.Same(source, Ast.GetSourceFileOfNode(nested), "nested descendant source ownership");
        checks.Null(Ast.GetSourceFileOfNode(orphan), "orphan has no source file");

        var secondSource = checks.RequireNotNull(
            factory.NewSourceFile(default, string.Empty, null, null) as SourceFile,
            "second source file");
        secondSource.Parent = orphan;
        checks.Same(secondSource, Ast.GetSourceFileOfNode(secondSource), "walk stops at nearest source file");

        var symbol = NamedSymbol("member");
        symbol.SetDeclarations(new Node[] { member });
        symbol.SetValueDeclaration(member);
        checks.Same(source, Ast.GetSourceFileOfSymbol(symbol), "file-bound symbol ownership");

        var firstOwned = NamedSymbol("first-owned");
        firstOwned.SetDeclarations(new Node[] { member, orphan });
        checks.Same(source, Ast.GetSourceFileOfSymbol(firstOwned), "only first declaration is inspected");

        var firstOrphan = NamedSymbol("first-orphan");
        firstOrphan.SetDeclarations(new Node[] { orphan, member });
        checks.ThrowsContaining<InvalidOperationException>(
            () => Ast.GetSourceFileOfSymbol(firstOrphan),
            "File-bound declaration has no source file",
            "first declaration without file fails");

        var transient = NamedSymbol("transient");
        transient.SetFlags(SymbolFlags.Transient);
        transient.SetDeclarations(new Node[] { member });
        checks.Null(Ast.GetSourceFileOfSymbol(transient), "transient symbol has no owning file");
        var transientEmpty = NamedSymbol("transient-empty");
        transientEmpty.SetFlags(SymbolFlags.Transient);
        checks.Null(Ast.GetSourceFileOfSymbol(transientEmpty), "transient check precedes declaration checks");

        var classSymbol = NamedSymbol("Outer");
        classSymbol.SetFlags(SymbolFlags.Class);
        classSymbol.SetDeclarations(new Node[] { classNode });
        var prototype = NamedSymbol("prototype");
        prototype.SetFlags(SymbolFlags.Prototype);
        prototype.SetParent(classSymbol);
        checks.Same(source, Ast.GetSourceFileOfSymbol(prototype), "prototype recovers declaring class file");
        prototype.SetDeclarations(Array.Empty<Node>());
        checks.Same(source, Ast.GetSourceFileOfSymbol(prototype), "empty prototype declarations recover declaring class file");

        checks.ThrowsContaining<InvalidOperationException>(
            () => Ast.GetSourceFileOfSymbol(null!),
            "Expected a symbol",
            "nil symbol assertion");
        checks.ThrowsContaining<InvalidOperationException>(
            () => Ast.GetSourceFileOfSymbol(NamedSymbol("empty")),
            "File-bound symbol has no declarations",
            "symbol without declarations assertion");

        var prototypeNoParent = NamedSymbol("prototype-no-parent");
        prototypeNoParent.SetFlags(SymbolFlags.Prototype);
        checks.ThrowsContaining<InvalidOperationException>(
            () => Ast.GetSourceFileOfSymbol(prototypeNoParent),
            "Prototype has no declaring class",
            "prototype without parent assertion");

        var wrongParent = NamedSymbol("wrong-parent");
        wrongParent.SetFlags(SymbolFlags.Function);
        var wrongParentPrototype = NamedSymbol("wrong-parent-prototype");
        wrongParentPrototype.SetFlags(SymbolFlags.Prototype);
        wrongParentPrototype.SetParent(wrongParent);
        checks.ThrowsContaining<InvalidOperationException>(
            () => Ast.GetSourceFileOfSymbol(wrongParentPrototype),
            "Prototype has no declaring class",
            "prototype parent must be a class");

        var transientParent = NamedSymbol("transient-parent");
        transientParent.SetFlags(SymbolFlags.Class | SymbolFlags.Transient);
        transientParent.SetDeclarations(new Node[] { classNode });
        var transientParentPrototype = NamedSymbol("transient-parent-prototype");
        transientParentPrototype.SetFlags(SymbolFlags.Prototype);
        transientParentPrototype.SetParent(transientParent);
        checks.ThrowsContaining<InvalidOperationException>(
            () => Ast.GetSourceFileOfSymbol(transientParentPrototype),
            "Prototype parent is not file-bound",
            "prototype parent cannot be transient");

        var emptyParent = NamedSymbol("empty-parent");
        emptyParent.SetFlags(SymbolFlags.Class);
        var emptyParentPrototype = NamedSymbol("empty-parent-prototype");
        emptyParentPrototype.SetFlags(SymbolFlags.Prototype);
        emptyParentPrototype.SetParent(emptyParent);
        checks.ThrowsContaining<InvalidOperationException>(
            () => Ast.GetSourceFileOfSymbol(emptyParentPrototype),
            "Prototype parent has no declarations",
            "prototype parent needs declarations");
    }

    private static void VerifySymbolNameAndFlags(Checks checks)
    {
        var factory = new NodeFactory();
        var symbol = NamedSymbol("stored");
        checks.Equal("stored", Ast.SymbolName(symbol), "stored symbol name without declaration");
        checks.True(!symbol.IsStatic(), "symbol without declaration is not static");

        var modifiers = new ModifierList
        {
            ModifierFlags = ModifierFlags.Public | ModifierFlags.Static,
        };
        var privateProperty = factory.NewPropertyDeclaration(
            modifiers,
            factory.NewPrivateIdentifier("#actual"),
            null,
            null,
            null);
        symbol.SetValueDeclaration(privateProperty);
        checks.Equal("#actual", Ast.SymbolName(symbol), "private property declaration name");
        checks.True(symbol.IsStatic(), "static private property symbol");

        var privateMethod = factory.NewMethodDeclaration(
            null,
            null,
            factory.NewPrivateIdentifier("#method"),
            null,
            null,
            null,
            null,
            null,
            null);
        symbol.SetValueDeclaration(privateMethod);
        checks.Equal("#method", Ast.SymbolName(symbol), "private method declaration name");
        checks.True(!symbol.IsStatic(), "unmodified method symbol is not static");

        var privateGetter = factory.NewGetAccessorDeclaration(
            null,
            factory.NewPrivateIdentifier("#get"),
            null,
            null,
            null,
            null,
            null);
        symbol.SetValueDeclaration(privateGetter);
        checks.Equal("#get", Ast.SymbolName(symbol), "private getter declaration name");

        var privateSetter = factory.NewSetAccessorDeclaration(
            null,
            factory.NewPrivateIdentifier("#set"),
            null,
            null,
            null,
            null,
            null);
        symbol.SetValueDeclaration(privateSetter);
        checks.Equal("#set", Ast.SymbolName(symbol), "private setter declaration name");

        var ordinaryProperty = factory.NewPropertyDeclaration(
            null,
            factory.NewIdentifier("declared"),
            null,
            null,
            null);
        symbol.SetName("stored-name");
        symbol.SetValueDeclaration(ordinaryProperty);
        checks.Equal("stored-name", Ast.SymbolName(symbol), "ordinary declaration keeps stored symbol name");

        var readonlyModifiers = new ModifierList
        {
            ModifierFlags = ModifierFlags.Protected | ModifierFlags.Readonly,
        };
        var readonlyProperty = factory.NewPropertyDeclaration(
            readonlyModifiers,
            factory.NewIdentifier("readonlyField"),
            null,
            null,
            null);
        symbol.SetValueDeclaration(readonlyProperty);
        checks.True(!symbol.IsStatic(), "non-static property symbol");

        var staticClass = factory.NewClassDeclaration(
            new ModifierList { ModifierFlags = ModifierFlags.Static },
            factory.NewIdentifier("StaticClass"),
            null,
            null,
            null);
        symbol.SetValueDeclaration(staticClass);
        checks.True(symbol.IsStatic(), "IsStatic checks the value declaration modifier bit");

        symbol.SetValueDeclaration(null);
        checks.Equal("stored-name", Ast.SymbolName(symbol), "cleared declaration keeps stored name");
        checks.True(!symbol.IsStatic(), "cleared declaration is not static");

        var externalModule = NamedSymbol("\"pkg\"");
        externalModule.SetFlags(SymbolFlags.Module);
        checks.True(externalModule.IsExternalModule(), "module flag and quoted ambient name");
        externalModule.SetFlags(SymbolFlags.ValueModule);
        checks.True(externalModule.IsExternalModule(), "value module ambient name");
        externalModule.SetFlags(SymbolFlags.NamespaceModule);
        checks.True(externalModule.IsExternalModule(), "namespace module ambient name");
        externalModule.SetName("\"\"");
        checks.True(externalModule.IsExternalModule(), "empty quoted ambient module name");
        externalModule.SetName(Ast.InternalSymbolNamePrefix + "\"pkg\"pattern@7");
        checks.True(externalModule.IsExternalModule(), "pattern ambient module name");
        externalModule.SetName("default");
        checks.True(!externalModule.IsExternalModule(), "non-ambient module name");
        externalModule.SetName("\"pkg\"");
        externalModule.SetFlags(SymbolFlags.Class);
        checks.True(!externalModule.IsExternalModule(), "module flag is required");
    }

    private static void VerifyAtomicIds(Checks checks)
    {
        checks.Equal(0x1_0000_0000_0000UL, Ast.BlockIdOffset, "block ID offset");
        checks.Equal(256UL, Ast.BlockIdSize, "block ID size");

        var firstNode = new TestNode();
        var secondNode = new TestNode();
        var firstNodeId = Ast.GetNodeId(firstNode);
        checks.Equal(1UL, firstNodeId.Value, "first global node ID");
        checks.Equal(firstNodeId, Ast.GetNodeId(firstNode), "cached node ID");
        checks.Equal(firstNodeId.Value, firstNode.GetCachedId(), "node cache stores ID");
        var secondNodeId = Ast.GetNodeId(secondNode);
        checks.Equal(2UL, secondNodeId.Value, "second global node ID");
        checks.Equal(2UL, (ulong)secondNodeId, "node ID explicit conversion out");
        checks.Equal(secondNodeId, (NodeId)2UL, "node ID explicit conversion in");

        var firstSymbol = Symbol.NewSymbol();
        var secondSymbol = Symbol.NewSymbol();
        var firstSymbolId = Ast.GetSymbolId(firstSymbol);
        checks.Equal(1UL, firstSymbolId.Value, "first global symbol ID");
        checks.Equal(firstSymbolId, Ast.GetSymbolId(firstSymbol), "cached symbol ID");
        checks.Equal(firstSymbolId.Value, firstSymbol.GetCachedId(), "symbol cache stores ID");
        var secondSymbolId = Ast.GetSymbolId(secondSymbol);
        checks.Equal(2UL, secondSymbolId.Value, "second global symbol ID");
        checks.Equal(2UL, (ulong)secondSymbolId, "symbol ID explicit conversion out");
        checks.Equal(secondSymbolId, (SymbolId)2UL, "symbol ID explicit conversion in");

        VerifyConcurrentIds(
            checks,
            new TestNode(),
            Enumerable.Range(0, 64).Select(_ => new TestNode()).ToArray(),
            Ast.GetNodeId);
        VerifyConcurrentIds(
            checks,
            Symbol.NewSymbol(),
            Enumerable.Range(0, 64).Select(_ => Symbol.NewSymbol()).ToArray(),
            Ast.GetSymbolId);

        var generatorOne = new NodeIdGenerator();
        var generatorNode0 = new TestNode();
        var generatorNode1 = new TestNode();
        var generatorId0 = generatorOne.GetNodeId(generatorNode0);
        checks.Equal(Ast.BlockIdOffset, generatorId0.Value, "node generator first block base");
        checks.Equal(Ast.BlockIdOffset + 1, generatorOne.GetNodeId(generatorNode1).Value, "node generator sequential ID");
        checks.Equal(generatorId0, generatorOne.GetNodeId(generatorNode0), "node generator cached ID");
        checks.Equal(Ast.BlockIdOffset + 2, generatorOne.GetNodeId(new TestNode()).Value, "node generator does not consume on cached hit");
        checks.Equal(generatorId0, Ast.GetNodeId(generatorNode0), "global lookup reuses generated node ID");

        var generatorTwo = new NodeIdGenerator();
        checks.Equal(
            Ast.BlockIdOffset + Ast.BlockIdSize,
            generatorTwo.GetNodeId(new TestNode()).Value,
            "second node generator gets the next block");

        var generatorThree = new NodeIdGenerator();
        var boundaryBase = Ast.BlockIdOffset + (Ast.BlockIdSize * 2);
        for (var i = 0; i < 256; i++)
        {
            checks.Equal(
                boundaryBase + (ulong)i,
                generatorThree.GetNodeId(new TestNode()).Value,
                $"node generator block boundary {i}");
        }

        checks.Equal(
            boundaryBase + Ast.BlockIdSize,
            generatorThree.GetNodeId(new TestNode()).Value,
            "node generator allocates the next block after 256 IDs");

        const int generatorRaceCount = 32;
        var raceGenerators = Enumerable.Range(0, generatorRaceCount).Select(_ => new NodeIdGenerator()).ToArray();
        var raceNode = new TestNode();
        var generatorRaceIds = new NodeId[generatorRaceCount];
        Parallel.For(0, generatorRaceCount, i =>
        {
            generatorRaceIds[i] = raceGenerators[i].GetNodeId(raceNode);
        });
        for (var i = 0; i < generatorRaceCount; i++)
        {
            checks.Equal(generatorRaceIds[0], generatorRaceIds[i], "node generator race converges on cached ID");
        }

        checks.True(generatorRaceIds[0].Value >= Ast.BlockIdOffset + (Ast.BlockIdSize * 4), "node generator race uses block IDs");

        var symbolGeneratorOne = new SymbolIdGenerator();
        var symbolGeneratorSymbol0 = Symbol.NewSymbol();
        var symbolGeneratorSymbol1 = Symbol.NewSymbol();
        var symbolGeneratorId0 = symbolGeneratorOne.GetSymbolId(symbolGeneratorSymbol0);
        checks.Equal(Ast.BlockIdOffset, symbolGeneratorId0.Value, "symbol generator first block base");
        checks.Equal(Ast.BlockIdOffset + 1, symbolGeneratorOne.GetSymbolId(symbolGeneratorSymbol1).Value, "symbol generator sequential ID");
        checks.Equal(symbolGeneratorId0, symbolGeneratorOne.GetSymbolId(symbolGeneratorSymbol0), "symbol generator cached ID");
        checks.Equal(Ast.BlockIdOffset + 2, symbolGeneratorOne.GetSymbolId(Symbol.NewSymbol()).Value, "symbol generator cached hit consumes nothing");
        checks.Equal(symbolGeneratorId0, Ast.GetSymbolId(symbolGeneratorSymbol0), "global lookup reuses generated symbol ID");

        var symbolGeneratorTwo = new SymbolIdGenerator();
        checks.Equal(
            Ast.BlockIdOffset + Ast.BlockIdSize,
            symbolGeneratorTwo.GetSymbolId(Symbol.NewSymbol()).Value,
            "second symbol generator gets the next block");

        var symbolGeneratorThree = new SymbolIdGenerator();
        for (var i = 0; i < 256; i++)
        {
            checks.Equal(
                boundaryBase + (ulong)i,
                symbolGeneratorThree.GetSymbolId(Symbol.NewSymbol()).Value,
                $"symbol generator block boundary {i}");
        }

        checks.Equal(
            boundaryBase + Ast.BlockIdSize,
            symbolGeneratorThree.GetSymbolId(Symbol.NewSymbol()).Value,
            "symbol generator allocates the next block after 256 IDs");
    }

    private static void VerifyConcurrentIds(
        Checks checks,
        TestNode sharedNode,
        TestNode[] nodes,
        Func<TestNode, NodeId> getNodeId)
    {
        var results = new NodeId[4096];
        Parallel.For(0, results.Length, i =>
        {
            results[i] = i < 2048
                ? getNodeId(sharedNode)
                : getNodeId(nodes[(i - 2048) % nodes.Length]);
        });

        var sharedId = results[0];
        checks.True(sharedId.Value > 2UL, "contended node ID is nonzero");
        for (var i = 0; i < 2048; i++)
        {
            checks.Equal(sharedId, results[i], "contended node returns one identity");
        }

        var seen = new HashSet<ulong>();
        for (var nodeIndex = 0; nodeIndex < nodes.Length; nodeIndex++)
        {
            var expected = results[2048 + nodeIndex];
            checks.True(expected.Value > 2UL, "concurrent node ID is nonzero");
            checks.True(seen.Add(expected.Value), "concurrent node IDs are unique");
            checks.True(expected != sharedId, "concurrent nodes differ from shared node");
            for (var offset = nodeIndex; offset < 2048; offset += nodes.Length)
            {
                checks.Equal(expected, results[2048 + offset], "concurrent node cache is stable");
            }
        }

        var maximum = results.Max(result => result.Value);
        var fresh = Ast.GetNodeId(new TestNode());
        checks.True(fresh.Value > maximum, "global node ID continues after burned race IDs");
    }

    private static void VerifyConcurrentIds(
        Checks checks,
        Symbol sharedSymbol,
        Symbol[] symbols,
        Func<Symbol, SymbolId> getSymbolId)
    {
        var results = new SymbolId[4096];
        Parallel.For(0, results.Length, i =>
        {
            results[i] = i < 2048
                ? getSymbolId(sharedSymbol)
                : getSymbolId(symbols[(i - 2048) % symbols.Length]);
        });

        var sharedId = results[0];
        checks.True(sharedId.Value > 2UL, "contended symbol ID is nonzero");
        for (var i = 0; i < 2048; i++)
        {
            checks.Equal(sharedId, results[i], "contended symbol returns one identity");
        }

        var seen = new HashSet<ulong>();
        for (var symbolIndex = 0; symbolIndex < symbols.Length; symbolIndex++)
        {
            var expected = results[2048 + symbolIndex];
            checks.True(expected.Value > 2UL, "concurrent symbol ID is nonzero");
            checks.True(seen.Add(expected.Value), "concurrent symbol IDs are unique");
            checks.True(expected != sharedId, "concurrent symbols differ from shared symbol");
            for (var offset = symbolIndex; offset < 2048; offset += symbols.Length)
            {
                checks.Equal(expected, results[2048 + offset], "concurrent symbol cache is stable");
            }
        }

        var maximum = results.Max(result => result.Value);
        var fresh = Ast.GetSymbolId(Symbol.NewSymbol());
        checks.True(fresh.Value > maximum, "global symbol ID continues after burned race IDs");
    }

    private static void VerifyTableContents(
        Checks checks,
        SymbolTable table,
        IReadOnlyList<string> keys,
        IReadOnlyList<Symbol> symbols,
        string context)
    {
        checks.Equal(keys.Count, table.Len(), $"{context}: length");
        var all = table.All().ToArray();
        checks.Equal(keys.Count, all.Length, $"{context}: All length");
        var enumeratedKeys = table.Keys().ToArray();
        var enumeratedValues = table.Values().ToArray();
        checks.Equal(keys.Count, enumeratedKeys.Length, $"{context}: Keys length");
        checks.Equal(keys.Count, enumeratedValues.Length, $"{context}: Values length");

        for (var i = 0; i < keys.Count; i++)
        {
            var key = keys[i];
            var symbol = symbols[i];
            checks.Equal(key, table.KeyAt(i), $"{context}: KeyAt({i})");
            checks.Same(symbol, table.SymbolAt(i), $"{context}: SymbolAt({i})");
            checks.Equal(i, table.Find(key), $"{context}: Find({key})");
            checks.Same(symbol, table.Get(key), $"{context}: Get({key})");
            var lookup = table.Lookup(key);
            checks.True(lookup.Ok, $"{context}: Lookup Ok({key})");
            checks.Same(symbol, lookup.Symbol, $"{context}: Lookup value({key})");
            checks.Equal(key, all[i].Key, $"{context}: All key({i})");
            checks.Same(symbol, all[i].Symbol, $"{context}: All symbol({i})");
            checks.Equal(key, enumeratedKeys[i], $"{context}: Keys({i})");
            checks.Same(symbol, enumeratedValues[i], $"{context}: Values({i})");
        }
    }

    private static Symbol NamedSymbol(string name)
    {
        var symbol = Symbol.NewSymbol();
        symbol.SetName(name);
        return symbol;
    }

    private sealed class TestNode : Node
    {
    }

    private sealed class Checks
    {
        internal int Count { get; private set; }

        internal void True(bool condition, string message)
        {
            if (!condition)
            {
                throw new InvalidDataException($"Assertion failed: {message}");
            }

            Count++;
        }

        internal void Equal<T>(T expected, T actual, string message)
        {
            if (!EqualityComparer<T>.Default.Equals(expected, actual))
            {
                throw new InvalidDataException(
                    $"Assertion failed: {message}; expected={expected}; actual={actual}");
            }

            Count++;
        }

        internal void Same(object? expected, object? actual, string message)
        {
            if (!ReferenceEquals(expected, actual))
            {
                throw new InvalidDataException($"Assertion failed: {message}; reference identity differed");
            }

            Count++;
        }

        internal void Null(object? value, string message)
        {
            if (value is not null)
            {
                throw new InvalidDataException($"Assertion failed: {message}; expected null");
            }

            Count++;
        }

        internal T RequireNotNull<T>(T? value, string message)
            where T : class
        {
            if (value is null)
            {
                throw new InvalidDataException($"Assertion failed: {message}; expected non-null");
            }

            Count++;
            return value;
        }

        internal void Throws<TException>(Action action, string message)
            where TException : Exception
        {
            try
            {
                action();
            }
            catch (TException)
            {
                Count++;
                return;
            }

            throw new InvalidDataException($"Assertion failed: {message}; expected {typeof(TException).Name}");
        }

        internal void ThrowsContaining<TException>(Action action, string expectedMessagePart, string message)
            where TException : Exception
        {
            try
            {
                action();
            }
            catch (TException exception) when (
                exception.Message.Contains(expectedMessagePart, StringComparison.Ordinal))
            {
                Count++;
                return;
            }
            catch (TException exception)
            {
                throw new InvalidDataException(
                    $"Assertion failed: {message}; expected message containing '{expectedMessagePart}'; actual='{exception.Message}'");
            }

            throw new InvalidDataException(
                $"Assertion failed: {message}; expected {typeof(TException).Name} containing '{expectedMessagePart}'");
        }
    }
}
