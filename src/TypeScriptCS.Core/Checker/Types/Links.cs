// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream file: internal/checker/types.go (symbol and node link data models).
// Apache-2.0 modifications: ported link fields, lazy allocation behavior, and reference
// identity; dependency-owned fields remain extension points in partial classes.

using System.Collections.Generic;
using TypeScriptCS.Ast;
using TypeScriptCS.Collections;
using TypeScriptCS.Core;

namespace TypeScriptCS.Checker;

/// <summary>Links for referenced symbols.</summary>
internal partial class SymbolReferenceLinks
{
    /// <summary>Flags for meanings of the symbol that were referenced.</summary>
    internal SymbolFlags ReferenceKinds;
}

/// <summary>Optional value symbol links allocated only when a non-null type is stored.</summary>
internal sealed class ValueSymbolExtra
{
    internal Type? WriteType;
    internal Type? NameType;
    internal Type? ContainingType;
}

/// <summary>Links for value symbols.</summary>
internal partial class ValueSymbolLinks
{
    /// <summary>Type of the value symbol.</summary>
    internal Type? ResolvedType;

    /// <summary>Target symbol for an alias-like value symbol.</summary>
    internal Symbol? Target;

    /// <summary>Instantiation mapper for value symbol links.</summary>
    internal TypeMapper? Mapper;

    /// <summary>Lazily allocated extra type links.</summary>
    internal ValueSymbolExtra? Extra;

    internal Type? GetWriteType() => Extra?.WriteType;

    internal Type? GetNameType() => Extra?.NameType;

    internal Type? GetContainingType() => Extra?.ContainingType;

    internal void SetWriteType(Checker checker, Type? type)
    {
        if (Extra is null)
        {
            if (type is null)
            {
                return;
            }

            Extra = new ValueSymbolExtra();
        }

        Extra.WriteType = type;
    }

    internal void SetNameType(Checker checker, Type? type)
    {
        if (Extra is null)
        {
            if (type is null)
            {
                return;
            }

            Extra = new ValueSymbolExtra();
        }

        Extra.NameType = type;
    }

    internal void SetContainingType(Checker checker, Type? type)
    {
        if (Extra is null)
        {
            if (type is null)
            {
                return;
            }

            Extra = new ValueSymbolExtra();
        }

        Extra.ContainingType = type;
    }
}

/// <summary>Additional links for mapped symbols.</summary>
internal partial class MappedSymbolLinks
{
    internal Type? KeyType;
    internal Symbol? SyntheticOrigin;
}

/// <summary>Additional links for deferred symbols.</summary>
internal partial class DeferredSymbolLinks
{
    internal Type? Parent;
    internal Type[]? Constituents;
    internal Type[]? WriteConstituents;
}

/// <summary>Links for alias symbols.</summary>
internal partial class AliasSymbolLinks
{
    internal Symbol? ImmediateTarget;
    internal Symbol? AliasTarget;
    internal bool Referenced;
    internal Node? TypeOnlyDeclaration;
}

/// <summary>Links for module symbols.</summary>
internal partial class ModuleSymbolLinks
{
    internal SymbolTable? ResolvedExports;
    internal Dictionary<string, Node?>? TypeOnlyExportStarMap;
    internal bool ExportsChecked;
}

/// <summary>Links for reverse-mapped symbols.</summary>
internal partial class ReverseMappedSymbolLinks
{
    internal Type? PropertyType;
    internal Type? MappedType;
    internal Type? ConstraintType;
}

/// <summary>Links for late-bound symbols.</summary>
internal partial class LateBoundLinks
{
    internal Symbol? LateSymbol;
}

/// <summary>Links for export-type symbols.</summary>
internal partial class ExportTypeLinks
{
    internal Symbol? Target;
    internal Node? OriginatingImport;
}

/// <summary>Links for type aliases.</summary>
internal partial class TypeAliasLinks
{
    internal Type? DeclaredType;
    internal Type[]? TypeParameters;

    // CacheHashKey-backed instantiations are added by the mapper/cache slice.

    internal bool IsConstructorDeclaredProperty;
}

/// <summary>Links for declared types.</summary>
internal partial class DeclaredTypeLinks
{
    internal Type? DeclaredType;
    internal bool InterfaceChecked;
    internal bool IndexSignaturesChecked;
    internal bool TypeParametersChecked;
    internal bool EnumChecked;
}

/// <summary>Links for switch clauses.</summary>
internal partial class SwitchStatementLinks
{
    internal ExhaustiveState ExhaustiveState;
    internal bool SwitchTypesComputed;
    internal bool WitnessesComputed;
    internal Type[]? SwitchTypes;
    internal string[]? Witnesses;
}

/// <summary>Links for array literals.</summary>
internal partial class ArrayLiteralLinks
{
    internal bool IndicesComputed;
    internal int FirstSpreadIndex;
    internal int LastSpreadIndex;
}

/// <summary>Members and exports symbol tables indexed by resolution kind.</summary>
internal partial class MembersAndExportsLinks
{
    /// <summary>Two nil-initialized slots matching the upstream fixed-size array.</summary>
    internal SymbolTable?[] Values { get; } = new SymbolTable?[2];

    /// <summary>Gets or sets the symbol table for the supplied resolution kind.</summary>
    internal SymbolTable? this[MembersOrExportsResolutionKind kind]
    {
        get => Values[(int)kind];
        set => Values[(int)kind] = value;
    }
}

/// <summary>Links for synthetic spread properties.</summary>
internal partial class SpreadLinks
{
    internal Symbol? LeftSpread;
    internal Symbol? RightSpread;
}

/// <summary>Links for alias and interface variances.</summary>
internal partial class VarianceLinks
{
    internal VarianceFlags[]? Variances;
}

/// <summary>Links for assignment-declaration symbols.</summary>
internal partial class MarkedAssignmentSymbolLinks
{
    internal int LastAssignmentPos;
    internal bool HasDefiniteAssignment;
}

/// <summary>Cache key for accessible-symbol chains.</summary>
internal readonly record struct AccessibleChainCacheKey(
    bool UseOnlyExternalAliasing,
    Node? Location,
    SymbolFlags Meaning);

/// <summary>Heap cell matching a Go pointer to a symbol slice.</summary>
internal sealed class SymbolSliceCell
{
    internal Symbol[]? Value;
}

/// <summary>Links for containing and extended-container symbols.</summary>
internal partial class ContainingSymbolLinks
{
    internal Dictionary<NodeId, Symbol[]?>? ExtendedContainersByFile;
    internal SymbolSliceCell? ExtendedContainers;
    internal Dictionary<AccessibleChainCacheKey, Symbol[]?>? AccessibleChainCache;
}

/// <summary>Common links for nodes.</summary>
internal partial class NodeLinks
{
    internal NodeCheckFlags Flags;
    internal Tristate DeclarationRequiresScopeChange;
    internal bool HasReportedStatementInAmbientContext;
}

/// <summary>Resolved symbol link for a node.</summary>
internal partial class SymbolNodeLinks
{
    internal Symbol? ResolvedSymbol;
}

/// <summary>Resolved type links for a node, including anonymous type parameters.</summary>
internal partial class TypeNodeLinks
{
    internal Type? ResolvedType;
    internal Type[]? OuterTypeParameters;

    internal Type[]? GetOuterTypeParameters() => OuterTypeParameters;

    internal void SetOuterTypeParameters(Checker checker, Type[]? types)
    {
        if (types is null)
        {
            OuterTypeParameters = null;
            return;
        }

        // The upstream heap cell is invisible to callers; retaining the supplied
        // array preserves slice element identity and nil-versus-empty semantics.
        OuterTypeParameters = types;
    }
}

/// <summary>Links for computed property names.</summary>
internal partial class ComputedNameNodeLinks
{
    internal Tristate HasName;
    internal string Name = string.Empty;
}

/// <summary>Links for assertion expressions.</summary>
internal partial class AssertionLinks
{
    internal Type? ExprType;
}

/// <summary>Links for source files.</summary>
internal partial class SourceFileLinks
{
    internal bool TypeChecked;
    internal bool UnusedChecked;
    internal Symbol? ExternalHelpersModule;
    internal ExternalEmitHelpers RequestedExternalEmitHelpers;
    internal OrderedSet<Node>? DeferredNodes;
    internal Node[]? IdentifierCheckNodes;
    internal string LocalJsxNamespace = string.Empty;
    internal string LocalJsxFragmentNamespace = string.Empty;

    // localJsxFactory and localJsxFragmentFactory await the Ast.EntityName slice.

    internal Type? JsxFragmentType;
}
