// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/checker.go and types.go.
// Apache-2.0 modifications: temporary-overlay Go oracle for the object-literal
// widening differential verifier. It calls the real checker expression and
// widening paths and emits stable structural snapshots.

package checker

import (
	"encoding/hex"
	"fmt"
	"strconv"
	"strings"

	"github.com/microsoft/TypeScript/tsc/internal/ast"
)

// RunTSCWidenOracle checks and widens expressions selected from a real parsed
// and bound source file.
func RunTSCWidenOracle(c *Checker, nodes []*ast.Node, prefix string, mode string) []string {
	lines := make([]string, 0, 80)
	emit := func(key string, value string) {
		lines = append(lines, prefix+"."+key+"\t"+value)
	}

	constituents := make([]*Type, 0, len(nodes)+1)
	for _, node := range nodes {
		constituents = append(constituents, c.checkExpression(node))
	}
	switch mode {
	case "unionWithNull":
		constituents = append(constituents, c.nullType)
	case "unionWithNumber":
		constituents = append(constituents, c.numberType)
	}
	raw := constituents[0]
	if len(constituents) > 1 {
		raw = c.GetUnionType(constituents)
	}
	if mode == "retainFlags" {
		raw.objectFlags |= ObjectFlagsJSLiteral
	}
	widened := c.GetWidenedType(raw)
	repeated := c.GetWidenedType(raw)
	idempotent := c.GetWidenedType(widened)

	appendWidenTypeDetails(c, &lines, prefix+".raw", raw)
	appendWidenTypeDetails(c, &lines, prefix+".widened", widened)
	emit("widened.cacheIdentity", strconv.FormatBool(widened == repeated))
	emit("widened.idempotentIdentity", strconv.FormatBool(widened == idempotent))
	emit("primitive.identity", strconv.FormatBool(c.GetWidenedType(c.numberType) == c.numberType))

	for _, prop := range c.getPropertiesOfObjectType(raw) {
		name := hex.EncodeToString([]byte(prop.Name()))
		widenedProp := c.getPropertyOfObjectType(widened, prop.Name())
		emit("symbol."+name+".same", strconv.FormatBool(widenedProp == prop))
	}

	switch mode {
	case "retainFlags":
		emit("retained.jsLiteral", strconv.FormatBool(widened.objectFlags&ObjectFlagsJSLiteral != 0))
		emit("retained.nonInferrable", strconv.FormatBool(widened.objectFlags&ObjectFlagsNonInferrableType != 0))
		emit("retained.objectLiteral", strconv.FormatBool(widened.objectFlags&ObjectFlagsObjectLiteral != 0))
		emit("retained.requiresWidening", strconv.FormatBool(widened.objectFlags&ObjectFlagsRequiresWidening != 0))
	case "context":
		root := &WideningContext{siblings: []*Type{raw}}
		first := c.getWidenedTypeWithContext(raw, root)
		second := c.getWidenedTypeWithContext(raw, root)
		emit("context.rootSame", strconv.FormatBool(first == second))
		emit("context.rootCacheAbsent", strconv.FormatBool(root.widenedTypes == nil))
		child := root.getChildContext("outer")
		emit("context.childReused", strconv.FormatBool(child == root.getChildContext("outer")))
		childFirst := c.getWidenedTypeWithContext(raw, child)
		childSecond := c.getWidenedTypeWithContext(raw, child)
		emit("context.childSame", strconv.FormatBool(childFirst == childSecond))
		cached := child.widenedTypes[raw]
		emit("context.childCached", strconv.FormatBool(cached != nil && cached == childFirst))
	case "sharedUndefined":
		var missing []*ast.Symbol
		for _, member := range widened.Types() {
			if member.flags&TypeFlagsObject == 0 {
				continue
			}
			prop := c.getPropertyOfObjectType(member, "c")
			if prop != nil && prop.Flags()&ast.SymbolFlagsOptional != 0 {
				missing = append(missing, prop)
			}
		}
		allSame := len(missing) >= 2
		for index := 1; index < len(missing); index++ {
			if missing[index] != missing[0] {
				allSame = false
				break
			}
		}
		emit("sharedUndefined.count", strconv.Itoa(len(missing)))
		emit("sharedUndefined.same", strconv.FormatBool(allSame))
	}

	return lines
}

func appendWidenTypeDetails(c *Checker, lines *[]string, prefix string, t *Type) {
	emit := func(key string, value string) {
		*lines = append(*lines, prefix+"."+key+"\t"+value)
	}
	if t == nil {
		emit("type", "<nil>")
		return
	}

	emit("type", describeWidenType(c, t, 0))
	composite := t.flags&TypeFlagsUnionOrIntersection != 0
	var properties []*ast.Symbol
	if !composite {
		properties = c.GetPropertiesOfType(t)
	}
	if composite || properties == nil {
		emit("property.count", "-1")
	} else {
		emit("property.count", strconv.Itoa(len(properties)))
	}
	for index, property := range properties {
		if composite {
			break
		}
		item := "property." + strconv.Itoa(index)
		emit(item+".name", hex.EncodeToString([]byte(property.Name())))
		emit(item+".flags", strconv.FormatUint(uint64(uint32(property.Flags())), 10))
		emit(item+".checkFlags", strconv.FormatUint(uint64(uint32(property.CheckFlags())), 10))
		emit(item+".type", describeWidenType(c, c.GetTypeOfSymbol(property), 0))
	}

	var indexInfos []*IndexInfo
	if !composite {
		indexInfos = c.GetIndexInfosOfType(t)
	}
	if composite || indexInfos == nil {
		emit("index.count", "-1")
	} else {
		emit("index.count", strconv.Itoa(len(indexInfos)))
	}
	for index, info := range indexInfos {
		if composite {
			break
		}
		item := "index." + strconv.Itoa(index)
		emit(item+".key", describeWidenType(c, info.keyType, 0))
		emit(item+".value", describeWidenType(c, info.valueType, 0))
		emit(item+".readonly", strconv.FormatBool(info.isReadonly))
		emit(item+".components", strconv.Itoa(len(info.components)))
	}
}

func describeWidenType(c *Checker, t *Type, depth int) string {
	if t == nil {
		return "<nil>"
	}

	var builder strings.Builder
	fmt.Fprintf(&builder, "type(flags=%d,obj=%d", uint32(t.flags), uint32(t.objectFlags))
	if t.flags&TypeFlagsFreshable != 0 {
		builder.WriteString(",fresh=")
		builder.WriteString(strconv.FormatBool(isFreshLiteralType(t)))
	}

	if t.flags&TypeFlagsUnion != 0 {
		builder.WriteString(",members=[")
		for index, member := range t.Types() {
			if index != 0 {
				builder.WriteByte('|')
			}
			builder.WriteString(describeWidenType(c, member, depth+1))
		}
		builder.WriteByte(']')
	} else if t.flags&TypeFlagsIntersection != 0 {
		builder.WriteString(",members=[")
		for index, member := range t.Types() {
			if index != 0 {
				builder.WriteByte('&')
			}
			builder.WriteString(describeWidenType(c, member, depth+1))
		}
		builder.WriteByte(']')
	} else if t.flags&TypeFlagsObject != 0 {
		if t.objectFlags&ObjectFlagsReference != 0 {
			targetObjectFlags := ObjectFlags(0)
			if target := t.Target(); target != nil {
				targetObjectFlags = target.objectFlags
			}
			fmt.Fprintf(&builder, ",targetObj=%d,args=[", uint32(targetObjectFlags))
			for index, argument := range c.GetTypeArguments(t) {
				if index != 0 {
					builder.WriteByte('|')
				}
				builder.WriteString(describeWidenType(c, argument, depth+1))
			}
			builder.WriteByte(']')
		}
		if depth < 2 {
			builder.WriteString(",properties=")
			builder.WriteString(describeWidenProperties(c, t, depth+1))
			builder.WriteString(",indexInfos=")
			builder.WriteString(describeWidenIndexInfos(c, t, depth+1))
		}
	}

	builder.WriteByte(')')
	return builder.String()
}

func describeWidenProperties(c *Checker, t *Type, depth int) string {
	properties := c.GetPropertiesOfType(t)
	if properties == nil {
		return "nil"
	}

	var builder strings.Builder
	builder.WriteByte('[')
	for index, property := range properties {
		if index != 0 {
			builder.WriteByte(';')
		}
		fmt.Fprintf(
			&builder,
			"%s:%d:%d:%s",
			hex.EncodeToString([]byte(property.Name())),
			uint32(property.Flags()),
			uint32(property.CheckFlags()),
			describeWidenType(c, c.GetTypeOfSymbol(property), depth),
		)
	}
	builder.WriteByte(']')
	return builder.String()
}

func describeWidenIndexInfos(c *Checker, t *Type, depth int) string {
	indexInfos := c.GetIndexInfosOfType(t)
	if indexInfos == nil {
		return "nil"
	}

	var builder strings.Builder
	builder.WriteByte('[')
	for index, info := range indexInfos {
		if index != 0 {
			builder.WriteByte(';')
		}
		fmt.Fprintf(
			&builder,
			"%s:%s:%t:%d",
			describeWidenType(c, info.keyType, depth),
			describeWidenType(c, info.valueType, depth),
			info.isReadonly,
			len(info.components),
		)
	}
	builder.WriteByte(']')
	return builder.String()
}
