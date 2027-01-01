# Printer emit verifier

This offline differential verifier compares `TypeScriptCS.Printer.Emit.Printer`
against the real Go printer in microsoft/TypeScript v7.1.2
(`715a8bf8d11b6ffac48be74167ea8caefa09e7a7`). It parses each fixture with
both parsers, emits it with both printers, and compares the complete WTF-8/UTF-8
output byte for byte.

The temporary Go module is created under ignored `.scratch/verify/` and uses
`replace` to read the locked Go module without modifying it. Run it through the
repository verifier runner:

```powershell
eng/verify/run.ps1 -Name printeremit -Configuration Release
```
