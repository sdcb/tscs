# Third-party notices

## Microsoft TypeScript v7.1.2 (Go compiler)

This repository is an independent C# migration of the Go compiler sources under
`tsc/internal` from `microsoft/TypeScript`:

- Version: `v7.1.2`
- Commit: `715a8bf8d11b6ffac48be74167ea8caefa09e7a7`
- Source module: `github.com/microsoft/TypeScript/tsc`
- License: Apache License 2.0

The root `LICENSE` reproduces the upstream `LICENSE.txt` verbatim and is identical to
the upstream `tsc/LICENSE`. The root `NOTICE.txt` reproduces the upstream `NOTICE.txt`
verbatim. Both notices are retained in source distributions and included in the NuGet
packages together with this file.

TypeScript and Microsoft are trademarks of Microsoft Corporation. tsc# (`tscs`) is an
independent project and is not sponsored or endorsed by Microsoft.

## gofswatch (retained upstream license)

The upstream `tsc/internal/fswatch/LICENSE` contains the following MIT license. No
watch implementation or dependency is included in the M0 skeleton.

```text
MIT License

Copyright (c) Microsoft Corporation.
Copyright (c) 2017-present Devon Govett

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

## Project artwork

`assets/icon.svg` and `assets/icon.png` are the new tsc# project mark introduced in
this repository. They do not reuse the icon artwork or font outlines of the legacy
`tscs-classic` project.
