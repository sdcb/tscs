// Source: microsoft/TypeScript v7.1.2 commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Apache-2.0 modifications: C# schema model for the TypeScriptCS AST port.

namespace TypeScriptCS.AstGenerator;

internal sealed class AstSchema
{
    public SourceInfo Source { get; init; } = new();
    public StructureDefinition NodeHeader { get; init; } = new();
    public List<StructureDefinition> SupportStructures { get; init; } = new();
    public List<StructureDefinition> BaseStructures { get; init; } = new();
    public List<AliasDefinition> NodeAliases { get; init; } = new();
    public List<AliasDefinition> ListAliases { get; init; } = new();
    public List<AliasDefinition> UnionAliases { get; init; } = new();
    public List<NodeDefinition> Nodes { get; init; } = new();
}

internal sealed class SourceInfo
{
    public string Repository { get; init; } = "microsoft/TypeScript";
    public string Version { get; init; } = "7.1.2";
    public string Commit { get; init; } = "715a8bf8d11b6ffac48be74167ea8caefa09e7a7";
    public Dictionary<string, string> FileSha256 { get; init; } = new();
}

internal sealed class StructureDefinition
{
    public string Name { get; init; } = "";
    public string Source { get; init; } = "";
    public List<string> Embeds { get; init; } = new();
    public List<FieldDefinition> Fields { get; init; } = new();
    public List<FieldDefinition> EffectiveFields { get; init; } = new();
}

internal sealed class NodeDefinition
{
    public string Name { get; init; } = "";
    public string Source { get; init; } = "";
    public List<string> Embeds { get; init; } = new();
    public List<FieldDefinition> Fields { get; init; } = new();
    public List<FieldDefinition> EffectiveFields { get; init; } = new();
    public List<ConstructorDefinition> Constructors { get; init; } = new();
    public List<string> Updaters { get; init; } = new();
    public List<GuardDefinition> Guards { get; init; } = new();
    public List<ChildEdge> Children { get; init; } = new();
    public string? DelegatedChildren { get; init; }
    public VisitEachChildDefinition? VisitEachChild { get; init; }
}

internal sealed class FieldDefinition
{
    public string Name { get; init; } = "";
    public string GoType { get; init; } = "";
    public bool Optional { get; init; }
    public bool Exported { get; init; }
    public string? Origin { get; init; }
}

internal sealed class ConstructorDefinition
{
    public string Name { get; init; } = "";
    public List<ParameterDefinition> Parameters { get; init; } = new();
    public List<string> Kinds { get; init; } = new();
    public List<ConstructorDispatch> Dispatch { get; init; } = new();
    public string? DefaultNode { get; init; }
    public List<FieldAssignment> Assignments { get; init; } = new();
    public List<DefaultTokenInitialization> DefaultTokens { get; init; } = new();
    public List<NodeConstructionMutation> PostNodeMutations { get; init; } = new();
    public string Allocation { get; init; } = "";
    public bool IncrementsTextCount { get; init; }
}

internal sealed class FieldAssignment
{
    public string Field { get; init; } = "";
    public string Expression { get; init; } = "";
}

internal sealed class DefaultTokenInitialization
{
    public string Parameter { get; init; } = "";
    public string Kind { get; init; } = "";
}

internal sealed class NodeConstructionMutation
{
    public string Field { get; init; } = "";
    public string Operator { get; init; } = "";
    public string Expression { get; init; } = "";
}

internal sealed class ConstructorDispatch
{
    public List<string> Kinds { get; init; } = new();
    public string Node { get; init; } = "";
}

internal sealed class ParameterDefinition
{
    public string Name { get; init; } = "";
    public string GoType { get; init; } = "";
}

internal sealed class GuardDefinition
{
    public string Name { get; init; } = "";
    public List<string> Kinds { get; init; } = new();
}

internal sealed class ChildEdge
{
    public string Visitor { get; init; } = "";
    public string Expression { get; init; } = "";
}

internal sealed class VisitEachChildDefinition
{
    public string Kind { get; init; } = "";
    public string? Updater { get; init; }
    public List<string> Arguments { get; init; } = new();
    public string? ArrayField { get; init; }
    public string? Delegate { get; init; }
}

internal sealed class AliasDefinition
{
    public string Name { get; init; } = "";
    public string Target { get; init; } = "";
    public string? Description { get; init; }
}
