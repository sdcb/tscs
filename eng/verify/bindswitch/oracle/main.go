// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/binder/binder.go oracle entry point.
// Apache-2.0 modifications: invokes the temporary upstream binder switch oracle
// for TypeScriptCS verification.

package main

import (
	"os"

	"github.com/microsoft/TypeScript/tsc/bindswitchoracle/binder"
)

func main() {
	binder.RunBindSwitchOracle(os.Stdout)
}
