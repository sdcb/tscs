# CheckAugmentationVerifier

Apache-2.0 modifications of microsoft/TypeScript v7.1.2 commit
715a8bf8d11b6ffac48be74167ea8caefa09e7a7.

`CheckAugmentationVerifier` is the independent differential verifier for
external module augmentations in `Checker/Program`. It creates real minimal
multi-file TypeScript projects, runs `ProgramGraphLoader`, binds them, and calls
the mainline C# `Program.GetTypeChecker()` so `Checker.NewChecker` executes
`InitializeGlobals` and `MergeModuleAugmentation`.

The same fixtures run through the read-only Go compiler and checker using the
real configuration, Program, and Checker APIs. The verifier compares declared
and exported symbols, merged flags and declarations, export insertion order,
alias-resolved targets, pattern ambient modules, `export *` augmentation
targets, and checker diagnostics including UTF-8 byte ranges.

Covered cases:

- relative external-module augmentation with multiple declarations in one
  combined augmentation symbol;
- relative external-module augmentation from multiple files into one target;
- ambient module target augmentation;
- pattern ambient module target augmentation with unidirectional merging;
- augmentation of a module whose target exports use `export *`;
- augmentation merging through an aliased re-export;
- non-module target and missing external-module target diagnostics.

Run from the repository root:

```powershell
pwsh eng/verify/run.ps1 -Name checkaugmentation -Upstream .reference/TypeScript/tsc/internal
```
