// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/semver.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: interactive Go oracle exposing the upstream package's observable behavior.

package main

import (
	"bufio"
	"encoding/json"
	"fmt"
	"os"
	"runtime"
	"strconv"
	"unicode"

	"github.com/microsoft/TypeScript/tsc/internal/semver"
)

type request struct {
	Op       string    `json:"op"`
	Text     string    `json:"text"`
	Left     *string   `json:"left"`
	Right    *string   `json:"right"`
	Versions []*string `json:"versions"`
}

type header struct {
	Magic     string `json:"magic"`
	GoVersion string `json:"goVersion"`
}

type response struct {
	Value           string  `json:"value,omitempty"`
	OK              bool    `json:"ok"`
	ErrorKind       string  `json:"errorKind,omitempty"`
	ErrorMessage    string  `json:"errorMessage,omitempty"`
	Comparison      *int    `json:"comparison,omitempty"`
	Tests           []bool  `json:"tests,omitempty"`
	Panic           *string `json:"panic,omitempty"`
	PrereleaseRunes []int   `json:"prereleaseRunes,omitempty"`
	BuildRunes      []int   `json:"buildRunes,omitempty"`
	TrimSpaceRunes  []int   `json:"trimSpaceRunes,omitempty"`
}

func main() {
	encoder := json.NewEncoder(os.Stdout)
	if err := encoder.Encode(header{Magic: "SEM1", GoVersion: runtime.Version()}); err != nil {
		fmt.Fprintln(os.Stderr, err)
		os.Exit(1)
	}

	scanner := bufio.NewScanner(os.Stdin)
	scanner.Buffer(make([]byte, 64*1024), 16*1024*1024)
	for scanner.Scan() {
		var req request
		if err := json.Unmarshal(scanner.Bytes(), &req); err != nil {
			fmt.Fprintln(os.Stderr, err)
			os.Exit(1)
		}

		result := handle(req)
		if err := encoder.Encode(result); err != nil {
			fmt.Fprintln(os.Stderr, err)
			os.Exit(1)
		}
	}
	if err := scanner.Err(); err != nil {
		fmt.Fprintln(os.Stderr, err)
		os.Exit(1)
	}
}

func handle(req request) response {
	switch req.Op {
	case "parse":
		version, err := semver.TryParseVersion(req.Text)
		return errorResponse(version.String(), err)

	case "must_parse":
		value, panicText := mustParse(req.Text)
		if panicText != nil {
			return response{OK: false, Panic: panicText}
		}
		return response{OK: true, Value: value, ErrorKind: "none"}

	case "compare":
		leftVersion, leftErr := parseOptional(req.Left)
		if leftErr != nil {
			return errorResponse("", leftErr)
		}
		rightVersion, rightErr := parseOptional(req.Right)
		if rightErr != nil {
			return errorResponse("", rightErr)
		}
		comparison := leftVersion.Compare(rightVersion)
		return response{OK: true, Comparison: &comparison}

	case "range":
		versionRange, ok := semver.TryParseVersionRange(req.Text)
		result := response{Value: versionRange.String(), OK: ok, ErrorKind: "none"}
		result.Tests = make([]bool, len(req.Versions))
		for i, versionText := range req.Versions {
			version, err := parseOptional(versionText)
			if err != nil {
				return errorResponse(versionRange.String(), err)
			}
			result.Tests[i] = versionRange.Test(version)
		}
		return result

	case "fold_sweep":
		return foldSweep()

	case "space_sweep":
		return spaceSweep()

	default:
		return response{OK: false, ErrorKind: "oracle", ErrorMessage: "unknown operation: " + req.Op}
	}
}

func foldSweep() response {
	prereleaseRunes := make([]int, 0, 4)
	buildRunes := make([]int, 0, 4)
	for r := rune(0x80); r <= unicode.MaxRune; r++ {
		if r >= 0xD800 && r <= 0xDFFF {
			continue
		}
		s := string(r)
		if _, err := semver.TryParseVersion("1.2.3-" + s); err == nil {
			prereleaseRunes = append(prereleaseRunes, int(r))
		}
		if _, err := semver.TryParseVersion("1.2.3+" + s); err == nil {
			buildRunes = append(buildRunes, int(r))
		}
	}
	return response{
		OK:              true,
		ErrorKind:       "none",
		PrereleaseRunes: prereleaseRunes,
		BuildRunes:      buildRunes,
	}
}

func spaceSweep() response {
	trimmedRunes := make([]int, 0, 32)
	for r := rune(0); r <= unicode.MaxRune; r++ {
		if r >= 0xD800 && r <= 0xDFFF {
			continue
		}
		s := string(r)
		if _, ok := semver.TryParseVersionRange(s + "1.2.3" + s); ok {
			trimmedRunes = append(trimmedRunes, int(r))
		}
	}
	return response{
		OK:             true,
		ErrorKind:      "none",
		TrimSpaceRunes: trimmedRunes,
	}
}

func parseOptional(text *string) (*semver.Version, error) {
	if text == nil {
		return nil, nil
	}
	version, err := semver.TryParseVersion(*text)
	if err != nil {
		return nil, err
	}
	return &version, nil
}

func mustParse(text string) (value string, panicText *string) {
	defer func() {
		if recovered := recover(); recovered != nil {
			message := fmt.Sprint(recovered)
			panicText = &message
		}
	}()
	version := semver.MustParse(text)
	return version.String(), nil
}

func errorResponse(value string, err error) response {
	if err == nil {
		return response{OK: true, Value: value, ErrorKind: "none"}
	}
	return response{OK: false, Value: value, ErrorKind: errorKind(err), ErrorMessage: err.Error()}
}

func errorKind(err error) string {
	switch typedError := err.(type) {
	case *semver.SemverParseError:
		return "semver"
	case *strconv.NumError:
		if typedError.Err == strconv.ErrRange {
			return "range"
		}
		return "syntax"
	default:
		return fmt.Sprintf("other:%T", err)
	}
}
