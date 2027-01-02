# Program graph verification

Apache-2.0 modifications of microsoft/TypeScript v7.1.2
(715a8bf8d11b6ffac48be74167ea8caefa09e7a7).

ProgramGraphVerifier is the independent acceptance project for
TypeScriptCS.Core.Compiler.Graph. Its unique assembly name is declared in the
project and verify.json, and the graph module grants access only to that
assembly through InternalsVisibleTo.

The verifier builds real tsconfig projects in a temporary directory and runs
the read-only upstream Go compiler.NewProgram through oracle/main.go. Both
implementations use their production filesystem, bundled library resources,
ProjectLoader, module resolver, and source parser. The comparison is strict,
with no tolerance fields: config diagnostics, source file order, path keys,
script kinds, declaration and library flags, and per-file module resolutions
must serialize identically after normalizing the temporary root.

The differential cases cover:

- diamond dependencies and duplicate import edges;
- cyclic imports and repeated references in a cycle;
- noResolve resolution caching;
- paths mappings, extensionless imports, and normalized path deduplication;
- package identity deduplication across two node_modules locations;
- package deduplication disabled explicitly;
- triple-slash path, type, and library references with bundled libs;
- the full default ES2022 library reference chain;
- JSON modules, wildcard automatic type directives, CommonJS require in
  JavaScript, synthetic react-jsx runtime imports, helper imports, and ambient
  module names;
- literal type-space imports and exclusion of relative imports inside ambient
  modules;
- multiple, duplicate, transitive, missing, invalid-child, cyclic, and
  tsbuildinfo-colliding project references;
- source-of-project-reference redirection with both present and faked
  declaration outputs;
- preservation of tsconfig option diagnostics.

Direct C# checks additionally assert canonical target identity, redirect
aliases, library root links, bundled writes failing explicitly, cycle edge
membership, dependency-first condensation order, and explicit NotSupportedException
with the unchanged error text for default project-reference loading,
libReplacement, and checker-stage requests. Go differential snapshots include
project-reference validation diagnostics, resolved-reference lists, parent/index
traversal order, source/output mappings, and redirected file/resolution graphs.

Run from the repository root with the cached offline Go 1.27.4 toolchain:

    pwsh eng/verify/run.ps1 -Name programgraph

The verifier sets GOWORK=off, GOPROXY=off, and GOSUMDB=off and never modifies the
upstream tree.

The separate locked graph-corpus harness in eng/oracle/graph-corpus keeps this
graph comparison strict by default and adds an explicit optional -Bind mode for
per-file binding differentials over the complete real Program file set.
