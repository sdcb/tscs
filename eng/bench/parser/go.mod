// Apache-2.0 modifications: original offline Go parser benchmark module for
// the locked microsoft/TypeScript v7.1.2 upstream checkout.
module github.com/microsoft/TypeScript/tsc/parserbench

go 1.27

require (
	github.com/microsoft/TypeScript/tsc v0.0.0
	github.com/klauspost/cpuid/v2 v2.2.10 // indirect
	github.com/zeebo/xxh3 v1.1.0 // indirect
	golang.org/x/sync v0.25.0 // indirect
	golang.org/x/text v0.44.0 // indirect
)

replace github.com/microsoft/TypeScript/tsc => ../../../.reference/TypeScript/tsc
