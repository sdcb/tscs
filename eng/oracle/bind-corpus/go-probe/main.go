// Apache-2.0 modifications: persistent real-file Binder probe for the locked corpus.
// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/parser/parser.go and tsc/internal/binder/binder.go.
// Calls upstream ParseSourceFile and BindSourceFile directly and emits a deterministic
// binding snapshot matching the C# probe schema.
package main

import (
	"bufio"
	"encoding/base64"
	"encoding/json"
	"fmt"
	"io"
	"os"
	"path/filepath"
	"strconv"
	"strings"

	"github.com/microsoft/TypeScript/tsc/internal/ast"
	"github.com/microsoft/TypeScript/tsc/internal/binder"
	"github.com/microsoft/TypeScript/tsc/internal/core"
	"github.com/microsoft/TypeScript/tsc/internal/parser"
	"github.com/microsoft/TypeScript/tsc/internal/tspath"
)

const probeSchemaVersion = 3

type nodeRecord struct {
	Ordinal                 int             `json:"ordinal"`
	Depth                   int             `json:"depth"`
	ChildIndex              int             `json:"childIndex"`
	Kind                    int             `json:"kind"`
	KindName                string          `json:"kindName"`
	Pos                     int             `json:"pos"`
	End                     int             `json:"end"`
	Flags                   uint32          `json:"flags"`
	DeclarationSlot         bool            `json:"declarationSlot"`
	ExportableSlot          bool            `json:"exportableSlot"`
	LocalsSlot              bool            `json:"localsSlot"`
	Symbol                  *int            `json:"symbol"`
	LocalSymbol             *int            `json:"localSymbol"`
	Locals                  *int            `json:"locals"`
	NextContainer           *int            `json:"nextContainer"`
	NextContainerNode       *nodeDescriptor `json:"nextContainerNode"`
	FlowNodeSlot            bool            `json:"flowNodeSlot"`
	FlowNode                *int            `json:"flowNode"`
	EndFlowNodeSlot         bool            `json:"endFlowNodeSlot"`
	EndFlowNode             *int            `json:"endFlowNode"`
	ReturnFlowNodeSlot      bool            `json:"returnFlowNodeSlot"`
	ReturnFlowNode          *int            `json:"returnFlowNode"`
	FallthroughFlowNodeSlot bool            `json:"fallthroughFlowNodeSlot"`
	FallthroughFlowNode     *int            `json:"fallthroughFlowNode"`
}

type tableEntryRecord struct {
	Key    string `json:"key"`
	Symbol *int   `json:"symbol"`
}

type tableRecord struct {
	ID            int                `json:"id"`
	OwnerKind     string             `json:"ownerKind"`
	OwnerOrdinal  *int               `json:"ownerOrdinal"`
	OwnerSymbol   *int               `json:"ownerSymbol"`
	GlobalExports bool               `json:"globalExports"`
	NodeOwners    []int              `json:"nodeOwners"`
	MemberOwners  []int              `json:"memberOwners"`
	ExportOwners  []int              `json:"exportOwners"`
	Entries       []tableEntryRecord `json:"entries"`
}

type nodeDescriptor struct {
	NodeID      int    `json:"nodeId"`
	NodeOrdinal *int   `json:"nodeOrdinal"`
	Kind        int    `json:"kind"`
	KindName    string `json:"kindName"`
	Pos         int    `json:"pos"`
	End         int    `json:"end"`
}

type externalNodeRecord struct {
	ID       int    `json:"id"`
	Kind     int    `json:"kind"`
	KindName string `json:"kindName"`
	Pos      int    `json:"pos"`
	End      int    `json:"end"`
}

type moduleAugmentationRecord struct {
	Node *nodeDescriptor `json:"node"`
	Text string          `json:"text"`
}

type patternAmbientModuleRecord struct {
	PatternText string `json:"patternText"`
	StarIndex   int    `json:"starIndex"`
	Symbol      *int   `json:"symbol"`
}

type repopulateDiagnosticRecord struct {
	Kind            int    `json:"kind"`
	ModuleReference string `json:"moduleReference"`
	Mode            int    `json:"mode"`
	PackageName     string `json:"packageName"`
}

type flowRecord struct {
	ID                int             `json:"id"`
	Flags             uint32          `json:"flags"`
	Node              *nodeDescriptor `json:"node"`
	Antecedent        *int            `json:"antecedent"`
	Antecedents       []*int          `json:"antecedents"`
	SwitchStatement   *nodeDescriptor `json:"switchStatement"`
	ClauseStart       *int            `json:"clauseStart"`
	ClauseEnd         *int            `json:"clauseEnd"`
	ReduceTarget      *int            `json:"reduceTarget"`
	ReduceAntecedents []*int          `json:"reduceAntecedents"`
}

type symbolRecord struct {
	ID               int               `json:"id"`
	Flags            uint32            `json:"flags"`
	CheckFlags       uint32            `json:"checkFlags"`
	Name             string            `json:"name"`
	Declarations     []*nodeDescriptor `json:"declarations"`
	ValueDeclaration *nodeDescriptor   `json:"valueDeclaration"`
	Parent           *int              `json:"parent"`
	Members          *int              `json:"members"`
	Exports          *int              `json:"exports"`
	ExportSymbol     *int              `json:"exportSymbol"`
}

type diagnosticRecord struct {
	Code               int                         `json:"code"`
	Pos                int                         `json:"pos"`
	End                int                         `json:"end"`
	Category           int                         `json:"category"`
	Source             string                      `json:"source"`
	MessageKey         string                      `json:"messageKey"`
	Message            string                      `json:"message"`
	MessageText        string                      `json:"messageText"`
	File               *nodeDescriptor             `json:"file"`
	ReportsUnnecessary bool                        `json:"reportsUnnecessary"`
	ReportsDeprecated  bool                        `json:"reportsDeprecated"`
	SkippedOnNoEmit    bool                        `json:"skippedOnNoEmit"`
	RepopulateInfo     *repopulateDiagnosticRecord `json:"repopulateInfo"`
	MessageArgs        []string                    `json:"messageArgs"`
	MessageChain       []diagnosticRecord          `json:"messageChain"`
	RelatedInformation []diagnosticRecord          `json:"relatedInformation"`
}

type probeResponse struct {
	SchemaVersion           int                          `json:"schemaVersion"`
	ID                      int64                        `json:"id"`
	OK                      bool                         `json:"ok"`
	Stage                   string                       `json:"stage,omitempty"`
	ErrorKind               string                       `json:"errorKind,omitempty"`
	ErrorType               string                       `json:"errorType,omitempty"`
	Message                 string                       `json:"message,omitempty"`
	IsBound                 bool                         `json:"isBound"`
	ScriptKind              int                          `json:"scriptKind,omitempty"`
	SymbolCount             int                          `json:"symbolCount,omitempty"`
	GlobalExports           *int                         `json:"globalExports"`
	SourceSymbol            *int                         `json:"sourceSymbol"`
	SourceLocals            *int                         `json:"sourceLocals"`
	ExternalModuleIndicator *nodeDescriptor              `json:"externalModuleIndicator"`
	CommonJSModuleIndicator *nodeDescriptor              `json:"commonJSModuleIndicator"`
	ModuleAugmentations     []moduleAugmentationRecord   `json:"moduleAugmentations"`
	PatternAmbientModules   []patternAmbientModuleRecord `json:"patternAmbientModules"`
	ExternalNodes           []externalNodeRecord         `json:"externalNodes"`
	Flows                   []flowRecord                 `json:"flows"`
	Nodes                   []nodeRecord                 `json:"nodes"`
	Tables                  []tableRecord                `json:"tables"`
	Symbols                 []symbolRecord               `json:"symbols"`
	BindDiagnostics         []diagnosticRecord           `json:"bindDiagnostics"`
}

func main() {
	if err := run(); err != nil {
		fmt.Fprintln(os.Stderr, "bind-corpus-go-probe:", err)
		os.Exit(2)
	}
}

func run() error {
	reader := bufio.NewReaderSize(os.Stdin, 64*1024)
	writer := bufio.NewWriterSize(os.Stdout, 256*1024)
	for {
		line, readErr := reader.ReadString('\n')
		if readErr != nil && len(line) == 0 {
			if readErr == io.EOF {
				return nil
			}
			return readErr
		}
		line = strings.TrimSuffix(strings.TrimSuffix(line, "\n"), "\r")
		if line != "" {
			id, path, err := parseRequest(line)
			if err != nil {
				return err
			}
			response := bindFile(id, path)
			encoded, err := json.Marshal(response)
			if err != nil {
				return fmt.Errorf("encode response %d: %w", id, err)
			}
			if _, err := writer.Write(encoded); err != nil {
				return err
			}
			if err := writer.WriteByte('\n'); err != nil {
				return err
			}
			if err := writer.Flush(); err != nil {
				return err
			}
		}
		if readErr == io.EOF {
			return nil
		}
		if readErr != nil {
			return readErr
		}
	}
}

func parseRequest(line string) (int64, string, error) {
	tab := strings.IndexByte(line, '\t')
	if tab < 0 {
		return 0, "", fmt.Errorf("malformed request: %q", line)
	}
	id, err := strconv.ParseInt(line[:tab], 10, 64)
	if err != nil {
		return 0, "", fmt.Errorf("invalid request id: %w", err)
	}
	pathBytes, err := base64.StdEncoding.DecodeString(line[tab+1:])
	if err != nil {
		return 0, "", fmt.Errorf("invalid base64 path: %w", err)
	}
	return id, string(pathBytes), nil
}

func bindFile(id int64, path string) (result probeResponse) {
	stage := "io"
	defer func() {
		if recovered := recover(); recovered != nil {
			result = errorResponse(id, stage, "panic", fmt.Sprintf("%T", recovered), fmt.Sprint(recovered))
		}
	}()

	data, err := os.ReadFile(path)
	if err != nil {
		return errorResponse(id, "io", "io", fmt.Sprintf("%T", err), err.Error())
	}

	baseName := filepath.Base(path)
	virtualFileName := "/bind-corpus/" + baseName
	fileName := tspath.RootedFilePathFromNormalized(virtualFileName)
	scriptKind := core.GetScriptKindFromFileName(fileName)
	if scriptKind == core.ScriptKindUnknown {
		return errorResponse(id, "select", "unsupported_script_kind", "", "unsupported script extension for "+baseName)
	}

	opts := ast.SourceFileParseOptions{
		FileName: fileName,
		PathKey:  tspath.CaseSensitive.PathKey(fileName.AsPath()),
	}
	stage = "parse"
	source := parser.ParseSourceFile(opts, string(data), scriptKind)
	stage = "bind"
	binder.BindSourceFile(source)
	stage = "snapshot"
	snapshot := buildSnapshot(source)
	return probeResponse{
		SchemaVersion:           probeSchemaVersion,
		ID:                      id,
		OK:                      true,
		IsBound:                 source.IsBound(),
		ScriptKind:              int(source.ScriptKind),
		SymbolCount:             source.SymbolCount,
		GlobalExports:           snapshot.globalExports,
		SourceSymbol:            snapshot.sourceSymbol,
		SourceLocals:            snapshot.sourceLocals,
		ExternalModuleIndicator: snapshot.externalModuleIndicator,
		CommonJSModuleIndicator: snapshot.commonJSModuleIndicator,
		ModuleAugmentations:     snapshot.moduleAugmentations,
		PatternAmbientModules:   snapshot.patternAmbientModules,
		ExternalNodes:           snapshot.externalNodes,
		Flows:                   snapshot.flows,
		Nodes:                   snapshot.nodes,
		Tables:                  snapshot.tables,
		Symbols:                 snapshot.symbols,
		BindDiagnostics:         snapshot.bindDiagnostics,
	}
}

func errorResponse(id int64, stage, kind, errorType, message string) probeResponse {
	return probeResponse{
		SchemaVersion: probeSchemaVersion,
		ID:            id,
		OK:            false,
		Stage:         stage,
		ErrorKind:     kind,
		ErrorType:     errorType,
		Message:       message,
	}
}

type collectedNode struct {
	Node       *ast.Node
	Depth      int
	ChildIndex int
}

type snapshotData struct {
	globalExports           *int
	sourceSymbol            *int
	sourceLocals            *int
	externalModuleIndicator *nodeDescriptor
	commonJSModuleIndicator *nodeDescriptor
	moduleAugmentations     []moduleAugmentationRecord
	patternAmbientModules   []patternAmbientModuleRecord
	externalNodes           []externalNodeRecord
	flows                   []flowRecord
	nodes                   []nodeRecord
	tables                  []tableRecord
	symbols                 []symbolRecord
	bindDiagnostics         []diagnosticRecord
}

type snapshotBuilder struct {
	source               *ast.SourceFile
	collected            []collectedNode
	nodeOrdinals         map[*ast.Node]int
	externalNodeIDs      map[*ast.Node]int
	externalNodeRefs     []*ast.Node
	externalNodes        []externalNodeRecord
	flowIDs              map[*ast.FlowNode]int
	flowRefs             []*ast.FlowNode
	flows                []flowRecord
	symbolIDs            map[*ast.Symbol]int
	symbolRefs           []*ast.Symbol
	symbols              []symbolRecord
	tableIDs             map[*ast.SymbolMap]int
	tableRefs            []ast.SymbolTable
	tables               []tableRecord
	privateIdentifierIDs map[string]int
	nodes                []nodeRecord
}

func buildSnapshot(source *ast.SourceFile) snapshotData {
	b := &snapshotBuilder{
		source:               source,
		nodeOrdinals:         make(map[*ast.Node]int),
		externalNodeIDs:      make(map[*ast.Node]int),
		externalNodes:        make([]externalNodeRecord, 0),
		flowIDs:              make(map[*ast.FlowNode]int),
		flows:                make([]flowRecord, 0),
		symbolIDs:            make(map[*ast.Symbol]int),
		tableIDs:             make(map[*ast.SymbolMap]int),
		privateIdentifierIDs: make(map[string]int),
		nodes:                make([]nodeRecord, 0),
		tables:               make([]tableRecord, 0),
		symbols:              make([]symbolRecord, 0),
	}

	b.collectNode(source.AsNode(), 0, 0)
	for index := range b.collected {
		b.nodeOrdinals[b.collected[index].Node] = index
	}

	for index := range b.collected {
		item := b.collected[index]
		node := item.Node
		declaration := node.DeclarationData()
		exportable := node.ExportableData()
		localsContainer := node.LocalsContainerData()
		var nextContainer *int
		var nextContainerNode *nodeDescriptor
		var locals *int
		if localsContainer != nil {
			locals = b.internTable(localsContainer.Locals, "locals", intPtr(index), nil)
			if locals != nil {
				b.tables[*locals].NodeOwners = append(b.tables[*locals].NodeOwners, index)
			}
			if localsContainer.NextContainer != nil {
				descriptor := b.describeNode(localsContainer.NextContainer)
				nextContainerNode = &descriptor
				if nextOrdinal, ok := b.nodeOrdinals[localsContainer.NextContainer]; ok {
					nextContainer = intPtr(nextOrdinal)
				} else {
					nextContainer = intPtr(-1)
				}
			}
		}

		var flowNodeSlot bool
		var flowNode *int
		if flowData := node.FlowNodeData(); flowData != nil {
			flowNodeSlot = true
			flowNode = b.internFlow(flowData.FlowNode)
		}
		var endFlowNodeSlot bool
		var endFlowNode *int
		if bodyData := node.BodyData(); bodyData != nil {
			endFlowNodeSlot = true
			endFlowNode = b.internFlow(bodyData.EndFlowNode)
		}
		var returnFlowNodeSlot bool
		var returnFlowNode *int
		switch node.Kind {
		case ast.KindConstructor:
			returnFlowNodeSlot = true
			returnFlowNode = b.internFlow(node.AsConstructorDeclaration().ReturnFlowNode)
		case ast.KindFunctionDeclaration:
			returnFlowNodeSlot = true
			returnFlowNode = b.internFlow(node.AsFunctionDeclaration().ReturnFlowNode)
		case ast.KindFunctionExpression:
			returnFlowNodeSlot = true
			returnFlowNode = b.internFlow(node.AsFunctionExpression().ReturnFlowNode)
		case ast.KindClassStaticBlockDeclaration:
			returnFlowNodeSlot = true
			returnFlowNode = b.internFlow(node.AsClassStaticBlockDeclaration().ReturnFlowNode)
		}
		var fallthroughFlowNodeSlot bool
		var fallthroughFlowNode *int
		if clauseData := node.CaseOrDefaultClauseData(); clauseData != nil {
			fallthroughFlowNodeSlot = true
			fallthroughFlowNode = b.internFlow(clauseData.FallthroughFlowNode)
		}

		var symbol *ast.Symbol
		if declaration != nil {
			symbol = declaration.Symbol
		}
		var localSymbol *ast.Symbol
		if exportable != nil {
			localSymbol = exportable.LocalSymbol
		}
		b.nodes = append(b.nodes, nodeRecord{
			Ordinal:                 index,
			Depth:                   item.Depth,
			ChildIndex:              item.ChildIndex,
			Kind:                    int(node.Kind),
			KindName:                node.KindString(),
			Pos:                     node.Pos(),
			End:                     node.End(),
			Flags:                   uint32(node.Flags),
			DeclarationSlot:         declaration != nil,
			ExportableSlot:          exportable != nil,
			LocalsSlot:              localsContainer != nil,
			Symbol:                  b.internSymbol(symbol),
			LocalSymbol:             b.internSymbol(localSymbol),
			Locals:                  locals,
			NextContainer:           nextContainer,
			NextContainerNode:       nextContainerNode,
			FlowNodeSlot:            flowNodeSlot,
			FlowNode:                flowNode,
			EndFlowNodeSlot:         endFlowNodeSlot,
			EndFlowNode:             endFlowNode,
			ReturnFlowNodeSlot:      returnFlowNodeSlot,
			ReturnFlowNode:          returnFlowNode,
			FallthroughFlowNodeSlot: fallthroughFlowNodeSlot,
			FallthroughFlowNode:     fallthroughFlowNode,
		})
	}

	var sourceSymbol, sourceLocals *int
	if len(b.nodes) > 0 {
		sourceSymbol = cloneIntPtr(b.nodes[0].Symbol)
		sourceLocals = cloneIntPtr(b.nodes[0].Locals)
	}

	var externalModuleIndicator *nodeDescriptor
	if source.ExternalModuleIndicator != nil {
		descriptor := b.describeNode(source.ExternalModuleIndicator)
		externalModuleIndicator = &descriptor
	}
	var commonJSModuleIndicator *nodeDescriptor
	if source.CommonJSModuleIndicator != nil {
		descriptor := b.describeNode(source.CommonJSModuleIndicator)
		commonJSModuleIndicator = &descriptor
	}
	var moduleAugmentations []moduleAugmentationRecord
	if source.ModuleAugmentations != nil {
		moduleAugmentations = make([]moduleAugmentationRecord, 0, len(source.ModuleAugmentations))
		for _, augmentation := range source.ModuleAugmentations {
			if augmentation == nil {
				moduleAugmentations = append(moduleAugmentations, moduleAugmentationRecord{})
				continue
			}
			descriptor := b.describeNode(augmentation)
			moduleAugmentations = append(moduleAugmentations, moduleAugmentationRecord{
				Node: &descriptor,
				Text: augmentation.Text(),
			})
		}
	}
	var patternAmbientModules []patternAmbientModuleRecord
	if source.PatternAmbientModules != nil {
		patternAmbientModules = make([]patternAmbientModuleRecord, 0, len(source.PatternAmbientModules))
		for _, module := range source.PatternAmbientModules {
			if module == nil {
				patternAmbientModules = append(patternAmbientModules, patternAmbientModuleRecord{})
				continue
			}
			patternAmbientModules = append(patternAmbientModules, patternAmbientModuleRecord{
				PatternText: module.Pattern.Text,
				StarIndex:   module.Pattern.StarIndex,
				Symbol:      b.internSymbol(module.Symbol),
			})
		}
	}

	globalExports := b.internTable(source.GlobalExports, "global-exports", intPtr(0), nil)
	if globalExports != nil {
		b.tables[*globalExports].GlobalExports = true
	}

	symbolIndex := 0
	tableIndex := 0
	for symbolIndex < len(b.symbols) || tableIndex < len(b.tables) {
		for symbolIndex < len(b.symbols) {
			b.fillSymbol(symbolIndex)
			symbolIndex++
		}
		for tableIndex < len(b.tables) {
			b.fillTable(tableIndex)
			tableIndex++
		}
	}
	flowIndex := 0
	for flowIndex < len(b.flows) {
		b.fillFlow(flowIndex)
		flowIndex++
	}

	diagnostics := make([]diagnosticRecord, 0)
	for _, item := range source.BindDiagnostics() {
		if item != nil {
			diagnostics = append(diagnostics, b.describeDiagnostic(item))
		}
	}

	return snapshotData{
		globalExports:           globalExports,
		sourceSymbol:            sourceSymbol,
		sourceLocals:            sourceLocals,
		externalModuleIndicator: externalModuleIndicator,
		commonJSModuleIndicator: commonJSModuleIndicator,
		moduleAugmentations:     moduleAugmentations,
		patternAmbientModules:   patternAmbientModules,
		externalNodes:           b.externalNodes,
		flows:                   b.flows,
		nodes:                   b.nodes,
		tables:                  b.tables,
		symbols:                 b.symbols,
		bindDiagnostics:         diagnostics,
	}
}

func (b *snapshotBuilder) collectNode(node *ast.Node, depth, childIndex int) {
	b.collected = append(b.collected, collectedNode{Node: node, Depth: depth, ChildIndex: childIndex})
	childOrdinal := 0
	node.ForEachChild(func(child *ast.Node) bool {
		b.collectNode(child, depth+1, childOrdinal)
		childOrdinal++
		return false
	})
}

func (b *snapshotBuilder) internSymbol(symbol *ast.Symbol) *int {
	if symbol == nil {
		return nil
	}
	if id, ok := b.symbolIDs[symbol]; ok {
		return intPtr(id)
	}
	id := len(b.symbols)
	b.symbolIDs[symbol] = id
	b.symbolRefs = append(b.symbolRefs, symbol)
	b.symbols = append(b.symbols, symbolRecord{ID: id})
	return intPtr(id)
}

func (b *snapshotBuilder) internTable(table ast.SymbolTable, ownerKind string, ownerOrdinal, ownerSymbol *int) *int {
	if table == nil {
		return nil
	}
	if id, ok := b.tableIDs[table]; ok {
		return intPtr(id)
	}
	id := len(b.tables)
	b.tableIDs[table] = id
	b.tableRefs = append(b.tableRefs, table)
	ownerOrdinalCopy := cloneIntPtr(ownerOrdinal)
	ownerSymbolCopy := cloneIntPtr(ownerSymbol)
	b.tables = append(b.tables, tableRecord{
		ID:           id,
		OwnerKind:    ownerKind,
		OwnerOrdinal: ownerOrdinalCopy,
		OwnerSymbol:  ownerSymbolCopy,
		NodeOwners:   make([]int, 0),
		MemberOwners: make([]int, 0),
		ExportOwners: make([]int, 0),
		Entries:      make([]tableEntryRecord, 0),
	})
	return intPtr(id)
}

func (b *snapshotBuilder) internFlow(flow *ast.FlowNode) *int {
	if flow == nil {
		return nil
	}
	if id, ok := b.flowIDs[flow]; ok {
		return intPtr(id)
	}
	id := len(b.flows)
	b.flowIDs[flow] = id
	b.flowRefs = append(b.flowRefs, flow)
	b.flows = append(b.flows, flowRecord{ID: id})
	return intPtr(id)
}

func (b *snapshotBuilder) internFlowList(list *ast.FlowList) []*int {
	if list == nil {
		return nil
	}
	result := make([]*int, 0)
	for list != nil {
		result = append(result, b.internFlow(list.Flow))
		list = list.Next
	}
	return result
}

func (b *snapshotBuilder) fillFlow(index int) {
	flow := b.flowRefs[index]
	record := flowRecord{
		ID:    index,
		Flags: uint32(flow.Flags),
	}
	if flow.Node != nil {
		descriptor := b.describeNode(flow.Node)
		record.Node = &descriptor
	}
	record.Antecedent = b.internFlow(flow.Antecedent)
	record.Antecedents = b.internFlowList(flow.Antecedents)
	if flow.Node != nil && flow.Flags&ast.FlowFlagsSwitchClause != 0 {
		data := flow.Node.AsFlowSwitchClauseData()
		if data.SwitchStatement != nil {
			descriptor := b.describeNode(data.SwitchStatement)
			record.SwitchStatement = &descriptor
		}
		start := int(data.ClauseStart)
		end := int(data.ClauseEnd)
		record.ClauseStart = &start
		record.ClauseEnd = &end
	}
	if flow.Node != nil && flow.Flags&ast.FlowFlagsReduceLabel != 0 {
		data := flow.Node.AsFlowReduceLabelData()
		record.ReduceTarget = b.internFlow(data.Target)
		record.ReduceAntecedents = b.internFlowList(data.Antecedents)
	}
	b.flows[index] = record
}

func (b *snapshotBuilder) fillSymbol(index int) {
	symbol := b.symbolRefs[index]
	record := symbolRecord{ID: index}
	record.Flags = uint32(symbol.Flags())
	record.CheckFlags = uint32(symbol.CheckFlags())
	record.Name = b.normalizeName(symbol.Name())
	if rawDeclarations := symbol.Declarations(); rawDeclarations != nil {
		record.Declarations = make([]*nodeDescriptor, 0, len(rawDeclarations))
		for _, declaration := range rawDeclarations {
			if declaration == nil {
				record.Declarations = append(record.Declarations, nil)
			} else {
				descriptor := b.describeNode(declaration)
				record.Declarations = append(record.Declarations, &descriptor)
			}
		}
	}
	if valueDeclaration := symbol.ValueDeclaration(); valueDeclaration != nil {
		descriptor := b.describeNode(valueDeclaration)
		record.ValueDeclaration = &descriptor
	}
	record.Parent = b.internSymbol(symbol.Parent())
	record.Members = b.internTable(symbol.Members(), "members", nil, intPtr(index))
	if record.Members != nil {
		b.tables[*record.Members].MemberOwners = append(b.tables[*record.Members].MemberOwners, index)
	}
	record.Exports = b.internTable(symbol.Exports(), "exports", nil, intPtr(index))
	if record.Exports != nil {
		b.tables[*record.Exports].ExportOwners = append(b.tables[*record.Exports].ExportOwners, index)
	}
	record.ExportSymbol = b.internSymbol(symbol.ExportSymbol())
	b.symbols[index] = record
}

func (b *snapshotBuilder) fillTable(index int) {
	table := b.tableRefs[index]
	record := b.tables[index]
	entries := make([]tableEntryRecord, 0, table.Len())
	for i := 0; i < table.Len(); i++ {
		key := b.normalizeName(table.KeyAt(i))
		symbol := b.internSymbol(table.SymbolAt(i))
		entries = append(entries, tableEntryRecord{Key: key, Symbol: symbol})
	}
	record.Entries = entries
	b.tables[index] = record
}

func (b *snapshotBuilder) describeNode(node *ast.Node) nodeDescriptor {
	nodeID := 0
	var ordinal *int
	if value, ok := b.nodeOrdinals[node]; ok {
		ordinal = intPtr(value)
		nodeID = value
	} else {
		value, ok := b.externalNodeIDs[node]
		if !ok {
			value = len(b.collected) + len(b.externalNodeRefs)
			b.externalNodeIDs[node] = value
			b.externalNodeRefs = append(b.externalNodeRefs, node)
			b.externalNodes = append(b.externalNodes, externalNodeRecord{
				ID:       value,
				Kind:     int(node.Kind),
				KindName: node.KindString(),
				Pos:      node.Pos(),
				End:      node.End(),
			})
		}
		nodeID = value
	}
	return nodeDescriptor{
		NodeID:      nodeID,
		NodeOrdinal: ordinal,
		Kind:        int(node.Kind),
		KindName:    node.KindString(),
		Pos:         node.Pos(),
		End:         node.End(),
	}
}

func (b *snapshotBuilder) normalizeName(rawName string) string {
	name := ast.EscapeAllInternalSymbolNames(rawName)
	if !strings.HasPrefix(name, "__#") {
		return name
	}
	at := strings.IndexByte(name[3:], '@')
	if at <= 0 {
		return name
	}
	at += 3
	for i := 3; i < at; i++ {
		if name[i] < '0' || name[i] > '9' {
			return name
		}
	}
	runtimeID := name[3:at]
	stableID, ok := b.privateIdentifierIDs[runtimeID]
	if !ok {
		stableID = len(b.privateIdentifierIDs)
		b.privateIdentifierIDs[runtimeID] = stableID
	}
	return "__#p" + strconv.Itoa(stableID) + name[at:]
}

func (b *snapshotBuilder) describeDiagnostic(item *ast.Diagnostic) diagnosticRecord {
	args := make([]string, 0)
	if rawArgs := item.MessageArgs(); rawArgs != nil {
		args = append(args, rawArgs...)
	}
	chain := make([]diagnosticRecord, 0)
	for _, entry := range item.MessageChain() {
		if entry != nil {
			chain = append(chain, b.describeDiagnostic(entry))
		}
	}
	related := make([]diagnosticRecord, 0)
	for _, entry := range item.RelatedInformation() {
		if entry != nil {
			related = append(related, b.describeDiagnostic(entry))
		}
	}
	var file *nodeDescriptor
	if item.File() != nil {
		descriptor := b.describeNode(item.File().AsNode())
		file = &descriptor
	}
	var repopulateInfo *repopulateDiagnosticRecord
	if item.RepopulateInfo() != nil {
		info := item.RepopulateInfo()
		repopulateInfo = &repopulateDiagnosticRecord{
			Kind:            int(info.Kind),
			ModuleReference: info.ModuleReference,
			Mode:            int(info.Mode),
			PackageName:     info.PackageName,
		}
	}
	return diagnosticRecord{
		Code:               int(item.Code()),
		Pos:                item.Pos(),
		End:                item.End(),
		Category:           int(item.Category()),
		Source:             item.Source(),
		MessageKey:         string(item.MessageKey()),
		Message:            item.String(),
		MessageText:        item.MessageText(),
		File:               file,
		ReportsUnnecessary: item.ReportsUnnecessary(),
		ReportsDeprecated:  item.ReportsDeprecated(),
		SkippedOnNoEmit:    item.SkippedOnNoEmit(),
		RepopulateInfo:     repopulateInfo,
		MessageArgs:        args,
		MessageChain:       chain,
		RelatedInformation: related,
	}
}

func intPtr(value int) *int {
	return &value
}

func cloneIntPtr(value *int) *int {
	if value == nil {
		return nil
	}
	return intPtr(*value)
}
