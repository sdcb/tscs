// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/printer.
// Apache-2.0 modifications: exposes unexported upstream functions to the offline oracle harness.

package printer

// OracleGetTrailingSemicolonDeferringWriter exposes getTrailingSemicolonDeferringWriter.
func OracleGetTrailingSemicolonDeferringWriter(writer EmitTextWriter) EmitTextWriter {
	return getTrailingSemicolonDeferringWriter(writer)
}

// OracleGrow reports whether writer implements Grow and performs the capacity request.
func OracleGrow(writer EmitTextWriter, n int) bool {
	grower, ok := writer.(interface{ Grow(int) })
	if ok {
		grower.Grow(n)
	}
	return ok
}

// OracleEscapeNonAsciiString exposes escapeNonAsciiString.
func OracleEscapeNonAsciiString(s string, quoteChar QuoteChar) string {
	return escapeNonAsciiString(s, quoteChar)
}

// OracleEscapeJsxAttributeString exposes escapeJsxAttributeString.
func OracleEscapeJsxAttributeString(s string, quoteChar QuoteChar) string {
	return escapeJsxAttributeString(s, quoteChar)
}
