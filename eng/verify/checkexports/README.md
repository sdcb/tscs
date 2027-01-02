# CheckExportsVerifier

Apache-2.0 modifications: this verifier loads real multi-file projects with
`ProgramGraphLoader` and checks the `Checker/ExportChecking` slice against a
temporary overlay of the pinned Go checker. It compares sorted diagnostics
(including UTF-8 byte offsets, message arguments, chains, and related
information), alias target and referenced-link state, import-attribute type
caches, and module `ExportsChecked` state. Additional checks cover exported
symbol identity across re-export chains, checked-expression alias targets for
missing default and `export =` export assignments through the shared unknown
symbol, and explicit unsupported boundaries.
Because `ProgramGraph` currently rejects attributes while computing resolution
modes, the verifier's attribute cases parse the real files and supply their
already-known sibling import edges; all export checking still runs through the
real Program and Checker.

Run it from the repository root:

```powershell
pwsh eng/verify/run.ps1 -Name checkexports -Upstream .reference/TypeScript/tsc/internal
```

The verifier uses the unique assembly name `CheckExportsVerifier` and never
writes to the upstream tree; Go overlays live in a temporary directory.
