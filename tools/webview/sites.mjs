#!/usr/bin/env node
// Compares pages of the web with Chrome: records them once and then replays each recording, offline, in Chrome and in
// darkraise-webpage (tests/Darkraise.Web.Command, built in Release).
//
//   node tools/webview/sites.mjs record DATA --list FILE [NAME...]   visits each page of FILE (lines "name address") once
//   node tools/webview/sites.mjs chrome DATA [NAME...]               chrome.boxes .text .errors .console .labels.json, .box.png, .real.png
//   node tools/webview/sites.mjs ours DATA [NAME...]                 ours.boxes .text .report .run.json .html .png, pair.png
//   node tools/webview/sites.mjs compare DATA [NAME...]              a table, and DATA/NAME/compare.txt
//   Time limits of pages hold in `ours` too, and the start of a program that is compiled as it runs is many times slower than
//   the browser: give --command one that was published (dotnet publish tests/Darkraise.Web.Command -r linux-x64
//   -p:PublishAot=true), or pages with much script lose parts that they have in the browser.
//   options: --chrome PATH, --command PATH, --wait MS (the time a page has after it loaded, 3000), --limit SECONDS (120),
//   --page-fonts (the other comparison: text in a font of the page is set in it on both sides, and only the rest in the box
//   font; its files are chrome.own.*, ours.own.* and compare.own.txt beside those of the first, and it takes no real.png)
//
// DATA holds other people's pages, so a folder that git would take is refused. Boxes, texts and errors are those of a
// viewport of 1280x800 with the box font for all text. With --page-fonts our lines stand as those of Chrome on Linux
// (--linux-lines of the command), which rounds a font's descent as Chrome does nowhere else. The .real and ours pictures have
// the system's fonts beside the page's own, and are for the eye. In both browsers the time of day is that of the recording and
// Math.random gives the same numbers. A page whose folder has a recording is not visited again; what a site refuses to an
// automated visit is left out. No package is used.

import { spawnSync } from "node:child_process";
import { createHash } from "node:crypto";
import {
  closeSync, existsSync, mkdirSync, mkdtempSync, openSync, readFileSync, readdirSync, rmSync, statSync, writeFileSync,
} from "node:fs";
import { tmpdir } from "node:os";
import { dirname, join, resolve, sep } from "node:path";
import { fileURLToPath, pathToFileURL } from "node:url";
import { Cdp, Tab, launchChrome } from "./reference.mjs";

const ROOT = resolve(dirname(fileURLToPath(import.meta.url)), "..", "..");
const BOX_FONT_FILE = join(ROOT, "tests", "assets", "verification", "webview", "WebBox.ttf");
const WIDTH = 1280, HEIGHT = 800, PICTURE_HEIGHT = 3000;
const TOLERANCE = 2;
const SCROLL_STEP = 600;
const MAX_SCROLLS = 50;
const MAX_BODY = 40 << 20;
const MAX_PAGE = 250 << 20;
const MAX_NAMED = 10;
// A picture beyond the viewport can take Chrome more than half a minute on a page of 70,000 px.
const PICTURE_TIMEOUT_MS = 180_000;

// Frames of other sites stay in the page's process, so that one session sees their requests; bodies arrive decoded.
// Without the switch for subpixel positioning, whatever its name says, Chrome on Linux rounds each character's width to whole
// pixels, which it does not on Windows and we do nowhere: 10 characters of 15.44 px were 150 px wide and are 154.4.
// With it, Chrome on Linux alone moves a baseline up by a pixel where the font's descent is rounded down, which flatBoxFont
// avoids. Scroll bars lie over the page here as in our window, or scrollbar-gutter would keep room for bars that --hide-scrollbars
// hides; and a page asks for the size of the screen, which is 800x600 whatever the protocol sets.
const FLAGS = [
  "--enable-features=OverlayScrollbar", `--screen-info={${WIDTH}x${HEIGHT}}`,
  "--disable-site-isolation-trials", "--font-render-hinting=none", "--disable-font-subpixel-positioning",
  "--disable-features=Translate,MediaRouter,OptimizationHints,IsolateOrigins,site-per-process,RendererSideContentDecoding",
];

const sleep = (ms) => new Promise((ok) => setTimeout(ok, ms));

function usage(message) {
  if (message) console.error(`sites.mjs: ${message}`);
  console.error("usage: node tools/webview/sites.mjs record|chrome|ours|compare DATA [--list FILE] [--chrome PATH] [--command PATH]\n"
    + "                                    [--wait MS] [--limit SECONDS] [--page-fonts] [NAME...]");
  process.exit(2);
}

function parseArgs(argv) {
  const args = {
    chrome: process.env.CHROME || "/usr/bin/google-chrome", list: null, wait: 3000, limit: 120, names: [],
    command: join(ROOT, "tests", "Darkraise.Web.Command", "bin", "Release", "net11.0", "darkraise-webpage"),
  };
  const words = [];
  for (let i = 0; i < argv.length; i++) {
    const name = argv[i].slice(2);
    if (!argv[i].startsWith("--")) words.push(argv[i]);
    else if (name === "page-fonts") args.pageFonts = true;
    else if (["chrome", "command", "list", "wait", "limit"].includes(name) && i + 1 < argv.length) args[name] = argv[++i];
    else usage(`unknown or unfinished argument ${argv[i]}`);
  }
  const [step, data, ...names] = words;
  if (!["record", "chrome", "ours", "compare"].includes(step) || !data) usage();
  return { ...args, step, data: resolve(data), names, wait: Number(args.wait), limit: Number(args.limit) };
}

function checkFolder(data) {
  if (!(data + sep).startsWith(ROOT + sep)) return;
  if (spawnSync("git", ["-C", ROOT, "check-ignore", "-q", join(data, "x")]).status !== 0)
    usage(`${data} is in the repository, and recordings never are: choose another folder`);
}

function recordings(args) {
  const all = existsSync(args.data) ? readdirSync(args.data).filter((name) => existsSync(join(args.data, name, "index.json"))).sort() : [];
  const unknown = args.names.filter((name) => !all.includes(name));
  if (unknown.length > 0) usage(`no recording of ${unknown.join(", ")}`);
  return (args.names.length > 0 ? args.names : all).map((name) => {
    const folder = join(args.data, name);
    return { name, folder, index: JSON.parse(readFileSync(join(folder, "index.json"), "utf8")) };
  });
}

// --- Chrome ---------------------------------------------------------------------------------------------------------

// Runs work with a tab of a new Chrome with an empty profile, in which nobody is signed in anywhere.
async function withTab(args, options, work) {
  const profile = mkdtempSync(join(tmpdir(), "webview-sites-"));
  const { chrome, url } = await launchChrome(args.chrome, profile, { ...options, extraFlags: [...FLAGS, ...(options.extraFlags ?? [])] });
  try {
    const cdp = await Cdp.connect(url);
    const { targetId } = await cdp.send("Target.createTarget", { url: "about:blank" });
    const { sessionId } = await cdp.send("Target.attachToTarget", { targetId, flatten: true });
    const tab = new Tab(cdp, sessionId);
    await tab.send("Emulation.setUserAgentOverride", asShown(await cdp.send("Browser.getVersion")));
    await tab.send("Page.enable");
    await tab.send("Network.enable");
    await tab.send("Network.setBypassServiceWorker", { bypass: true });
    await tab.send("Emulation.setDeviceMetricsOverride", {
      width: WIDTH, height: HEIGHT, screenWidth: WIDTH, screenHeight: HEIGHT, deviceScaleFactor: 1, mobile: false,
    });
    await tab.send("Emulation.setEmulatedMedia", { features: [{ name: "prefers-color-scheme", value: "light" }] });
    on(cdp, sessionId, "Page.javascriptDialogOpening", () => tab.send("Page.handleJavaScriptDialog", { accept: false }).catch(() => {}));
    return await work(tab, (method, act) => on(cdp, sessionId, method, act));
  } finally {
    chrome.kill("SIGTERM");
    await new Promise((ok) => (chrome.exitCode !== null || chrome.signalCode !== null ? ok() : chrome.once("exit", ok)));
    rmSync(profile, { recursive: true, force: true, maxRetries: 5 });
  }
}

// The name of the browser with a window: pages give one without a window other contents, all of a page at once for instance.
function asShown({ userAgent, product }) {
  const version = product.split("/")[1], major = version.split(".")[0];
  const brands = (of) => [{ brand: "Chromium", version: of }, { brand: "Google Chrome", version: of }, { brand: "Not A(Brand", version: "24" }];
  return {
    userAgent: userAgent.replace("HeadlessChrome", "Chrome"),
    userAgentMetadata: {
      brands: brands(major), fullVersionList: brands(version), platform: "Linux", platformVersion: "", architecture: "x86", model: "", mobile: false,
    },
  };
}

function on(cdp, sessionId, method, act) {
  cdp.listeners.push((message) => { if (message.method === method && message.sessionId === sessionId) act(message.params); });
}

// Goes to an address and waits for its load event; false when that did not come in time.
async function open(tab, url) {
  const loaded = tab.cdp.waitFor("Page.loadEventFired", tab.sessionId).then(() => true, () => false);
  const { errorText } = await tab.send("Page.navigate", { url });
  if (errorText) throw new Error(errorText);
  return loaded;
}

// Evaluates in a world of its own, where the page's changes to the platform's objects do not reach.
async function look(tab, expression) {
  const { frameTree } = await tab.send("Page.getFrameTree");
  const { executionContextId } = await tab.send("Page.createIsolatedWorld", { frameId: frameTree.frame.id });
  const answer = await tab.send("Runtime.evaluate", { expression, contextId: executionContextId, awaitPromise: true, returnByValue: true });
  if (answer.exceptionDetails) throw new Error(answer.exceptionDetails.exception?.description ?? answer.exceptionDetails.text);
  return answer.result.value;
}

async function scrollThrough(tab, most, pause) {
  for (let i = 1; i <= most; i++) {
    const isEnd = await look(tab, `(scrollTo({ top: ${i * SCROLL_STEP}, behavior: 'instant' }), innerHeight + scrollY >= document.documentElement.scrollHeight - 1)`);
    await sleep(pause);
    if (isEnd) break;
  }
  await look(tab, "scrollTo({ top: 0, behavior: 'instant' })");
  await sleep(pause);
}

// --- record ---------------------------------------------------------------------------------------------------------

// What says how a body was sent is not true of the decoded one that is kept, and a cookie's value is a secret.
const DROPPED = new Set(["set-cookie", "content-encoding", "content-length", "transfer-encoding"]);
const REFUSED = /just a moment|captcha|are you (a )?(robot|human)|verify(ing)? (that )?you|access denied|attention required|unusual traffic/i;

async function record(args) {
  if (!args.list) usage("record needs --list FILE");
  const pages = readFileSync(args.list, "utf8").split("\n").filter((line) => line.trim()).map((line) => {
    const [name, address] = line.trim().split(/\s+/);
    return { name, address: new URL(address).href };
  });
  for (const { name, address } of pages) {
    const folder = join(args.data, name);
    if ((args.names.length > 0 && !args.names.includes(name)) || existsSync(join(folder, "index.json")) || existsSync(join(folder, "refused.txt")))
      continue;
    rmSync(folder, { recursive: true, force: true });
    mkdirSync(join(folder, "bodies"), { recursive: true });
    try {
      const { answers, refusal, notes } = await withTab(args, { isOnline: true }, (tab, listen) => visit(tab, listen, address, folder));
      if (refusal) {
        rmSync(join(folder, "bodies"), { recursive: true });
        writeFileSync(join(folder, "refused.txt"), refusal + "\n");
        console.log(`${name}: left out, ${refusal}`);
        continue;
      }
      const index = { name, address, recorded: new Date().toISOString(), notes, answers };
      writeFileSync(join(folder, "index.json"), JSON.stringify(index, null, 1));
      const bytes = readdirSync(join(folder, "bodies")).reduce((sum, file) => sum + statSync(join(folder, "bodies", file)).size, 0);
      console.log(`${name}: ${answers.length} answers, ${(bytes / 1e6).toFixed(1)} MB${notes.length > 0 ? `; ${notes.join("; ")}` : ""}`);
    } catch (e) {
      writeFileSync(join(folder, "refused.txt"), `not recorded: ${e.message}\n`);
      console.log(`${name}: not recorded, ${e.message}`);
    }
  }
}

async function visit(tab, listen, address, folder) {
  const answers = [], notes = [];
  const running = new Set();
  let total = 0;
  let status = null;
  const keep = async (paused) => {
    const { requestId, request, resourceType, responseStatusCode: code, responseHeaders = [] } = paused;
    try {
      if (code === undefined || resourceType === "Media" || resourceType === "EventSource") return;
      if (resourceType === "Document" && status === null && !(code >= 300 && code < 400)) status = code;
      const answer = {
        method: request.method, url: request.url, type: resourceType, status: code, statusText: paused.responseStatusText ?? "",
        headers: responseHeaders.filter((h) => !DROPPED.has(h.name.toLowerCase())).map((h) => [h.name, h.value]), body: null,
      };
      // Its place is that of its headers, whenever the body ends.
      answers.push(answer);
      if ((code >= 300 && code < 400) || code === 204) return;
      const { body, base64Encoded } = await tab.send("Fetch.getResponseBody", { requestId });
      const bytes = Buffer.from(body, base64Encoded ? "base64" : "utf8");
      if (bytes.length > MAX_BODY || total + bytes.length > MAX_PAGE) {
        notes.push(`too large: ${request.url.slice(0, 200)}`);
        answers.splice(answers.indexOf(answer), 1);
        return;
      }
      total += bytes.length;
      answer.body = createHash("sha256").update(bytes).digest("hex").slice(0, 24);
      writeFileSync(join(folder, "bodies", answer.body), bytes);
    } catch (e) {
      notes.push(`no body: ${request.url.slice(0, 200)} (${e.message})`);
    } finally {
      await tab.send("Fetch.continueRequest", { requestId }).catch(() => {});
    }
  };
  listen("Fetch.requestPaused", (paused) => {
    const work = keep(paused).finally(() => running.delete(work));
    running.add(work);
  });
  await tab.send("Fetch.enable", { patterns: [{ urlPattern: "*", requestStage: "Response" }] });
  if (!(await open(tab, address))) notes.push("the load event did not come within 30 s");
  await sleep(8000);
  const shown = await look(tab, "document.title + '\\n' + (document.body?.innerText ?? '')");
  const refusal = status >= 400 ? `status ${status}` : shown.length < 1500 && REFUSED.test(shown) ? "a check for robots" : null;
  if (refusal) return { answers, refusal, notes };
  await scrollThrough(tab, MAX_SCROLLS, 400);
  await Promise.race([Promise.all(running), sleep(5000)]);
  return { answers, refusal: null, notes };
}

// --- chrome ---------------------------------------------------------------------------------------------------------

// Finite animations show their end and endless ones nothing, as darkraise-webpage shows them.
const SETTLE = `(() => {
  for (const a of document.getAnimations()) {
    try { if (a.effect?.getComputedTiming().endTime === Infinity) a.cancel(); else a.finish(); } catch { }
  }
})()`;

// Every element's border box by path, as darkraise-webpage writes it, with a name to find it by.
const COLLECT = `(() => {
  const round = (v) => Math.round(v * 100) / 100;
  const lines = [], labels = {};
  const visit = (el, path) => {
    let box = '-';
    if (el.getClientRects().length > 0) {
      const r = el.getBoundingClientRect();
      box = [r.left, r.top, r.width, r.height].map(round).join(' ');
    }
    lines.push(path + '\\t' + box);
    labels[path] = el.localName + (el.id ? '#' + el.id : '') + [...el.classList].slice(0, 3).map((c) => '.' + c).join('');
    if (el.localName === 'svg') return;
    const counts = {};
    for (const child of el.children) {
      const tag = child.localName;
      if (tag === 'head') continue;
      counts[tag] = (counts[tag] || 0) + 1;
      visit(child, path + '/' + tag + '[' + counts[tag] + ']');
    }
  };
  visit(document.documentElement, '/html[1]');
  return { boxes: lines.join('\\n') + '\\n', labels };
})()`;

// The text darkraise-webpage gives has no options of a select and has that of shadow trees, which innerText leaves out; the
// page is not looked at again after this.
const TEXT = `(() => {
  for (const select of document.querySelectorAll('select')) select.replaceChildren();
  const texts = [document.body?.innerText ?? ''];
  const enter = (root) => {
    for (const host of root.querySelectorAll('*')) {
      if (!host.shadowRoot) continue;
      if (host.checkVisibility()) for (const child of host.shadowRoot.children) if (child.checkVisibility()) texts.push(child.innerText ?? '');
      enter(host.shadowRoot);
    }
  };
  enter(document);
  return texts.join('\\n');
})()`;

// Gives every document of a tab the time of day of the recording and the same Math.random, as darkraise-webpage does
// (RecordedRandom.cs). The clock goes on at its own pace; workers keep the computer's.
function timeOf(recorded) {
  return `(() => {
    const before = ${Date.parse(recorded) - Date.now()}, Real = Date, real = Real.now;
    const now = () => real() + before;
    globalThis.Date = new Proxy(Real, {
      construct: (target, given, made) => Reflect.construct(target, given.length ? given : [now()], made === globalThis.Date ? target : made),
      apply: () => new Real(now()).toString(),
    });
    Real.now = now;
    Real.prototype.constructor = globalThis.Date;
    const origin = performance.timeOrigin + before;
    Object.defineProperty(Performance.prototype, "timeOrigin", { get: () => origin, enumerable: true, configurable: true });
    let state = 1;
    Math.random = () => {
      state = (state + 0x6D2B79F5) | 0;
      let mixed = Math.imul(state ^ (state >>> 15), state | 1);
      mixed ^= mixed + Math.imul(mixed ^ (mixed >>> 7), mixed | 61);
      return ((mixed ^ (mixed >>> 14)) >>> 0) / 4294967296;
    };
  })()`;
}

// Answers each request of a tab from a recording, the answers to one address in their order and the last one again and again.
async function answerFrom(tab, listen, folder, index, change) {
  const known = new Map();
  for (const answer of index.answers) {
    const key = `${answer.method} ${answer.url}`;
    known.set(key, [...(known.get(key) ?? []), answer]);
  }
  const missing = new Set();
  listen("Fetch.requestPaused", ({ requestId, request, resourceType }) => {
    const answers = known.get(`${request.method} ${request.url}`);
    const answer = answers && (answers.length > 1 ? answers.shift() : answers[0]);
    let reply;
    if (!answer || change.refuses(resourceType, request.url)) {
      if (!answer) missing.add(`${request.method} ${request.url}`);
      reply = tab.send("Fetch.failRequest", { requestId, errorReason: "ConnectionRefused" });
    } else {
      const body = answer.body ? change.body(answer, readFileSync(join(folder, "bodies", answer.body))) : Buffer.alloc(0);
      reply = tab.send("Fetch.fulfillRequest", {
        requestId, responseCode: answer.status, responsePhrase: answer.statusText || undefined,
        responseHeaders: answer.headers.map(([name, value]) => ({ name, value })), body: body.toString("base64"),
      });
    }
    reply.catch(() => {});
  });
  await tab.send("Fetch.enable", { patterns: [{ urlPattern: "*", requestStage: "Request" }] });
  if (index.recorded) await tab.send("Page.addScriptToEvaluateOnNewDocument", { source: timeOf(index.recorded) });
  return missing;
}

// All text in the box font: it is the only font of the system, no font is loaded, and those inside a style sheet are taken
// out of it (then the page's hashes of its sheets do not hold any more).
const BOX_FONT = {
  refuses: (type, url) => type === "Font" || /\.(woff2?|ttf|otf)(\?|$)/.test(url),
  body(answer, bytes) {
    const type = answer.headers.find(([name]) => name.toLowerCase() === "content-type")?.[1] ?? "";
    if (!/text\/(css|html)/i.test(type) || !bytes.includes("@font-face")) return bytes;
    const text = bytes.toString("latin1").replace(/@font-face(\s*\{[^}]*data:)/g, "@font-gone$1");
    return Buffer.from(type.includes("html") ? text.replace(/\bintegrity=/g, "data-was=") : text, "latin1");
  },
};
const OWN_FONTS = { refuses: () => false, body: (_, bytes) => bytes };

// The box font with all of its em above the baseline, as both sides use it: Chrome on Linux rounds no other line as we do.
function flatBoxFont(folder) {
  const font = readFileSync(BOX_FONT_FILE);
  for (let i = 0, count = font.readUInt16BE(4); i < count; i++) {
    const entry = 12 + 16 * i, name = font.toString("latin1", entry, entry + 4), at = font.readUInt32BE(entry + 8);
    for (const [table, ascent] of [["hhea", 4], ["OS/2", 68], ["OS/2", 74]]) {
      if (name !== table) continue;
      font.writeUInt16BE(1000, at + ascent);
      font.writeUInt16BE(0, at + ascent + 2);
    }
  }
  writeFileSync(join(folder, "WebBox.ttf"), font);
}

function boxFontOnly(work) {
  const folder = mkdtempSync(join(tmpdir(), "webview-fonts-"));
  flatBoxFont(folder);
  const config = join(folder, "fonts.conf");
  writeFileSync(config, `<?xml version="1.0"?><!DOCTYPE fontconfig SYSTEM "fonts.dtd">
<fontconfig><dir>${folder}</dir><cachedir>${folder}</cachedir></fontconfig>`);
  return work({ ...process.env, FONTCONFIG_FILE: config }).finally(() => rmSync(folder, { recursive: true, force: true }));
}

async function screenshot(tab, file, height = PICTURE_HEIGHT, width = WIDTH, scale = 1) {
  const { data } = await tab.cdp.send("Page.captureScreenshot", {
    format: "png", captureBeyondViewport: true, clip: { x: 0, y: 0, width, height, scale },
  }, tab.sessionId, PICTURE_TIMEOUT_MS);
  writeFileSync(file, Buffer.from(data, "base64"));
}

// The files of both comparisons stand beside each other.
const kindOf = (args) => (args.pageFonts ? "own." : "");

function forget(args, folder, side) {
  for (const file of readdirSync(folder))
    if (file.startsWith(`${side}.`) && file.startsWith(`${side}.own.`) === Boolean(args.pageFonts) || file === "pair.png" && !args.pageFonts)
      rmSync(join(folder, file));
}

async function chrome(args) {
  for (const { name, folder, index } of recordings(args)) {
    const to = (file) => join(folder, `chrome.${kindOf(args)}${file}`);
    const errors = [], said = [];
    forget(args, folder, "chrome");
    try {
      const missing = await boxFontOnly((env) => withTab(args, { env }, async (tab, listen) => {
        listen("Runtime.exceptionThrown", ({ exceptionDetails: e }) =>
          errors.push(`${e.exception?.description?.split("\n")[0] ?? `${e.text} ${e.exception?.value ?? ""}`}\t${e.url ?? ""}:${e.lineNumber + 1}`));
        listen("Runtime.consoleAPICalled", ({ type, args: values }) => {
          if (type === "error") said.push(values.map((v) => v.description ?? String(v.value ?? "")).join(" "));
        });
        await tab.send("Runtime.enable");
        const missing = await answerFrom(tab, listen, folder, index, args.pageFonts ? OWN_FONTS : BOX_FONT);
        await open(tab, index.address);
        await sleep(args.wait);
        await look(tab, SETTLE);
        const { boxes, labels } = await look(tab, COLLECT);
        writeFileSync(to("boxes"), boxes);
        writeFileSync(to("labels.json"), JSON.stringify(labels));
        await screenshot(tab, to("box.png"));
        writeFileSync(to("text"), (await look(tab, TEXT)) + "\n");
        return missing;
      }));
      writeFileSync(to("errors"), errors.map((line) => line.replace(/\n/g, " ") + "\n").join(""));
      writeFileSync(to("console"), said.map((line) => line.replace(/\s+/g, " ") + "\n").join(""));
      writeFileSync(to("missing"), [...missing].map((line) => line + "\n").join(""));
      if (!args.pageFonts) await withTab(args, {}, async (tab, listen) => {
        await answerFrom(tab, listen, folder, index, OWN_FONTS);
        await open(tab, index.address);
        await sleep(args.wait);
        await scrollThrough(tab, Math.ceil(PICTURE_HEIGHT / SCROLL_STEP), 200);
        await look(tab, SETTLE);
        await screenshot(tab, to("real.png"));
      });
      console.log(`${name}: ${errors.length} script errors, ${missing.size} requests not recorded`);
    } catch (e) {
      console.log(`${name}: failed, ${e.message}`);
    }
  }
}

// --- ours -----------------------------------------------------------------------------------------------------------

const CODES = { 0: "ok", 1: "not opened", 2: "bad arguments", 4: "stopped", 5: "output cut" };

function run(args, folder, address, output, options) {
  const at = (file) => join(folder, `ours.${kindOf(args)}${file}`);
  const out = openSync(at(output), "w"), errors = openSync(at(`${output}.log`), "w");
  const start = performance.now();
  const done = spawnSync(args.command, ["--replay", folder, "--size", `${WIDTH}x${HEIGHT}`, "--wait", `${args.wait}`,
    "--max-chars", "100000000", ...options, output, address], { stdio: ["ignore", out, errors], timeout: args.limit * 1000, killSignal: "SIGKILL" });
  closeSync(out);
  closeSync(errors);
  const seconds = Math.round((performance.now() - start) / 100) / 10;
  const result = done.error?.code === "ETIMEDOUT" ? "timeout" : done.error ? done.error.code : CODES[done.status] ?? `crash (${done.signal ?? done.status})`;
  const log = readFileSync(at(`${output}.log`), "utf8").trim();
  return { result, seconds, log: log.split("\n").slice(0, 3).join(" | ").slice(0, 400) };
}

async function ours(args) {
  if (!existsSync(args.command)) usage(`${args.command} is not built (dotnet build tests/Darkraise.Web.Command -c Release)`);
  const fonts = mkdtempSync(join(tmpdir(), "webview-fonts-"));
  flatBoxFont(fonts);
  for (const { name, folder, index } of recordings(args)) {
    forget(args, folder, "ours");
    const to = (file) => join(folder, `ours.${kindOf(args)}${file}`);
    const boxes = run(args, folder, index.address, "boxes",
      ["--fonts", fonts, args.pageFonts ? "--linux-lines" : "--no-page-fonts", "--also", `text=${to("text")}`, "--also", `report=${to("report")}`]);
    if (args.pageFonts) {
      writeFileSync(to("run.json"), JSON.stringify({ boxes }, null, 1));
      console.log(`${name}: ${boxes.result} ${boxes.seconds} s`);
      continue;
    }
    const picture = run(args, folder, index.address, "picture", ["--picture-height", `${PICTURE_HEIGHT}`]);
    writeFileSync(to("run.json"), JSON.stringify({ boxes, picture }, null, 1));
    let drawn = "";
    if (statSync(join(folder, "ours.picture")).size > 0) {
      try {
        await draw(args, folder);
      } catch (e) {
        drawn = `; the picture was not drawn: ${e.message}`;
      }
    }
    console.log(`${name}: ${boxes.result} ${boxes.seconds} s, picture ${picture.result} ${picture.seconds} s${drawn}`);
  }
  rmSync(fonts, { recursive: true });
}

// Chrome's drawing of our display list, and beside Chrome's own picture of the page at half size.
async function draw(args, folder) {
  const html = join(folder, "ours.html");
  writeFileSync(html, readFileSync(join(folder, "ours.picture")));
  rmSync(join(folder, "ours.picture"));
  await withTab(args, {}, async (tab) => {
    await open(tab, pathToFileURL(html).href);
    await screenshot(tab, join(folder, "ours.png"));
    if (!existsSync(join(folder, "chrome.real.png"))) return;
    const pair = join(folder, "pair.html");
    writeFileSync(pair, `<style>body{margin:0;background:#f0f}img{position:absolute;top:0}</style><img src="chrome.real.png"><img src="ours.png" style="left:${WIDTH + 20}px">`);
    await open(tab, pathToFileURL(pair).href);
    await screenshot(tab, join(folder, "pair.png"), PICTURE_HEIGHT, 2 * WIDTH + 20, 0.5);
    rmSync(pair);
  });
}

// --- compare --------------------------------------------------------------------------------------------------------

function readBoxes(file) {
  const boxes = new Map();
  for (const line of readFileSync(file, "utf8").split("\n")) {
    if (!line) continue;
    const [path, box] = line.split("\t");
    boxes.set(path, box === "-" ? null : box.split(" ").map(Number));
  }
  return boxes;
}

// The tree of both lists, children in the order of Chrome's and then those that only ours has.
function treeOf(theirs, ours) {
  const nodes = new Map();
  for (const path of [...theirs.keys(), ...ours.keys()]) {
    if (nodes.has(path)) continue;
    const node = { path, theirs: theirs.get(path), ours: ours.get(path), children: [] };
    nodes.set(path, node);
    nodes.get(path.slice(0, path.lastIndexOf("/")))?.children.push(node);
  }
  return nodes.get("/html[1]");
}

// Finds the first differences: those that no earlier sibling, ancestor or, for a height, descendant explains. Every element
// that differs counts for one of them. A width goes from the outside in, so one that the content gives is its box's.
export function firstDifferences(theirs, ours) {
  const causes = [];
  let differing = 0;
  const differs = (by) => Math.abs(by) > TOLERANCE;
  const found = (node, what, by) => {
    const cause = { path: node.path, what, by: Math.round(Math.abs(by)), theirs: node.theirs, ours: node.ours, count: 0, into: null };
    causes.push(cause);
    return cause;
  };
  const final = (cause) => (cause?.into ? final(cause.into) : cause);
  const sizeOf = (node) => node.children.reduce((sum, child) => sum + sizeOf(child), 1);

  // around is what the parent's place and width differ by and for what cause, before the cause of what an earlier sibling
  // differs by. Gives back what the next siblings may owe their differences to.
  const visit = (node, around, before) => {
    if (!node.theirs !== !node.ours) {
      const [, , width, height] = node.theirs ?? node.ours;
      const what = node.theirs ? (node.ours === undefined ? "no element" : "no box") : node.theirs === undefined ? "only ours" : "only our box";
      const cause = final(before)?.what === what && final(before).parent === around.path ? before : Object.assign(found(node, what, height || width), { parent: around.path });
      const size = sizeOf(node);
      cause.count += size;
      differing += size;
      return width > 0 && height > 0 ? cause : null;
    }
    // A box in neither: its children stand in the parent's.
    let inside = { ...around, path: node.path };
    let moved = null, wide = null, by = null;
    if (node.theirs) {
      by = node.ours.map((value, i) => value - node.theirs[i]);
      const [x, y] = [by[0] - around.x, by[1] - around.y];
      if (differs(x) || differs(y))
        moved = before ?? around.wide ?? found(node, !differs(y) ? "x" : differs(x) ? "x and y" : "y", Math.max(Math.abs(x), Math.abs(y)));
      if (differs(by[2])) wide = around.wide ?? before ?? moved ?? found(node, "width", by[2]);
      inside = { path: node.path, x: by[0], y: by[1], moved: moved ?? around.moved, wide };
    }
    let first = node.theirs ? null : before;
    for (const child of node.children) first = visit(child, inside, first) ?? first;
    // What made a sibling higher stretched this one with it.
    for (const child of node.children)
      if (child.tall?.what === "height" && child.tall.path === child.path)
        child.tall.into = node.children.find((one) => one.tall && one.tall !== child.tall && final(one.tall) !== child.tall && !differs(one.high - child.high))?.tall ?? null;
    if (!node.theirs) return first === before ? null : first;
    if (differs(by[3])) {
      node.high = by[3];
      node.tall = wide ?? first ?? found(node, "height", by[3]);
    }
    if (by.some(differs)) {
      differing++;
      // Small shifts of its ancestors, none of them a difference by itself, can add up to one.
      (moved ?? wide ?? (differs(by[0]) || differs(by[1]) ? around.moved : null) ?? node.tall ?? before
        ?? found(node, "x and y", Math.max(Math.abs(by[0]), Math.abs(by[1])))).count++;
    }
    return moved ?? wide ?? node.tall ?? null;
  };
  visit(treeOf(theirs, ours), { path: "", x: 0, y: 0, moved: null, wide: null }, null);
  for (const cause of causes) if (cause.into) final(cause).count += cause.count;
  return { causes: causes.filter((cause) => !cause.into).sort((a, b) => b.count - a.count), differing };
}

const wordsOf = (text) => text.match(/[\p{Script=Han}\p{Script=Hiragana}\p{Script=Katakana}]|[\p{L}\p{N}\p{M}]+/gu) ?? [];

// The share of Chrome's words that ours has too, each as often as it is there, and how many words only ours has.
function wordsShared(theirs, ours) {
  const left = new Map();
  for (const word of wordsOf(ours)) left.set(word, (left.get(word) ?? 0) + 1);
  const words = wordsOf(theirs);
  const missing = [];
  for (const word of words) {
    const count = left.get(word) ?? 0;
    if (count > 0) left.set(word, count - 1);
    else missing.push(word);
  }
  return { count: words.length, share: words.length ? 1 - missing.length / words.length : 1, missing, extra: [...left.values()].reduce((a, b) => a + b, 0) };
}

function scriptErrors(at) {
  // Only the message: the places and the names in front differ between the engines.
  const plain = (text) => text.replace(/^(Uncaught )?(\(in promise\) )?/, "").replace(/\s+/g, " ").trim();
  const theirs = new Set(readFileSync(at("chrome.errors"), "utf8").split("\n").map((line) => plain(line.split("\t")[0])));
  return readFileSync(at("ours.report"), "utf8").split("\n").filter((line) => line.split("\t")[1] === "Script")
    .map((line) => ({ place: line.split("\t")[2], message: line.split("\t")[3] }))
    .filter((error) => ![...theirs].some((other) => other && plain(error.message).includes(other)));
}

function compare(args) {
  console.log(["page".padEnd(18), "result".padEnd(10), "secs", "text", "extra", "elements", "differ", "first", "errors", "limits", "not recorded"].join("  "));
  for (const { name, folder } of recordings(args)) {
    const at = (file) => join(folder, file.replace(".", `.${kindOf(args)}`));
    if (["chrome.boxes", "chrome.text", "chrome.missing", "ours.run.json"].some((file) => !existsSync(at(file)))) {
      console.log(`${name.padEnd(18)}  not replayed in both`);
      continue;
    }
    const { boxes: { result, seconds, log } } = JSON.parse(readFileSync(at("ours.run.json"), "utf8"));
    if (!existsSync(at("ours.report"))) {
      console.log(`${name.padEnd(18)}  ${result} after ${seconds} s: ${log}`);
      continue;
    }
    const theirs = readBoxes(at("chrome.boxes")), our = readBoxes(at("ours.boxes"));
    const labels = JSON.parse(readFileSync(at("chrome.labels.json"), "utf8"));
    const { causes, differing } = firstDifferences(theirs, our);
    const words = wordsShared(readFileSync(at("chrome.text"), "utf8"), readFileSync(at("ours.text"), "utf8"));
    const errors = scriptErrors(at);
    const report = readFileSync(at("ours.report"), "utf8").split("\n").map((line) => line.split("\t"));
    const asked = readFileSync(at("chrome.missing"), "utf8").split("\n");
    const missing = report.filter(([severity]) => severity === "not recorded").map((line) => line[3]);
    const own = missing.filter((request) => !asked.includes(request));
    // Those of time depend on what else the machine does, and so may what the page shows after them.
    const limits = report.filter(([, kind]) => kind === "Limit").map((line) => line[3]);
    const said = readFileSync(at("chrome.console"), "utf8");
    const complaints = report.filter(([severity, kind]) => severity === "console" && kind === "Error").map((line) => line[3])
      .filter((message) => !said.includes(message.slice(0, 80)));
    console.log([name.padEnd(18), result.padEnd(10), String(seconds).padStart(4), `${Math.floor(words.share * 100)}%`.padStart(4), String(words.extra).padStart(5),
      String(theirs.size).padStart(8), String(differing).padStart(6), String(causes.length).padStart(5), String(errors.length).padStart(6), String(limits.length).padStart(6), String(missing.length).padStart(12)].join("  "));
    const box = (b) => (b === undefined ? "no element" : b === null ? "no box" : b.join(" "));
    const lines = [
      `${name}: ${result} in ${seconds} s; ${theirs.size} elements in Chrome, ${our.size} in ours, ${differing} differ by more than ${TOLERANCE} px from ${causes.length} first differences`,
      "", "First differences, by the elements that owe theirs to them:",
      ...causes.slice(0, 40).map((c) => `${String(c.count).padStart(6)}  ${c.what} by ${c.by}  ${labels[c.path] ?? "?"}\n        Chrome ${box(c.theirs)}, ours ${box(c.ours)}\n        ${c.path}`),
      "", `Words: ${words.count} in Chrome, ${words.missing.length} of them not in ours, ${words.extra} only in ours`,
      `  missing: ${words.missing.slice(0, 60).join(" ")}`,
      "", `Script errors that Chrome does not have: ${errors.length}`, ...errors.slice(0, 40).map((e) => `  ${e.place}\t${e.message.slice(0, 300)}`),
      "", `Limits of ours that the page met: ${limits.length}`, ...limits.map((message) => `  ${message.slice(0, 300)}`),
      "", `Console errors that Chrome does not have: ${complaints.length}`, ...complaints.slice(0, 20).map((message) => `  ${message.slice(0, 400)}`),
      "", `Requests without a recorded answer that Chrome did not make: ${own.length}`, ...own.slice(0, 20).map((request) => `  ${request.slice(0, 200)}`),
    ];
    writeFileSync(at("compare.txt"), lines.join("\n") + "\n");
    if (args.names.length > 0) console.log(lines.slice(2, 4 + 3 * MAX_NAMED).filter((line) => !line.startsWith("        /")).join("\n") + `\n(${at("compare.txt")})`);
  }
}

async function main() {
  const args = parseArgs(process.argv.slice(2));
  checkFolder(args.data);
  await { record, chrome, ours, compare }[args.step](args);
}

if (process.argv[1] && resolve(process.argv[1]) === fileURLToPath(import.meta.url)) {
  main().catch((e) => {
    console.error(`sites.mjs: ${e.stack ?? e.message}`);
    process.exit(1);
  });
}
