// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/checker/checker.go (createNameResolverForSuggestion,
// getSuggestedLibForNonExistentName, getSuggestedSymbolForNonexistentSymbol,
// getPrimitiveTypeAliasSuggestions, getSuggestionForSymbolNameLookup,
// getSpellingSuggestionForName), tsc/internal/core/core.go (GetSpellingSuggestion),
// tsc/internal/checker/printer.go (symbolToString), nodebuilderimpl.go
// (getNameOfSymbolAsWritten), and tsc/internal/checker/utilities.go
// (compareSymbolsWorker, isUncheckedJSSuggestion).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: ports lexical spelling-candidate resolution to C# over the
// real checker scope tables, alias links, symbol identities, Program file order, and
// UTF-8 scalar values. Candidate compatibility, Levenshtein scores, tie-breaking,
// primitive type-alias candidates, lib hints, and unchecked-JavaScript routing follow Go.

using System;
using System.Collections.Generic;
using System.Text;
using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using AstApi = TypeScriptCS.Ast.Ast;
using BinderApi = TypeScriptCS.Binder.Binder;

namespace TypeScriptCS.Checker;

internal partial class Checker
{
    private static readonly Lazy<Dictionary<string, Symbol>> PrimitiveTypeAliasSuggestions =
        new(CreatePrimitiveTypeAliasSuggestions);

    private static readonly Dictionary<string, string> MinimumLibByTypeName =
        new(StringComparer.Ordinal)
        {
            ["Array"] = "es2015",
            ["Iterator"] = "es2015",
            ["IteratorConstructor"] = "es2026",
            ["RawJSON"] = "es2026",
            ["JSON"] = "es2026",
            ["AsyncIterator"] = "es2015",
            ["ArrayBuffer"] = "es2024",
            ["Atomics"] = "es2017",
            ["SharedArrayBuffer"] = "es2017",
            ["AsyncIterable"] = "es2018",
            ["AsyncIterableIterator"] = "es2018",
            ["AsyncGenerator"] = "es2018",
            ["AsyncGeneratorFunction"] = "es2018",
            ["RegExp"] = "es2015",
            ["RegExpConstructor"] = "es2025",
            ["Reflect"] = "es2015",
            ["ArrayConstructor"] = "es2015",
            ["ObjectConstructor"] = "es2015",
            ["NumberConstructor"] = "es2015",
            ["Math"] = "es2015",
            ["Map"] = "es2015",
            ["MapConstructor"] = "es2024",
            ["Set"] = "es2015",
            ["PromiseConstructor"] = "es2015",
            ["Symbol"] = "es2015",
            ["WeakMap"] = "es2015",
            ["WeakSet"] = "es2015",
            ["String"] = "es2015",
            ["StringConstructor"] = "es2015",
            ["DateTimeFormat"] = "es2017",
            ["Promise"] = "es2015",
            ["RegExpMatchArray"] = "es2018",
            ["RegExpExecArray"] = "es2018",
            ["Intl"] = "es2018",
            ["NumberFormat"] = "es2018",
            ["SymbolConstructor"] = "es2020",
            ["DataView"] = "es2020",
            ["BigInt"] = "es2020",
            ["RelativeTimeFormat"] = "es2020",
            ["Int8Array"] = "es2022",
            ["Uint8Array"] = "es2022",
            ["Uint8ClampedArray"] = "es2022",
            ["Int16Array"] = "es2022",
            ["Uint16Array"] = "es2022",
            ["Int32Array"] = "es2022",
            ["Uint32Array"] = "es2022",
            ["Float16Array"] = "es2025",
            ["Float32Array"] = "es2022",
            ["Float64Array"] = "es2022",
            ["BigInt64Array"] = "es2020",
            ["BigUint64Array"] = "es2020",
            ["Error"] = "es2022",
            ["ErrorConstructor"] = "es2026",
            ["Uint8ArrayConstructor"] = "es2026",
            ["DisposableStack"] = "esnext",
            ["AsyncDisposableStack"] = "esnext",
            ["Date"] = "esnext",
        };

    /// <summary>
    /// Creates the upstream resolver used only to find a nearby valid symbol without
    /// emitting diagnostics or updating resolved-symbol links.
    /// </summary>
    private NameResolver CreateNameResolverForSuggestion()
    {
        CompilerOptions options = CompilerOptions ??= new CompilerOptions();
        return new NameResolver
        {
            CompilerOptions = options,
            GetSymbolOfDeclaration = GetMergedSymbolOfDeclaration,
            Globals = Globals,
            ArgumentsSymbol = GetArgumentsSymbol(),
            RequireSymbol = GetRequireSymbol(),
            Lookup = GetSuggestionForSymbolNameLookup,
            SymbolReferenced = SymbolReferenced,
            SetRequiresScopeChangeCache = SetRequiresScopeChangeCache,
            GetRequiresScopeChangeCache = GetRequiresScopeChangeCache,
            Error = (location, message, args) => Error(location, message, args),
        };
    }

    private Symbol? GetSuggestedSymbolForNonexistentSymbol(
        Node? location,
        string outerName,
        SymbolFlags meaning)
    {
        return CreateNameResolverForSuggestion().Resolve(
            location,
            outerName,
            meaning,
            nameNotFoundMessage: null,
            isUse: false,
            excludeGlobals: false);
    }

    private Symbol? GetSuggestionForSymbolNameLookup(
        SymbolTable? symbols,
        string name,
        SymbolFlags meaning)
    {
        Symbol? symbol = GetSymbol(symbols, name, meaning);
        if (symbol is not null)
        {
            return symbol;
        }

        IEnumerable<Symbol> candidates = EnumerateSymbolValues(symbols);
        if ((meaning & SymbolFlags.GlobalLookup) != 0)
        {
            candidates = ConcatenateCandidates(
                candidates,
                GetPrimitiveTypeAliasSuggestions(symbols));
        }

        return GetSpellingSuggestionForName(name, candidates, meaning);
    }

    private static Dictionary<string, Symbol> CreatePrimitiveTypeAliasSuggestions()
    {
        (string Primitive, string Builtin)[] entries =
        [
            ("string", "String"),
            ("number", "Number"),
            ("boolean", "Boolean"),
            ("object", "Object"),
            ("bigint", "BigInt"),
            ("symbol", "Symbol"),
        ];
        var result = new Dictionary<string, Symbol>(entries.Length, StringComparer.Ordinal);
        foreach ((string primitive, string builtin) in entries)
        {
            Symbol symbol = Symbol.NewSymbol();
            symbol.SetFlags(SymbolFlags.TypeAlias | SymbolFlags.Transient);
            symbol.SetName(primitive);
            result[builtin] = symbol;
        }

        return result;
    }

    private static IEnumerable<Symbol> GetPrimitiveTypeAliasSuggestions(SymbolTable? symbols)
    {
        foreach ((string builtinName, Symbol suggestion) in PrimitiveTypeAliasSuggestions.Value)
        {
            if (symbols is not null && symbols.Lookup(builtinName).Ok)
            {
                yield return suggestion;
            }
        }
    }

    private static IEnumerable<Symbol> EnumerateSymbolValues(SymbolTable? symbols)
    {
        foreach (Symbol? symbol in symbols.Values())
        {
            if (symbol is not null)
            {
                yield return symbol;
            }
        }
    }

    private static IEnumerable<Symbol> ConcatenateCandidates(
        IEnumerable<Symbol> first,
        IEnumerable<Symbol> second)
    {
        foreach (Symbol symbol in first)
        {
            yield return symbol;
        }

        foreach (Symbol symbol in second)
        {
            yield return symbol;
        }
    }

    /// <summary>
    /// Ports upstream <c>getSpellingSuggestionForName</c>, including compatibility by
    /// meaning or resolved alias, Go's mixed byte/rune length window, and symbol ordering.
    /// </summary>
    private Symbol? GetSpellingSuggestionForName(
        string name,
        IEnumerable<Symbol> symbols,
        SymbolFlags meaning)
    {
        int[] nameRunes = ToRunes(name);
        int maximumLengthDifference = Math.Max(2, (int)(nameRunes.Length * 0.34));
        double bestDistance = Math.Floor(nameRunes.Length * 0.4) + 0.9;
        Symbol? bestCandidate = null;
        bool hasBest = false;
        foreach (Symbol candidate in symbols)
        {
            string? candidateName = GetSpellingSuggestionCandidateName(candidate, meaning);
            if (candidateName is null)
            {
                continue;
            }

            // Upstream compares UTF-8 byte length for candidateName with the target rune count.
            int candidateLength = Encoding.UTF8.GetByteCount(candidateName);
            int maxLength = Math.Max(candidateLength, nameRunes.Length);
            int minLength = Math.Min(candidateLength, nameRunes.Length);
            if (maxLength - minLength > maximumLengthDifference)
            {
                continue;
            }

            if (string.Equals(candidateName, name, StringComparison.Ordinal))
            {
                continue;
            }

            // Short candidates are considered only when they differ by case.
            if (candidateLength < 3 &&
                !string.Equals(candidateName, name, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            double distance = LevenshteinWithMax(
                nameRunes,
                ToRunes(candidateName),
                bestDistance);
            if (distance < 0)
            {
                continue;
            }

            if (distance < bestDistance)
            {
                bestDistance = distance;
                bestCandidate = candidate;
                hasBest = true;
            }
            else if (!hasBest || CompareSymbolsForNameResolution(candidate, bestCandidate) < 0)
            {
                bestCandidate = candidate;
                hasBest = true;
            }
        }

        return bestCandidate;
    }

    private string? GetSpellingSuggestionCandidateName(Symbol candidate, SymbolFlags meaning)
    {
        string candidateName = AstApi.SymbolName(candidate);
        if (candidateName.Length == 0 || candidateName[0] is '"' or '\u00FE')
        {
            return null;
        }

        if ((candidate.Flags() & meaning) != 0)
        {
            return candidateName;
        }

        if ((candidate.Flags() & SymbolFlags.Alias) != 0)
        {
            Symbol? alias = TryResolveAlias(candidate);
            if (alias is not null && (alias.Flags() & meaning) != 0)
            {
                return candidateName;
            }
        }

        return null;
    }

    private int CompareSymbolsForNameResolution(Symbol? first, Symbol? second)
    {
        if (ReferenceEquals(first, second))
        {
            return 0;
        }

        if (first is null)
        {
            return 1;
        }

        if (second is null)
        {
            return -1;
        }

        Node[]? firstDeclarations = first.Declarations();
        Node[]? secondDeclarations = second.Declarations();
        bool firstHasDeclarations = firstDeclarations is { Length: > 0 };
        bool secondHasDeclarations = secondDeclarations is { Length: > 0 };
        if (firstHasDeclarations && secondHasDeclarations)
        {
            int nodeComparison = CompareNodesForNameResolution(
                firstDeclarations![0],
                secondDeclarations![0]);
            if (nodeComparison != 0)
            {
                return nodeComparison;
            }
        }
        else if (firstHasDeclarations)
        {
            return -1;
        }
        else if (secondHasDeclarations)
        {
            return 1;
        }

        int nameComparison = string.CompareOrdinal(first.Name(), second.Name());
        if (nameComparison != 0)
        {
            return nameComparison;
        }

        ulong firstId = (ulong)AstApi.GetSymbolId(first);
        ulong secondId = (ulong)AstApi.GetSymbolId(second);
        return firstId < secondId ? -1 : firstId > secondId ? 1 : 0;
    }

    private int CompareNodesForNameResolution(Node? first, Node? second)
    {
        if (ReferenceEquals(first, second))
        {
            return 0;
        }

        if (first is null)
        {
            return 1;
        }

        if (second is null)
        {
            return -1;
        }

        if (first.Parent is not null && ReferenceEquals(first.Parent, second.Parent))
        {
            return first.Pos() - second.Pos();
        }

        SourceFile? firstFile = AstApi.GetSourceFileOfNode(first);
        SourceFile? secondFile = AstApi.GetSourceFileOfNode(second);
        if (!ReferenceEquals(firstFile, secondFile))
        {
            int firstIndex = firstFile is not null && FileIndexMap.TryGetValue(firstFile, out int index)
                ? index
                : 0;
            int secondIndex = secondFile is not null && FileIndexMap.TryGetValue(secondFile, out index)
                ? index
                : 0;
            return firstIndex - secondIndex;
        }

        return first.Pos() - second.Pos();
    }

    private static string GetSuggestedLibForNonExistentName(string name)
    {
        return MinimumLibByTypeName.TryGetValue(name, out string? lib) ? lib : string.Empty;
    }

    /// <summary>
    /// Mirrors the single-symbol form of upstream <c>symbolToString</c> used for spelling
    /// suggestions, preserving declaration spelling (including escapes) before falling back
    /// to the escaped internal symbol name.
    /// </summary>
    private static string GetSymbolNameForSuggestion(Symbol symbol)
    {
        Node[]? declarations = symbol.Declarations();
        if (declarations is not null)
        {
            foreach (Node declaration in declarations)
            {
                if (AstApi.GetNameOfDeclaration(declaration) is { } declarationName)
                {
                    return BinderApi.DeclarationNameToString(declarationName);
                }
            }

            if (declarations.Length != 0)
            {
                Node firstDeclaration = declarations[0];
                if (firstDeclaration.Parent?.Kind == Kind.VariableDeclaration)
                {
                    return BinderApi.DeclarationNameToString(
                        NodeAccessors.Name(firstDeclaration.Parent));
                }

                if (AstApi.IsClassExpression(firstDeclaration) ||
                    AstApi.IsFunctionExpression(firstDeclaration) ||
                    AstApi.IsArrowFunction(firstDeclaration))
                {
                    return AstApi.IsClassExpression(firstDeclaration)
                        ? "(Anonymous class)"
                        : "(Anonymous function)";
                }
            }
        }

        return AstApi.EscapeInternalSymbolName(symbol.Name());
    }

    /// <summary>
    /// Ports upstream <c>isUncheckedJSSuggestion</c> for deciding whether a spelling hint
    /// is a suggestion diagnostic in an unchecked JavaScript file.
    /// </summary>
    private bool IsUncheckedJSSuggestion(Node? node, Symbol? suggestion, bool excludeClasses)
    {
        SourceFile? file = node is null ? null : AstApi.GetSourceFileOfNode(node);
        if (file is null ||
            CompilerOptions?.CheckJs != Tristate.TSUnknown ||
            file.CheckJsDirective is not null ||
            file.ScriptKind is not (ScriptKind.JS or ScriptKind.JSX))
        {
            return false;
        }

        SourceFile? declarationFile = null;
        if (suggestion is not null &&
            suggestion.Declarations() is { Length: > 0 } declarations &&
            declarations[0] is { } firstDeclaration)
        {
            declarationFile = AstApi.GetSourceFileOfNode(firstDeclaration);
        }

        bool suggestionHasNoExtendsOrDecorators =
            suggestion is null ||
            suggestion.ValueDeclaration() is not { } suggestionDeclaration ||
            !AstApi.IsClassLike(suggestionDeclaration) ||
            GetExtendsHeritageClauseElementsForSuggestion(suggestionDeclaration).Count != 0 ||
            ClassOrConstructorParameterIsDecoratedForSuggestion(false, suggestionDeclaration);

        bool suggestionComesFromDifferentGlobalFile =
            !ReferenceEquals(file, declarationFile) &&
            declarationFile is not null &&
            AstApi.IsGlobalSourceFile(declarationFile.AsNode());
        return !suggestionComesFromDifferentGlobalFile &&
            !(excludeClasses &&
              suggestion is not null &&
              (suggestion.Flags() & SymbolFlags.Class) != 0 &&
              suggestionHasNoExtendsOrDecorators) &&
            !(node is not null &&
              excludeClasses &&
              AstApi.IsPropertyAccessExpression(node) &&
              ((PropertyAccessExpression)node).Expression?.Kind == Kind.ThisKeyword &&
              suggestionHasNoExtendsOrDecorators);
    }

    private static List<Node> GetExtendsHeritageClauseElementsForSuggestion(Node node)
    {
        NodeList? clauses = node switch
        {
            ClassDeclaration declaration => declaration.HeritageClauses,
            ClassExpression expression => expression.HeritageClauses,
            InterfaceDeclaration declaration => declaration.HeritageClauses,
            _ => null,
        };
        var result = new List<Node>();
        if (clauses?.Nodes is not { } elements)
        {
            return result;
        }

        foreach (Node element in elements)
        {
            if (element is HeritageClause { Token: Kind.ExtendsKeyword, Types.Nodes: { } types })
            {
                result.AddRange(types);
            }
        }

        return result;
    }

    private static Node? GetFirstConstructorWithBodyForSuggestion(Node node)
    {
        foreach (Node member in NodeAccessors.Members(node) ?? [])
        {
            if (AstApi.IsConstructorDeclaration(member) &&
                BinderApi.NodeIsPresent(NodeAccessors.Body(member)))
            {
                return member;
            }
        }

        return null;
    }

    private static bool ClassOrConstructorParameterIsDecoratedForSuggestion(
        bool useLegacyDecorators,
        Node node)
    {
        if (NodeIsDecoratedForSuggestion(useLegacyDecorators, node, null, null))
        {
            return true;
        }

        Node? constructor = GetFirstConstructorWithBodyForSuggestion(node);
        return constructor is not null &&
            ChildIsDecoratedForSuggestion(useLegacyDecorators, constructor, node);
    }

    private static bool NodeOrChildIsDecoratedForSuggestion(
        bool useLegacyDecorators,
        Node node,
        Node? parent,
        Node? grandparent)
    {
        return NodeIsDecoratedForSuggestion(useLegacyDecorators, node, parent, grandparent) ||
            ChildIsDecoratedForSuggestion(useLegacyDecorators, node, parent);
    }

    private static bool NodeIsDecoratedForSuggestion(
        bool useLegacyDecorators,
        Node node,
        Node? parent,
        Node? grandparent)
    {
        return HasDecorators(node) &&
            NodeCanBeDecorated(useLegacyDecorators, node, parent, grandparent);
    }

    private static bool ChildIsDecoratedForSuggestion(
        bool useLegacyDecorators,
        Node node,
        Node? parent)
    {
        switch (node.Kind)
        {
            case Kind.ClassDeclaration:
            case Kind.ClassExpression:
                foreach (Node member in NodeAccessors.Members(node) ?? [])
                {
                    if (NodeOrChildIsDecoratedForSuggestion(useLegacyDecorators, member, node, parent))
                    {
                        return true;
                    }
                }

                return false;

            case Kind.MethodDeclaration:
            case Kind.SetAccessor:
            case Kind.Constructor:
                foreach (Node parameter in NodeAccessors.Parameters(node) ?? [])
                {
                    if (NodeIsDecoratedForSuggestion(useLegacyDecorators, parameter, node, parent))
                    {
                        return true;
                    }
                }

                return false;

            default:
                return false;
        }
    }
}
