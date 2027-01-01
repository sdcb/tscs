#!/usr/bin/env node
import { value as imported } from './mod';
class Box<T> { #value?: T; static { this.#value = null; } }
const answer = (0x1_f + 0b10 + 0o7 + 1_000 + 1e3 + .5 + 123n) >>> 1;
answer ??= answer?.value ?? -1;
const ok = !false && true || answer === 42;
