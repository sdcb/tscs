// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Apache-2.0 modifications: standalone Go differential oracle driver for the
// TypeScriptCS BindTryStatement slice.

package main

import (
	"encoding/json"
	"fmt"
	"os"
	"strings"

	"github.com/microsoft/TypeScript/tsc/bindtryoracle/binder"
)

type request struct {
	Scenarios []binder.TryScenario `json:"scenarios"`
}

func main() {
	var input request
	if err := json.NewDecoder(os.Stdin).Decode(&input); err != nil {
		fmt.Fprintln(os.Stderr, "decode oracle request:", err)
		os.Exit(1)
	}

	var output strings.Builder
	for _, scenario := range input.Scenarios {
		transcript, err := binder.RunTryScenario(scenario)
		if err != nil {
			fmt.Fprintf(os.Stderr, "scenario %s: %v\n", scenario.Name, err)
			os.Exit(1)
		}
		output.WriteString(transcript)
	}

	fmt.Print(output.String())
}
