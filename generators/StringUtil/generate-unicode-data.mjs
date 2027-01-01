#!/usr/bin/env node

// Derived from microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// internal/stringutil/_scripts/generate-unicode-data.mts.
// Modifications for TypeScriptCS: translate the pinned Go Unicode tables to C#.
// Licensed under the Apache License, Version 2.0.

import { mkdirSync, readFileSync, writeFileSync } from "node:fs";
import { dirname, resolve } from "node:path";

const UNICODE_VERSION = "15.1.0";
const UPSTREAM_VERSION = "7.1.2";
const UPSTREAM_COMMIT = "715a8bf8d11b6ffac48be74167ea8caefa09e7a7";

function parseArgs(argv) {
    const options = { target: "all" };
    for (let i = 0; i < argv.length; i++) {
        const arg = argv[i];
        if (arg === "--source" || arg === "--out" || arg === "--target") {
            const value = argv[++i];
            if (value === undefined) {
                throw new Error(`Missing value for ${arg}`);
            }
            options[arg.slice(2)] = value;
        }
        else {
            throw new Error(`Unknown argument: ${arg}`);
        }
    }
    if (options.source === undefined || options.out === undefined) {
        throw new Error("Usage: generate-unicode-data.mjs --source <go-dir> --out <csharp-dir> [--target all|identifier|case]");
    }
    if (!["all", "identifier", "case"].includes(options.target)) {
        throw new Error(`Unsupported target: ${options.target}`);
    }
    return options;
}

function parseRangeTable(source, name) {
    const startMarker = `var ${name} = &unicode.RangeTable{`;
    const start = source.indexOf(startMarker);
    if (start < 0) {
        throw new Error(`Range table not found: ${name}`);
    }
    const end = source.indexOf("\n}", start);
    if (end < 0) {
        throw new Error(`Unterminated range table: ${name}`);
    }
    const block = source.slice(start, end);
    const r32Marker = "R32: []unicode.Range32{";
    const r32Index = block.indexOf(r32Marker);
    if (r32Index < 0) {
        throw new Error(`R32 section not found in ${name}`);
    }
    const r16Block = block.slice(block.indexOf("R16:"), r32Index);
    const r32Block = block.slice(r32Index, block.indexOf("LatinOffset:"));
    const latinMatch = /LatinOffset:\s*(\d+)/.exec(block);
    if (latinMatch === null) {
        throw new Error(`LatinOffset not found in ${name}`);
    }

    const readRanges = (text) => {
        const ranges = [];
        const pattern = /^\s*\{0x([0-9A-Fa-f]+),\s*0x([0-9A-Fa-f]+),\s*(\d+)\},$/gm;
        let match;
        while ((match = pattern.exec(text)) !== null) {
            ranges.push({
                lo: Number.parseInt(match[1], 16),
                hi: Number.parseInt(match[2], 16),
                stride: Number.parseInt(match[3], 10),
            });
        }
        if (ranges.length === 0) {
            throw new Error(`No ranges parsed for ${name}`);
        }
        return ranges;
    };

    const r16 = readRanges(r16Block);
    const r32 = readRanges(r32Block);
    const latinOffset = Number.parseInt(latinMatch[1], 10);
    validateRanges(name, r16, r32, latinOffset);
    return { r16, r32, latinOffset };
}

function validateRanges(name, r16, r32, latinOffset) {
    if (!Number.isInteger(latinOffset) || latinOffset < 0 || latinOffset > r16.length) {
        throw new Error(`Invalid LatinOffset in ${name}: ${latinOffset}`);
    }
    const validate = (ranges, min, max) => {
        let previousHi = -1;
        for (const range of ranges) {
            if (!Number.isInteger(range.lo) || !Number.isInteger(range.hi) || !Number.isInteger(range.stride) ||
                range.lo < min || range.hi > max || range.lo > range.hi || range.stride <= 0) {
                throw new Error(`Invalid range in ${name}: ${JSON.stringify(range)}`);
            }
            if (range.lo <= previousHi) {
                throw new Error(`Overlapping or unsorted range in ${name}: ${JSON.stringify(range)}`);
            }
            previousHi = range.hi;
        }
    };
    validate(r16, 0, 0xFFFF);
    validate(r32, 0x10000, 0x10FFFF);
    for (let i = 0; i < latinOffset; i++) {
        if (r16[i].hi > 0xFF) {
            throw new Error(`LatinOffset points past Latin-1 in ${name}`);
        }
    }
    if (latinOffset < r16.length && r16[latinOffset].hi <= 0xFF) {
        throw new Error(`LatinOffset stops before the last Latin-1 range in ${name}`);
    }
}

function parseSpecialCasing(source) {
    const startMarker = "var specialCasingMappings = map[rune]specialCasingMapping{";
    const start = source.indexOf(startMarker);
    if (start < 0) {
        throw new Error("specialCasingMappings not found");
    }
    const end = source.indexOf("\n}", start);
    if (end < 0) {
        throw new Error("Unterminated specialCasingMappings");
    }
    const block = source.slice(start + startMarker.length, end);
    const pattern = /^\s*0x([0-9A-Fa-f]+):\s+\{lower: "((?:[^"\\]|\\.)*)", upper: "((?:[^"\\]|\\.)*)",(?: conditionalLower: "((?:[^"\\]|\\.)*)",)? condition: specialCasingCondition(None|FinalSigma)\},$/gm;
    const entries = [];
    let match;
    let previousCodePoint = -1;
    while ((match = pattern.exec(block)) !== null) {
        const codePoint = Number.parseInt(match[1], 16);
        if (codePoint <= previousCodePoint || codePoint > 0x10FFFF || (codePoint >= 0xD800 && codePoint <= 0xDFFF)) {
            throw new Error(`Invalid or unsorted casing code point: 0x${match[1]}`);
        }
        previousCodePoint = codePoint;
        const lower = match[2];
        const upper = match[3];
        const conditionalLower = match[4] ?? "";
        const condition = match[5];
        for (const value of [lower, upper, conditionalLower]) {
            if (!/^(?:\\u[0-9A-Fa-f]{4}|\\U[0-9A-Fa-f]{8})*$/.test(value)) {
                throw new Error(`Unexpected Go string escape at 0x${match[1]}: ${value}`);
            }
        }
        if (condition === "FinalSigma" && conditionalLower.length === 0) {
            throw new Error(`Missing FinalSigma mapping at 0x${match[1]}`);
        }
        entries.push({ codePoint, lower, upper, conditionalLower, condition });
    }
    if (entries.length === 0) {
        throw new Error("No special casing entries parsed");
    }
    return entries;
}

function header(upstreamFile) {
    return [
        "// <auto-generated>",
        `// Generated by generators/StringUtil/generate-unicode-data.mjs from ${upstreamFile}.`,
        `// Derived from microsoft/TypeScript v${UPSTREAM_VERSION} (${UPSTREAM_COMMIT}) and`,
        `// @unicode/unicode-${UNICODE_VERSION} (Unicode ${UNICODE_VERSION}).`,
        "// Modifications for TypeScriptCS: C# table layout and member naming.",
        "// Licensed under the Apache License, Version 2.0.",
        "// </auto-generated>",
    ].join("\n");
}

function renderRangeTable(name, table) {
    const r16 = table.r16.map(range =>
        `        new UnicodeRange16((ushort)0x${range.lo.toString(16).toUpperCase().padStart(4, "0")}, (ushort)0x${range.hi.toString(16).toUpperCase().padStart(4, "0")}, (ushort)${range.stride}),`,
    ).join("\n");
    const r32 = table.r32.map(range =>
        `        new UnicodeRange32(0x${range.lo.toString(16).toUpperCase().padStart(8, "0")}U, 0x${range.hi.toString(16).toUpperCase().padStart(8, "0")}U, ${range.stride}U),`,
    ).join("\n");
    const tableLines = table.r32.length > 0
        ? [
            `\n    private static readonly UnicodeRange32[] ${name}R32 = new UnicodeRange32[]`,
            "    {",
            r32,
            "    };",
        ]
        : [`\n    private static readonly UnicodeRange32[] ${name}R32 = Array.Empty<UnicodeRange32>();`];
    return [
        `\n    private static readonly UnicodeRange16[] ${name}R16 = new UnicodeRange16[]`,
        "    {",
        r16,
        "    };",
        ...tableLines,
        `\n    private static readonly UnicodeRangeTable ${name} = new UnicodeRangeTable(${name}R16, ${name}R32, ${table.latinOffset});`,
    ].join("\n");
}

function renderIdentifierFile(source) {
    const start = parseRangeTable(source, "unicodeESNextIdentifierStart");
    const part = parseRangeTable(source, "unicodeESNextIdentifierPart");
    return [
        header("internal/stringutil/identifier_parts_generated.go"),
        "",
        "namespace TypeScriptCS.StringUtil;",
        "",
        "internal static partial class StringUtil",
        "{",
        "    // unicodeESNextIdentifierStart corresponds to ID_Start and Other_ID_Start.",
        "    // unicodeESNextIdentifierPart corresponds to ID_Continue, Other_ID_Continue,",
        "    // plus ID_Start and Other_ID_Start.",
        renderRangeTable("UnicodeESNextIdentifierStart", start),
        renderRangeTable("UnicodeESNextIdentifierPart", part),
        "}",
        "",
    ].join("\n");
}

function renderCaseFile(source) {
    const entries = parseSpecialCasing(source);
    const cased = parseRangeTable(source, "unicodeCasedRanges");
    const ignorable = parseRangeTable(source, "unicodeCaseIgnorableRanges");
    const mappings = entries.map(entry => {
        const conditional = entry.conditionalLower.length === 0 ? "string.Empty" : `"${entry.conditionalLower}"`;
        return `        [0x${entry.codePoint.toString(16).toUpperCase().padStart(4, "0")}] = new SpecialCasingMapping("${entry.lower}", "${entry.upper}", ${conditional}, SpecialCasingCondition.${entry.condition}),`;
    }).join("\n");
    return [
        header("internal/stringutil/js_case_generated.go"),
        "",
        "using System.Collections.Generic;",
        "",
        "namespace TypeScriptCS.StringUtil;",
        "",
        "internal static partial class StringUtil",
        "{",
        "    private enum SpecialCasingCondition : byte",
        "    {",
        "        None = 0,",
        "        FinalSigma = 1,",
        "    }",
        "",
        "    private readonly struct SpecialCasingMapping",
        "    {",
        "        public readonly string Lower;",
        "        public readonly string Upper;",
        "        public readonly string ConditionalLower;",
        "        public readonly SpecialCasingCondition Condition;",
        "",
        "        public SpecialCasingMapping(string lower, string upper, string conditionalLower, SpecialCasingCondition condition)",
        "        {",
        "            Lower = lower;",
        "            Upper = upper;",
        "            ConditionalLower = conditionalLower;",
        "            Condition = condition;",
        "        }",
        "    }",
        "",
        "    // Locale-insensitive mappings for ECMAScript default casing, pinned to Unicode 15.1.0.",
        "    private static readonly Dictionary<int, SpecialCasingMapping> SpecialCasingMappings = new Dictionary<int, SpecialCasingMapping>",
        "    {",
        mappings,
        "    };",
        renderRangeTable("UnicodeCasedRanges", cased),
        renderRangeTable("UnicodeCaseIgnorableRanges", ignorable),
        "}",
        "",
    ].join("\n");
}

function main() {
    const options = parseArgs(process.argv.slice(2));
    const sourceDir = resolve(options.source);
    const outDir = resolve(options.out);
    mkdirSync(outDir, { recursive: true });

    if (options.target === "all" || options.target === "identifier") {
        const source = readFileSync(resolve(sourceDir, "identifier_parts_generated.go"), "utf8");
        const output = renderIdentifierFile(source);
        writeFileSync(resolve(outDir, "IdentifierParts.Generated.cs"), output, "utf8");
        process.stdout.write(`Generated IdentifierParts.Generated.cs (${UNICODE_VERSION})\n`);
    }

    if (options.target === "all" || options.target === "case") {
        const source = readFileSync(resolve(sourceDir, "js_case_generated.go"), "utf8");
        const output = renderCaseFile(source);
        writeFileSync(resolve(outDir, "JsCase.Generated.cs"), output, "utf8");
        process.stdout.write(`Generated JsCase.Generated.cs (${UNICODE_VERSION})\n`);
    }
}

main();
