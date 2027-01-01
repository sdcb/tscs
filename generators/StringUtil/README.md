# StringUtil Unicode generators

`generate-unicode-data.mjs` regenerates the C# Unicode tables from the pinned
generated Go tables in microsoft/TypeScript v7.1.2. It validates range ordering,
widths, Latin-1 offsets, and casing escapes before writing output.

Run it from the repository root:

```powershell
node generators/StringUtil/generate-unicode-data.mjs `
  --source C:/path/to/tsc/internal/stringutil `
  --out src/TypeScriptCS.Core/StringUtil
```

Use `--target identifier` or `--target case` to regenerate one table. The source
tables are derived from `@unicode/unicode-15.1.0` by the upstream generator.
