// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/checker/checker.go (getGlobalTypeResolver,
// getGlobalTypeAliasResolver, getGlobalValueSymbolResolver, getGlobalTypeSymbolResolver,
// getGlobalTypesResolver, getGlobalTypeAliasSymbol, GetTypeAliasTypeParameters,
// getGlobalType, getGlobalTypeDeclaration, getGlobalSymbol, createTypeFromGenericGlobalType,
// getGlobalStrictFunctionType, and the special/global-type initialization block of initializeChecker).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: splits the upstream deferred global-type initialization into
// InitializeGlobalTypes, preserves memoized resolver identity, symbol lookup meanings,
// declared-type arity checks, fallback identities, and diagnostic locations over the
// existing Program.Globals, Symbols, and ObjectTypes implementations.

using System;
using System.Collections.Generic;
using TypeScriptCS.Ast;
using TypeScriptCS.Diagnostics;
using AstApi = TypeScriptCS.Ast.Ast;

namespace TypeScriptCS.Checker;

internal partial class Checker
{
    /// <summary>Global RegExp interface type, initialized with the other core global types.</summary>
    internal Type? GlobalRegExpType;

    /// <summary>Global conditional ThisType interface target, initialized with the other core global types.</summary>
    internal Type? GlobalThisType;

    /// <summary>Evolving-array marker created for the automatic any type.</summary>
    internal Type? AutoArrayType;

    private bool _globalTypesInitialized;

    /// <summary>Returns a memoized resolver for a global class or interface of the requested arity.</summary>
    internal Func<Type> GetGlobalTypeResolver(string name, int arity, bool reportErrors)
    {
        Type? value = null;
        bool initialized = false;
        return () =>
        {
            if (!initialized)
            {
                value = GetGlobalType(name, arity, reportErrors);
                initialized = true;
            }

            return value!;
        };
    }

    /// <summary>Returns a memoized resolver for a global type-alias symbol of the requested arity.</summary>
    internal Func<Symbol?> GetGlobalTypeAliasResolver(string name, int arity, bool reportErrors)
    {
        Symbol? value = null;
        bool initialized = false;
        return () =>
        {
            if (!initialized)
            {
                value = GetGlobalTypeAliasSymbol(name, arity, reportErrors);
                initialized = true;
            }

            return value;
        };
    }

    /// <summary>Returns a memoized resolver for a global value symbol.</summary>
    internal Func<Symbol?> GetGlobalValueSymbolResolver(string name, bool reportErrors)
    {
        Symbol? value = null;
        bool initialized = false;
        return () =>
        {
            if (!initialized)
            {
                value = GetGlobalSymbol(
                    name,
                    SymbolFlags.Value,
                    reportErrors ? DiagnosticMessages.CannotFindGlobalValue0 : null);
                initialized = true;
            }

            return value;
        };
    }

    /// <summary>Returns a memoized resolver for a global type symbol.</summary>
    internal Func<Symbol?> GetGlobalTypeSymbolResolver(string name, bool reportErrors)
    {
        Symbol? value = null;
        bool initialized = false;
        return () =>
        {
            if (!initialized)
            {
                value = GetGlobalSymbol(
                    name,
                    SymbolFlags.Type,
                    reportErrors ? DiagnosticMessages.CannotFindGlobalType0 : null);
                initialized = true;
            }

            return value;
        };
    }

    /// <summary>Returns a memoized resolver for an ordered list of global types.</summary>
    internal Func<Type[]> GetGlobalTypesResolver(string[] names, int arity, bool reportErrors)
    {
        Type[]? value = null;
        bool initialized = false;
        return () =>
        {
            if (!initialized)
            {
                var result = new Type[names.Length];
                for (int index = 0; index < names.Length; index++)
                {
                    result[index] = GetGlobalType(names[index], arity, reportErrors);
                }

                value = result;
                initialized = true;
            }

            return value!;
        };
    }

    /// <summary>Resolves a global type alias symbol, checking its type-parameter arity after declaration resolution.</summary>
    internal Symbol? GetGlobalTypeAliasSymbol(string name, int arity, bool reportErrors)
    {
        Symbol? symbol = GetGlobalSymbol(
            name,
            SymbolFlags.TypeAlias,
            reportErrors ? DiagnosticMessages.CannotFindGlobalType0 : null);
        if (symbol is null)
        {
            return null;
        }

        // Resolving the declared type populates the alias's type parameters before the arity check.
        _ = GetDeclaredTypeOfSymbol(symbol);
        Type[]? typeParameters = TypeAliasLinks.Get(symbol).TypeParameters;
        if ((typeParameters?.Length ?? 0) != arity)
        {
            if (reportErrors)
            {
                Node? declaration = null;
                Node[]? declarations = symbol.Declarations();
                if (declarations is not null)
                {
                    for (int index = 0; index < declarations.Length; index++)
                    {
                        if (AstApi.IsTypeAliasDeclaration(declarations[index]))
                        {
                            declaration = declarations[index];
                            break;
                        }
                    }
                }

                _ = Error(
                    declaration,
                    DiagnosticMessages.GlobalType0MustHave1TypeParameterS,
                    AstApi.SymbolName(symbol),
                    arity);
            }

            return null;
        }

        return symbol;
    }

    /// <summary>Returns a type alias's type parameters after resolving its declared type.</summary>
    internal Type[]? GetTypeAliasTypeParameters(Symbol symbol)
    {
        if ((symbol.Flags() & SymbolFlags.TypeAlias) == 0)
        {
            throw new InvalidOperationException(
                "Attempted to fetch type alias parameters for non-type-alias symbol");
        }

        _ = GetDeclaredTypeOfSymbol(symbol);
        return TypeAliasLinks.Get(symbol).TypeParameters;
    }

    /// <summary>Resolves a global class or interface type and validates its type-parameter arity.</summary>
    internal Type GetGlobalType(string name, int arity, bool reportErrors)
    {
        Symbol? symbol = GetGlobalSymbol(
            name,
            SymbolFlags.Type,
            reportErrors ? DiagnosticMessages.CannotFindGlobalType0 : null);
        if (symbol is not null)
        {
            if ((symbol.Flags() & (SymbolFlags.Class | SymbolFlags.Interface)) != 0)
            {
                Type type = GetDeclaredTypeForInterfaceChecking(symbol);
                NormalizeMergedTypeParameters(type);
                int typeParameterCount = type.AsInterfaceType()?.TypeParameters()?.Length ?? 0;
                if (typeParameterCount == arity)
                {
                    return type;
                }

                if (reportErrors)
                {
                    _ = Error(
                        GetGlobalTypeDeclaration(symbol),
                        DiagnosticMessages.GlobalType0MustHave1TypeParameterS,
                        AstApi.SymbolName(symbol),
                        arity);
                }
            }
            else if (reportErrors)
            {
                _ = Error(
                    GetGlobalTypeDeclaration(symbol),
                    DiagnosticMessages.GlobalType0MustBeAClassOrInterfaceType,
                    AstApi.SymbolName(symbol));
            }
        }

        if (arity != 0)
        {
            return RequireInitializedType(EmptyGenericType, nameof(EmptyGenericType));
        }

        return RequireInitializedType(EmptyObjectType, nameof(EmptyObjectType));
    }

    /// <summary>
    /// Reconciles type parameters collected from merged interface declarations with the
    /// canonical merged parameter symbols used by upstream getSymbolOfDeclaration.
    /// </summary>
    private void NormalizeMergedTypeParameters(Type type)
    {
        if (type.AsInterfaceType() is not { AllTypeParameters: { Length: > 0 } allTypeParameters } interfaceType)
        {
            return;
        }

        int outerCount = interfaceType.OuterTypeParameterCount;
        int localEnd = allTypeParameters.Length - 1;
        if (outerCount < 0 || outerCount > localEnd)
        {
            return;
        }

        var normalized = new List<Type>(allTypeParameters.Length);
        var changed = false;
        for (int index = 0; index < outerCount; index++)
        {
            normalized.Add(allTypeParameters[index]);
        }

        var seenParameters = new HashSet<Symbol>(ReferenceEqualityComparer.Instance);
        for (int index = outerCount; index < localEnd; index++)
        {
            Type parameter = allTypeParameters[index];
            Symbol? rawSymbol = parameter.Symbol();
            if (rawSymbol is null)
            {
                normalized.Add(parameter);
                continue;
            }

            Symbol mergedSymbol = GetMergedSymbol(rawSymbol) ?? rawSymbol;
            if (!seenParameters.Add(mergedSymbol))
            {
                changed = true;
                continue;
            }

            if (ReferenceEquals(mergedSymbol, rawSymbol))
            {
                normalized.Add(parameter);
            }
            else
            {
                changed = true;
                normalized.Add(GetDeclaredTypeOfTypeParameter(mergedSymbol));
            }
        }

        normalized.Add(allTypeParameters[localEnd]);
        if (!changed)
        {
            return;
        }

        Type[] normalizedAll = normalized.ToArray();
        Type[] oldTypeParameters = [.. allTypeParameters[..localEnd]];
        Type[] normalizedTypeParameters = normalizedAll[..^1];
        interfaceType.AllTypeParameters = normalizedAll;
        interfaceType.ResolvedTypeArguments = normalizedTypeParameters;
        interfaceType.Instantiations ??= new Dictionary<CacheHashKey, Type>();
        interfaceType.Instantiations.Remove(GetTypeListKey(oldTypeParameters));
        interfaceType.Instantiations[GetTypeListKey(normalizedTypeParameters)] = type;
    }

    /// <summary>Returns the first class, interface, enum, or type-alias declaration of a symbol for diagnostics.</summary>
    internal static Node? GetGlobalTypeDeclaration(Symbol symbol)
    {
        Node[]? declarations = symbol.Declarations();
        if (declarations is not null)
        {
            for (int index = 0; index < declarations.Length; index++)
            {
                Node declaration = declarations[index];
                switch (declaration.Kind)
                {
                    case Kind.ClassDeclaration:
                    case Kind.InterfaceDeclaration:
                    case Kind.EnumDeclaration:
                    case Kind.TypeAliasDeclaration:
                        return declaration;
                }
            }
        }

        return null;
    }

    /// <summary>Resolves a name in the global scope and optionally reports its missing-global diagnostic.</summary>
    internal Symbol? GetGlobalSymbol(string name, SymbolFlags meaning, Message? diagnostic)
    {
        // Global references never record reference links, so isUse and excludeGlobals are false.
        Symbol? symbol = ResolveName(
            location: null,
            name,
            meaning,
            nameNotFoundMessage: null,
            isUse: false,
            excludeGlobals: false);
        if (symbol is null && diagnostic is not null)
        {
            // The shared resolver reports failures only at source nodes. Upstream also reports
            // missing globals at a null location, yielding a checker-global diagnostic.
            _ = Error(null, diagnostic, name);
        }

        return symbol;
    }

    /// <summary>Resolves a strict callable or newable function type, falling back to the global Function type.</summary>
    internal Type GetGlobalStrictFunctionType(string name)
    {
        if (StrictBindCallApply)
        {
            return GetGlobalType(name, 0, reportErrors: true);
        }

        return RequireInitializedType(GlobalFunctionType, nameof(GlobalFunctionType));
    }

    /// <summary>Creates a reference to a generic global type, erasing a missing generic target to the empty object type.</summary>
    internal Type CreateTypeFromGenericGlobalType(Type genericGlobalType, Type[] typeArguments)
    {
        if (!ReferenceEquals(genericGlobalType, EmptyGenericType))
        {
            return CreateTypeReference(genericGlobalType, typeArguments);
        }

        return RequireInitializedType(EmptyObjectType, nameof(EmptyObjectType));
    }

    /// <summary>
    /// Initializes the checker's core global types and array references from the
    /// merged Program.Globals table in upstream order.
    /// </summary>
    internal void InitializeGlobalTypes()
    {
        if (_globalTypesInitialized)
        {
            return;
        }

        // The upstream constructor allocates empty object/generic singletons before initializeChecker.
        InitializeObjectLiteralTypes();
        EmptyGenericType ??= NewAnonymousType(null, null, null, null, null);

        Symbol undefinedSymbol = UndefinedSymbol ??
            throw new InvalidOperationException("Checker symbol 'undefined' is not initialized.");
        Symbol argumentsSymbol = ArgumentsSymbol ??
            throw new InvalidOperationException("Checker symbol 'arguments' is not initialized.");
        Symbol unknownSymbol = UnknownSymbol ??
            throw new InvalidOperationException("Checker symbol 'unknown' is not initialized.");
        Symbol globalThisSymbol = GlobalThisSymbol ??
            throw new InvalidOperationException("Checker symbol 'globalThis' is not initialized.");

        ValueSymbolLinks.Get(undefinedSymbol).ResolvedType =
            RequireInitializedType(UndefinedWideningType, nameof(UndefinedWideningType));
        ValueSymbolLinks.Get(argumentsSymbol).ResolvedType =
            GetGlobalType("IArguments", 0, reportErrors: true);
        ValueSymbolLinks.Get(unknownSymbol).ResolvedType =
            RequireInitializedType(ErrorType, nameof(ErrorType));
        ValueSymbolLinks.Get(globalThisSymbol).ResolvedType =
            NewObjectType(ObjectFlags.Anonymous, globalThisSymbol);

        GlobalArrayType = GetGlobalType("Array", 1, reportErrors: true);
        GlobalObjectType = GetGlobalType("Object", 0, reportErrors: true);
        GlobalFunctionType = GetGlobalType("Function", 0, reportErrors: true);
        GlobalCallableFunctionType = GetGlobalStrictFunctionType("CallableFunction");
        GlobalNewableFunctionType = GetGlobalStrictFunctionType("NewableFunction");
        GlobalStringType = GetGlobalType("String", 0, reportErrors: true);
        GlobalNumberType = GetGlobalType("Number", 0, reportErrors: true);
        GlobalBooleanType = GetGlobalType("Boolean", 0, reportErrors: true);
        GlobalRegExpType = GetGlobalType("RegExp", 0, reportErrors: true);
        AnyArrayType = CreateArrayType(RequireInitializedType(AnyType, nameof(AnyType)));
        AutoArrayType = CreateArrayType(RequireInitializedType(AutoType, nameof(AutoType)));
        if (ReferenceEquals(AutoArrayType, EmptyObjectType))
        {
            // autoArrayType is a marker, so it must remain unique when the global Array type is absent.
            AutoArrayType = NewAnonymousType(null, null, null, null, null);
        }

        GlobalReadonlyArrayType = GetGlobalType("ReadonlyArray", 1, reportErrors: false);
        if (ReferenceEquals(GlobalReadonlyArrayType, EmptyGenericType))
        {
            GlobalReadonlyArrayType = RequireInitializedType(GlobalArrayType, nameof(GlobalArrayType));
        }

        AnyReadonlyArrayType = CreateTypeFromGenericGlobalType(
            RequireInitializedType(GlobalReadonlyArrayType, nameof(GlobalReadonlyArrayType)),
            [RequireInitializedType(AnyType, nameof(AnyType))]);
        GlobalThisType = GetGlobalType("ThisType", 1, reportErrors: false);

        // Upstream exposes these through memoized global resolvers initialized in NewChecker.
        GlobalESSymbolType = GetGlobalType("Symbol", 0, reportErrors: false);
        GlobalBigIntType = GetGlobalType("BigInt", 0, reportErrors: false);
        GlobalIterableType = GetGlobalType("Iterable", 3, reportErrors: false);
        _globalTypesInitialized = true;
    }
}
