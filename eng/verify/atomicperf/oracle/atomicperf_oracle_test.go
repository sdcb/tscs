// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream path: .reference/TypeScript/tsc/internal/ast/ast.go.
// Apache-2.0 modifications: read-only overlay oracle for CompositeBase.facts
// atomic operations and clone/update isolation.

package ast

import (
	"fmt"
	"os"
	"strings"
	"testing"
)

func TestAtomicPerfOracle(t *testing.T) {
	outputPath := os.Getenv("TSCS_ATOMICPERF_ORACLE_OUT")
	if outputPath == "" {
		t.Fatal("TSCS_ATOMICPERF_ORACLE_OUT is required")
	}

	var trace strings.Builder
	f := NewNodeFactory(NodeFactoryHooks{})
	a := f.NewIdentifier("a")
	b := f.NewIdentifier("b")
	c := f.NewIdentifier("c")
	qualified := f.NewQualifiedName(a, b).AsQualifiedName()
	fmt.Fprintf(&trace, "atomic.initial=%d\n", qualified.facts.Load())
	qualified.facts.Store(0xFFFFFFF0)
	fmt.Fprintf(&trace, "atomic.store=%d\n", qualified.facts.Load())
	fmt.Fprintf(&trace, "atomic.add=%d\n", qualified.facts.Add(0x20))
	fmt.Fprintf(&trace, "atomic.add.load=%d\n", qualified.facts.Load())
	fmt.Fprintf(&trace, "atomic.swap=%d\n", qualified.facts.Swap(0x12345678))
	fmt.Fprintf(&trace, "atomic.swap.load=%d\n", qualified.facts.Load())
	fmt.Fprintf(&trace, "atomic.cas.fail=%t\n", qualified.facts.CompareAndSwap(0, 1))
	fmt.Fprintf(&trace, "atomic.cas.fail.load=%d\n", qualified.facts.Load())
	fmt.Fprintf(&trace, "atomic.cas.ok=%t\n", qualified.facts.CompareAndSwap(0x12345678, 0x89ABCDEF))
	fmt.Fprintf(&trace, "atomic.cas.ok.load=%d\n", qualified.facts.Load())

	qualified.facts.Store(0x11223344)
	unchanged := f.UpdateQualifiedName(qualified, a, b).AsQualifiedName()
	fmt.Fprintf(&trace, "update.same=%t\n", unchanged == qualified)
	fmt.Fprintf(&trace, "update.same.facts=%d\n", unchanged.facts.Load())
	changed := f.UpdateQualifiedName(qualified, c, b).AsQualifiedName()
	fmt.Fprintf(&trace, "update.changed=%t\n", changed != qualified)
	fmt.Fprintf(&trace, "update.changed.facts=%d\n", changed.facts.Load())
	changed.facts.Store(0x55667788)
	fmt.Fprintf(&trace, "update.original.facts=%d\n", qualified.facts.Load())

	clone := qualified.Clone(f).AsQualifiedName()
	fmt.Fprintf(&trace, "clone.distinct=%t\n", clone != qualified)
	fmt.Fprintf(&trace, "clone.facts=%d\n", clone.facts.Load())
	clone.facts.Store(0xAABBCCDD)
	fmt.Fprintf(&trace, "clone.original.facts=%d\n", qualified.facts.Load())
	fmt.Fprintf(&trace, "clone.own.facts=%d\n", clone.facts.Load())

	independent := f.NewQualifiedName(a, b).AsQualifiedName()
	fmt.Fprintf(&trace, "independent.initial=%d\n", independent.facts.Load())
	independent.facts.Store(7)
	fmt.Fprintf(&trace, "independent.own=%d\n", independent.facts.Load())
	fmt.Fprintf(&trace, "independent.other=%d\n", qualified.facts.Load())

	source := f.NewSourceFile(
		SourceFileParseOptions{},
		"",
		f.NewNodeList(nil),
		f.NewToken(KindEndOfFile),
	).AsSourceFile()
	fmt.Fprintf(&trace, "source.initial=%d\n", source.facts.Load())
	source.facts.Store(0xCAFEBABE)
	sourceClone := source.Clone(f).AsSourceFile()
	fmt.Fprintf(&trace, "source.clone.distinct=%t\n", sourceClone != source)
	fmt.Fprintf(&trace, "source.clone.facts=%d\n", sourceClone.facts.Load())
	sourceClone.facts.Store(0x01020304)
	fmt.Fprintf(&trace, "source.original.facts=%d\n", source.facts.Load())

	if err := os.WriteFile(outputPath, []byte(trace.String()), 0o600); err != nil {
		t.Fatalf("write atomic oracle trace: %v", err)
	}
}
