// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/exports.go,
// checker.go (GetTypeOfSymbol, getTypeOfSymbol, getTypeOfInstantiatedSymbol,
// getTypeOfFuncClassEnumModule, getTypeOfEnumMember, getTypeOfAlias,
// resolveAnonymousTypeMembers
// function/method/enum/module branch, module export resolution, numeric enum
// index info, getTypeOfVariableOrParameterOrProperty,
// getTypeForVariableLikeDeclaration, widenTypeForVariableLikeDeclaration,
// addOptionality, removeMissingType, type-resolution stack, and
// context-sensitive parameter helpers; class value symbols delegate to the
// shared Checker/ClassChecking getTypeOfFuncClassEnumModule class branch,
// getTypeOfPrototypeProperty, and class static member resolution), and types.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated the checker symbol-to-type path to C#,
// preserving dispatch order, check-flag precedence, value/type-node link reuse,
// optional-type allocation order, and circular-resolution tracking. Named
// declarations, name resolution, and diagnostics live in sibling files; unported
// inference, accessor, mapped, and remaining import-alias diagnostic paths fail
// explicitly.

using System;
using System.Collections.Generic;
using TypeScriptCS.Ast;
using TypeScriptCS.Diagnostics;
using AstApi = TypeScriptCS.Ast.Ast;

namespace TypeScriptCS.Checker;

internal partial class Checker
{
    /// <summary>Controls checks that report errors for declarations without an explicit type.</summary>
    internal bool NoImplicitAny;

    /// <summary>Selects unknown instead of any for unannotated catch-clause variables.</summary>
    internal bool UseUnknownInCatchVariables;

    /// <summary>Optional global SymbolConstructor symbol used by the symbol-type widening exception.</summary>
    internal Symbol? GlobalESSymbolConstructorTypeSymbol;

    private struct TypeResolution
    {
        internal object? Target;
        internal TypeSystemPropertyName PropertyName;
        internal bool Result;
    }

    private List<TypeResolution>? _typeResolutions;
    private int _resolutionStart = 0;
    private Dictionary<TypeId, Type>? _widenedTypes;

    /// <summary>Returns the type of a symbol through the upstream symbol dispatch path.</summary>
    internal Type GetTypeOfSymbol(Symbol symbol)
    {
        ArgumentNullException.ThrowIfNull(symbol);
        return GetTypeOfSymbolCore(symbol);
    }

    /// <summary>Preserves the exported wrapper's direct call to the upstream private helper.</summary>
    private Type GetTypeOfSymbolCore(Symbol symbol)
    {
        if ((symbol.CheckFlags() & CheckFlags.DeferredType) != 0)
        {
            return GetTypeOfSymbolWithDeferredType(symbol);
        }

        if ((symbol.CheckFlags() & CheckFlags.Instantiated) != 0)
        {
            return GetTypeOfInstantiatedSymbol(symbol);
        }

        if ((symbol.CheckFlags() & CheckFlags.Mapped) != 0)
        {
            return GetTypeOfMappedSymbol(symbol);
        }

        if ((symbol.CheckFlags() & CheckFlags.ReverseMapped) != 0)
        {
            return GetTypeOfReverseMappedSymbol(symbol);
        }

        if ((symbol.Flags() & SymbolFlags.Accessor) != 0)
        {
            return GetTypeOfAccessors(symbol);
        }

        if ((symbol.Flags() & (SymbolFlags.Variable | SymbolFlags.Property)) != 0)
        {
            return GetTypeOfVariableOrParameterOrProperty(symbol);
        }

        if ((symbol.Flags() &
             (SymbolFlags.Function | SymbolFlags.Method | SymbolFlags.Class |
              SymbolFlags.Enum | SymbolFlags.ValueModule)) != 0)
        {
            return GetTypeOfFuncClassEnumModule(symbol);
        }

        if ((symbol.Flags() & SymbolFlags.EnumMember) != 0)
        {
            return GetTypeOfEnumMember(symbol);
        }

        if ((symbol.Flags() & SymbolFlags.Alias) != 0)
        {
            return GetTypeOfAlias(symbol);
        }

        return RequireInitializedType(ErrorType, nameof(ErrorType));
    }

    /// <summary>Removes the missing marker from an optional symbol when exact optional checking applies.</summary>
    internal Type GetNonMissingTypeOfSymbol(Symbol symbol)
    {
        return RemoveMissingType(
            GetTypeOfSymbol(symbol),
            (symbol.Flags() & SymbolFlags.Optional) != 0);
    }

    private Type GetTypeOfSymbolWithDeferredType(Symbol symbol)
    {
        throw UnsupportedSymbolFeature("getTypeOfSymbolWithDeferredType");
    }

    private Type GetTypeOfInstantiatedSymbol(Symbol symbol)
    {
        ValueSymbolLinks links = ValueSymbolLinks.Get(symbol);
        if (links.ResolvedType is null)
        {
            Symbol target = links.Target
                ?? throw new InvalidOperationException("Instantiated symbol has no target symbol.");
            links.ResolvedType = InstantiateType(GetTypeOfSymbol(target), links.Mapper)
                ?? throw new InvalidOperationException("Instantiated symbol type resolved to null.");
        }

        return links.ResolvedType;
    }

    private Type GetTypeOfMappedSymbol(Symbol symbol)
    {
        throw UnsupportedSymbolFeature("getTypeOfMappedSymbol");
    }

    private Type GetTypeOfReverseMappedSymbol(Symbol symbol)
    {
        throw UnsupportedSymbolFeature("getTypeOfReverseMappedSymbol");
    }

    private Type GetTypeOfAccessors(Symbol symbol)
    {
        throw UnsupportedSymbolFeature("getTypeOfAccessors");
    }

    private Type GetTypeOfFuncClassEnumModule(Symbol symbol)
    {
        ValueSymbolLinks links = ValueSymbolLinks.Get(symbol);
        if (links.ResolvedType is not null)
        {
            if ((symbol.Flags() & SymbolFlags.Class) != 0)
            {
                ResolveClassStaticTypeMembers(links.ResolvedType);
            }

            return links.ResolvedType;
        }

        SymbolFlags flags = symbol.Flags();
        if ((flags & SymbolFlags.Class) != 0)
        {
            Type classValueType = GetTypeOfClass(symbol);
            links.ResolvedType ??= classValueType;
            ResolveClassStaticTypeMembers(links.ResolvedType);
            return links.ResolvedType;
        }

        if ((flags & SymbolFlags.Module) != 0 && IsShorthandAmbientModuleSymbol(symbol))
        {
            links.ResolvedType = RequireInitializedType(AnyType, nameof(AnyType));
            return links.ResolvedType;
        }

        if ((flags & SymbolFlags.ValueModule) != 0 &&
            symbol.ValueDeclaration() is SourceFile sourceFile &&
            sourceFile.CommonJSModuleIndicator is not null)
        {
            Symbol? resolvedModule = ResolveExternalModuleSymbol(symbol, dontResolveAlias: false);
            if (resolvedModule is not null && !ReferenceEquals(resolvedModule, symbol))
            {
                links.ResolvedType = GetTypeOfSymbol(resolvedModule);
                return links.ResolvedType;
            }
        }

        if ((flags & (SymbolFlags.Function | SymbolFlags.Method | SymbolFlags.Enum | SymbolFlags.ValueModule)) == 0)
        {
            throw new InvalidOperationException(
                "Unhandled symbol flags in getTypeOfFuncClassEnumModuleWorker: " + flags);
        }

        Type type = NewObjectType(ObjectFlags.Anonymous, symbol);
        Type result = StrictNullChecks && (flags & SymbolFlags.Optional) != 0
            ? GetOptionalType(type, isProperty: true)
            : type;

        // Upstream installs links.resolvedType before anonymous members are resolved.
        // Publishing the result first preserves the same recursive typeof identity
        // when signature resolution runs eagerly through the shared structured-type cache.
        links.ResolvedType = result;
        try
        {
            ResolveAnonymousObjectTypeMembers(type, symbol);
        }
        catch
        {
            if (ReferenceEquals(links.ResolvedType, result))
            {
                links.ResolvedType = null;
            }

            throw;
        }

        return links.ResolvedType ?? result;
    }

    /// <summary>
    /// Installs exports, index signatures, and call signatures for an anonymous
    /// object type backed by a function, method, enum, or module symbol in upstream
    /// resolveAnonymousTypeMembers order.
    /// </summary>
    private void ResolveAnonymousObjectTypeMembers(Type type, Symbol originalSymbol)
    {
        Symbol symbol = GetMergedSymbol(type.SymbolValue ?? originalSymbol) ?? originalSymbol;
        if ((symbol.Flags() & SymbolFlags.Class) != 0)
        {
            EnsureClassStaticTypeMembers(type);
            return;
        }

        SymbolTable? members = GetExportsOfAnonymousObjectSymbol(symbol);
        SetStructuredTypeMembers(type, members, null, null, null);

        IndexInfo[]? indexInfos = null;
        Symbol? indexSymbol = members?.Get(AstApi.InternalSymbolNameIndex);
        if (indexSymbol is not null)
        {
            var siblings = new List<Symbol>();
            foreach (Symbol? sibling in members!.Values())
            {
                if (sibling is not null)
                {
                    siblings.Add(sibling);
                }
            }

            indexInfos = GetIndexInfosOfIndexSymbol(indexSymbol, siblings.ToArray());
        }
        else if ((symbol.Flags() & SymbolFlags.Enum) != 0)
        {
            bool hasEnumNumberIndex;
            if ((GetDeclaredTypeOfSymbol(symbol).Flags() & TypeFlags.Enum) != 0)
            {
                hasEnumNumberIndex = true;
            }
            else
            {
                hasEnumNumberIndex = false;
                Symbol[]? properties = type.AsStructuredType()?.GetProperties();
                if (properties is not null)
                {
                    for (int index = 0; index < properties.Length; index++)
                    {
                        if ((GetTypeOfSymbol(properties[index]).Flags() & TypeFlags.NumberLike) != 0)
                        {
                            hasEnumNumberIndex = true;
                            break;
                        }
                    }
                }
            }

            if (hasEnumNumberIndex)
            {
                indexInfos = [GetEnumNumberIndexInfo()];
            }
        }

        StructuredType data = type.AsStructuredType()
            ?? throw new InvalidCastException("Expected a structured type.");
        if (indexInfos is { Length: > 0 })
        {
            data.EnsureExtra().IndexInfosData = indexInfos;
        }

        if ((symbol.Flags() & (SymbolFlags.Function | SymbolFlags.Method)) != 0)
        {
            Signature[]? signatures = GetSignaturesOfSymbol(symbol);
            if (signatures is { Length: > 0 })
            {
                StructuredTypeExtra extra = data.EnsureExtra();
                extra.SignaturesData = signatures;
                extra.CallSignatureCount = signatures.Length;
            }
        }
    }

    /// <summary>
    /// Installs class static members and construct signatures for a class value
    /// type or the anonymous constituents of a mixin-base intersection. Upstream
    /// performs this lazily in resolveAnonymousTypeMembers; eager installation
    /// keeps the shared ObjectTypes resolver off its unsupported class branch.
    /// </summary>
    private void ResolveClassStaticTypeMembers(Type type)
    {
        if ((type.Flags() & TypeFlags.Intersection) != 0)
        {
            Type[] constituents = type.Types() ?? [];
            for (int index = 0; index < constituents.Length; index++)
            {
                Type constituent = constituents[index];
                if ((constituent.ObjectFlags() & ObjectFlags.Anonymous) != 0 &&
                    constituent.SymbolValue is { } constituentSymbol &&
                    (constituentSymbol.Flags() & SymbolFlags.Class) != 0)
                {
                    EnsureClassStaticTypeMembers(constituent);
                }
            }

            return;
        }

        if ((type.ObjectFlags() & ObjectFlags.Anonymous) != 0 &&
            type.SymbolValue is { } symbol &&
            (symbol.Flags() & SymbolFlags.Class) != 0)
        {
            EnsureClassStaticTypeMembers(type);
        }
    }

    /// <summary>
    /// Returns the export table used to resolve anonymous object members for a
    /// function, method, enum, or module symbol.
    /// </summary>
    private SymbolTable? GetExportsOfAnonymousObjectSymbol(Symbol symbol)
    {
        if ((symbol.Flags() & SymbolFlags.LateBindingContainer) != 0)
        {
            return GetLateBoundExportsOfSymbol(symbol);
        }

        return GetExportsOfSymbolInternal(symbol);
    }

    /// <summary>
    /// Resolves exports for a late-binding container. Supported function, enum,
    /// interface, and namespace declarations contribute no late-bound names, so
    /// computed or assignment-declared names fail explicitly instead of being
    /// skipped; module export tables still come from the shared resolver.
    /// </summary>
    private SymbolTable? GetLateBoundExportsOfSymbol(Symbol symbol)
    {
        MembersAndExportsLinks links = MembersAndExportsLinks.Get(symbol);
        SymbolTable? resolved = links[MembersOrExportsResolutionKind.ResolvedExports];
        if (resolved is not null)
        {
            return resolved;
        }

        SymbolTable? earlySymbols = symbol.Exports();
        if ((symbol.Flags() & SymbolFlags.Module) != 0)
        {
            var (exports, _) = GetExportsOfModuleWorker(symbol);
            earlySymbols = exports;
        }

        Symbol? assignmentSymbol = symbol.Exports()?.Get(AstApi.InternalSymbolNameAssignmentDeclaration);
        if (assignmentSymbol?.Declarations() is { Length: > 0 })
        {
            throw UnsupportedSymbolFeature("late-bound function export tables");
        }

        Node[]? declarations = symbol.Declarations();
        if (declarations is not null)
        {
            for (int declarationIndex = 0; declarationIndex < declarations.Length; declarationIndex++)
            {
                Node declaration = declarations[declarationIndex];
                Node[]? members = declaration.Kind switch
                {
                    Kind.InterfaceDeclaration or Kind.ClassDeclaration or Kind.ClassExpression or
                        Kind.TypeLiteral => NodeAccessors.Members(declaration),
                    Kind.ObjectLiteralExpression => NodeAccessors.Properties(declaration),
                    _ => null,
                };
                if (members is null)
                {
                    continue;
                }

                for (int memberIndex = 0; memberIndex < members.Length; memberIndex++)
                {
                    Node? name = NodeAccessors.Name(members[memberIndex]);
                    if (name is { Kind: Kind.ComputedPropertyName })
                    {
                        throw UnsupportedSymbolFeature("late-bound export tables");
                    }
                }
            }
        }

        // combineSymbolTables(earlySymbols, nil): an empty first table yields nil.
        SymbolTable? combined = earlySymbols is not null && earlySymbols.Len() > 0 ? earlySymbols : null;
        links[MembersOrExportsResolutionKind.ResolvedExports] = combined;
        return combined;
    }

    /// <summary>Returns the shared numeric enum index info allocated on first use.</summary>
    private IndexInfo GetEnumNumberIndexInfo()
    {
        return EnumNumberIndexInfo ??= IndexInfo.NewIndexInfo(
            RequireInitializedType(NumberType, nameof(NumberType)),
            RequireInitializedType(StringType, nameof(StringType)),
            isReadonly: true,
            declaration: null);
    }

    private Type GetTypeOfEnumMember(Symbol symbol)
    {
        ValueSymbolLinks links = ValueSymbolLinks.Get(symbol);
        if (links.ResolvedType is null)
        {
            links.ResolvedType = GetDeclaredTypeOfEnumMember(symbol);
        }

        return links.ResolvedType;
    }

    /// <summary>
    /// Resolves and caches the value type of an alias symbol from its resolved target,
    /// returning the error type when the target has no value meaning or the resolution
    /// stack reports a circularity.
    /// </summary>
    private Type GetTypeOfAlias(Symbol symbol)
    {
        ValueSymbolLinks links = ValueSymbolLinks.Get(symbol);
        if (links.ResolvedType is null)
        {
            if (!PushTypeResolution(symbol, TypeSystemPropertyName.Type))
            {
                return RequireInitializedType(ErrorType, nameof(ErrorType));
            }

            try
            {
                Symbol targetSymbol = ResolveAlias(symbol).Symbol ?? GetUnknownSymbol();
                Symbol? exportSymbol = GetTargetOfAliasDeclaration(
                    GetDeclarationOfAliasSymbol(symbol),
                    dontRecursivelyResolve: false);

                // It only makes sense to get the type of a value symbol. If the result of
                // resolving the alias is not a value, then it has no type. To get the type
                // associated with a type symbol, call getDeclaredTypeOfSymbol. This check
                // also prevents recursive getTypeOfAlias calls from overflowing the stack.
                if (links.ResolvedType is null)
                {
                    if ((GetSymbolFlagsForAliasResolution(targetSymbol) & SymbolFlags.Value) != 0)
                    {
                        links.ResolvedType = GetTypeOfSymbol(targetSymbol);
                    }
                    else
                    {
                        links.ResolvedType = RequireInitializedType(ErrorType, nameof(ErrorType));
                    }
                }

                if (!PopTypeResolution())
                {
                    _ = ReportCircularityError(exportSymbol ?? symbol);
                    links.ResolvedType ??= RequireInitializedType(ErrorType, nameof(ErrorType));
                    return links.ResolvedType;
                }
            }
            catch
            {
                PopTypeResolutionAfterFailure(symbol, TypeSystemPropertyName.Type);
                throw;
            }
        }

        return links.ResolvedType
            ?? throw new InvalidOperationException("Alias symbol type resolved to null.");
    }

    /// <summary>Resolves and caches a variable, parameter, or property symbol's type.</summary>
    private Type GetTypeOfVariableOrParameterOrProperty(Symbol symbol)
    {
        ValueSymbolLinks links = ValueSymbolLinks.Get(symbol);
        if (links.ResolvedType is null)
        {
            Type type = GetTypeOfVariableOrParameterOrPropertyWorker(symbol);
            if (links.ResolvedType is null && !IsParameterOfContextSensitiveSignature(symbol))
            {
                links.ResolvedType = type;
            }

            return type;
        }

        return links.ResolvedType;
    }

    /// <summary>Selects the declaration-specific value type computation.</summary>
    private Type GetTypeOfVariableOrParameterOrPropertyWorker(Symbol symbol)
    {
        if ((symbol.Flags() & SymbolFlags.Prototype) != 0)
        {
            throw UnsupportedSymbolFeature("getTypeOfPrototypeProperty");
        }

        if (ReferenceEquals(symbol, RequireSymbol))
        {
            return RequireInitializedType(AnyType, nameof(AnyType));
        }

        Node? declaration = symbol.ValueDeclaration();
        if (declaration is null)
        {
            throw new InvalidOperationException("Unexpected nil value declaration in getTypeOfVariableOrParameterOrPropertyWorker.");
        }

        if (declaration.Kind == Kind.SourceFile && AstApi.IsJsonSourceFile(declaration.AsSourceFile()))
        {
            throw UnsupportedSymbolFeature("JSON source-file expression checking");
        }

        if (!PushTypeResolution(symbol, TypeSystemPropertyName.Type))
        {
            return ReportCircularityError(symbol);
        }

        Type result;
        bool resolutionSucceeded;
        try
        {
            if ((symbol.Flags() & SymbolFlags.ModuleExports) != 0)
            {
                throw UnsupportedSymbolFeature("getTypeOfVariableOrParameterOrPropertyWorker(ModuleExports)");
            }

            switch (declaration.Kind)
            {
                case Kind.Parameter:
                case Kind.PropertyDeclaration:
                case Kind.PropertySignature:
                case Kind.VariableDeclaration:
                case Kind.BindingElement:
                    result = GetWidenedTypeForVariableLikeDeclaration(
                        declaration,
                        !IsParameterOfContextSensitiveSignature(symbol));
                    break;
                case Kind.PropertyAssignment:
                case Kind.ShorthandPropertyAssignment:
                case Kind.MethodDeclaration:
                case Kind.ExportAssignment:
                case Kind.BinaryExpression:
                case Kind.CallExpression:
                case Kind.JsxAttribute:
                case Kind.EnumMember:
                    throw UnsupportedSymbolFeature(
                        "getTypeOfVariableOrParameterOrPropertyWorker(" + declaration.Kind + ")");
                default:
                    throw new InvalidOperationException(
                        "Unhandled case in getTypeOfVariableOrParameterOrPropertyWorker: " + declaration.KindString());
            }

            resolutionSucceeded = PopTypeResolution();
        }
        catch
        {
            PopTypeResolutionAfterFailure(symbol, TypeSystemPropertyName.Type);
            throw;
        }

        if (!resolutionSucceeded)
        {
            return ReportCircularityError(symbol);
        }

        return result;
    }

    /// <summary>Returns the widened type of a variable-like declaration.</summary>
    private Type GetWidenedTypeForVariableLikeDeclaration(Node declaration, bool reportErrors)
    {
        return WidenTypeForVariableLikeDeclaration(
            GetTypeForVariableLikeDeclaration(declaration, includeOptionality: true, CheckMode.Normal),
            declaration,
            reportErrors);
    }

    /// <summary>
    /// Returns the declared or inferred type of a variable, parameter, or property.
    /// This slice supports explicit annotations, catch-clause annotation rules,
    /// and the non-context-sensitive parameter fast path.
    /// </summary>
    private Type? GetTypeForVariableLikeDeclaration(
        Node declaration,
        bool includeOptionality,
        CheckMode checkMode)
    {
        if (AstApi.IsVariableDeclaration(declaration))
        {
            Node? grandParent = declaration.Parent?.Parent;
            switch (grandParent?.Kind)
            {
                case Kind.ForInStatement:
                    throw UnsupportedSymbolFeature("for-in variable declaration checking");
                case Kind.ForOfStatement:
                    throw UnsupportedSymbolFeature("for-of variable declaration checking");
            }
        }
        else if (AstApi.IsBindingElement(declaration))
        {
            throw UnsupportedSymbolFeature("getTypeForBindingElement");
        }

        bool isProperty =
            AstApi.IsPropertyDeclaration(declaration) &&
            !AstApi.HasSyntacticModifier(declaration, ModifierFlags.Accessor) ||
            AstApi.IsPropertySignatureDeclaration(declaration);
        bool isOptional = includeOptionality && IsOptionalDeclaration(declaration);

        // Use the cache-backed TypeNodes path when an annotation is present.
        Type? declaredType = TryGetTypeFromTypeNode(declaration);
        if (AstApi.IsCatchClauseVariableDeclarationOrBindingElement(declaration))
        {
            if (declaredType is not null)
            {
                if ((declaredType.Flags() & TypeFlags.AnyOrUnknown) != 0)
                {
                    return declaredType;
                }

                return RequireInitializedType(ErrorType, nameof(ErrorType));
            }

            return UseUnknownInCatchVariables
                ? RequireInitializedType(UnknownType, nameof(UnknownType))
                : RequireInitializedType(AnyType, nameof(AnyType));
        }

        if (declaredType is not null)
        {
            return AddOptionalityEx(declaredType, isProperty, isOptional);
        }

        if (NoImplicitAny &&
            AstApi.IsVariableDeclaration(declaration) &&
            NodeAccessors.Name(declaration) is { } variableName &&
            !AstApi.IsBindingPattern(variableName) &&
            (AstApi.GetCombinedModifierFlags(declaration) & ModifierFlags.Export) == 0 &&
            (declaration.Flags & NodeFlags.Ambient) == 0)
        {
            // Use the control-flow tracked any type for non-ambient, non-exported
            // declarations without an initializer or with a null/undefined initializer.
            Node? initializer = NodeAccessors.Initializer(declaration);
            if ((GetCombinedNodeFlagsCached(declaration) & NodeFlags.Constant) == 0 &&
                (initializer is null || IsNullOrUndefinedForNoImplicitAny(initializer)))
            {
                return RequireInitializedType(AutoType, nameof(AutoType));
            }

            // Track element evolution for empty array literal initializers.
            if (initializer is not null && IsEmptyArrayLiteral(initializer))
            {
                return RequireInitializedType(AutoArrayType, nameof(AutoArrayType));
            }
        }

        if (AstApi.IsParameterDeclaration(declaration))
        {
            throw UnsupportedSymbolFeature("contextual parameter type resolution");
        }

        if (NodeAccessors.Initializer(declaration) is not null)
        {
            Type initialized = WidenTypeInferredFromInitializer(
                declaration,
                CheckDeclarationInitializer(declaration, checkMode));
            return AddOptionalityEx(initialized, isProperty, isOptional);
        }

        if (NoImplicitAny && AstApi.IsPropertyDeclaration(declaration))
        {
            throw UnsupportedSymbolFeature("noImplicitAny property control-flow typing");
        }

        if (declaration.Kind == Kind.JsxAttribute)
        {
            throw UnsupportedSymbolFeature("JSX attribute type resolution");
        }

        if (NodeAccessors.Name(declaration) is { } name && AstApi.IsBindingPattern(name))
        {
            throw UnsupportedSymbolFeature("getTypeFromBindingPattern");
        }

        // No annotation or initializer was available. The caller supplies the
        // upstream implicit-any fallback and diagnostic decision.
        return null;
    }

    /// <summary>Widens and validates the type selected for a variable-like declaration.</summary>
    private Type WidenTypeForVariableLikeDeclaration(Type? type, Node declaration, bool reportErrors)
    {
        if (type is not null)
        {
            if ((type.Flags() & TypeFlags.ESSymbol) != 0 &&
                IsGlobalSymbolConstructor(declaration.Parent))
            {
                throw UnsupportedSymbolFeature("getESSymbolLikeTypeForNode");
            }

            if (reportErrors)
            {
                ReportErrorsFromWidening(declaration, type, WideningKind.Normal);
            }

            if ((type.Flags() & TypeFlags.UniqueESSymbol) != 0 &&
                (AstApi.IsBindingElement(declaration) || NodeAccessors.Type(declaration) is null) &&
                !ReferenceEquals(type.SymbolValue, GetSymbolOfDeclaration(declaration)))
            {
                type = RequireInitializedType(ESSymbolType, nameof(ESSymbolType));
            }

            return GetWidenedType(type);
        }

        if (AstApi.IsParameterDeclaration(declaration) && IsRestParameter(declaration))
        {
            throw UnsupportedSymbolFeature("anyArrayType initialization for rest parameters");
        }

        type = RequireInitializedType(AnyType, nameof(AnyType));
        if (reportErrors)
        {
            ReportImplicitAny(declaration, type, WideningKind.Normal);
        }

        return type;
    }

    private Type GetWidenedType(Type type) => GetWidenedTypeWithContext(type, null);

    /// <summary>Widens types when propagating object flags require it, preserving root cache identity.</summary>
    private Type GetWidenedTypeWithContext(Type type, object? context)
    {
        if ((type.ObjectFlags() & ObjectFlags.RequiresWidening) == 0)
        {
            return type;
        }

        if (context is null &&
            _widenedTypes is not null &&
            _widenedTypes.TryGetValue(type.Id(), out Type? cached))
        {
            return cached;
        }

        Type? result;
        if ((type.Flags() & (TypeFlags.Any | TypeFlags.Nullable)) != 0)
        {
            result = RequireInitializedType(AnyType, nameof(AnyType));
        }
        else if ((type.ObjectFlags() & ObjectFlags.ObjectLiteral) != 0)
        {
            throw UnsupportedSymbolFeature("getWidenedTypeOfObjectLiteral");
        }
        else if ((type.Flags() & TypeFlags.Union) != 0)
        {
            object unionContext = context ?? new object();
            Type[] types = type.Types() ?? [];
            var widened = new Type[types.Length];
            for (int index = 0; index < types.Length; index++)
            {
                Type constituent = types[index];
                if ((constituent.ObjectFlags() & ObjectFlags.ObjectLiteral) != 0)
                {
                    throw UnsupportedSymbolFeature("empty-object widening union reduction");
                }

                widened[index] = (constituent.Flags() & TypeFlags.Nullable) != 0
                    ? constituent
                    : GetWidenedTypeWithContext(constituent, unionContext);
            }

            result = GetUnionTypeEx(widened, UnionReduction.Literal, alias: null, origin: null);
        }
        else if ((type.Flags() & TypeFlags.Intersection) != 0)
        {
            Type[] types = type.Types() ?? [];
            var widened = new Type[types.Length];
            for (int index = 0; index < types.Length; index++)
            {
                widened[index] = GetWidenedType(types[index]);
            }

            result = GetIntersectionType(widened);
        }
        else if ((type.ObjectFlags() & (ObjectFlags.Reference | ObjectFlags.Tuple)) != 0)
        {
            throw UnsupportedSymbolFeature("array or tuple widening");
        }
        else
        {
            result = null;
        }

        if (result is not null && context is null)
        {
            (_widenedTypes ??= new Dictionary<TypeId, Type>())[type.Id()] = result;
        }

        return result ?? type;
    }

    private void ReportErrorsFromWidening(Node declaration, Type type, WideningKind wideningKind)
    {
        if (NoImplicitAny && (type.ObjectFlags() & ObjectFlags.ContainsWideningType) != 0)
        {
            throw UnsupportedSymbolFeature("reportErrorsFromWidening diagnostics");
        }
    }

    /// <summary>
    /// Ports the variable-declaration branch of upstream <c>reportImplicitAny</c>,
    /// reporting the exact error or suggestion identity and declaration range.
    /// </summary>
    private void ReportImplicitAny(Node declaration, Type type, WideningKind wideningKind)
    {
        if ((declaration.Flags & NodeFlags.JavaScriptFile) != 0)
        {
            throw UnsupportedSymbolFeature("JavaScript implicit-any diagnostics");
        }

        if (declaration.Kind != Kind.VariableDeclaration)
        {
            throw UnsupportedSymbolFeature(
                "reportImplicitAny diagnostics for " + declaration.KindString());
        }

        string typeAsString = TypeToString(GetWidenedType(type));
        Message diagnostic = NoImplicitAny
            ? DiagnosticMessages.Variable0ImplicitlyHasAn1Type
            : DiagnosticMessages.Variable0ImplicitlyHasAn1TypeButABetterTypeMayBeInferredFromUsage;
        Node name = NodeAccessors.Name(declaration)
            ?? throw new InvalidOperationException("Variable declaration has no name.");
        ErrorOrSuggestion(
            NoImplicitAny,
            declaration,
            diagnostic,
            TypeScriptCS.Binder.Binder.DeclarationNameToString(name),
            typeAsString);
    }

    private bool IsParameterOfContextSensitiveSignature(Symbol symbol)
    {
        Node? declaration = symbol.ValueDeclaration();
        if (declaration is null)
        {
            return false;
        }

        if (AstApi.IsBindingElement(declaration))
        {
            declaration = AstApi.WalkUpBindingElementsAndPatterns(declaration);
        }

        if (AstApi.IsParameterDeclaration(declaration))
        {
            return IsContextSensitiveFunctionOrObjectLiteralMethod(declaration.Parent);
        }

        return false;
    }

    private bool IsContextSensitiveFunctionOrObjectLiteralMethod(Node? function)
    {
        if (function is null)
        {
            return false;
        }

        return (AstApi.IsFunctionExpression(function) ||
                AstApi.IsArrowFunction(function) ||
                AstApi.IsObjectLiteralMethod(function)) &&
            IsContextSensitiveFunctionLikeDeclaration(function);
    }

    private bool IsContextSensitiveFunctionLikeDeclaration(Node node)
    {
        return HasContextSensitiveParameters(node) ||
            HasContextSensitiveReturnExpression(node) ||
            HasContextSensitiveYieldExpression(node);
    }

    private static bool HasContextSensitiveParameters(Node node)
    {
        if (NodeAccessors.TypeParameters(node) is null)
        {
            Node[]? parameters = NodeAccessors.Parameters(node);
            if (parameters is not null)
            {
                for (int index = 0; index < parameters.Length; index++)
                {
                    if (NodeAccessors.Type(parameters[index]) is null)
                    {
                        return true;
                    }
                }
            }

            if (!AstApi.IsArrowFunction(node))
            {
                Node? firstParameter = parameters is { Length: > 0 } ? parameters[0] : null;
                if (firstParameter is null || !AstApi.IsThisParameter(firstParameter))
                {
                    return (node.Flags & NodeFlags.ContainsThis) != 0;
                }
            }
        }

        return false;
    }

    private bool HasContextSensitiveReturnExpression(Node node)
    {
        if (NodeAccessors.TypeParameters(node) is not null || NodeAccessors.Type(node) is not null)
        {
            return false;
        }

        Node? body = NodeAccessors.Body(node);
        if (body is null)
        {
            return false;
        }

        if (!AstApi.IsBlock(body))
        {
            return IsContextSensitive(body);
        }

        bool foundContextSensitiveReturn = false;

        bool Visit(Node current)
        {
            if (current.Kind == Kind.ReturnStatement &&
                NodeAccessors.Expression(current) is { } expression)
            {
                foundContextSensitiveReturn = true;
                return IsContextSensitive(expression);
            }

            return current.ForEachChild(Visit);
        }

        body.ForEachChild(Visit);

        return foundContextSensitiveReturn;
    }

    private bool HasContextSensitiveYieldExpression(Node node)
    {
        if (!IsGeneratorFunction(node) || NodeAccessors.Body(node) is not { } body)
        {
            return false;
        }

        body.ForEachChild(current => VisitYieldExpressions(current));
        return false;

        bool VisitYieldExpressions(Node current)
        {
            if (current.Kind == Kind.YieldExpression)
            {
                throw UnsupportedSymbolFeature("isContextSensitive yield-expression analysis");
            }

            return current.ForEachChild(VisitYieldExpressions);
        }
    }

    private static bool IsGeneratorFunction(Node node)
    {
        return node switch
        {
            FunctionExpression expression => expression.AsteriskToken is not null,
            MethodDeclaration method => method.AsteriskToken is not null,
            _ => false,
        };
    }

    private bool IsContextSensitive(Node expression)
    {
        throw UnsupportedSymbolFeature("isContextSensitive expression analysis");
    }

    private bool IsGlobalSymbolConstructor(Node? node)
    {
        if (node is null || GlobalESSymbolConstructorTypeSymbol is null)
        {
            return false;
        }

        return ReferenceEquals(GetSymbolOfDeclaration(node), GlobalESSymbolConstructorTypeSymbol);
    }

    private static Symbol? GetSymbolOfDeclaration(Node node)
    {
        return NodeAccessors.DeclarationData(node)?.Symbol;
    }

    /// <summary>Removes the missing type from an optional property type.</summary>
    private Type RemoveMissingType(Type type, bool isOptional)
    {
        if (ExactOptionalPropertyTypes && isOptional)
        {
            return RemoveType(type, RequireInitializedType(MissingType, nameof(MissingType)));
        }

        return type;
    }

    /// <summary>Removes one exact constituent from a union while preserving identity rules.</summary>
    private Type RemoveType(Type type, Type targetType)
    {
        if ((type.Flags() & TypeFlags.Union) == 0)
        {
            return ReferenceEquals(type, targetType)
                ? RequireInitializedType(NeverType, nameof(NeverType))
                : type;
        }

        UnionType union = type.AsUnionType();
        if (union.OriginData is not null &&
            (union.OriginData.Flags() & TypeFlags.Union) != 0 &&
            ContainsReference(union.OriginData.Types(), targetType))
        {
            return FilterType(type, (checker, constituent) => !ReferenceEquals(constituent, targetType));
        }

        Type[] types = union.TypesData ?? [];
        if (types.Length == 2)
        {
            if (ReferenceEquals(targetType, types[0]))
            {
                return types[1];
            }

            if (ReferenceEquals(targetType, types[1]))
            {
                return types[0];
            }

            return type;
        }

        int index = BinarySearchType(types, targetType);
        if (index >= 0)
        {
            var filtered = new Type[types.Length - 1];
            Array.Copy(types, 0, filtered, 0, index);
            Array.Copy(types, index + 1, filtered, index, types.Length - index - 1);
            return GetUnionTypeFromSortedList(
                filtered,
                union.ObjectFlags() & (ObjectFlags.PrimitiveUnion | ObjectFlags.ContainsIntersections),
                alias: null,
                origin: null);
        }

        return type;
    }

    private static bool ContainsReference(Type[]? types, Type target)
    {
        if (types is null)
        {
            return false;
        }

        for (int index = 0; index < types.Length; index++)
        {
            if (ReferenceEquals(types[index], target))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Pushes a type-resolution target and marks an existing cycle when found.</summary>
    private bool PushTypeResolution(object target, TypeSystemPropertyName propertyName)
    {
        int resolutionCycleStartIndex = FindResolutionCycleStartIndex(target, propertyName);
        if (resolutionCycleStartIndex >= 0)
        {
            List<TypeResolution> resolutions = _typeResolutions!;
            for (int index = resolutionCycleStartIndex; index < resolutions.Count; index++)
            {
                TypeResolution resolution = resolutions[index];
                resolution.Result = false;
                resolutions[index] = resolution;
            }

            return false;
        }

        (_typeResolutions ??= new List<TypeResolution>()).Add(new TypeResolution
        {
            Target = target,
            PropertyName = propertyName,
            Result = true,
        });
        return true;
    }

    /// <summary>Pops the latest type-resolution target and returns its cycle flag.</summary>
    private bool PopTypeResolution()
    {
        List<TypeResolution> resolutions = _typeResolutions!;
        int lastIndex = resolutions.Count - 1;
        bool result = resolutions[lastIndex].Result;
        resolutions.RemoveAt(lastIndex);
        return result;
    }

    private void PopTypeResolutionAfterFailure(object target, TypeSystemPropertyName propertyName)
    {
        if (_typeResolutions is not { Count: > 0 })
        {
            return;
        }

        TypeResolution last = _typeResolutions[^1];
        if (ReferenceEquals(last.Target, target) && last.PropertyName == propertyName)
        {
            _ = PopTypeResolution();
        }
    }

    private int FindResolutionCycleStartIndex(object target, TypeSystemPropertyName propertyName)
    {
        if (_typeResolutions is null)
        {
            return -1;
        }

        for (int index = _typeResolutions.Count - 1; index >= _resolutionStart; index--)
        {
            TypeResolution resolution = _typeResolutions[index];
            if (TypeResolutionHasProperty(resolution))
            {
                return -1;
            }

            if (ReferenceEquals(resolution.Target, target) && resolution.PropertyName == propertyName)
            {
                return index;
            }
        }

        return -1;
    }

    private bool TypeResolutionHasProperty(TypeResolution resolution)
    {
        switch (resolution.PropertyName)
        {
            case TypeSystemPropertyName.Type:
                if (resolution.Target is not Symbol symbol)
                {
                    throw new InvalidOperationException(
                        "Type-resolution target for the Type property must be a symbol.");
                }

                return ValueSymbolLinks.Get(symbol).ResolvedType is not null;
            case TypeSystemPropertyName.DeclaredType:
                if (resolution.Target is not Symbol aliasSymbol)
                {
                    throw new InvalidOperationException(
                        "Type-resolution target for the DeclaredType property must be a symbol.");
                }

                return TypeAliasLinks.Get(aliasSymbol).DeclaredType is not null;
            case TypeSystemPropertyName.ResolvedReturnType:
                if (resolution.Target is not Signature signature)
                {
                    throw new InvalidOperationException(
                        "Type-resolution target for the ResolvedReturnType property must be a signature.");
                }

                return signature.ResolvedReturnType is not null;
            default:
                throw UnsupportedSymbolFeature(
                    "typeResolutionHasProperty(" + resolution.PropertyName + ")");
        }
    }

    private Type ReportCircularityError(Symbol symbol)
    {
        Node? declaration = symbol.ValueDeclaration();
        if (declaration is not null)
        {
            if (NodeAccessors.Type(declaration) is not null)
            {
                Error(
                    declaration,
                    DiagnosticMessages.X0IsReferencedDirectlyOrIndirectlyInItsOwnTypeAnnotation,
                    SymbolToString(symbol));
                return RequireInitializedType(ErrorType, nameof(ErrorType));
            }

            if (NoImplicitAny &&
                (!AstApi.IsParameterDeclaration(declaration) ||
                 NodeAccessors.Initializer(declaration) is not null))
            {
                Error(
                    declaration,
                    DiagnosticMessages.X0ImplicitlyHasTypeAnyBecauseItDoesNotHaveATypeAnnotationAndIsReferencedDirectlyOrIndirectlyInItsOwnInitializer,
                    SymbolToString(symbol));
            }
        }
        else if ((symbol.Flags() & SymbolFlags.Alias) != 0)
        {
            throw UnsupportedSymbolFeature("alias circular-definition diagnostics");
        }

        return RequireInitializedType(AnyType, nameof(AnyType));
    }

    private static NotSupportedException UnsupportedSymbolFeature(string feature)
    {
        return new NotSupportedException(feature + " is outside the Checker/Symbols slice.");
    }
}
