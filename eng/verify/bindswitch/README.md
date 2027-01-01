# Switch-flow binder verification

Apache-2.0 modifications: this verifier exercises the `BindSwitchVerifier` assembly
against the pinned Go implementation of `tsc/internal/binder/binder.go` from
microsoft/TypeScript v7.1.2 (commit `715a8bf8d11b6ffac48be74167ea8caefa09e7a7`).
The upstream tree is read only; only source text may be used as the reference.

The project references the real `TypeScriptCS.Core` project. The narrow
`InternalsVisibleTo("BindSwitchVerifier")` declaration lives with the switch
partial in `src/TypeScriptCS.Core/Binder/SwitchFlow.cs`.

The verifier parses real TypeScript source files through the production parser,
binds them twice through `Binder.BindSourceFile`, and compares a deterministic
transcript with a temporary Go oracle built from the pinned upstream binder and
parser. It covers:

- switches with and without a default clause, including a leading default and the
  synthetic empty `FlowSwitchClauseData` range for a missing default;
- narrowing switch expressions, the special `true` literal case, and
  non-narrowing switch expressions;
- empty clauses, grouped clause ranges, reachable and unreachable fallthrough
  flow slots, and the unset slot on the final clause;
- case expressions bound from the pre-switch flow and restored before clause
  statements, break and continue routing, nested switches, and labeled exits;
- case-block locals and duplicate declaration diagnostics with UTF-8 byte spans;
- stable one-shot binding, flow-node identity, antecedent order, shared flags,
  clause-range indices, and ties back to the owning switch statement.

The verifier expects the production `BindChildren` switch owner to add these
four dispatches in `src/TypeScriptCS.Core/Binder/BindSourceFile.cs`:

```csharp
case Kind.SwitchStatement:
    BindSwitchStatement(node);
    break;

case Kind.CaseBlock:
    BindCaseBlock(node);
    break;

case Kind.CaseClause:
case Kind.DefaultClause:
    BindCaseOrDefaultClause(node);
    break;
```

Until that wiring lands, run verification from a scratch project that compiles
the same verifier sources against a temporary copy of Core with those calls
inserted. The temporary project must set `AssemblyName` to `BindSwitchVerifier`
and must keep the production `SwitchFlow.cs` unchanged.

When the production dispatch is present, run from the repository root:

```powershell
dotnet build eng/verify/bindswitch/BindSwitchVerifier.csproj -c Release -m:1 -nr:false
dotnet eng/verify/bindswitch/bin/Release/net11.0/BindSwitchVerifier.dll --upstream .reference/TypeScript/tsc/internal/binder
```

The Go oracle uses `GOTOOLCHAIN=go1.27.4`, `GOWORK=off`, and `GOPROXY=off`.
`noFallthroughCasesInSwitch` diagnostics are emitted by the checker from
`FallthroughFlowNode`; this binder slice supplies the flow data and does not port
that checker diagnostic path.
