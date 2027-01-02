#!/usr/bin/env node
// Chrome's references for the webview pages: for each page and each variant of its <page>.variants.json, loads the
// page in headless Chrome with the box font forced, applies the variant's steps, and writes
// <page>.<variant>.boxes.json beside the page (format: tests/assets/verification/webview/README.md, "References").
//
//   node tools/webview/reference.mjs [--check] [--page NAME.html]... [--chrome PATH] [--screenshots DIR] [--no-references]
//
// --check regenerates in memory and compares with the committed files (exit 1 on a difference); --screenshots also
// writes Chrome's viewport as DIR/<page>.<variant>.png and, beside it, <page>.<variant>.regions.json: the viewport
// boxes of the data-check regions and the probes inside the viewport with Chrome's value there, which
// tools/webview/pixel_compare.py reads; --no-references writes and checks no .boxes.json (the Windows pixel job's
// Chrome may be another version). No package is used:
// Node's built-in WebSocket speaks the DevTools protocol.

import { spawn } from "node:child_process";
import { mkdirSync, mkdtempSync, readFileSync, readdirSync, rmSync, writeFileSync, existsSync } from "node:fs";
import { tmpdir } from "node:os";
import { basename, dirname, join, resolve } from "node:path";
import { fileURLToPath, pathToFileURL } from "node:url";
import { inflateSync } from "node:zlib";

const ROOT = resolve(dirname(fileURLToPath(import.meta.url)), "..", "..");
const WEBVIEW = join(ROOT, "tests", "assets", "verification", "webview");
// The corpus, the blind pages and the layout phases' unit pages, one folder per feature under units/.
const FOLDERS = ["pages", "blind", ...readdirSync(join(WEBVIEW, "units"), { withFileTypes: true })
  .filter((d) => d.isDirectory()).map((d) => `units/${d.name}`).sort()];
const FONT = join(WEBVIEW, "WebBox.ttf");
const STEP_TIMEOUT_MS = 30_000;

function usage(message) {
  if (message) console.error(`reference.mjs: ${message}`);
  console.error("usage: node tools/webview/reference.mjs [--check] [--page NAME.html]... [--chrome PATH] [--screenshots DIR] [--no-references]");
  process.exit(2);
}

function parseArgs(argv) {
  const args = { check: false, pages: [], chrome: process.env.CHROME || "/usr/bin/google-chrome", screenshots: null, references: true };
  for (let i = 0; i < argv.length; i++) {
    const a = argv[i];
    if (a === "--check") args.check = true;
    else if (a === "--page") args.pages.push(argv[++i] ?? usage("--page needs a value"));
    else if (a === "--chrome") args.chrome = argv[++i] ?? usage("--chrome needs a value");
    else if (a === "--screenshots") args.screenshots = argv[++i] ?? usage("--screenshots needs a value");
    else if (a === "--no-references") args.references = false;
    else usage(`unknown argument ${a}`);
  }
  return args;
}

export function comparedPages() {
  const pages = [];
  for (const folder of FOLDERS) {
    const dir = join(WEBVIEW, folder);
    for (const name of readdirSync(dir).sort()) {
      if (name.endsWith(".variants.json")) {
        const page = name.slice(0, -".variants.json".length) + ".html";
        pages.push({ folder, name: page, path: join(dir, page), variants: JSON.parse(readFileSync(join(dir, name), "utf8")).variants });
      }
    }
  }
  return pages;
}

// --- A font's coverage, read from its format 12 cmap or its format 4 one ------------------------------------------

export function fontCoverage(data) {
  const numTables = data.readUInt16BE(4);
  let cmap = -1;
  for (let i = 0; i < numTables; i++) {
    const rec = 12 + 16 * i;
    if (data.toString("latin1", rec, rec + 4) === "cmap") cmap = data.readUInt32BE(rec + 8);
  }
  if (cmap < 0) throw new Error("the font has no cmap");
  const tables = Array.from({ length: data.readUInt16BE(cmap + 2) }, (_, i) => cmap + data.readUInt32BE(cmap + 4 + 8 * i + 4));
  for (const offset of tables) {
    if (data.readUInt16BE(offset) !== 12) continue;
    const groups = [];
    const n = data.readUInt32BE(offset + 12);
    for (let g = 0; g < n; g++) {
      const at = offset + 16 + 12 * g;
      groups.push([data.readUInt32BE(at), data.readUInt32BE(at + 4)]);
    }
    return (cp) => groups.some(([lo, hi]) => cp >= lo && cp <= hi);
  }
  for (const offset of tables) {
    if (data.readUInt16BE(offset) !== 4) continue;
    const segments = data.readUInt16BE(offset + 6) / 2;
    const at = (column, i) => data.readUInt16BE(offset + 14 + 2 * segments * column + (column > 0 ? 2 : 0) + 2 * i);
    return (cp) => {
      for (let i = 0; i < segments; i++) {
        if (cp > at(0, i)) continue;
        const start = at(1, i), delta = at(2, i), range = at(3, i);
        if (cp < start) return false;
        if (range === 0) return ((cp + delta) & 0xffff) !== 0;
        return data.readUInt16BE(offset + 16 + 6 * segments + 2 * i + range + 2 * (cp - start)) !== 0;
      }
      return false;
    };
  }
  throw new Error("the font has no format 12 or 4 cmap");
}

// --- PNG decoding, for the probes (8-bit RGB or RGBA, not interlaced: what Chrome's screenshots are) -----------------

export function decodePng(buf) {
  if (buf.readUInt32BE(0) !== 0x89504e47) throw new Error("not a PNG");
  let pos = 8;
  let width = 0, height = 0, channels = 0;
  const idat = [];
  while (pos < buf.length) {
    const len = buf.readUInt32BE(pos);
    const type = buf.toString("latin1", pos + 4, pos + 8);
    const body = buf.subarray(pos + 8, pos + 8 + len);
    if (type === "IHDR") {
      width = body.readUInt32BE(0);
      height = body.readUInt32BE(4);
      const depth = body[8], colour = body[9], interlace = body[12];
      if (depth !== 8 || interlace !== 0 || (colour !== 2 && colour !== 6)) {
        throw new Error(`unsupported PNG: depth ${depth}, colour ${colour}, interlace ${interlace}`);
      }
      channels = colour === 6 ? 4 : 3;
    } else if (type === "IDAT") idat.push(body);
    else if (type === "IEND") break;
    pos += 12 + len;
  }
  const raw = inflateSync(Buffer.concat(idat));
  const stride = width * channels;
  const out = Buffer.alloc(stride * height);
  for (let y = 0; y < height; y++) {
    const filter = raw[y * (stride + 1)];
    const line = raw.subarray(y * (stride + 1) + 1, (y + 1) * (stride + 1));
    for (let x = 0; x < stride; x++) {
      const a = x >= channels ? out[y * stride + x - channels] : 0;
      const b = y > 0 ? out[(y - 1) * stride + x] : 0;
      const c = x >= channels && y > 0 ? out[(y - 1) * stride + x - channels] : 0;
      let v = line[x];
      if (filter === 1) v += a;
      else if (filter === 2) v += b;
      else if (filter === 3) v += (a + b) >> 1;
      else if (filter === 4) {
        const p = a + b - c, pa = Math.abs(p - a), pb = Math.abs(p - b), pc = Math.abs(p - c);
        v += pa <= pb && pa <= pc ? a : pb <= pc ? b : c;
      } else if (filter !== 0) throw new Error(`bad PNG filter ${filter}`);
      out[y * stride + x] = v & 0xff;
    }
  }
  return { width, height, channels, pixel: (x, y) => [...out.subarray((y * width + x) * channels, (y * width + x) * channels + 3)] };
}

// --- Chrome and the DevTools protocol -------------------------------------------------------------------------------

// LCD text is off: its colour fringes depend on the machine's display settings (Windows Chrome has them, Linux Chrome does
// not), and alone they differ from grayscale text by up to 2.4 % of a frame.
// Large pictures are decoded before the frame that shows them: otherwise a screenshot can show their boxes empty.
// Offline unless asked otherwise; of a switch given twice Chrome takes the last, so the caller's flags win.
export async function launchChrome(chromePath, profile, { extraFlags = [], env = process.env, isOnline = false } = {}) {
  const flags = [
    "--headless=new", "--hide-scrollbars", "--remote-debugging-port=0", `--user-data-dir=${profile}`,
    ...(isOnline ? [] : ["--host-resolver-rules=MAP * ~NOTFOUND"]), "--force-color-profile=srgb", "--no-first-run",
    "--no-default-browser-check", "--disable-lcd-text", "--disable-checker-imaging", "--disable-background-networking", "--disable-extensions", "--mute-audio",
    "--disable-features=Translate,MediaRouter,OptimizationHints", "--lang=en-US", ...extraFlags,
  ];
  if (process.getuid?.() === 0) flags.push("--no-sandbox");
  const chrome = spawn(chromePath, [...flags, "about:blank"], { env, stdio: ["ignore", "ignore", "pipe"] });
  const url = await new Promise((ok, fail) => {
    let err = "";
    const timer = setTimeout(() => fail(new Error(`Chrome did not start:\n${err}`)), STEP_TIMEOUT_MS);
    chrome.stderr.on("data", (d) => {
      err += d;
      const m = /DevTools listening on (ws:\/\/\S+)/.exec(err);
      if (m) { clearTimeout(timer); ok(m[1]); }
    });
    chrome.on("exit", (code) => { clearTimeout(timer); fail(new Error(`Chrome exited with ${code}:\n${err}`)); });
  });
  return { chrome, url };
}

export class Cdp {
  constructor(ws) {
    this.ws = ws;
    this.next = 1;
    this.pending = new Map();
    this.listeners = [];
    ws.addEventListener("message", (e) => {
      const msg = JSON.parse(e.data);
      if (msg.id !== undefined) {
        const p = this.pending.get(msg.id);
        this.pending.delete(msg.id);
        if (msg.error) p.fail(new Error(`${p.method}: ${msg.error.message}`));
        else p.ok(msg.result);
      } else {
        for (const l of [...this.listeners]) l(msg);
      }
    });
  }

  static async connect(url) {
    const ws = new WebSocket(url);
    await new Promise((ok, fail) => { ws.onopen = ok; ws.onerror = () => fail(new Error(`cannot connect to ${url}`)); });
    return new Cdp(ws);
  }

  send(method, params = {}, sessionId, limit = STEP_TIMEOUT_MS) {
    const id = this.next++;
    this.ws.send(JSON.stringify({ id, method, params, sessionId }));
    return withTimeout(new Promise((ok, fail) => this.pending.set(id, { ok, fail, method })), method, limit);
  }

  waitFor(method, sessionId) {
    return withTimeout(new Promise((ok) => {
      const l = (msg) => {
        if (msg.method === method && msg.sessionId === sessionId) {
          this.listeners.splice(this.listeners.indexOf(l), 1);
          ok(msg.params);
        }
      };
      this.listeners.push(l);
    }), method);
  }
}

function withTimeout(promise, what, limit = STEP_TIMEOUT_MS) {
  let timer;
  return Promise.race([
    promise.finally(() => clearTimeout(timer)),
    new Promise((_, fail) => { timer = setTimeout(() => fail(new Error(`${what} timed out`)), limit); }),
  ]);
}

// --- In the page ----------------------------------------------------------------------------------------------------

// Loads the box font and finishes every animation and transition (D3: an animation shows the state after it ends, a
// transition its new value, an infinite animation its base style). It waits for no frame: with scripts disabled no
// timer or animation frame callback runs, and the boxes are read through synchronous layout queries.
const SETTLE = `(async () => {
  await document.fonts.load('16px WebBox');
  await document.fonts.ready;
  for (const a of document.getAnimations()) {
    const timing = a.effect && a.effect.getComputedTiming();
    if (timing && timing.endTime === Infinity) a.cancel(); else a.finish();
  }
  return document.fonts.check('16px WebBox') && [...document.fonts].some((f) => f.family === 'WebBox' && f.status === 'loaded');
})()`;

// The page's state: every element's border box by path, the line count of each text-bearing element, the probes'
// centres, and the text the page shows (for the box font's coverage). No callback into the page (a tree walker's
// filter, a timer) is used, because none runs while scripts are disabled.
const COLLECT = `(() => {
  const NO_LINES = new Set(['TEXTAREA', 'SELECT', 'OPTION', 'OPTGROUP', 'SCRIPT', 'STYLE']);
  const round = (v) => Math.round(v * 100) / 100;
  const elements = [], probes = [], checks = [], text = [];
  const visit = (el, path) => {
    const rects = el.getClientRects();
    let box = null;
    if (rects.length > 0) {
      const r = el.getBoundingClientRect();
      box = [round(r.left), round(r.top), round(r.width), round(r.height)];
    }
    const item = { path, box };
    if (box && !NO_LINES.has(el.tagName) && el.namespaceURI === 'http://www.w3.org/1999/xhtml') {
      const tops = new Set();
      const isVertical = getComputedStyle(el).writingMode !== 'horizontal-tb';
      let bearing = false;
      for (const child of el.childNodes) {
        if (child.nodeType !== Node.TEXT_NODE || child.data.trim() === '') continue;
        bearing = true;
        const range = document.createRange();
        range.selectNodeContents(child);
        for (const r of range.getClientRects()) if (r.width > 0 && r.height > 0) tops.add(Math.round((isVertical ? r.left : r.top) * 4));
      }
      if (bearing) item.lines = tops.size;
    }
    elements.push(item);
    if (el.hasAttribute('data-probe')) {
      const r = el.getBoundingClientRect();
      probes.push({ path, x: r.left + r.width / 2, y: r.top + r.height / 2 });
    }
    if (box && el.hasAttribute('data-check')) checks.push({ path, mode: el.getAttribute('data-check'), box });
    if (box) {
      for (const pseudo of ['::before', '::after']) {
        const c = getComputedStyle(el, pseudo).content;
        if (c && c !== 'none' && c !== 'normal') text.push(c);
      }
      if (el.tagName === 'INPUT' || el.tagName === 'TEXTAREA') text.push(el.value, el.placeholder || '');
    }
    if (el.tagName !== 'SCRIPT' && el.tagName !== 'STYLE') {
      for (const child of el.childNodes) if (child.nodeType === Node.TEXT_NODE) text.push(child.data);
    }
    if (el.namespaceURI === 'http://www.w3.org/2000/svg') return;
    const counts = {};
    for (const child of el.children) {
      if (child.tagName === 'HEAD') continue;
      const tag = child.localName;
      counts[tag] = (counts[tag] || 0) + 1;
      visit(child, path + '/' + tag + '[' + counts[tag] + ']');
    }
  };
  visit(document.documentElement, '/html[1]');
  return { elements, probes, checks, text: text.join('\\n'), scroll: [round(scrollX), round(scrollY)], title: document.title };
})()`;

// A variant's own probes: points that show what its steps change, from the top left of an element's border box.
const probesOf = (probes) => `(${JSON.stringify(probes)}).map(({ selector, at }) => {
  const el = document.querySelector(selector);
  if (!el) throw new Error('no element matches the probe ' + selector);
  const r = el.getBoundingClientRect();
  return { path: selector + ' at ' + at.join(', '), x: r.left + at[0], y: r.top + at[1] };
})`;

const KEYS = {
  Escape: { code: "Escape", keyCode: 27 }, Enter: { code: "Enter", keyCode: 13, text: "\r" }, Tab: { code: "Tab", keyCode: 9 },
  ArrowLeft: { code: "ArrowLeft", keyCode: 37 }, ArrowUp: { code: "ArrowUp", keyCode: 38 },
  ArrowRight: { code: "ArrowRight", keyCode: 39 }, ArrowDown: { code: "ArrowDown", keyCode: 40 },
  Home: { code: "Home", keyCode: 36 }, End: { code: "End", keyCode: 35 }, PageUp: { code: "PageUp", keyCode: 33 },
  PageDown: { code: "PageDown", keyCode: 34 }, Backspace: { code: "Backspace", keyCode: 8 },
  Delete: { code: "Delete", keyCode: 46 }, " ": { code: "Space", keyCode: 32, text: " " },
};

function keyOf(name) {
  if (KEYS[name]) return { key: name, ...KEYS[name] };
  if ([...name].length !== 1) throw new Error(`unknown key ${JSON.stringify(name)}`);
  const upper = name.toUpperCase();
  const code = /[A-Z]/.test(upper) ? `Key${upper}` : /[0-9]/.test(name) ? `Digit${name}` : "";
  // Only a letter's or a digit's character code is its key's: "." has Delete's (46).
  return { key: name, code, keyCode: code ? upper.charCodeAt(0) : 0, text: name };
}

export class Tab {
  constructor(cdp, sessionId) { this.cdp = cdp; this.sessionId = sessionId; }
  send(method, params) { return this.cdp.send(method, params, this.sessionId); }

  async evaluate(expression) {
    const r = await this.send("Runtime.evaluate", { expression, awaitPromise: true, returnByValue: true });
    if (r.exceptionDetails) throw new Error(`in the page: ${r.exceptionDetails.exception?.description ?? r.exceptionDetails.text}`);
    return r.result.value;
  }

  // The centre of the first element matching the selector, which has to lie inside the viewport.
  async centre(selector) {
    const at = await this.evaluate(`(() => {
      const el = document.querySelector(${JSON.stringify(selector)});
      if (!el) return null;
      const r = el.getBoundingClientRect();
      return { x: r.left + r.width / 2, y: r.top + r.height / 2, w: innerWidth, h: innerHeight };
    })()`);
    if (!at) throw new Error(`no element matches ${selector}`);
    if (at.x < 0 || at.y < 0 || at.x >= at.w || at.y >= at.h) throw new Error(`${selector} is outside the viewport`);
    return at;
  }

  async key(name) {
    const k = keyOf(name);
    const base = { key: k.key, code: k.code, windowsVirtualKeyCode: k.keyCode, nativeVirtualKeyCode: k.keyCode };
    await this.send("Input.dispatchKeyEvent", k.text ? { type: "keyDown", ...base, text: k.text, unmodifiedText: k.text } : { type: "rawKeyDown", ...base });
    await this.send("Input.dispatchKeyEvent", { type: "keyUp", ...base });
  }

  async step(step) {
    const [kind] = Object.keys(step);
    const arg = step[kind];
    if (kind === "click" || kind === "hover") {
      const { x, y } = await this.centre(arg);
      await this.send("Input.dispatchMouseEvent", { type: "mouseMoved", x, y });
      if (kind === "click") {
        await this.send("Input.dispatchMouseEvent", { type: "mousePressed", x, y, button: "left", buttons: 1, clickCount: 1 });
        await this.send("Input.dispatchMouseEvent", { type: "mouseReleased", x, y, button: "left", buttons: 0, clickCount: 1 });
      }
    } else if (kind === "key") {
      await this.key(arg);
    } else if (kind === "type") {
      const found = await this.evaluate(`(() => {
        const el = document.querySelector(${JSON.stringify(arg.selector)});
        if (!el) return false;
        el.focus();
        el.setSelectionRange(el.value.length, el.value.length);
        return true;
      })()`);
      if (!found) throw new Error(`no element matches ${arg.selector}`);
      for (const ch of arg.text) await this.key(ch);
    } else if (kind === "range") {
      const found = await this.evaluate(`(() => {
        const el = document.querySelector(${JSON.stringify(arg.selector)});
        if (!el) return false;
        el.value = ${JSON.stringify(String(arg.value))};
        el.dispatchEvent(new Event('input', { bubbles: true }));
        el.dispatchEvent(new Event('change', { bubbles: true }));
        return true;
      })()`);
      if (!found) throw new Error(`no element matches ${arg.selector}`);
    } else if (kind === "scroll") {
      const target = arg.selector === "page" ? "window" : `document.querySelector(${JSON.stringify(arg.selector)})`;
      const found = await this.evaluate(`(() => {
        const t = ${target};
        if (!t) return false;
        t.scrollTo({ left: ${Number(arg.x)}, top: ${Number(arg.y)}, behavior: 'instant' });
        return true;
      })()`);
      if (!found) throw new Error(`no element matches ${arg.selector}`);
    } else if (kind === "advance") {
      const expired = this.cdp.waitFor("Emulation.virtualTimeBudgetExpired", this.sessionId);
      await this.send("Emulation.setVirtualTimePolicy", { policy: "advance", budget: Number(arg) });
      await expired;
    } else {
      throw new Error(`unknown step ${kind}`);
    }
  }
}

// The box font for every element, and scrolling made instant (D3 treats scroll-behavior as instant).
export const FONT_SHEET = () => {
  const data = readFileSync(FONT).toString("base64");
  return `@font-face { font-family: WebBox; src: url(data:font/ttf;base64,${data}) format("truetype"); }
*, *::before, *::after, *::marker, *::placeholder { font-family: WebBox !important; }
* { scroll-behavior: auto !important; }`;
};

async function capture(cdp, page, variant, fontSheet, covered, version, screenshot) {
  const { targetId } = await cdp.send("Target.createTarget", { url: "about:blank" });
  const { sessionId } = await cdp.send("Target.attachToTarget", { targetId, flatten: true });
  const tab = new Tab(cdp, sessionId);
  try {
    const { width, height } = variant.viewport;
    await tab.send("Page.enable");
    await tab.send("Network.enable");
    await tab.send("Network.emulateNetworkConditions", { offline: true, latency: 0, downloadThroughput: -1, uploadThroughput: -1 });
    await tab.send("Emulation.setDeviceMetricsOverride", { width, height, deviceScaleFactor: 1, mobile: false });
    await tab.send("Emulation.setEmulatedMedia", {
      features: [{ name: "prefers-color-scheme", value: variant.colorScheme }, { name: "prefers-reduced-motion", value: "no-preference" }],
    });
    await tab.send("Emulation.setScriptExecutionDisabled", { value: !variant.scripts });
    await tab.send("Emulation.setTimezoneOverride", { timezoneId: "UTC" });
    await tab.send("Emulation.setLocaleOverride", { locale: "en-US" });

    const loaded = cdp.waitFor("Page.loadEventFired", sessionId);
    await tab.send("Page.navigate", { url: pathToFileURL(page.path).href });
    await loaded;

    await tab.send("DOM.enable");
    await tab.send("CSS.enable");
    const { frameTree } = await tab.send("Page.getFrameTree");
    const { styleSheetId } = await tab.send("CSS.createStyleSheet", { frameId: frameTree.frame.id });
    await tab.send("CSS.setStyleSheetText", { styleSheetId, text: fontSheet });
    if (!(await tab.evaluate(SETTLE))) throw new Error("the box font did not load");

    for (const step of variant.steps ?? []) {
      await tab.step(step);
      await tab.evaluate(SETTLE);
    }

    const state = await tab.evaluate(COLLECT);
    if (variant.probes) state.probes.push(...(await tab.evaluate(probesOf(variant.probes))));
    const outside = [...new Set([...state.text].filter((ch) => /\S/.test(ch) && !covered(ch.codePointAt(0))))];
    if (outside.length > 0) {
      throw new Error(`text outside the box font: ${outside.map((c) => "U+" + c.codePointAt(0).toString(16).toUpperCase().padStart(4, "0")).join(" ")}`);
    }

    // Probes below the fold are read too: one capture of the whole document, at document coordinates.
    let probes = [];
    if (state.probes.length > 0) {
      const size = await tab.evaluate("[document.documentElement.scrollWidth, document.documentElement.scrollHeight]");
      const shot = await tab.send("Page.captureScreenshot", {
        format: "png", captureBeyondViewport: true, clip: { x: 0, y: 0, width: size[0], height: size[1], scale: 1 },
      });
      const png = decodePng(Buffer.from(shot.data, "base64"));
      probes = state.probes.map((p) => {
        const x = Math.floor(p.x + state.scroll[0]), y = Math.floor(p.y + state.scroll[1]);
        if (x < 0 || y < 0 || x >= png.width || y >= png.height) throw new Error(`probe ${p.path} is outside the document`);
        return { path: p.path, rgb: png.pixel(x, y) };
      });
    }

    if (screenshot) {
      const data = Buffer.from((await tab.send("Page.captureScreenshot", { format: "png" })).data, "base64");
      writeFileSync(screenshot, data);
      writeFileSync(screenshot.replace(/\.png$/, ".regions.json"), regionsOf(state, decodePng(data)));
    }

    return {
      page: `${page.folder}/${page.name}`,
      variant: variant.name,
      chrome: version,
      viewport: [width, height],
      colorScheme: variant.colorScheme,
      scripts: variant.scripts,
      scroll: state.scroll,
      elements: state.elements,
      probes,
    };
  } finally {
    await cdp.send("Target.closeTarget", { targetId }).catch(() => {});
  }
}

// The viewport's data-check regions and the probes it shows, with Chrome's value at each probe's centre pixel.
export function regionsOf(state, png) {
  const probes = [];
  for (const p of state.probes) {
    const x = Math.floor(p.x), y = Math.floor(p.y);
    if (x >= 0 && y >= 0 && x < png.width && y < png.height) probes.push({ path: p.path, x: p.x, y: p.y, rgb: png.pixel(x, y) });
  }
  return JSON.stringify({ checks: state.checks, probes }, null, 1) + "\n";
}

// One element or probe per line, so a change shows as a short diff.
export function format(ref) {
  const head = ["page", "variant", "chrome", "viewport", "colorScheme", "scripts", "scroll"]
    .map((k) => `  ${JSON.stringify(k)}: ${JSON.stringify(ref[k])}`);
  const list = (items) => (items.length === 0 ? "[]" : `[\n${items.map((i) => `    ${JSON.stringify(i)}`).join(",\n")}\n  ]`);
  return `{\n${head.join(",\n")},\n  "elements": ${list(ref.elements)},\n  "probes": ${list(ref.probes)}\n}\n`;
}

export function referencePath(page, variant) {
  return join(dirname(page.path), `${basename(page.name, ".html")}.${variant.name}.boxes.json`);
}

function describeDifference(expected, actual) {
  const a = JSON.parse(expected), b = JSON.parse(actual);
  const lines = [];
  for (const k of ["viewport", "colorScheme", "scripts", "scroll"]) {
    if (JSON.stringify(a[k]) !== JSON.stringify(b[k])) lines.push(`${k}: ${JSON.stringify(a[k])} -> ${JSON.stringify(b[k])}`);
  }
  for (const key of ["elements", "probes"]) {
    const before = new Map(a[key].map((e) => [e.path, JSON.stringify(e)]));
    const after = new Map(b[key].map((e) => [e.path, JSON.stringify(e)]));
    for (const [path, v] of after) if (before.get(path) !== v) lines.push(`${key} ${before.has(path) ? before.get(path) : "(none)"} -> ${v}`);
    for (const [path, v] of before) if (!after.has(path)) lines.push(`${key} ${v} -> (none)`);
  }
  return lines;
}

async function main() {
  const args = parseArgs(process.argv.slice(2));
  let pages = comparedPages();
  if (args.pages.length > 0) {
    const unknown = args.pages.filter((p) => !pages.some((q) => q.name === p));
    if (unknown.length > 0) usage(`no compared page named ${unknown.join(", ")}`);
    pages = pages.filter((p) => args.pages.includes(p.name));
  }
  if (!existsSync(args.chrome)) usage(`Chrome not found at ${args.chrome} (--chrome or CHROME)`);
  if (args.screenshots) mkdirSync(args.screenshots, { recursive: true });

  const covered = fontCoverage(readFileSync(FONT));
  const fontSheet = FONT_SHEET();
  const profile = mkdtempSync(join(tmpdir(), "webview-reference-"));
  const { chrome, url } = await launchChrome(args.chrome, profile);
  let failed = 0;
  try {
    const cdp = await Cdp.connect(url);
    const version = (await cdp.send("Browser.getVersion")).product.replace(/^[^/]*\//, "");
    for (const page of pages) {
      for (const variant of page.variants) {
        const where = `${page.folder}/${page.name} ${variant.name}`;
        const out = referencePath(page, variant);
        let text;
        try {
          const shot = args.screenshots && join(args.screenshots, `${basename(page.name, ".html")}.${variant.name}.png`);
          text = format(await capture(cdp, page, variant, fontSheet, covered, version, shot));
        } catch (e) {
          console.error(`${where}: ${e.message}`);
          failed++;
          continue;
        }
        if (!args.references) {
          console.log(`${where}: captured`);
        } else if (!args.check) {
          writeFileSync(out, text);
          console.log(`${where}: wrote ${out.slice(ROOT.length + 1)}`);
        } else if (!existsSync(out)) {
          console.error(`${where}: ${out.slice(ROOT.length + 1)} is missing`);
          failed++;
        } else {
          const committed = readFileSync(out, "utf8");
          const diff = describeDifference(committed, text);
          if (diff.length === 0) {
            const was = JSON.parse(committed).chrome;
            console.log(`${where}: same${was !== version ? ` (written by Chrome ${was}, checked with ${version})` : ""}`);
          } else {
            console.error(`${where}: differs from ${out.slice(ROOT.length + 1)}`);
            for (const line of diff.slice(0, 20)) console.error(`  ${line}`);
            if (diff.length > 20) console.error(`  ... ${diff.length - 20} more`);
            failed++;
          }
        }
      }
    }
    cdp.ws.close();
  } finally {
    chrome.kill("SIGTERM");
    await new Promise((r) => (chrome.exitCode !== null ? r() : chrome.once("exit", r)));
    rmSync(profile, { recursive: true, force: true });
  }
  if (failed > 0) {
    console.error(`${failed} variant(s) failed`);
    process.exit(1);
  }
}

if (process.argv[1] && resolve(process.argv[1]) === fileURLToPath(import.meta.url)) {
  main().catch((e) => {
    console.error(`reference.mjs: ${e.stack ?? e.message}`);
    process.exit(1);
  });
}
