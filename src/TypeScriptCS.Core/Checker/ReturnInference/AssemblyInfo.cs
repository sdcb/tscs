// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Apache-2.0 modifications: grants the dedicated return-inference verifier
// access to this internal checker slice without adding a shared verification bridge.

using System.Runtime.CompilerServices;

[assembly: InternalsVisibleTo("CheckReturnVerifier")]
