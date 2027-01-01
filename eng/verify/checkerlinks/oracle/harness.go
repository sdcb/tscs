// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/checker/links.go, clearablemap.go, checker.go, and types_test.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: deterministic upstream transcript harness for TypeScriptCS link caches.
// This file is overlaid into the pinned upstream Go checker package in a temporary build only.

package checker

import (
	"fmt"
	"io"
	"runtime"
	"strconv"

	"github.com/microsoft/TypeScript/tsc/internal/ast"
)

func writeOracleLine(w io.Writer, fields ...any) {
	for index, field := range fields {
		if index != 0 {
			fmt.Fprint(w, "\t")
		}
		fmt.Fprint(w, field)
	}
	fmt.Fprint(w, "\n")
}

// RunCheckerLinksOracle emits deterministic node links, symbol links, and clearable-map transcripts.
func RunCheckerLinksOracle(w io.Writer) {
	writeNodeLinkStoreOracle(w)
	writeSymbolLinkStoreOracle(w)
	writeClearableMapOracle(w)
}

func writeNodeLinkStoreOracle(w io.Writer) {
	factory := ast.NewNodeFactory(ast.NodeFactoryHooks{})
	first := &Checker{}
	second := &Checker{}
	nodes := make([]*ast.Node, 4096)
	for i := range nodes {
		node := factory.NewIdentifier(strconv.Itoa(i))
		if i%2 == 0 {
			ast.GetNodeId(node)
		}
		nodes[i] = node
		writeOracleLine(w, "node-has-before", i, first.typeNodeLinks.Has(node), second.typeNodeLinks.Has(node))
		first.typeNodeLinks.Get(node).resolvedType = &Type{id: TypeId(i + 1)}
		second.typeNodeLinks.Get(node).resolvedType = &Type{id: TypeId(i + 2)}
		writeOracleLine(w, "node-has-after", i, first.typeNodeLinks.Has(node), second.typeNodeLinks.Has(node))
	}
	runtime.GC()
	for i, node := range nodes {
		firstLinks := first.typeNodeLinks.Get(node)
		secondLinks := second.typeNodeLinks.Get(node)
		writeOracleLine(
			w,
			"node-values",
			i,
			uint32(firstLinks.resolvedType.id),
			uint32(secondLinks.resolvedType.id),
		)
	}
	clone := nodes[0].Clone(factory)
	writeOracleLine(
		w,
		"node-clone",
		first.typeNodeLinks.Has(clone),
		second.typeNodeLinks.Has(clone),
		first.typeNodeLinks.TryGet(clone) != nil,
		second.typeNodeLinks.TryGet(clone) != nil,
	)
	first.typeNodeLinks.Get(clone).resolvedType = &Type{id: TypeId(5001)}
	second.typeNodeLinks.Get(clone).resolvedType = &Type{id: TypeId(5002)}
	writeOracleLine(
		w,
		"node-clone-separate",
		uint32(first.typeNodeLinks.Get(nodes[0]).resolvedType.id),
		uint32(first.typeNodeLinks.Get(clone).resolvedType.id),
	)
}

func writeSymbolLinkStoreOracle(w io.Writer) {
	first := &Checker{}
	second := &Checker{}
	symbols := make([]*ast.Symbol, 4096)
	firstTargets := make([]*ast.Symbol, 4096)
	secondTargets := make([]*ast.Symbol, 4096)
	for i := range symbols {
		symbol := ast.NewSymbol()
		firstTargets[i] = ast.NewSymbol()
		secondTargets[i] = ast.NewSymbol()
		if i%2 == 0 {
			ast.GetSymbolId(symbol)
		}
		symbols[i] = symbol
		writeOracleLine(w, "symbol-has-before", i, first.valueSymbolLinks.Has(symbol), second.valueSymbolLinks.Has(symbol))
		firstLinks := first.valueSymbolLinks.Get(symbol)
		firstLinks.resolvedType = &Type{id: TypeId(i + 3)}
		firstLinks.target = firstTargets[i]
		secondLinks := second.valueSymbolLinks.Get(symbol)
		secondLinks.resolvedType = &Type{id: TypeId(i + 4)}
		secondLinks.target = secondTargets[i]
		writeOracleLine(w, "symbol-has-after", i, first.valueSymbolLinks.Has(symbol), second.valueSymbolLinks.Has(symbol))
	}
	runtime.GC()
	for i, symbol := range symbols {
		firstLinks := first.valueSymbolLinks.Get(symbol)
		secondLinks := second.valueSymbolLinks.Get(symbol)
		writeOracleLine(
			w,
			"symbol-values",
			i,
			uint32(firstLinks.resolvedType.id),
			firstLinks.target == firstTargets[i],
			firstLinks.extra == nil,
			uint32(secondLinks.resolvedType.id),
			secondLinks.target == secondTargets[i],
			secondLinks.extra == nil,
		)
	}
	fresh := ast.NewSymbol()
	writeOracleLine(
		w,
		"symbol-clone",
		first.valueSymbolLinks.Has(fresh),
		second.valueSymbolLinks.Has(fresh),
		first.valueSymbolLinks.TryGet(fresh) != nil,
		second.valueSymbolLinks.TryGet(fresh) != nil,
	)
	freshLinks := first.valueSymbolLinks.Get(fresh)
	freshLinks.resolvedType = &Type{id: TypeId(6001)}
	freshLinks.target = symbols[0]
	originalLinks := first.valueSymbolLinks.Get(symbols[0])
	writeOracleLine(
		w,
		"symbol-clone-separate",
		uint32(freshLinks.resolvedType.id),
		freshLinks.target == symbols[0],
		uint32(originalLinks.resolvedType.id),
		originalLinks.target == firstTargets[0],
	)
}

func emitClearableState(w io.Writer, label string, m *clearableMap[int32]) {
	writeOracleLine(w, "clear-state", label, m.count, len(m.entries), m.generation, m.shift)
}

func emitClearableGet(w io.Writer, label string, m *clearableMap[int32], key CacheHashKey) {
	value, ok := m.get(key)
	writeOracleLine(w, "clear-get", label, ok, value)
}

func writeClearableMapOracle(w io.Writer) {
	var m clearableMap[int32]
	emitClearableState(w, "initial", &m)
	zeroKey := CacheHashKey{Lo: 0, Hi: 0}
	emitClearableGet(w, "initial-zero", &m, zeroKey)
	m.set(zeroKey, -1)
	emitClearableState(w, "zero-insert", &m)
	emitClearableGet(w, "zero-insert", &m, zeroKey)
	m.set(zeroKey, 42)
	emitClearableState(w, "zero-overwrite", &m)
	emitClearableGet(w, "zero-overwrite", &m, zeroKey)
	k1 := CacheHashKey{Lo: 1, Hi: 0}
	k2 := CacheHashKey{Lo: 0, Hi: 1}
	m.set(k1, 11)
	m.set(k2, 22)
	emitClearableState(w, "initial-collision", &m)
	emitClearableGet(w, "initial-collision-k1", &m, k1)
	emitClearableGet(w, "initial-collision-k2", &m, k2)

	batch := make([]CacheHashKey, 200)
	for i := range batch {
		key := CacheHashKey{
			Lo: uint64(i) * 0x9e3779b97f4a7c15,
			Hi: uint64(i+17) * 0xd6e8feb86659fd93,
		}
		batch[i] = key
		m.set(key, int32(i))
		emitClearableState(w, fmt.Sprintf("insert-%d", i), &m)
	}
	for i, key := range batch {
		emitClearableGet(w, fmt.Sprintf("batch-%d", i), &m, key)
	}
	m.set(batch[17], -17)
	emitClearableState(w, "batch-overwrite", &m)
	emitClearableGet(w, "batch-overwrite", &m, batch[17])
	m.clear()
	emitClearableState(w, "cleared", &m)
	m.clear()
	emitClearableState(w, "cleared-empty-again", &m)
	for _, index := range []int{0, 17, 199} {
		emitClearableGet(w, fmt.Sprintf("cleared-old-%d", index), &m, batch[index])
	}
	reinserted := make([]CacheHashKey, 20)
	for i := range reinserted {
		key := CacheHashKey{
			Lo: uint64(i+1000) * 0xa24baed4963ee407,
			Hi: uint64(i+2000) * 0x9fb21c651e98df25,
		}
		reinserted[i] = key
		m.set(key, int32(i+500))
		emitClearableState(w, fmt.Sprintf("reinsert-%d", i), &m)
	}
	for i, key := range reinserted {
		emitClearableGet(w, fmt.Sprintf("reinsert-get-%d", i), &m, key)
	}
	for _, index := range []int{0, 17, 199} {
		emitClearableGet(w, fmt.Sprintf("reinsert-old-%d", index), &m, batch[index])
	}

	var collisions clearableMap[int32]
	const collisionXor = uint64(0x0123456789abcdef)
	collisionKeys := make([]CacheHashKey, 80)
	for i := range collisionKeys {
		lo := uint64(i+1) * 0x1111111111111111
		key := CacheHashKey{Lo: lo, Hi: lo ^ collisionXor}
		collisionKeys[i] = key
		collisions.set(key, int32(1000+i))
		if i == 0 || i == 7 || i == 8 || i == 20 || i == 79 {
			emitClearableState(w, fmt.Sprintf("collision-insert-%d", i), &collisions)
		}
	}
	for i, key := range collisionKeys {
		emitClearableGet(w, fmt.Sprintf("collision-%d", i), &collisions, key)
	}
	collisions.set(collisionKeys[0], -123)
	emitClearableState(w, "collision-overwrite", &collisions)
	emitClearableGet(w, "collision-overwrite", &collisions, collisionKeys[0])
	collisions.clear()
	emitClearableState(w, "collision-cleared", &collisions)
	for i, key := range collisionKeys {
		emitClearableGet(w, fmt.Sprintf("collision-cleared-%d", i), &collisions, key)
	}
	for i := range 10 {
		collisions.set(collisionKeys[i], int32(2000+i))
	}
	emitClearableState(w, "collision-reinserted", &collisions)
	for i := range 10 {
		emitClearableGet(w, fmt.Sprintf("collision-reinserted-%d", i), &collisions, collisionKeys[i])
	}
}
