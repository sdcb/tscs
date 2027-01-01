// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/jsnum/jsnum.go and pseudobigint.go.
// Apache-2.0 modifications: offline Go oracle for exponentiation and pseudo-BigInt parsing.

package main

import (
	"bufio"
	"encoding/base64"
	"fmt"
	"math"
	"math/big"
	"os"
	"strconv"
	"strings"
)

func exponentiate(base, exponent float64) float64 {
	if (base == 1 || base == -1) && math.IsInf(exponent, 0) {
		return math.NaN()
	}
	if base == 1 && math.IsNaN(exponent) {
		return math.NaN()
	}
	if base >= math.MinInt64 && base < 0x1p63 && base == math.Trunc(base) &&
		exponent >= 0 && exponent < 0x1p63 && exponent == math.Trunc(exponent) && !math.IsInf(exponent, 0) {
		magnitude := exponent * math.Log2(math.Abs(base))
		if magnitude > 53 && magnitude <= math.Log2(math.MaxFloat64) {
			value := new(big.Int).Exp(big.NewInt(int64(base)), big.NewInt(int64(exponent)), nil)
			result, _ := new(big.Float).SetPrec(256).SetInt(value).Float64()
			return result
		}
	}
	return math.Pow(base, exponent)
}

func parsePseudoBigInt(stringValue string) string {
	stringValue = strings.TrimSuffix(stringValue, "n")
	var second byte
	if len(stringValue) > 1 {
		second = stringValue[1]
	}
	switch second {
	case 'b', 'B', 'o', 'O', 'x', 'X':
	default:
		stringValue = strings.TrimLeft(stringValue, "0")
		if stringValue == "" {
			return "0"
		}
		return stringValue
	}
	value, ok := new(big.Int).SetString(stringValue, 0)
	if !ok {
		panic(fmt.Sprintf("Failed to parse big int: %q", stringValue))
	}
	return value.String()
}

func main() {
	in := bufio.NewScanner(os.Stdin)
	in.Buffer(make([]byte, 64*1024), 4*1024*1024)
	out := bufio.NewWriter(os.Stdout)
	defer out.Flush()
	for in.Scan() {
		kind, payload, ok := strings.Cut(in.Text(), " ")
		if !ok {
			panic("malformed oracle input")
		}
		switch kind {
		case "p":
			parts := strings.Fields(payload)
			baseBits, err := strconv.ParseUint(parts[0], 16, 64)
			if err != nil {
				panic(err)
			}
			exponentBits, err := strconv.ParseUint(parts[1], 16, 64)
			if err != nil {
				panic(err)
			}
			result := exponentiate(math.Float64frombits(baseBits), math.Float64frombits(exponentBits))
			fmt.Fprintf(out, "%016x\n", math.Float64bits(result))
		case "b":
			raw, err := base64.StdEncoding.DecodeString(payload)
			if err != nil {
				panic(err)
			}
			result := "ERR"
			func() {
				defer func() {
					if recover() != nil {
						result = "ERR"
					}
				}()
				parsed := parsePseudoBigInt(string(raw))
				result = "OK " + base64.StdEncoding.EncodeToString([]byte(parsed))
			}()
			fmt.Fprintln(out, result)
		default:
			panic("unknown oracle command")
		}
	}
	if err := in.Err(); err != nil {
		panic(err)
	}
}
