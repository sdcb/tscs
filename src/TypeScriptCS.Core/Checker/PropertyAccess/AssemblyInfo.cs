// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Apache-2.0 modifications: grants only the dedicated property/element access verifier
// access to internal checker contracts.

using System.Runtime.CompilerServices;

[assembly: InternalsVisibleTo("CheckPropsVerifier")]
[assembly: InternalsVisibleTo("CheckPropsCheckArrayVerifier")]
