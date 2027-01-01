// Apache-2.0 modifications for the TypeScriptCS port.
// Models for checker-owned numeric enums and flags extracted from pinned Go sources.

using System.Numerics;

namespace TypeScriptCS.Generators.CheckerFlags;

internal sealed record GoTypeDeclaration(
    string Name,
    string Underlying,
    string SourceFile,
    int LineIndex);

internal sealed record FlagMemberModel(
    string GoName,
    string CSharpName,
    string Expression,
    BigInteger Value,
    string? TrailingComment,
    IReadOnlyList<string> LeadingComments,
    bool PrecededByBlankLine);

internal sealed record FlagEnumModel(
    string GoName,
    string CSharpName,
    string GoUnderlying,
    string CSharpUnderlying,
    bool IsExported,
    bool IsFlags,
    string SourceFile,
    string StrippedPrefix,
    IReadOnlyList<string> HeaderComments,
    IReadOnlyList<FlagMemberModel> Members);

internal sealed record MemberBinding(string CSharpName, BigInteger Value);
