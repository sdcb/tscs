// Apache-2.0 modifications
// Ported from microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// internal/diagnostics/generate.go, diagnostics.go, and diagnostics_generated.go.

using System.Globalization;
using System.Text;

namespace TypeScriptCS.Generators.Diagnostics;

internal static class DiagnosticInventoryValidator
{
    internal const int ExpectedMessageCount = 2247;
    private const int ExpectedWarningCount = 0;
    private const int ExpectedErrorCount = 1419;
    private const int ExpectedSuggestionCount = 20;
    private const int ExpectedMessageCategoryCount = 808;
    private const int ExpectedReportsUnnecessaryCount = 9;
    private const int ExpectedElidedCount = 4;
    private const int ExpectedReportsDeprecatedCount = 2;
    private const int ExpectedXPrefixedNameCount = 211;
    private const int ExpectedTruncatedKeyCount = 307;
    private const int MaximumUntruncatedBaseBytes = 100;

    internal static void Validate(GoDiagnosticsDocument document)
    {
        var messages = document.Messages;
        Require(messages.Count == ExpectedMessageCount,
            $"Expected {ExpectedMessageCount} diagnostic messages, found {messages.Count}.");
        Require(document.AllMessageReferences.Count == ExpectedMessageCount,
            $"Expected {ExpectedMessageCount} allMessages entries, found {document.AllMessageReferences.Count}.");

        var names = new HashSet<string>(StringComparer.Ordinal);
        var memberNames = new HashSet<string>(StringComparer.Ordinal);
        var keys = new HashSet<string>(StringComparer.Ordinal);
        var codes = new HashSet<int>();
        var categoryCounts = new Dictionary<DiagnosticCategory, int>();
        var reportsUnnecessaryCount = 0;
        var elidedCount = 0;
        var reportsDeprecatedCount = 0;
        var xPrefixedNameCount = 0;
        var truncatedKeyCount = 0;

        for (var index = 0; index < messages.Count; index++)
        {
            var message = messages[index];
            Require(names.Add(message.GoName), $"Duplicate Go diagnostic name {message.GoName}.");
            var memberName = CSharpDiagnosticEmitter.ConvertMemberName(message.GoName);
            Require(memberNames.Add(memberName), $"Duplicate C# diagnostic member name {memberName}.");
            Require(keys.Add(message.Key), $"Duplicate diagnostic key {message.Key}.");
            Require(codes.Add(message.Code), $"Duplicate diagnostic code {message.Code.ToString(CultureInfo.InvariantCulture)}.");
            Require(document.AllMessageReferences[index] == message.GoName,
                $"allMessages entry {index.ToString(CultureInfo.InvariantCulture)} does not match generated order: expected {message.GoName}, found {document.AllMessageReferences[index]}.");

            if (index > 0)
            {
                Require(messages[index - 1].Code < message.Code,
                    $"Diagnostic messages are not strictly ordered by code at {message.GoName} ({message.Code.ToString(CultureInfo.InvariantCulture)}).");
            }

            categoryCounts[message.Category] = categoryCounts.GetValueOrDefault(message.Category) + 1;
            reportsUnnecessaryCount += message.ReportsUnnecessary ? 1 : 0;
            elidedCount += message.ElidedInCompatibilityPyramid ? 1 : 0;
            reportsDeprecatedCount += message.ReportsDeprecated ? 1 : 0;
            xPrefixedNameCount += message.GoName.StartsWith("X_", StringComparison.Ordinal) ? 1 : 0;

            var matchingBaseLengths = GetKeyBaseLengths(message.GoName, message.Code, message.Key);
            Require(matchingBaseLengths.Count > 0,
                $"Diagnostic key {message.Key} does not match the generated identifier/key rule for {message.GoName}.");
            if (matchingBaseLengths.Exists(length => length > MaximumUntruncatedBaseBytes))
            {
                truncatedKeyCount++;
            }
        }

        RequireCount(categoryCounts, DiagnosticCategory.Warning, ExpectedWarningCount);
        RequireCount(categoryCounts, DiagnosticCategory.Error, ExpectedErrorCount);
        RequireCount(categoryCounts, DiagnosticCategory.Suggestion, ExpectedSuggestionCount);
        RequireCount(categoryCounts, DiagnosticCategory.Message, ExpectedMessageCategoryCount);
        Require(reportsUnnecessaryCount == ExpectedReportsUnnecessaryCount,
            $"Expected {ExpectedReportsUnnecessaryCount} reportsUnnecessary flags, found {reportsUnnecessaryCount}.");
        Require(elidedCount == ExpectedElidedCount,
            $"Expected {ExpectedElidedCount} elidedInCompatibilityPyramid flags, found {elidedCount}.");
        Require(reportsDeprecatedCount == ExpectedReportsDeprecatedCount,
            $"Expected {ExpectedReportsDeprecatedCount} reportsDeprecated flags, found {reportsDeprecatedCount}.");
        Require(xPrefixedNameCount == ExpectedXPrefixedNameCount,
            $"Expected {ExpectedXPrefixedNameCount} X_-prefixed Go names, found {xPrefixedNameCount}.");
        Require(truncatedKeyCount == ExpectedTruncatedKeyCount,
            $"Expected {ExpectedTruncatedKeyCount} keys truncated at {MaximumUntruncatedBaseBytes} bytes, found {truncatedKeyCount}.");

        ValidateFlagInventory(messages);
        ValidateSpecialCases(messages);
    }

    private static void ValidateFlagInventory(IReadOnlyList<DiagnosticRecord> messages)
    {
        ValidateFlagInventory(
            messages,
            message => message.ElidedInCompatibilityPyramid,
            "elidedInCompatibilityPyramid",
            [
                "Call_signature_return_types_0_and_1_are_incompatible",
                "Construct_signature_return_types_0_and_1_are_incompatible",
                "Call_signatures_with_no_arguments_have_incompatible_return_types_0_and_1",
                "Construct_signatures_with_no_arguments_have_incompatible_return_types_0_and_1",
            ]);
        ValidateFlagInventory(
            messages,
            message => message.ReportsUnnecessary,
            "reportsUnnecessary",
            [
                "Left_side_of_comma_operator_is_unused_and_has_no_side_effects",
                "X_0_is_declared_but_its_value_is_never_read",
                "Property_0_is_declared_but_its_value_is_never_read",
                "All_imports_in_import_declaration_are_unused",
                "X_0_is_declared_but_never_used",
                "All_destructured_elements_are_unused",
                "All_variables_are_unused",
                "Unreachable_code_detected",
                "Unused_label",
            ]);
        ValidateFlagInventory(
            messages,
            message => message.ReportsDeprecated,
            "reportsDeprecated",
            [
                "X_0_is_deprecated",
                "The_signature_0_of_1_is_deprecated",
            ]);
    }

    private static void ValidateFlagInventory(
        IReadOnlyList<DiagnosticRecord> messages,
        Func<DiagnosticRecord, bool> selector,
        string flagName,
        IReadOnlyList<string> expectedNames)
    {
        var actualNames = messages.Where(selector).Select(message => message.GoName).ToArray();
        Require(actualNames.SequenceEqual(expectedNames, StringComparer.Ordinal),
            $"The {flagName} flag inventory does not match the upstream message list.");
    }

    private static List<int> GetKeyBaseLengths(string goName, int code, string key)
    {
        var candidates = new List<string> { goName };
        if (goName.StartsWith("X_", StringComparison.Ordinal))
        {
            candidates.Add(goName[1..]);
            candidates.Add(goName[2..]);
        }

        var suffix = "_" + code.ToString(CultureInfo.InvariantCulture);
        var result = new List<int>();
        foreach (var candidate in candidates)
        {
            var bytes = Encoding.UTF8.GetBytes(candidate);
            var prefixLength = Math.Min(bytes.Length, MaximumUntruncatedBaseBytes);
            var prefix = Encoding.UTF8.GetString(bytes, 0, prefixLength);
            if (string.Equals(prefix + suffix, key, StringComparison.Ordinal))
            {
                result.Add(bytes.Length);
            }
        }

        return result;
    }

    private static void ValidateSpecialCases(IReadOnlyList<DiagnosticRecord> messages)
    {
        ValidateSpecialCase(messages, 0, "Unterminated_string_literal", 1002, DiagnosticCategory.Error,
            "Unterminated_string_literal_1002", "Unterminated string literal.", false, false, false);
        ValidateSpecialCase(messages, 2, "X_0_expected", 1005, DiagnosticCategory.Error,
            "_0_expected_1005", "'{0}' expected.", false, false, false);
        ValidateSpecialCase(messages, 6, "Asterisk_Slash_expected", 1010, DiagnosticCategory.Error,
            "Asterisk_Slash_expected_1010", "'*/' expected.", false, false, false);
        ValidateSpecialCase(messages, 18, "X_readonly_modifier_can_only_appear_on_a_property_declaration_or_index_signature", 1024,
            DiagnosticCategory.Error, "readonly_modifier_can_only_appear_on_a_property_declaration_or_index_signature_1024",
            "'readonly' modifier can only appear on a property declaration or index signature.", false, false, false);
        ValidateSpecialCase(messages, 40,
            "Type_0_is_not_a_valid_async_function_return_type_in_ES5_because_it_does_not_refer_to_a_Promise_compatible_constructor_value",
            1055, DiagnosticCategory.Error,
            "Type_0_is_not_a_valid_async_function_return_type_in_ES5_because_it_does_not_refer_to_a_Promise_compa_1055",
            "Type '{0}' is not a valid async function return type in ES5 because it does not refer to a Promise-compatible constructor value.",
            false, false, false);
        ValidateSpecialCaseByName(messages,
            "Call_signature_return_types_0_and_1_are_incompatible", 2202, DiagnosticCategory.Error,
            "Call_signature_return_types_0_and_1_are_incompatible_2202",
            "Call signature return types '{0}' and '{1}' are incompatible.", false, true, false);
        ValidateSpecialCaseByName(messages,
            "Left_side_of_comma_operator_is_unused_and_has_no_side_effects", 2695, DiagnosticCategory.Error,
            "Left_side_of_comma_operator_is_unused_and_has_no_side_effects_2695",
            "Left side of comma operator is unused and has no side effects.", true, false, false);
        ValidateSpecialCaseByName(messages,
            "X_0_is_declared_but_its_value_is_never_read", 6133, DiagnosticCategory.Error,
            "_0_is_declared_but_its_value_is_never_read_6133",
            "'{0}' is declared but its value is never read.", true, false, false);
        ValidateSpecialCaseByName(messages,
            "X_0_is_deprecated", 6385, DiagnosticCategory.Suggestion,
            "_0_is_deprecated_6385", "'{0}' is deprecated.", false, false, true);
        ValidateSpecialCase(messages, messages.Count - 11, "X_1_reference", 95199, DiagnosticCategory.Message,
            "1_reference_95199", "1 reference", false, false, false);
        ValidateSpecialCase(messages, messages.Count - 1, "JSDoc_comment", 95209, DiagnosticCategory.Message,
            "JSDoc_comment_95209", "JSDoc comment", false, false, false);
    }

    private static void ValidateSpecialCase(
        IReadOnlyList<DiagnosticRecord> messages,
        int index,
        string goName,
        int code,
        DiagnosticCategory category,
        string key,
        string text,
        bool reportsUnnecessary,
        bool elidedInCompatibilityPyramid,
        bool reportsDeprecated)
    {
        Require(index >= 0 && index < messages.Count, $"Missing special-case diagnostic {goName}.");
        ValidateSpecialCaseByName(messages, goName, code, category, key, text, reportsUnnecessary, elidedInCompatibilityPyramid, reportsDeprecated);
        Require(string.Equals(messages[index].GoName, goName, StringComparison.Ordinal),
            $"Expected {goName} at stable position {index.ToString(CultureInfo.InvariantCulture)}, found {messages[index].GoName}.");
    }

    private static void ValidateSpecialCaseByName(
        IReadOnlyList<DiagnosticRecord> messages,
        string goName,
        int code,
        DiagnosticCategory category,
        string key,
        string text,
        bool reportsUnnecessary,
        bool elidedInCompatibilityPyramid,
        bool reportsDeprecated)
    {
        var message = messages.FirstOrDefault(message => string.Equals(message.GoName, goName, StringComparison.Ordinal));
        Require(message is not null, $"Missing special-case diagnostic {goName}.");
        Require(message!.Code == code, $"Special-case diagnostic {goName} has code {message.Code}, expected {code}.");
        Require(message.Category == category, $"Special-case diagnostic {goName} has category {message.Category}, expected {category}.");
        Require(string.Equals(message.Key, key, StringComparison.Ordinal), $"Special-case diagnostic {goName} has key {message.Key}, expected {key}.");
        Require(string.Equals(message.Text, text, StringComparison.Ordinal), $"Special-case diagnostic {goName} has unexpected text.");
        Require(message.ReportsUnnecessary == reportsUnnecessary, $"Special-case diagnostic {goName} has unexpected reportsUnnecessary.");
        Require(message.ElidedInCompatibilityPyramid == elidedInCompatibilityPyramid, $"Special-case diagnostic {goName} has unexpected elidedInCompatibilityPyramid.");
        Require(message.ReportsDeprecated == reportsDeprecated, $"Special-case diagnostic {goName} has unexpected reportsDeprecated.");
    }

    private static void RequireCount(Dictionary<DiagnosticCategory, int> counts, DiagnosticCategory category, int expected)
    {
        var actual = counts.GetValueOrDefault(category);
        Require(actual == expected, $"Expected {expected.ToString(CultureInfo.InvariantCulture)} {category} diagnostics, found {actual.ToString(CultureInfo.InvariantCulture)}.");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidDataException(message);
        }
    }
}
