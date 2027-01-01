# Flow-node verification

This verifier compiles `src/TypeScriptCS.Core/Ast/Flow.cs` against the real `FlowFlags.cs`, `Kind.cs`, `Node.cs`, `NodeFlags.cs`, `ModifierFlags.cs`, `KindExtensions.cs`, and `Text.cs` sources. The existing `FlowFlags` definition is linked from the main tree and is not duplicated in `Flow.cs`.

The port covers `FlowNode`, `FlowList`, the `FlowLabel` alias semantics (represented by the same `FlowNode` reference type), `FlowSwitchClauseData`, `FlowReduceLabelData`, `NewFlowSwitchClauseData`, `NewFlowReduceLabelData`, `FlowSwitchClauseData.IsEmpty`, and the `Node.AsFlowSwitchClauseData` / `Node.AsFlowReduceLabelData` casts used to consume flow nodes.

The verifier writes the actual upstream `flow.go` and `kind_generated.go` into a temporary package, changing only the package name to `main`, and extracts the two cast methods from `ast.go` verbatim. A minimal standalone `Node`/`NodeBase`/`newNode` dependency allows that code to compile without touching the upstream tree. The oracle runs offline with Go 1.27.4 and checks:

- synthetic `Kind` values and all 15 `FlowFlags` bit and composite values;
- 81 clause-bound combinations covering `int32` boundaries, constructor fields, `Loc` initialization, `Kind`, `Parent`, `SwitchStatement` identity, 32-bit clause bounds, and `IsEmpty`;
- five reduce-label scenarios covering null references, shared lists, cyclic lists, target mutation through the stored reference, and list mutation through the stored reference;
- valid cast identity and all four invalid-cast panic messages.

The C# checks also verify 32-bit `FlowFlags` storage, shared `FlowList` tail identity, linked-list mutation visibility, cyclic `FlowNode.Antecedent` and `FlowList.Next` references, and default null/zero values.

From the repository root:

```powershell
dotnet build src/TypeScriptCS.Core/TypeScriptCS.Core.csproj -c Release -m:1 -nr:false
dotnet build eng/verify/flow/FlowVerifier.csproj -c Release -m:1 -nr:false
dotnet eng/verify/flow/bin/Release/net11.0/FlowVerifier.dll --upstream .reference/TypeScript/tsc/internal/ast
```

Generated build outputs and the temporary Go oracle are disposable and are not committed.
