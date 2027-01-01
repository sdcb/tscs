# Compiler file include

Apache-2.0 modifications of microsoft/TypeScript v7.1.2 (commit
`715a8bf8d11b6ffac48be74167ea8caefa09e7a7`). The upstream source is
`.reference/TypeScript/tsc/internal/compiler/fileInclude.go`, with the redirect
record from `fileloader.go` and the diagnostic cache key from `includeprocessor.go`.

This first slice migrates the independently testable include-reason model:

- include-kind and synthetic-import byte discriminants;
- referenced-file and automatic-type-directive payloads;
- reference-based include reason construction and accessors;
- `referenceFileLocation` source-text extraction and diagnostic placement using
  UTF-8 byte offsets;
- referenced-file diagnostic and related-information message selection for all
  four reference kinds;
- redirect-file and include-reason diagnostic cache records.

The program-bound methods `getReferencedLocation`, `toDiagnostic`,
`computeDiagnostic`, and `toRelatedInfo` remain for the program integration
slice. They require the compiler `Program`, its resolution maps, include caches,
and the parsed-config file-spec and syntax-query APIs. No substitute program or
parser is introduced here.
