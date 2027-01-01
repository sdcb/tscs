// Verification-only helpers that expose private generator state without adding production seams.

namespace TypeScriptCS.SourceMap;

internal sealed partial class Generator
{
    internal void ConfigureForVerification(string file, string sourceRoot)
    {
        _file = file;
        _sourceRoot = sourceRoot;
    }

    internal SourceIndex RegisterSourceForVerification(string source)
    {
        SourceIndex sourceIndex = new(_sources.Count);
        _sources.Add(source);
        return sourceIndex;
    }
}
