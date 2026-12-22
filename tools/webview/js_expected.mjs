#!/usr/bin/env node
// Node's output for the webview script corpus: runs each <name>.js of the scripts folder (prelude.js first, in the same
// fresh context) in its own Node process with TZ=UTC and an en-US locale, and writes <name>.expected.txt beside it.
// The engine's differential tests run the same prelude and script and compare their output with that file.
//
//   node tools/webview/js_expected.mjs [--check] [--dir DIR]
//
// The context holds the ECMAScript built-ins, `console.log` and `structuredClone`, nothing of Node or the DOM. Output:
// one line per `console.log` call, its arguments passed through String() and joined by a space; an uncaught exception
// or unhandled rejection adds `uncaught: <name>` (the error's `name`, or String() of a thrown non-error), because the
// engines' messages differ. --check compares with the committed files (exit 1 on a difference).

import { spawnSync } from "node:child_process";
import { existsSync, readFileSync, readdirSync, writeFileSync } from "node:fs";
import { basename, dirname, join, resolve } from "node:path";
import { fileURLToPath } from "node:url";
import vm from "node:vm";

const SELF = fileURLToPath(import.meta.url);
const ROOT = resolve(dirname(SELF), "..", "..");
const DEFAULT_DIR = join(ROOT, "tests", "assets", "verification", "webview", "scripts");
const PRELUDE = "prelude.js";
const TIMEOUT_MS = 10_000;

function describe(e) {
  return typeof e === "object" && e !== null && typeof e.name === "string" ? e.name : String(e);
}

// The child: runs one script and prints its output on stdout.
async function runOne(dir, file) {
  const lines = [];
  const print = (...args) => lines.push(args.map((a) => String(a)).join(" "));
  process.on("unhandledRejection", (e) => print(`uncaught: ${describe(e)}`));
  const context = vm.createContext({ console: { log: print }, structuredClone });
  const prelude = join(dir, PRELUDE);
  try {
    if (existsSync(prelude)) vm.runInContext(readFileSync(prelude, "utf8"), context, { filename: PRELUDE });
    vm.runInContext(readFileSync(join(dir, file), "utf8"), context, { filename: file });
  } catch (e) {
    print(`uncaught: ${describe(e)}`);
  }
  // Lets the microtask queue drain and unhandled rejections surface.
  await new Promise((r) => setImmediate(r));
  await new Promise((r) => setImmediate(r));
  process.stdout.write(lines.map((l) => l + "\n").join(""));
}

function expectedOf(dir, file) {
  const env = { ...process.env, TZ: "UTC", LC_ALL: "en_US.UTF-8", LANG: "en_US.UTF-8" };
  const r = spawnSync(process.execPath, [SELF, "--run", dir, file], { env, encoding: "utf8", timeout: TIMEOUT_MS });
  if (r.error || r.status !== 0) throw new Error(`${file}: ${r.error?.message ?? `exit ${r.status}`}\n${r.stderr}`);
  return r.stdout;
}

function main(argv) {
  if (argv[0] === "--run") return runOne(argv[1], argv[2]);
  let check = false;
  let dir = DEFAULT_DIR;
  for (let i = 0; i < argv.length; i++) {
    if (argv[i] === "--check") check = true;
    else if (argv[i] === "--dir" && argv[i + 1]) dir = resolve(argv[++i]);
    else {
      console.error("usage: node tools/webview/js_expected.mjs [--check] [--dir DIR]");
      process.exit(2);
    }
  }
  const scripts = existsSync(dir) ? readdirSync(dir).filter((f) => f.endsWith(".js") && f !== PRELUDE).sort() : [];
  if (scripts.length === 0) {
    console.error(`no scripts in ${dir}`);
    process.exit(2);
  }
  let failed = 0;
  for (const file of scripts) {
    const out = join(dir, `${basename(file, ".js")}.expected.txt`);
    let text;
    try {
      text = expectedOf(dir, file);
    } catch (e) {
      console.error(e.message);
      failed++;
      continue;
    }
    if (!check) {
      writeFileSync(out, text);
      console.log(`${file}: wrote ${basename(out)}`);
    } else if (!existsSync(out) || readFileSync(out, "utf8") !== text) {
      console.error(`${file}: ${basename(out)} ${existsSync(out) ? `differs from the output of Node ${process.versions.node}` : "is missing"}`);
      failed++;
    } else {
      console.log(`${file}: same`);
    }
  }
  console.log(`${scripts.length} script(s) in ${dir}`);
  if (failed > 0) process.exit(1);
}

await main(process.argv.slice(2));
