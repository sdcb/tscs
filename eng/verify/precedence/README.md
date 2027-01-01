# AST precedence verification

Source: microsoft/TypeScript v7.1.2 at commit
715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
Apache-2.0 modifications: this verifier compiles the TypeScriptCS precedence
slice against the Go oracle.

This verifier compiles Precedence.cs, OperatorUtilities.cs,
OperatorPrecedenceFlags.cs, KindPredicates.cs, and the real generated Kind.cs.
It checks the function inventory in upstream internal/ast/precedence.go and
extracts the real Go GetOperatorPrecedence and
GetBinaryOperatorPrecedence functions. It also extracts
shouldConsumeBinaryOperator from internal/parser/parser.go, which is the
node-independent Go rule for binary operator associativity.

The extracted Go code is compiled into a temporary standalone oracle with
network access disabled. The verifier compares:

- Every OperatorPrecedence and TypePrecedence constant, alias, and invalid
  value, plus OperatorPrecedenceFlags values.
- GetBinaryOperatorPrecedence for every short Kind value from -32768 through
  32767.
- GetOperatorPrecedence for Kind.BinaryExpression with every short operator
  kind and eight flag bit patterns covering all low-bit combinations and
  high-bit edge values.
- GetOperatorPrecedence for every short node kind across five operator kinds
  and the same eight flag patterns.
- ShouldConsumeBinaryOperator for every short operator kind across current
  precedences -2 through 24, plus the full 27 by 27 precedence matrix for both
  right-associative exponentiation and a left-associative representative.

Run from the repository root:

    dotnet build eng/verify/precedence/PrecedenceVerifier.csproj -m:1 -nr:false
    dotnet eng/verify/precedence/bin/Debug/net11.0/PrecedenceVerifier.dll --upstream ../upstream/tsc/internal/ast

The verifier does not modify the upstream source tree. Its generated Go oracle
and build outputs are disposable and are not committed.

Functions that require AST nodes remain deferred until those nodes exist:
getOperator, GetExpressionPrecedence, GetLeftmostExpression, and
GetTypeNodePrecedence. No placeholder implementation is emitted for them.
