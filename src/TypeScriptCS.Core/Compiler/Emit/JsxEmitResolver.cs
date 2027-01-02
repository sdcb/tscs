// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/checker/{jsx.go,emitresolver.go} and .reference/TypeScript/tsc/internal/parser/parser.go (ParseIsolatedEntityName).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: implements the checker-independent JSX factory,
// fragment, pragma, and entity-name subset consumed by JSXTransformer.

using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.Printer.Emit;
using TypeScriptCS.Scanner;
using TypeScriptCS.Transformer.Jsx;
using AstTools = TypeScriptCS.Ast.Ast;
using ScannerClass = TypeScriptCS.Scanner.Scanner;

namespace TypeScriptCS.Compiler.Emit;

/// <summary>
/// Supplies the JSX-facing emit-resolver operations that do not require checker
/// symbol or reference analysis for the guarded emitter subset.
/// </summary>
internal sealed class JsxEmitResolver : IJsxEmitResolver
{
    private readonly CompilerOptions _compilerOptions;
    private readonly NodeFactory _entityFactory = new();
    private readonly Dictionary<SourceFile, Node?> _localJsxFactories =
        new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<SourceFile, Node?> _localJsxFragmentFactories =
        new(ReferenceEqualityComparer.Instance);
    private Node? _jsxFactoryEntity;

    /// <summary>Initializes the resolver from the active compiler options.</summary>
    internal JsxEmitResolver(CompilerOptions compilerOptions)
    {
        ArgumentNullException.ThrowIfNull(compilerOptions);
        _compilerOptions = compilerOptions;
    }

    /// <summary>Returns the pragma-selected or configured JSX factory entity.</summary>
    public Node? GetJsxFactoryEntity(Node location)
    {
        SourceFile? file = AstTools.GetSourceFileOfNode(location);
        if (file is not null)
        {
            if (!_localJsxFactories.TryGetValue(file, out Node? localFactory))
            {
                localFactory = ParsePragmaFactory(file, "jsx");
                _localJsxFactories[file] = localFactory;
            }

            if (localFactory is not null)
            {
                return localFactory;
            }
        }

        return GetGlobalJsxFactoryEntity();
    }

    /// <summary>Returns the pragma-selected or configured JSX fragment factory entity.</summary>
    public Node? GetJsxFragmentFactoryEntity(Node location)
    {
        SourceFile? file = AstTools.GetSourceFileOfNode(location);
        if (file is not null)
        {
            if (!_localJsxFragmentFactories.TryGetValue(file, out Node? localFactory))
            {
                localFactory = ParsePragmaFactory(file, "jsxfrag");
                _localJsxFragmentFactories[file] = localFactory;
            }

            if (localFactory is not null)
            {
                return localFactory;
            }
        }

        return _compilerOptions.JsxFragmentFactory.Length != 0
            ? ParseIsolatedEntityName(_compilerOptions.JsxFragmentFactory)
            : null;
    }

    /// <summary>
    /// Returns null because runtime module declarations are rejected by the
    /// guarded subset; source-file export containers do not alter JSX factories.
    /// </summary>
    public Node? GetReferencedExportContainer(Node node, bool prefixLocals)
    {
        _ = node;
        _ = prefixLocals;
        return null;
    }

    /// <summary>Records no checker link because generated runtime imports are already retained.</summary>
    public void SetReferencedImportDeclaration(Node node, Node declaration)
    {
        _ = node;
        _ = declaration;
    }

    private Node GetGlobalJsxFactoryEntity()
    {
        if (_jsxFactoryEntity is not null)
        {
            return _jsxFactoryEntity;
        }

        string jsxNamespace = "React";
        Node? configuredFactory = null;
        if (_compilerOptions.JsxFactory.Length != 0)
        {
            configuredFactory = ParseIsolatedEntityName(_compilerOptions.JsxFactory);
            if (configuredFactory is not null)
            {
                jsxNamespace = GetFirstIdentifierText(configuredFactory);
            }
        }
        else if (_compilerOptions.ReactNamespace.Length != 0)
        {
            jsxNamespace = _compilerOptions.ReactNamespace;
        }

        _jsxFactoryEntity = configuredFactory ?? _entityFactory.NewQualifiedName(
            _entityFactory.NewIdentifier(jsxNamespace),
            _entityFactory.NewIdentifier("createElement"));
        return _jsxFactoryEntity;
    }

    private Node? ParsePragmaFactory(SourceFile file, string pragmaName)
    {
        Pragma? pragma = GetPragmaFromSourceFile(file, pragmaName);
        string factory = GetPragmaArgument(pragma, "factory");
        return factory.Length != 0 ? ParseIsolatedEntityName(factory) : null;
    }

    private Node? ParseIsolatedEntityName(string text)
    {
        bool hadError = false;
        var scanner = new ScannerClass();
        scanner.SetSkipTrivia(true);
        scanner.SetLanguageVariant(LanguageVariant.Standard);
        scanner.SetOnError((_, _, _, _) => hadError = true);
        scanner.SetText(text);
        Kind token = scanner.Scan();
        if (hadError || !IsIdentifierNameToken(scanner, token))
        {
            return null;
        }

        Node entity = _entityFactory.NewIdentifier(scanner.TokenValue());
        while (true)
        {
            token = scanner.Scan();
            if (hadError)
            {
                return null;
            }

            if (token == Kind.EndOfFile)
            {
                return entity;
            }

            if (token != Kind.DotToken)
            {
                return null;
            }

            token = scanner.Scan();
            if (hadError || !IsIdentifierNameToken(scanner, token))
            {
                return null;
            }

            entity = _entityFactory.NewQualifiedName(
                entity,
                _entityFactory.NewIdentifier(scanner.TokenValue()));
        }
    }

    private static bool IsIdentifierNameToken(ScannerClass scanner, Kind token)
    {
        if (!ScannerClass.TokenIsIdentifierOrKeyword(token))
        {
            return false;
        }

        return !AstTools.IsKeyword(token) ||
            (!scanner.HasUnicodeEscape() && !scanner.HasExtendedUnicodeEscape());
    }

    private static string GetFirstIdentifierText(Node entityName)
    {
        Node current = entityName;
        while (current.Kind == Kind.QualifiedName)
        {
            current = ((QualifiedName)current).Left!;
        }

        return NodeAccessors.Text(current);
    }

    private static Pragma? GetPragmaFromSourceFile(SourceFile file, string name)
    {
        Pragma? result = null;
        if (file.Pragmas is { } pragmas)
        {
            for (int index = 0; index < pragmas.Length; index++)
            {
                if (string.Equals(pragmas[index].Name, name, StringComparison.Ordinal))
                {
                    result = pragmas[index];
                }
            }
        }

        return result;
    }

    private static string GetPragmaArgument(Pragma? pragma, string name)
    {
        if (pragma is { Args: { } args } && args.TryGetValue(name, out PragmaArgument argument))
        {
            return argument.Value;
        }

        return string.Empty;
    }
}
