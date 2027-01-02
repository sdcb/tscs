// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/checker.go
// (checkSourceElementWorker JSDoc entry, checkJSDocComments,
// checkJSDocComment, resolveJSDocMemberName) and internal/ast/ast.go
// (Node.EagerJSDoc, Node.Comments).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: offline oracle hook compiled only into a temporary
// overlay of the pinned upstream checker package for JSDoc differential checks.

package checker

import (
	"fmt"
	"strconv"
	"strings"

	"github.com/microsoft/TypeScript/tsc/internal/ast"
)

func oracleCheckJSDocEncodeName(name string) string {
	var builder strings.Builder
	for index := 0; index < len(name); index++ {
		value := name[index]
		switch {
		case value == 0xFE:
			builder.WriteString("~FE~")
		case value >= 0x20 && value <= 0x7E && value != '~':
			builder.WriteByte(value)
		default:
			fmt.Fprintf(&builder, "~%02X", value)
		}
	}
	return builder.String()
}

func oracleCheckJSDocDescribeNode(node *ast.Node) string {
	if node == nil {
		return "null"
	}
	return fmt.Sprintf("%d:%d:%d", int16(node.Kind), node.Pos(), node.End())
}

func oracleCheckJSDocDescribeSymbol(symbol *ast.Symbol) string {
	if symbol == nil {
		return "null"
	}
	declarations := symbol.Declarations()
	firstDeclaration := "none"
	if len(declarations) > 0 {
		firstDeclaration = oracleCheckJSDocDescribeNode(declarations[0])
	}
	return oracleCheckJSDocEncodeName(symbol.Name()) + "|" +
		strconv.FormatUint(uint64(uint32(symbol.Flags())), 10) + "|" +
		strconv.FormatBool(declarations == nil) + "|" +
		strconv.Itoa(len(declarations)) + "|" +
		firstDeclaration + "|" +
		oracleCheckJSDocDescribeNode(symbol.ValueDeclaration())
}

func oracleCheckJSDocDescribeEntityName(node *ast.Node) string {
	if node == nil {
		return "null"
	}
	switch node.Kind {
	case ast.KindIdentifier:
		return fmt.Sprintf("%d:%d:%d:%s", int16(node.Kind), node.Pos(), node.End(), oracleCheckJSDocEncodeName(node.Text()))
	case ast.KindQualifiedName:
		qualified := node.AsQualifiedName()
		return fmt.Sprintf(
			"%d:%d:%d[%s, %s]",
			int16(node.Kind),
			node.Pos(),
			node.End(),
			oracleCheckJSDocDescribeEntityName(qualified.Left),
			oracleCheckJSDocDescribeEntityName(qualified.Right),
		)
	default:
		return oracleCheckJSDocDescribeNode(node)
	}
}

type checkJSDocOracleLink struct {
	host int
	key  string
	name *ast.Node
}

func oracleCheckJSDocEmitCommentNodes(
	lines *[]string,
	prefix string,
	commentNode *ast.Node,
	host int,
	links *[]checkJSDocOracleLink,
) {
	comments := commentNode.Comments()
	*lines = append(*lines, prefix+".commentCount\t"+strconv.Itoa(len(comments)))
	for index, comment := range comments {
		key := prefix + "." + strconv.Itoa(index)
		*lines = append(*lines, key+".node\t"+oracleCheckJSDocDescribeNode(comment))
		if ast.IsJSDocLinkLike(comment) {
			name := comment.Name()
			*lines = append(*lines, key+".nameNode\t"+oracleCheckJSDocDescribeNode(name))
			*lines = append(*lines, key+".name\t"+oracleCheckJSDocDescribeEntityName(name))
			*links = append(*links, checkJSDocOracleLink{host: host, key: key, name: name})
		}
	}
}

// RunTSCSCheckJSDocOracle walks every source file in Program order, captures
// the real Go parser's eager JSDoc state, executes the exact upstream
// checkSourceElementWorker JSDoc entry using checkJSDocComments, and reports
// symbol reference links plus resolveJSDocMemberName results. No unrelated
// source-element checking or diagnostic checks are invoked.
func RunTSCSCheckJSDocOracle(c *Checker, files []*ast.SourceFile) []string {
	var lines []string
	emitInt := func(key string, value int) {
		lines = append(lines, key+"\t"+strconv.Itoa(value))
	}
	emit := func(key string, value string) {
		lines = append(lines, key+"\t"+value)
	}

	type symbolEntry struct {
		node   *ast.Node
		symbol *ast.Symbol
	}

	emitInt("fileCount", len(files))
	for fileIndex, file := range files {
		prefix := "file." + strconv.Itoa(fileIndex)
		symbols := make([]symbolEntry, 0)
		hosts := make([]*ast.Node, 0)
		var visit func(*ast.Node)
		visit = func(node *ast.Node) {
			if node == nil {
				return
			}
			if node.Flags&ast.NodeFlagsHasJSDoc != 0 {
				hosts = append(hosts, node)
			}
			if symbol := node.Symbol(); symbol != nil {
				symbols = append(symbols, symbolEntry{node: node, symbol: symbol})
			}
			_ = node.ForEachChild(func(child *ast.Node) bool {
				visit(child)
				return false
			})
		}
		visit(file.AsNode())

		emitInt(prefix+".symbolCount", len(symbols))
		for index, entry := range symbols {
			base := prefix + ".symbol." + strconv.Itoa(index)
			emit(base+".node", oracleCheckJSDocDescribeNode(entry.node))
			emit(base+".symbol", oracleCheckJSDocDescribeSymbol(entry.symbol))
			emit(base+".before", strconv.FormatUint(uint64(uint32(c.symbolReferenceLinks.Get(entry.symbol).referenceKinds)), 10))
		}

		emitInt(prefix+".hostCount", len(hosts))
		links := make([]checkJSDocOracleLink, 0)
		for hostIndex, host := range hosts {
			hostPrefix := prefix + ".host." + strconv.Itoa(hostIndex)
			jsdocs := host.EagerJSDoc(file)
			emit(hostPrefix+".node", oracleCheckJSDocDescribeNode(host))
			emitInt(hostPrefix+".eagerBefore", len(jsdocs))
			for jsdocIndex, jsdoc := range jsdocs {
				jsdocPrefix := hostPrefix + ".jsdoc." + strconv.Itoa(jsdocIndex)
				emit(jsdocPrefix+".node", oracleCheckJSDocDescribeNode(jsdoc))
				oracleCheckJSDocEmitCommentNodes(&lines, jsdocPrefix+".comments", jsdoc, hostIndex, &links)
				tags := jsdoc.AsJSDoc().Tags
				if tags == nil {
					emitInt(jsdocPrefix+".tagCount", 0)
					continue
				}
				emitInt(jsdocPrefix+".tagCount", len(tags.Nodes))
				for tagIndex, tag := range tags.Nodes {
					tagPrefix := jsdocPrefix + ".tag." + strconv.Itoa(tagIndex)
					emit(tagPrefix+".node", oracleCheckJSDocDescribeNode(tag))
					oracleCheckJSDocEmitCommentNodes(&lines, tagPrefix+".comments", tag, hostIndex, &links)
				}
			}
		}

		for hostIndex, host := range hosts {
			for _, jsdoc := range host.EagerJSDoc(file) {
				c.checkJSDocComments(jsdoc)
				if tags := jsdoc.AsJSDoc().Tags; tags != nil {
					for _, tag := range tags.Nodes {
						c.checkJSDocComments(tag)
					}
				}
			}
			hostPrefix := prefix + ".host." + strconv.Itoa(hostIndex)
			emitInt(hostPrefix+".eagerAfter", len(host.EagerJSDoc(file)))
		}

		for index, entry := range symbols {
			base := prefix + ".symbol." + strconv.Itoa(index)
			emit(base+".after", strconv.FormatUint(uint64(uint32(c.symbolReferenceLinks.Get(entry.symbol).referenceKinds)), 10))
		}

		emitInt(prefix+".linkCount", len(links))
		for index, link := range links {
			linkPrefix := prefix + ".link." + strconv.Itoa(index)
			emitInt(linkPrefix+".host", link.host)
			emit(linkPrefix+".key", link.key)
			emit(linkPrefix+".node", oracleCheckJSDocDescribeNode(link.name))
			emit(linkPrefix+".name", oracleCheckJSDocDescribeEntityName(link.name))
			emit(linkPrefix+".resolved", oracleCheckJSDocDescribeSymbol(c.resolveJSDocMemberName(link.name)))
		}
	}
	return lines
}
