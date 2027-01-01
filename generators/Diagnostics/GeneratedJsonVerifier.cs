// Apache-2.0 modifications
// Ported from microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// internal/diagnostics/generate.go and diagnosticMessages.generated.json.

using System.Globalization;
using System.Text.Json;

namespace TypeScriptCS.Generators.Diagnostics;

internal static class GeneratedJsonVerifier
{
    internal static void Verify(GoDiagnosticsDocument document, string generatedJsonPath)
    {
        using var stream = File.OpenRead(generatedJsonPath);
        using var json = JsonDocument.Parse(stream);
        if (json.RootElement.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidDataException($"Expected a JSON object in {generatedJsonPath}.");
        }

        var index = 0;
        foreach (var property in json.RootElement.EnumerateObject())
        {
            if (index >= document.Messages.Count)
            {
                throw new InvalidDataException($"Generated diagnostic JSON has more than {document.Messages.Count.ToString(CultureInfo.InvariantCulture)} entries.");
            }

            var message = document.Messages[index];
            if (!string.Equals(property.Name, message.Key, StringComparison.Ordinal))
            {
                throw new InvalidDataException($"Generated diagnostic JSON key at index {index.ToString(CultureInfo.InvariantCulture)} does not match diagnostics_generated.go: expected {message.Key}, found {property.Name}.");
            }

            if (property.Value.ValueKind != JsonValueKind.String ||
                !string.Equals(property.Value.GetString(), message.Text, StringComparison.Ordinal))
            {
                throw new InvalidDataException($"Generated diagnostic JSON text for {message.Key} does not match diagnostics_generated.go.");
            }

            index++;
        }

        if (index != document.Messages.Count)
        {
            throw new InvalidDataException($"Generated diagnostic JSON has {index.ToString(CultureInfo.InvariantCulture)} entries; expected {document.Messages.Count.ToString(CultureInfo.InvariantCulture)}.");
        }
    }
}
