// Source: microsoft/TypeScript v7.1.2 commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Apache-2.0 modifications: models for generated C# AST shared accessors.

namespace TypeScriptCS.AstAccessors;

internal sealed record GoFunctionInfo(string FileName, string Name, string ReturnType, string Body);

internal sealed record SwitchBranch(IReadOnlyList<string> Kinds, string ReturnExpression);

internal sealed record SwitchAccessorInfo(
    string Name,
    IReadOnlyList<SwitchBranch> Branches,
    string? DefaultReturn);

internal sealed record TypeCastInfo(
    string Name,
    string TargetType,
    IReadOnlyList<string> Kinds,
    string? PanicMessage,
    bool IsIdentity);

internal sealed record SchemaChildInfo(string Visitor, string Expression);

internal sealed record SchemaNodeInfo(
    string Name,
    IReadOnlyList<string> Kinds,
    IReadOnlyList<SchemaChildInfo> Children,
    string? DelegatedChildren);

internal sealed class AccessorSchema
{
    public required IReadOnlyList<SchemaNodeInfo> Nodes { get; init; }

    public required IReadOnlySet<string> NodeNames { get; init; }

    public required IReadOnlySet<string> AllKinds { get; init; }
}

internal sealed class AccessorDocument
{
    public required IReadOnlyDictionary<string, GoFunctionInfo> Functions { get; init; }

    public required IReadOnlyDictionary<string, SwitchAccessorInfo> SwitchAccessors { get; init; }

    public required IReadOnlyList<TypeCastInfo> Casts { get; init; }

    public required AccessorSchema Schema { get; init; }
}

internal sealed class GeneratorException : Exception
{
    public GeneratorException(string message)
        : base(message)
    {
    }
}
