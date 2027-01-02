// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/checker/checker.go (NewChecker context,
// createFileIndexMap, countGlobalSymbols, and global symbol initialization).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: initializes the available checker identity, option,
// source-file, symbol, cache, and global-scope context over the C# Core slices.

using System;
using System.Collections.Generic;
using TypeScriptCS.Ast;
using TypeScriptCS.Core;

namespace TypeScriptCS.Checker;

/// <summary>Stores the per-checker merged-symbol link cell using the upstream symbol link store.</summary>
internal sealed class MergedSymbolLink
{
    /// <summary>Initializes an empty merged-symbol link cell.</summary>
    public MergedSymbolLink()
    {
    }

    /// <summary>Gets or sets the canonical transient symbol recorded for a source symbol.</summary>
    internal Symbol? Symbol;
}

internal partial class Checker
{
    private static readonly AtomicUInt32 NextCheckerId = new();

    /// <summary>Gets the checker's process-wide unsigned 32-bit identity.</summary>
    internal uint Id;

    /// <summary>Gets the Program that owns this checker.</summary>
    internal Program? Program;

    /// <summary>Gets the compiler option snapshot associated with the checker.</summary>
    internal CompilerOptions? CompilerOptions;

    /// <summary>Gets the Program source-file snapshot in Program order.</summary>
    internal SourceFile[] Files = [];

    /// <summary>Gets the reference-identity map from each source file to its Program index.</summary>
    internal Dictionary<SourceFile, int> FileIndexMap = new(ReferenceEqualityComparer.Instance);

    /// <summary>Gets the effective ECMAScript language version.</summary>
    internal ScriptTarget LanguageVersion;

    /// <summary>Gets the effective module kind.</summary>
    internal ModuleKind ModuleKind;

    /// <summary>Gets the effective module resolution kind.</summary>
    internal ModuleResolutionKind ModuleResolutionKind;

    /// <summary>Gets whether legacy experimental decorators are enabled.</summary>
    internal bool LegacyDecorators;

    /// <summary>Gets whether standard class fields are emitted for the effective target.</summary>
    internal bool EmitStandardClassFields;

    /// <summary>Gets whether strict function type checking is enabled.</summary>
    internal bool StrictFunctionTypes;

    /// <summary>Gets whether strict bind/call/apply checking is enabled.</summary>
    internal bool StrictBindCallApply;

    /// <summary>Gets whether strict property initialization checking is enabled.</summary>
    internal bool StrictPropertyInitialization;

    /// <summary>Gets whether strict built-in iterator return checking is enabled.</summary>
    internal bool StrictBuiltinIteratorReturn;

    /// <summary>Gets whether implicit any checking is disabled for <c>this</c>.</summary>
    internal bool NoImplicitThis;

    /// <summary>Gets whether symbol alias accessibility metadata may be collected.</summary>
    internal bool CanCollectSymbolAliasAccessibilityData;

    /// <summary>Gets the variance cache seeded with one covariant entry.</summary>
    internal VarianceFlags[] ArrayVariances = [];

    /// <summary>Gets the merged root scope for script files, ambient modules, and UMD exports.</summary>
    internal SymbolTable Globals = SymbolTable.NewSymbolTable();

    /// <summary>Gets the checker-owned transient <c>undefined</c> symbol.</summary>
    internal Symbol? UndefinedSymbol;

    /// <summary>Gets the checker-owned transient <c>arguments</c> symbol.</summary>
    internal Symbol? ArgumentsSymbol;

    /// <summary>Gets the checker-owned transient <c>unknown</c> symbol.</summary>
    internal Symbol? UnknownSymbol;

    /// <summary>Gets the checker-owned transient <c>globalThis</c> symbol.</summary>
    internal Symbol? GlobalThisSymbol;

    /// <summary>Gets the per-checker merged-symbol identity map.</summary>
    internal SymbolLinkStore<MergedSymbolLink> MergedSymbols;

    /// <summary>Gets the checker-owned arena for optional symbol metadata.</summary>
    internal SymbolExtraArena SymbolExtraArena = new();

    /// <summary>Gets the pattern ambient modules collected in Program file order.</summary>
    internal List<PatternAmbientModule> PatternAmbientModules = new();

    /// <summary>
    /// Creates a checker context for a bound Program. This entry performs the upstream
    /// identity, option, primitive-cache, global-scope, and special global-type initialization
    /// slices available in the current port; later checker stages remain outside this slice.
    /// </summary>
    internal static Checker NewChecker(Program program)
    {
        ArgumentNullException.ThrowIfNull(program);
        program.BindSourceFiles();

        var checker = new Checker
        {
            Id = NextCheckerId.Add(1),
            Program = program,
            CompilerOptions = program.Options(),
            Files = program.SourceFiles(),
        };
        checker.FileIndexMap = CreateFileIndexMap(checker.Files);

        CompilerOptions options = checker.CompilerOptions;
        checker.LanguageVersion = options.GetEmitScriptTarget();
        checker.ModuleKind = options.GetEmitModuleKind();
        checker.ModuleResolutionKind = options.GetModuleResolutionKind();
        checker.LegacyDecorators = options.ExperimentalDecorators == Tristate.TSTrue;
        checker.EmitStandardClassFields = options.GetEmitStandardClassFields();
        checker.StrictNullChecks = options.GetStrictOptionValue(options.StrictNullChecks);
        checker.StrictFunctionTypes = options.GetStrictOptionValue(options.StrictFunctionTypes);
        checker.StrictBindCallApply = options.GetStrictOptionValue(options.StrictBindCallApply);
        checker.StrictPropertyInitialization = options.GetStrictOptionValue(options.StrictPropertyInitialization);
        checker.StrictBuiltinIteratorReturn = options.GetStrictOptionValue(options.StrictBuiltinIteratorReturn);
        checker.NoImplicitAny = options.GetStrictOptionValue(options.NoImplicitAny);
        checker.NoImplicitThis = options.GetStrictOptionValue(options.NoImplicitThis);
        checker.UseUnknownInCatchVariables = options.GetStrictOptionValue(options.UseUnknownInCatchVariables);
        checker.ExactOptionalPropertyTypes = options.ExactOptionalPropertyTypes == Tristate.TSTrue;
        checker.CanCollectSymbolAliasAccessibilityData = options.VerbatimModuleSyntax.IsFalseOrUnknown();
        checker.ArrayVariances = [VarianceFlags.Covariant];

        checker.Globals = SymbolTable.NewSymbolTableWithCapacity(CountGlobalSymbols(checker.Files));
        checker.UndefinedSymbol = checker.NewSymbol(SymbolFlags.Property, "undefined");
        checker.ArgumentsSymbol = checker.NewSymbol(SymbolFlags.Property, "arguments");
        checker.RequireSymbol = checker.NewSymbol(SymbolFlags.Property, "require");
        checker.UnknownSymbol = checker.NewSymbol(SymbolFlags.Property, "unknown");
        checker.GlobalThisSymbol = checker.NewSymbolEx(
            SymbolFlags.Module,
            "globalThis",
            CheckFlags.Readonly);
        checker.GlobalThisSymbol.SetExports(checker.Globals, checker.SymbolExtraArena);
        checker.Globals.Set(checker.GlobalThisSymbol.Name(), checker.GlobalThisSymbol);

        checker.InitializePrimitiveTypes();
        checker.InitializeGlobals();
        return checker;
    }

    private static Dictionary<SourceFile, int> CreateFileIndexMap(SourceFile[] files)
    {
        var result = new Dictionary<SourceFile, int>(files.Length, ReferenceEqualityComparer.Instance);
        for (int index = 0; index < files.Length; index++)
        {
            result[files[index]] = index;
        }

        return result;
    }

    private static int CountGlobalSymbols(SourceFile[] files)
    {
        int count = 0;
        for (int index = 0; index < files.Length; index++)
        {
            SourceFile file = files[index];
            if (!Ast.Ast.IsExternalOrCommonJSModule(file))
            {
                count += file.Locals.Len();
            }
        }

        return count;
    }
}
