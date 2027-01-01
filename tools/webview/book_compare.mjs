#!/usr/bin/env node
// Compares the sections of a book in Chrome and in darkraise-webpage (tests/Darkraise.Web.Command), set in the same fonts:
// the boxes of all block elements, how many lines they have, and the rectangles of links.
//
//   dotnet build tests/Darkraise.Web.Command -c Release
//   node tools/webview/book_compare.mjs --font NAME=FILE [--font NAME=FILE]... [--size WxH] [--tolerance PX] [--section TEXT]
//       [--css TEXT] [--show N] [--out DIR] [--command PATH] [--chrome PATH]  BOOK|PAGE.html...
//
// NAME is the family name inside the font file; the fonts after the first are for the characters that it lacks. The sections
// are as BookPages lays them out, without its page breaks. --size is the room for text, by default that of BookPageOptions;
// --section takes only the sections whose path holds a text; --css is added to every page; --out keeps the pages; --show
// prints at most N differences of a section (default 20). A page that is no book is compared as it is.
//
// A block that is only as far down as the blocks before it have pushed it is counted as moved, not as different. Exit 1 when
// a block or a link differs.

import { execFileSync, spawnSync } from "node:child_process";
import { copyFileSync, mkdirSync, mkdtempSync, readFileSync, rmSync, writeFileSync } from "node:fs";
import { tmpdir } from "node:os";
import { basename, dirname, join, resolve } from "node:path";
import { fileURLToPath, pathToFileURL } from "node:url";
import { Cdp, Tab, fontCoverage, launchChrome } from "./reference.mjs";

const ROOT = resolve(dirname(fileURLToPath(import.meta.url)), "..", "..");

function parseArgs(argv) {
  const args = {
    font: [], size: "463x698", tolerance: 1, section: "", css: "", show: 20, out: "", books: [],
    chrome: process.env.CHROME || "/usr/bin/google-chrome",
    command: join(ROOT, "tests", "Darkraise.Web.Command", "bin", "Release", "net11.0", "darkraise-webpage"),
  };
  for (let i = 0; i < argv.length; i++) {
    const name = argv[i].replace(/^--/, "");
    if (name === argv[i]) {
      args.books.push(resolve(name));
      continue;
    }
    const value = argv[++i];
    if (!(name in args) || name === "books" || value === undefined) throw new Error(`${argv[i - 1]} is not an option with a value`);
    if (Array.isArray(args[name])) args[name].push(value);
    else args[name] = typeof args[name] === "number" ? Number(value) : value;
  }
  if (args.books.length === 0 || args.font.length === 0) throw new Error("name a book and a font; the head of the file lists the options");
  return args;
}

// The fonts are synthesised by neither side: every weight and slant takes the one face.
export function fontSheet(fonts) {
  const faces = fonts.map(({ name, file }) =>
    `@font-face { font-family: "${name}"; font-weight: 1 1000; src: url("${pathToFileURL(file).href}"); }`);
  const family = fonts.map(({ name }) => `"${name}"`).join(", ");
  return `${faces.join("\n")}\n*, *::before, *::after, *::marker { font-family: ${family} !important; font-synthesis: none !important; }`;
}

// --- The two sides --------------------------------------------------------------------------------------------------

// Elements as [path, box, lines, parts of an inline element or null, whether it is a link, beginning of its text,
// writing mode of the element around it].
// The fonts are the page's last ones, after those of the book.
const collect = (fonts) => `(async () => {
  const faces = await Promise.all([...document.fonts].slice(-${fonts}).map((face) => face.load()));
  if (faces.length < ${fonts}) throw new Error("a font is missing");
  await Promise.all([...document.images].map((image) => image.decode().catch(() => {})));
  await new Promise((r) => requestAnimationFrame(() => requestAnimationFrame(r)));
  const elements = [], boxOf = (r) => [r.left, r.top, r.width, r.height];
  const visit = (el, path) => {
    const rects = [...el.getClientRects()], tops = new Set(), isVertical = getComputedStyle(el).writingMode !== "horizontal-tb";
    if (rects.length > 0)
      for (const child of el.childNodes) {
        if (child.nodeType !== Node.TEXT_NODE || child.data.trim() === "") continue;
        const range = document.createRange();
        range.selectNodeContents(child);
        for (const r of range.getClientRects()) if (r.width > 0 && r.height > 0) tops.add(Math.round((isVertical ? r.left : r.top) * 4));
      }
    const isInline = getComputedStyle(el).display === "inline" && !["IMG", "VIDEO", "INPUT"].includes(el.tagName);
    elements.push([path, rects.length === 0 ? null : boxOf(el.getBoundingClientRect()), tops.size,
      isInline ? rects.map(boxOf) : null, el.tagName === "A", el.textContent.trim().replace(/\\s+/g, " ").slice(0, 40),
      getComputedStyle(el.parentElement ?? el).writingMode]);
    if (el.localName === "svg") return;
    const counts = {};
    for (const child of el.children) {
      if (child.localName === "head") continue;
      counts[child.localName] = (counts[child.localName] || 0) + 1;
      visit(child, path + "/" + child.localName + "[" + counts[child.localName] + "]");
    }
  };
  visit(document.documentElement, "/html[1]");
  return { elements, text: document.body.innerText };
})()`;

export function readLines(output) {
  const numbers = (text) => text.split(" ").map(Number);
  return output.split("\n").filter((line) => line !== "").map((line) => {
    const [path, box, lines, parts] = line.split("\t");
    return [path, box === "-" ? null : numbers(box), Number(lines), parts === "" ? [] : parts.split(";").map(numbers)];
  });
}

// --- The comparison -------------------------------------------------------------------------------------------------

const shown = (box) => box?.map((v) => Math.round(v * 100) / 100).join(" ") ?? "-";

// The parts from the top left, those of a line that touch as one: for an element without a background or a border Chrome gives
// one for each level of its text.
function joined(parts) {
  const all = [];
  for (const part of parts.toSorted((a, b) => a[1] - b[1] || a[0] - b[0])) {
    const last = all.at(-1);
    if (last && Math.abs(last[1] - part[1]) < 0.1 && Math.abs(last[3] - part[3]) < 0.1 && part[0] - last[0] - last[2] < 0.1) last[2] = part[0] + part[2] - last[0];
    else all.push([...part]);
  }
  return all;
}

// A box as in a page from top to bottom, for what stands in vertical text.
const flat = (box, mode) => mode === "vertical-rl" ? [box[1], -box[0] - box[2], box[3], box[2]]
  : mode === "vertical-lr" ? [box[1], box[0], box[3], box[2]] : box;

// What differs by more than the tolerance; `moved` counts the blocks that only those before them have pushed down or up.
export function compareElements(ours, theirs, tolerance) {
  const result = { blocks: 0, lines: 0, equal: 0, moved: 0, links: 0, equalLinks: 0, differences: [] };
  const far = (a, b) => Math.abs(a - b) > tolerance;
  // How far the last block is from Chrome's place at its top and at its bottom.
  let push = [0, 0];
  for (let i = 0; i < Math.max(ours.length, theirs.length); i++) {
    if (ours[i]?.[0] !== theirs[i]?.[0]) {
      result.differences.push({ path: theirs[i]?.[0] ?? "(none)", what: `our element is ${ours[i]?.[0] ?? "(none)"}` });
      return result;
    }
    const [path, box, lines, parts] = ours[i], [, chromeBox, chromeLines, chromeParts, isLink, text, mode] = theirs[i];
    const differs = (what) => result.differences.push({ path, text, what });
    if (chromeParts === null) {
      result.blocks++;
      result.lines += chromeLines;
      if (box === null || chromeBox === null) {
        if (box === chromeBox) result.equal++;
        else differs(`box ${shown(box)}, Chrome ${shown(chromeBox)}`);
        continue;
      }
      const [own, other] = [flat(box, mode), flat(chromeBox, mode)];
      const moved = own[1] - other[1];
      const found = [];
      if (lines !== chromeLines) found.push(`${lines} lines, Chrome ${chromeLines}`);
      if ([0, 2, 3].some((k) => far(own[k], other[k])) || push.every((by) => far(moved, by))) found.push(`box ${shown(box)}, Chrome ${shown(chromeBox)}`);
      if (found.length > 0) differs(found.join("; "));
      else if (far(moved, 0)) result.moved++;
      else result.equal++;
      push = [moved, moved + own[3] - other[3]];
      continue;
    }
    if (!isLink) continue;
    result.links++;
    const ourParts = joined(parts.map((part) => flat(part, mode))), theirParts = joined(chromeParts.map((part) => flat(part, mode)));
    const isEqual = ourParts.length === theirParts.length
      && ourParts.every((part, k) => !far(part[0], theirParts[k][0]) && !far(part[2], theirParts[k][2]) && push.some((by) => !far(part[1] - theirParts[k][1], by)));
    if (isEqual) result.equalLinks++;
    else differs(`link ${ourParts.map(shown).join("; ") || "-"}, Chrome ${theirParts.map(shown).join("; ") || "-"}`);
  }
  return result;
}

async function main() {
  const args = parseArgs(process.argv.slice(2));
  const fonts = args.font.map((f) => ({ name: f.slice(0, f.indexOf("=")), file: resolve(f.slice(f.indexOf("=") + 1)) }));
  const covers = fonts.map(({ file }) => fontCoverage(readFileSync(file)));
  const [width, height] = args.size.split("x").map(Number);
  const work = mkdtempSync(join(tmpdir(), "book-compare-"));
  const fontFolder = join(work, "fonts");
  mkdirSync(fontFolder);
  fonts.forEach(({ file }, i) => copyFileSync(file, join(fontFolder, `${i}-${basename(file)}`)));
  const { chrome, url } = await launchChrome(args.chrome, join(work, "profile"));
  let differing = 0;
  try {
    const cdp = await Cdp.connect(url);
    for (const [index, book] of args.books.entries()) {
      const isPage = /\.html?$/.test(book), name = basename(book);
      const folder = isPage ? dirname(book) : args.out ? join(resolve(args.out), name) : join(work, `book${index}`);
      const sections = isPage ? [name] : execFileSync(args.command, ["--to", folder, "sections", book], { encoding: "utf8" })
        .split("\n").filter((section) => section !== "" && section.includes(args.section));
      const total = { blocks: 0, lines: 0, equal: 0, moved: 0, links: 0, equalLinks: 0, different: 0 }, lacking = new Set();
      for (const section of sections) {
        const file = isPage ? join(folder, `.${process.pid}.${section}`) : join(folder, section);
        const html = readFileSync(join(folder, section), "utf8"), sheet = `<style>${fontSheet(fonts)}\n${args.css}</style>`;
        writeFileSync(file, html.includes("</head>") ? html.replace("</head>", () => `${sheet}</head>`) : html + sheet);
        try {
          const ran = spawnSync(args.command, ["--fonts", fontFolder, "--shaped", "--size", args.size, "--max-chars", "100000000", "lines", file],
            { encoding: "utf8", maxBuffer: 1 << 28 });
          if (ran.status !== 0) throw new Error(`darkraise-webpage gave ${ran.status}: ${ran.stderr}`);
          const theirs = await load(cdp, file, width, height, fonts.length);
          for (const c of theirs.text) if (/\S/.test(c) && !covers.some((covered) => covered(c.codePointAt(0)))) lacking.add(c);
          const found = compareElements(readLines(ran.stdout), theirs.elements, args.tolerance);
          for (const key of Object.keys(total)) total[key] += key === "different" ? found.differences.length : found[key];
          if (found.differences.length > 0) console.log(`${name} ${section}: ${found.differences.length} different`);
          for (const { path, text, what } of found.differences.slice(0, args.show)) console.log(`  ${path}\t${what}\t${text ?? ""}`);
        } finally {
          if (isPage) rmSync(file);
        }
      }
      console.log(`${name}: ${sections.length} sections, ${total.blocks} blocks with ${total.lines} lines: ${total.equal} equal, ${total.moved} moved; `
        + `${total.links} links: ${total.equalLinks} equal; ${total.different} differences`);
      if (lacking.size > 0)
        console.log(`  in no font: ${[...lacking].map((c) => `U+${c.codePointAt(0).toString(16).toUpperCase().padStart(4, "0")}`).join(" ")}`);
      differing += total.different;
    }
    cdp.ws.close();
  } finally {
    chrome.kill("SIGTERM");
    await new Promise((r) => (chrome.exitCode !== null ? r() : chrome.once("exit", r)));
    rmSync(work, { recursive: true, force: true });
  }
  process.exit(differing > 0 ? 1 : 0);
}

async function load(cdp, file, width, height, fonts) {
  const { targetId } = await cdp.send("Target.createTarget", { url: "about:blank" });
  const { sessionId } = await cdp.send("Target.attachToTarget", { targetId, flatten: true });
  const tab = new Tab(cdp, sessionId);
  await tab.send("Page.enable");
  await tab.send("Network.enable");
  await tab.send("Network.emulateNetworkConditions", { offline: true, latency: 0, downloadThroughput: -1, uploadThroughput: -1 });
  await tab.send("Emulation.setDeviceMetricsOverride", { width, height, deviceScaleFactor: 1, mobile: false });
  const loaded = cdp.waitFor("Page.loadEventFired", sessionId);
  await tab.send("Page.navigate", { url: pathToFileURL(file).href });
  await loaded;
  const state = await tab.evaluate(collect(fonts));
  await cdp.send("Target.closeTarget", { targetId });
  return state;
}

if (process.argv[1] && import.meta.url === pathToFileURL(resolve(process.argv[1])).href)
  main().catch((e) => {
    console.error(`book_compare.mjs: ${e.stack ?? e.message}`);
    process.exit(2);
  });
