# Kind generator

Source: microsoft/TypeScript v7.1.2 at commit
715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
Apache-2.0 modifications: this generator and its outputs are adapted for
TypeScriptCS from the Go implementation.

The generator reads only these read-only upstream files from
internal/ast:

- kind_generated.go: the Kind constants, constant aliases, and Go type
  aliases.
- flow.go: the two unexported synthetic flow-node kinds.
- kind_stringer_generated.go: the exact Go Kind.String() table and
  fallback contract.

It cross-checks all three sources before emitting any file. A mismatch in
values, order, names, alias targets, or stringer indexes fails generation.

Run from the repository root:

    dotnet run --project generators/Kinds/Kinds.csproj -- --source <path-to-upstream-internal-ast> --output src/TypeScriptCS.Core/Ast
    dotnet run --project generators/Kinds/Kinds.csproj -- --source <path-to-upstream-internal-ast> --output src/TypeScriptCS.Core/Ast --check

Generated interface:

- TypeScriptCS.Ast.Kind: a short-backed enum whose members omit the Go
  Kind prefix. Constant aliases such as FirstAssignment and LastToken
  remain enum members with the same values and relationships.
- KindExtensions.ToGoString(this Kind value): reproduces Go
  Kind.String() exactly, including the Go Kind prefix, the two lower-case
  synthetic flow-node names, and Kind(n) for out-of-range values.
- KindAliases: internal read-only spans for the member lists documented by
  Go type ... = Kind aliases. Go aliases have the same type identity as
  Kind; C# therefore uses Kind directly in signatures and stores the
  alias membership lists only as generated metadata.

Go acronyms and spelling in the suffix are retained, including JSDoc,
Jsx, JS, XML, and JSDocPublic.
