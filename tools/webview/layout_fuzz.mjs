#!/usr/bin/env node
// Compares the boxes of random small documents in Chrome and in darkraise-webpage (tests/Darkraise.Web.Command), and
// reduces each document that differs to the fewest elements and declarations that still do.
//
//   dotnet build tests/Darkraise.Web.Command -c Release
//   node tools/webview/layout_fuzz.mjs [--seed N] [--count N] [--kinds block,inline,flex,grid,table,list,position,float,direction,writing-mode]
//       [--tolerance PX] [--shrink N] [--skip REGEX]... [--html FILE]... [--chrome PATH] [--command PATH]
//
// The same seed gives the same documents. --kinds limits what is generated; --shrink N reduces at most the first N
// differing documents (default 20) and prints the reductions grouped by what they hold; --skip drops the reductions whose
// HTML matches, for causes already known; --html compares the body in a file instead and prints both sides' boxes. Every
// document uses the box font and only properties and display values that floor.json lists. Exit 1 when a document differs.
//
// The kinds list, direction and writing-mode are made only when they are named. direction gives every other kind directions,
// isolates, logical sides and words of both directions; a document that differs from left to right as well, in Latin letters
// with its sides as they are or exchanged, is counted and not reduced. writing-mode sets them all in vertical text, with changes
// of the mode and the orientation and ideographs; there what differs in horizontal text too is counted, with its sides as
// they are or turned.

import { spawn } from "node:child_process";
import { mkdtempSync, readFileSync, rmSync, writeFileSync } from "node:fs";
import { tmpdir } from "node:os";
import { dirname, join, resolve } from "node:path";
import { createInterface } from "node:readline";
import { fileURLToPath } from "node:url";
import { Cdp, FONT_SHEET, Tab, launchChrome } from "./reference.mjs";

const ROOT = resolve(dirname(fileURLToPath(import.meta.url)), "..", "..");
const FONTS = join(ROOT, "tests", "assets", "verification", "webview");
const WIDTH = 800, HEIGHT = 600;
const BASE = "body { margin: 0; } table { border-spacing: 2px; }";
// Chrome's widths have up to 1/64 px more for each part of one level, which is less than a layout without its float sums can
// tell. Without this, a line of two words is often exactly as wide as the word its box is made for.
const SPACED = " body { word-spacing: 1px; }";
const BATCH = 200;
const MAX_ROUNDS = 60;

function parseArgs(argv) {
  const args = {
    seed: 1, count: 1000, tolerance: 0.3, shrink: 20, skip: [], html: [],
    kinds: ["block", "inline", "flex", "grid", "table", "position", "float"],
    chrome: process.env.CHROME || "/usr/bin/google-chrome",
    command: join(ROOT, "tests", "Darkraise.Web.Command", "bin", "Release", "net11.0", "darkraise-webpage"),
  };
  for (let i = 0; i < argv.length; i += 2) {
    const name = argv[i].replace(/^--/, ""), value = argv[i + 1];
    if (!argv[i].startsWith("--") || !(name in args) || value === undefined) {
      console.error(`layout_fuzz.mjs: ${argv[i]} is not an option with a value; the head of the file lists them`);
      process.exit(2);
    }
    if (Array.isArray(args[name]) && name !== "kinds") args[name].push(value);
    else args[name] = name === "kinds" ? value.split(",") : typeof args[name] === "number" ? Number(value) : value;
  }
  return args;
}

// --- Documents ------------------------------------------------------------------------------------------------------

// A node is a string of text or { tag, style: { property: value }, attributes, children }.

function random(seed) {
  let state = seed >>> 0;
  return () => {
    state = (state + 0x6d2b79f5) >>> 0;
    let t = state;
    t = Math.imul(t ^ (t >>> 15), t | 1);
    t ^= t + Math.imul(t ^ (t >>> 7), t | 61);
    return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
  };
}

const DISPLAYS = {
  block: ["block", "block", "flow-root"], inline: ["inline", "inline-block"], flex: ["flex", "flex", "inline-flex"],
  grid: ["grid", "grid", "inline-grid"], table: ["table", "inline-table"], list: ["list-item"],
};
const FEATURES = ["position", "float", "direction", "writing-mode"];
// Supported, but on no page of the survey that floor.json comes from.
const BEYOND_FLOOR = ["direction", "unicode-bidi", "list-style-position", "writing-mode", "text-orientation"];
const LETTERS = ["abcdefgh", "abcdefgh", "\u05d0\u05d1\u05d2\u05d3\u05d4\u05d5", "\u05d0\u05d1\u05d2\u05d3\u05d4\u05d5", "\u0633\u0644\u0627\u0645", "1234", "\u0661\u0662"];
const ISOLATES = ["embed", "isolate", "bidi-override", "isolate-override", "plaintext"];
const MODES = ["vertical-rl", "vertical-rl", "vertical-lr"];
const UPRIGHT = [..."\u6f22\u3042\u30a2\u65e5"];

class Generator {
  constructor(seed, kinds) {
    this.next = random(seed);
    this.kinds = kinds;
    this.left = 0;
    this.directed = kinds.includes("direction");
    this.vertical = kinds.includes("writing-mode");
  }

  chance(p) { return this.next() < p; }
  whole(least, most) { return least + Math.floor(this.next() * (most - least + 1)); }
  pick(list) { return list[Math.floor(this.next() * list.length)]; }

  document() {
    this.left = this.whole(3, 11);
    const nodes = Array.from({ length: this.whole(1, 2) }, () => this.element(0, null)).filter(Boolean);
    if (this.vertical) {
      const style = { "writing-mode": this.pick(MODES), ...(this.chance(0.3) && { height: "300px" }), ...(this.chance(0.3) && { "text-orientation": this.pick(["sideways", "upright"]) }) };
      return [{ tag: "div", style, children: nodes }];
    }
    return this.directed ? [{ tag: "div", attributes: { dir: this.pick(["rtl", "rtl", "rtl", "ltr"]) }, style: {}, children: nodes }] : nodes;
  }

  px(most) { return `${this.whole(0, most)}px`; }
  length(most) {
    return this.pick([
      () => this.px(most), () => this.px(most), () => `${this.whole(1, 24) * 5}%`, () => `${this.whole(1, 8) / 2}em`,
      () => `calc(${this.whole(1, 9) * 10}% - ${this.whole(0, 20)}px)`,
    ])();
  }
  size(most) { return this.chance(0.25) ? this.pick(["auto", "min-content", "max-content", "fit-content"]) : this.length(most); }

  text() {
    if (!this.directed && !this.vertical) return Array.from({ length: this.whole(1, 6) }, () => "x".repeat(this.whole(1, 7))).join(" ");
    const words = Array.from({ length: this.whole(1, 6) }, () => this.word()).join(this.chance(0.04) ? "\t" : " ");
    return (this.chance(0.3) ? " " : "") + words + (this.chance(0.3) ? " " : "");
  }

  word() {
    if (this.vertical) return (this.chance(0.6) ? ["x"] : UPRIGHT).flatMap((letter) => Array.from({ length: this.whole(0, 3) }, () => letter)).join("") || "x";
    const letters = this.pick(LETTERS);
    let word = Array.from({ length: this.whole(1, 6) }, () => this.pick([...letters])).join("");
    if (this.chance(0.08)) word = `(${word})`;
    if (this.chance(0.1)) word += this.pick([".", ",", "!", ":"]);
    if (this.chance(0.03)) word += "\u00ad" + this.pick(["ab", "\u05d0\u05d1"]);
    return word;
  }

  // Flex boxes, grids and tables are horizontal here in vertical text too, which is known: they say so themselves.
  writingMode(style, parent) {
    if (isIsland(style.display)) style["writing-mode"] = "horizontal-tb";
    else if (this.chance(["flex", "grid", "cell"].includes(parent) ? 0.35 : 0.1)) style["writing-mode"] = this.pick([...MODES, "horizontal-tb", "horizontal-tb"]);
    if (this.chance(0.08)) style["text-orientation"] = this.pick(["mixed", "upright", "sideways"]);
  }

  direction(node, display) {
    const { style } = node;
    if (this.chance(0.15)) node.attributes = { dir: this.pick(["ltr", "rtl", "auto"]) };
    else if (this.chance(0.1)) style.direction = this.pick(["ltr", "rtl"]);
    if (this.chance(0.06)) style["unicode-bidi"] = this.pick(ISOLATES);
    if (display === "inline" && this.chance(0.1)) node.tag = "bdi";
    else if (display === "inline" && this.chance(0.05)) [node.tag, node.attributes] = ["bdo", { dir: this.pick(["ltr", "rtl"]) }];
    for (const side of ["left", "right"])
      for (const property of Object.keys(style))
        if (property.endsWith(`-${side}`) && this.chance(0.3)) {
          const logical = property.replace(side, side === "left" ? "inline-start" : "inline-end");
          style[logical] = style[property];
          delete style[property];
        }
    for (const side of ["left", "right"])
      if (style[side] && this.chance(0.3)) {
        style[side === "left" ? "inset-inline-start" : "inset-inline-end"] = style[side];
        delete style[side];
      }
    if (style["text-align"] && this.chance(0.5)) style["text-align"] = this.pick(["start", "end", "left"]);
    if (style["justify-content"] && this.chance(0.5)) style["justify-content"] = this.pick(["left", "right", "start", "end"]);
    if (style["justify-self"] && this.chance(0.5)) style["justify-self"] = this.pick(["left", "right", "self-start", "self-end"]);
    if (style["justify-items"] && this.chance(0.4)) style["justify-items"] = this.pick(["left", "right", "self-start", "self-end"]);
  }

  element(depth, parent) {
    if (this.left-- <= 0) return null;
    const flow = this.kinds.filter((k) => !FEATURES.includes(k));
    const kind = parent === "inline" && this.chance(0.8) && flow.includes("inline") ? "inline" : this.pick(flow);
    if (kind === "table" && this.chance(0.5)) return this.table(depth);
    const display = this.pick(DISPLAYS[kind]);
    const style = {};
    // Chrome's own style sheet isolates the text of a div for its direction, inline ones too, which moves line breaks.
    const tag = kind === "inline" ? "span" : kind === "list" ? "li" : "div";
    if (!["block", "inline", "list-item"].includes(display)) style.display = display;
    this.box(style, display);
    if (parent === "flex") this.flexItem(style);
    if (parent === "grid") this.gridItem(style);
    if (kind === "flex") this.flexBox(style);
    if (kind === "grid") this.gridBox(style);
    if (kind === "table" && this.vertical) style["writing-mode"] = "horizontal-tb";
    if (kind === "table") return { tag: "div", style: this.tableBox(style), children: this.rows(depth, "div") };
    this.words(style);
    if (kind === "list" && this.chance(0.1)) style["list-style-position"] = "inside";
    const inside = kind === "flex" || kind === "grid" || kind === "table" ? kind : this.pick(["block", "inline"]);
    const children = [];
    for (let i = this.whole(depth === 0 ? 1 : 0, 4); i > 0; i--) {
      if (depth >= 4 || this.chance(0.35)) children.push(this.text());
      else children.push(this.element(depth + 1, inside));
    }
    // Two texts side by side are one text to the parser.
    // A box of no content shows itself by its size alone.
    if (!children.some(Boolean) && (kind !== "block" || !style.height)) children.push(this.text());
    const kept = children.filter(Boolean).filter((c, i, all) => typeof c !== "string" || typeof all[i - 1] !== "string");
    const node = { tag, style, children: kept };
    if (this.directed) {
      this.direction(node, display);
      node.children = spaced(kept);
    }
    if (this.vertical) this.writingMode(style, parent);
    return kind === "list" ? { tag: this.pick(["ul", "ol"]), style: {}, children: [node] } : node;
  }

  box(style, display) {
    if (this.chance(0.35)) style.width = this.size(300);
    if (this.chance(0.3)) style.height = this.size(120);
    if (this.chance(0.1)) style["min-width"] = this.size(200);
    if (this.chance(0.1)) style["max-width"] = this.size(200);
    if (this.chance(0.1)) style["min-height"] = this.size(80);
    if (this.chance(0.1)) style["max-height"] = this.size(80);
    if (this.chance(0.15)) style["box-sizing"] = "border-box";
    if (this.chance(0.06)) style["aspect-ratio"] = this.pick(["1", "2", "3 / 2", "1 / 2"]);
    for (const side of ["top", "right", "bottom", "left"]) {
      if (this.chance(0.12))
        style[`margin-${side}`] = this.chance(0.25) ? "auto" : this.chance(0.2) ? `-${this.px(20)}` : this.chance(0.2) ? "5%" : this.px(30);
      if (this.chance(0.1)) style[`padding-${side}`] = this.chance(0.2) ? "5%" : this.px(20);
      if (this.chance(0.07)) style[`border-${side}`] = `${this.whole(1, 6)}px solid`;
    }
    if (this.chance(0.07)) style.overflow = "hidden";
    if (this.kinds.includes("float")) this.floating(style);
    if (this.kinds.includes("position") && this.chance(0.15)) {
      style.position = this.pick(["relative", "relative", "absolute", "absolute", "fixed"]);
      for (const side of ["top", "right", "bottom", "left"])
        if (this.chance(0.4)) style[side] = this.chance(0.3) ? "10%" : this.px(40);
    }
  }

  // Floats need text and blocks beside them, and boxes that clear them.
  floating(style) {
    if (this.chance(0.3)) {
      style.float = this.pick(["left", "left", "right", "right", "inline-start", "inline-end"]);
      if (!style.width && this.chance(0.6)) style.width = this.length(200);
    }
    if (this.chance(0.12)) style.clear = this.pick(["left", "right", "both", "both"]);
  }

  words(style) {
    if (this.chance(0.1)) style["font-size"] = this.pick(["10px", "24px", "1.5em", "80%"]);
    if (this.chance(0.1)) style["line-height"] = this.pick(["1", "1.5", "30px", "150%"]);
    if (this.chance(0.1)) style["text-align"] = this.pick(["center", "right", "justify"]);
    if (this.chance(0.07)) style["white-space"] = this.pick(["nowrap", "pre-wrap"]);
    if (this.chance(0.05)) style["text-indent"] = this.length(40);
    if (this.chance(0.05)) style["letter-spacing"] = "2px";
    if (this.chance(0.12)) style["vertical-align"] = this.pick(["top", "middle", "bottom", "text-top", "text-bottom", "5px", "-20%"]);
  }

  flexBox(style) {
    if (this.chance(0.35)) style["flex-direction"] = this.pick(["column", "column", "row-reverse", "column-reverse"]);
    if (this.chance(0.35)) style["flex-wrap"] = this.pick(["wrap", "wrap", "wrap-reverse"]);
    if (this.chance(0.25)) style["justify-content"] = this.pick(["center", "flex-end", "space-between", "space-around", "space-evenly"]);
    if (this.chance(0.25)) style["align-items"] = this.pick(["center", "flex-start", "flex-end", "baseline", "stretch"]);
    if (this.chance(0.15)) style["align-content"] = this.pick(["center", "flex-end", "space-between", "stretch"]);
    if (this.chance(0.25)) style.gap = this.pick(["10px", "5px 12px", "5%"]);
  }

  flexItem(style) {
    if (this.chance(0.3)) style["flex-grow"] = this.pick(["1", "2", "0.5"]);
    if (this.chance(0.2)) style["flex-shrink"] = this.pick(["0", "2"]);
    if (this.chance(0.2)) style["flex-basis"] = this.pick(["0px", "100px", "50%", "auto", "max-content"]);
    if (this.chance(0.12)) style["align-self"] = this.pick(["center", "flex-start", "flex-end", "baseline", "stretch"]);
    if (this.chance(0.05)) style.order = this.pick(["-1", "1"]);
  }

  tracks() {
    if (this.chance(0.1)) return `repeat(${this.pick(["auto-fill", "auto-fit"])}, minmax(${this.whole(4, 15) * 10}px, 1fr))`;
    return Array.from({ length: this.whole(1, 3) }, () =>
      this.pick(["1fr", "2fr", "auto", "auto", "50px", "20%", "min-content", "max-content", "minmax(20px, 1fr)", "minmax(auto, 80px)"])).join(" ");
  }

  gridBox(style) {
    if (this.chance(0.75)) style["grid-template-columns"] = this.tracks();
    if (this.chance(0.3)) style["grid-template-rows"] = this.tracks();
    if (this.chance(0.15)) style["grid-auto-flow"] = this.pick(["column", "dense"]);
    if (this.chance(0.15)) style["grid-auto-rows"] = this.pick(["40px", "1fr", "minmax(20px, auto)"]);
    if (this.chance(0.3)) style.gap = this.pick(["10px", "5px 12px", "5%"]);
    if (this.chance(0.2)) style["justify-items"] = this.pick(["center", "start", "end", "stretch"]);
    if (this.chance(0.2)) style["align-items"] = this.pick(["center", "start", "end", "baseline", "stretch"]);
    if (this.chance(0.15)) style["justify-content"] = this.pick(["center", "end", "space-between"]);
    if (this.chance(0.15)) style["align-content"] = this.pick(["center", "end", "space-between"]);
  }

  gridItem(style) {
    if (this.chance(0.2)) style["grid-column"] = this.pick(["span 2", "2", "1 / 3", "1 / -1"]);
    if (this.chance(0.12)) style["grid-row"] = this.pick(["span 2", "2", "1 / 3"]);
    if (this.chance(0.12)) style["justify-self"] = this.pick(["center", "start", "end"]);
    if (this.chance(0.12)) style["align-self"] = this.pick(["center", "start", "end"]);
  }

  tableBox(style) {
    if (this.chance(0.3)) style["border-spacing"] = this.pick(["0px", "10px", "4px 8px"]);
    if (this.chance(0.2)) style["border-collapse"] = "collapse";
    if (this.chance(0.15)) style["table-layout"] = "fixed";
    return style;
  }

  table(depth) {
    const style = this.vertical ? { "writing-mode": "horizontal-tb" } : {};
    this.box(style, "table");
    return { tag: "table", style: this.tableBox(style), children: [{ tag: "tbody", style: {}, children: this.rows(depth, "td") }] };
  }

  rows(depth, tag) {
    const columns = this.whole(1, 3);
    return Array.from({ length: this.whole(1, 3) }, () => ({
      tag: tag === "td" ? "tr" : "div",
      style: { ...(tag === "div" && { display: "table-row" }), ...(this.chance(0.15) && { height: this.px(60) }) },
      children: Array.from({ length: columns }, () => this.cell(depth, tag)),
    }));
  }

  cell(depth, tag) {
    const style = tag === "div" ? { display: "table-cell" } : {};
    if (this.chance(0.25)) style.width = this.length(150);
    if (this.chance(0.15)) style.height = this.px(60);
    if (this.chance(0.15)) style["vertical-align"] = this.pick(["top", "middle", "bottom"]);
    if (this.chance(0.15)) style.padding = this.px(12);
    if (this.chance(0.12)) style.border = `${this.whole(1, 4)}px solid`;
    const child = depth < 3 && this.chance(0.4) ? this.element(depth + 1, "cell") : null;
    const attributes = tag === "td" && this.chance(0.1) ? { [this.pick(["colspan", "rowspan"])]: "2" } : undefined;
    return { tag, style, attributes, children: [child ?? this.text()] };
  }
}

// Chrome ends no line in front of an inline element that isolates or embeds, but for one behind a space, in text without a
// right-to-left letter too: not a matter of the direction.
const isolates = (node) => typeof node !== "string" && ["span", "bdi", "bdo"].includes(node.tag)
  && (node.tag !== "span" || Boolean(node.attributes?.dir || node.style["unicode-bidi"]));
const behindSpace = (before) => typeof before === "string" && before.endsWith(" ");

function spaced(children) {
  const out = [];
  for (const child of children) {
    if (isolates(child) && !behindSpace(out.at(-1)))
      if (typeof out.at(-1) === "string") out[out.length - 1] += " ";
      else out.push("a ");
    out.push(child);
  }
  return out;
}

const apart = (nodes) => nodes.every((n, i) => typeof n === "string" || ((!isolates(n) || behindSpace(nodes[i - 1])) && apart(n.children)));

// The document from left to right, as it is and with its sides exchanged.
function twins(nodes) {
  const latin = (node) => {
    if (typeof node === "string") return node.replace(/[\u0661\u0662]/g, "1").replace(/[\u0590-\u08ff]/g, "a");
    const { direction, ...style } = node.style;
    const attributes = { ...node.attributes, ...(node.attributes?.dir && { dir: "ltr" }) };
    return { ...node, attributes, style, children: node.children.map(latin) };
  };
  const other = (word) => word.replace(/left|right/, (w) => (w === "left" ? "right" : "left"));
  const mirrored = (node) => typeof node === "string" ? node : {
    ...node, children: node.children.map(mirrored),
    style: Object.fromEntries(Object.entries(node.style).map(([p, v]) => [other(p), other(v)])),
  };
  const plain = nodes.map(latin);
  return [plain, plain.map(mirrored)];
}

// The document in horizontal text, with its sides as they are and as they lie along its lines.
function flatTwins(nodes) {
  const flat = (node) => {
    if (typeof node === "string") return node;
    const { "writing-mode": mode, "text-orientation": orientation, ...style } = node.style;
    return { ...node, style, children: node.children.map(flat) };
  };
  const block = nodes[0]?.style?.["writing-mode"] === "vertical-lr" ? ["left", "right"] : ["right", "left"];
  const sides = { top: "left", bottom: "right", [block[0]]: "top", [block[1]]: "bottom", width: "height", height: "width" };
  const turned = (node) => typeof node === "string" ? node : {
    ...node, children: node.children.map(turned),
    style: Object.fromEntries(Object.entries(node.style).map(([p, v]) => [p === "vertical-align" ? p : p.replace(/\b(top|bottom|left|right|width|height)$/, (w) => sides[w]), v])),
  };
  const plain = nodes.map(flat);
  return [plain, plain.map(turned)];
}

const isIsland = (display) => /flex|grid|table$/.test(display ?? "");
const saysItsMode = (nodes) => nodes.every((n) => typeof n === "string"
  || (!(isIsland(n.style.display) || n.tag === "table") || n.style["writing-mode"] === "horizontal-tb") && saysItsMode(n.children));

function html(node) {
  if (typeof node === "string") return node;
  const style = Object.entries(node.style).map(([p, v]) => `${p}:${v}`).join(";");
  const attributes = Object.entries(node.attributes ?? {}).map(([n, v]) => ` ${n}=${v}`).join("");
  return `<${node.tag}${attributes}${style ? ` style="${style}"` : ""}>${node.children.map(html).join("")}</${node.tag}>`;
}
const bodyOf = (nodes) => nodes.map(html).join("");

// What the generator writes has to be in the supported floor: anything else is no difference of the layout's.
function checkFloor(nodes, floor) {
  for (const node of nodes) {
    if (typeof node === "string") continue;
    for (const property of Object.keys(node.style))
      if (!floor.properties.includes(property) && !BEYOND_FLOOR.includes(property)) throw new Error(`the generator writes ${property}, which floor.json does not list`);
    if (node.style.display && !floor.keywords.display.includes(node.style.display))
      throw new Error(`the generator writes display: ${node.style.display}, which floor.json does not list`);
    checkFloor(node.children, floor);
  }
}

// --- The two sides --------------------------------------------------------------------------------------------------

const COLLECT = `(bodies) => bodies.map((body) => {
  document.body.innerHTML = body;
  const boxes = [];
  const visit = (el, path) => {
    const r = el.getBoundingClientRect();
    boxes.push([path, el.getClientRects().length === 0 ? null : [r.left, r.top, r.width, r.height]]);
    const counts = {};
    for (const child of el.children) {
      const tag = child.localName;
      counts[tag] = (counts[tag] || 0) + 1;
      visit(child, path + '/' + tag + '[' + counts[tag] + ']');
    }
  };
  visit(document.body, '');
  return boxes;
})`;

class Chrome {
  static async start(path, base) {
    const profile = mkdtempSync(join(tmpdir(), "layout-fuzz-chrome-"));
    const { chrome, url } = await launchChrome(path, profile);
    const cdp = await Cdp.connect(url);
    const { targetId } = await cdp.send("Target.createTarget", { url: "about:blank" });
    const { sessionId } = await cdp.send("Target.attachToTarget", { targetId, flatten: true });
    const tab = new Tab(cdp, sessionId);
    await tab.send("Emulation.setDeviceMetricsOverride", { width: WIDTH, height: HEIGHT, deviceScaleFactor: 1, mobile: false });
    const { frameTree } = await tab.send("Page.getFrameTree");
    await tab.send("Page.setDocumentContent", {
      frameId: frameTree.frame.id, html: `<!DOCTYPE html><html><head><style>${FONT_SHEET()}${base}</style></head><body></body></html>`,
    });
    if (!(await tab.evaluate("document.fonts.load('16px WebBox').then((f) => f.length === 1 && document.compatMode === 'CSS1Compat')")))
      throw new Error("the box font did not load");
    return Object.assign(new Chrome(), { chrome, profile, cdp, tab });
  }

  boxes(bodies) { return this.tab.evaluate(`(${COLLECT})(${JSON.stringify(bodies)})`); }

  async stop() {
    this.cdp.ws.close();
    this.chrome.kill("SIGTERM");
    await new Promise((r) => (this.chrome.exitCode !== null ? r() : this.chrome.once("exit", r)));
    rmSync(this.profile, { recursive: true, force: true });
  }
}

class Command {
  constructor(path, base) {
    this.base = base;
    this.folder = mkdtempSync(join(tmpdir(), "layout-fuzz-"));
    this.process = spawn(path, ["--fonts", FONTS, "--size", `${WIDTH}x${HEIGHT}`, "boxes", "--batch"], { stdio: ["pipe", "pipe", "inherit"] });
    this.lines = createInterface({ input: this.process.stdout })[Symbol.asyncIterator]();
    this.process.on("error", (e) => { throw e; });
  }

  async boxes(bodies) {
    const files = bodies.map((body, i) => {
      const file = join(this.folder, `${i}.html`);
      writeFileSync(file, `<!DOCTYPE html><html><head><style>${this.base}</style></head><body>${body}</body></html>`);
      return file;
    });
    this.process.stdin.write(files.join("\n") + "\n");
    const all = [];
    for (const file of files) {
      const boxes = [];
      for (;;) {
        const { value: line, done } = await this.lines.next();
        if (done) throw new Error("darkraise-webpage ended");
        if (line.startsWith("== ")) {
          if (!line.startsWith("== 0 ")) throw new Error(`${line}\n${readFileSync(file, "utf8")}`);
          break;
        }
        const [path, box] = line.split("\t");
        if (path.startsWith("/html[1]/body[1]"))
          boxes.push([path.slice("/html[1]/body[1]".length), box === "-" ? null : box.split(" ").map(Number)]);
      }
      all.push(boxes);
    }
    return all;
  }

  async stop() {
    this.process.stdin.end();
    await new Promise((r) => (this.process.exitCode !== null ? r() : this.process.once("exit", r)));
    rmSync(this.folder, { recursive: true, force: true });
  }
}

function differences(ours, theirs, tolerance) {
  const found = [];
  for (let i = 0; i < Math.max(ours.length, theirs.length); i++) {
    const [path, a] = ours[i] ?? ["(none)", null], [other, b] = theirs[i] ?? ["(none)", null];
    if (path !== other) return [...found, `our ${path} is Chrome's ${other}`];
    if ((a === null) !== (b === null) || a?.some((v, k) => Math.abs(v - b[k]) > tolerance))
      found.push(`${path || "body"}: ours ${a?.join(" ") ?? "-"}, Chrome ${b?.map((v) => Math.round(v * 100) / 100).join(" ") ?? "-"}`);
  }
  return found;
}

// --- Reduction ------------------------------------------------------------------------------------------------------

const clone = (nodes) => structuredClone(nodes);

// Every document one step smaller, the large steps first: without a node, with its children in its place, without a
// declaration or an attribute, with a shorter text.
function* smaller(nodes) {
  const places = [];
  const visit = (list, path) => list.forEach((node, i) => {
    places.push([...path, i]);
    if (typeof node !== "string") visit(node.children, [...path, i]);
  });
  visit(nodes, []);
  const at = (copy, path) => {
    let list = copy;
    for (const i of path.slice(0, -1)) list = list[i].children;
    return [list, path.at(-1)];
  };
  const changed = (path, change) => {
    const copy = clone(nodes);
    const [list, i] = at(copy, path);
    change(list, i);
    return copy;
  };
  for (const path of places) yield changed(path, (list, i) => list.splice(i, 1));
  for (const path of places) {
    const [list, i] = at(nodes, path);
    const node = list[i];
    if (typeof node === "string") {
      if (node.length > 1) {
        yield changed(path, (l, k) => (l[k] = "x"));
        if (/[\u0590-\u08ff]/.test(node)) yield changed(path, (l, k) => (l[k] = "\u05d0"));
        if (/. ./.test(node)) yield changed(path, (l, k) => (l[k] = node.slice(node.indexOf(" ", 1) + 1)));
        if (node.includes(" ")) yield changed(path, (l, k) => (l[k] = node.slice(0, node.lastIndexOf(" "))));
      }
      continue;
    }
    if (node.children.length > 0 && !["table", "tbody", "tr", "td"].includes(node.tag))
      yield changed(path, (l, k) => l.splice(k, 1, ...node.children));
    for (const property of Object.keys(node.style)) yield changed(path, (l, k) => delete l[k].style[property]);
    for (const name of Object.keys(node.attributes ?? {})) yield changed(path, (l, k) => delete l[k].attributes[name]);
  }
}

const texts = (nodes) => nodes.every((n, i) => typeof n === "string" ? typeof nodes[i - 1] !== "string" : texts(n.children));
const empties = (nodes) => nodes.reduce((sum, n) => sum + (typeof n === "string" ? 0 : n.children.length === 0 ? 1 : empties(n.children)), 0);

async function reduce(nodes, compare, isVertical) {
  for (let round = 0; round < MAX_ROUNDS; round++) {
    // One that empties an element would often find how empty boxes differ instead.
    const most = empties(nodes);
    const candidates = [...smaller(nodes)].filter((c) => c.length > 0 && texts(c) && apart(c) && empties(c) <= most
      && (!isVertical || saysItsMode(c)));
    const found = await compare(candidates);
    const next = candidates.findIndex((_, i) => found[i].length > 0);
    if (next < 0) break;
    nodes = candidates[next];
  }
  return nodes;
}

// The displays and properties of a reduction, which its cause is likely one of.
function signature(nodes) {
  const words = new Set();
  const visit = (node) => {
    if (typeof node === "string") return void words.add("text");
    words.add(node.tag === "span" ? node.style.display ?? "inline" : node.tag === "div" ? node.style.display ?? "block" : node.tag);
    for (const property of Object.keys(node.style)) if (property !== "display") words.add(property.replace(/-(top|right|bottom|left)$/, ""));
    node.children.forEach(visit);
  };
  nodes.forEach(visit);
  return [...words].sort().join(" ");
}

async function main() {
  const args = parseArgs(process.argv.slice(2));
  const floor = JSON.parse(readFileSync(join(ROOT, "tools", "webview", "floor.json"), "utf8")).css;
  const base = BASE + (args.kinds.some((k) => k === "direction" || k === "writing-mode") ? SPACED : "");
  const command = new Command(args.command, base);
  const chrome = await Chrome.start(args.chrome, base);
  let differing = 0;
  try {
    const compareBodies = async (bodies) => {
      const found = [];
      for (let i = 0; i < bodies.length; i += BATCH) {
        const part = bodies.slice(i, i + BATCH);
        const [ours, theirs] = await Promise.all([command.boxes(part), chrome.boxes(part)]);
        found.push(...part.map((_, k) => differences(ours[k], theirs[k], args.tolerance)));
      }
      return found;
    };
    const inBoth = new Set();
    const compare = async (documents) => {
      const found = await compareBodies(documents.map(bodyOf));
      const twinsOf = args.kinds.includes("direction") ? twins : args.kinds.includes("writing-mode") ? flatTwins : null;
      if (!twinsOf) return found;
      const different = documents.flatMap((d, i) => (found[i].length > 0 ? [i] : []));
      const plain = await compareBodies(different.flatMap((i) => twinsOf(documents[i]).map(bodyOf)));
      different.forEach((i, k) => {
        if (plain[2 * k].length === 0 && plain[2 * k + 1].length === 0) return;
        inBoth.add(documents[i]);
        found[i] = [];
      });
      return found;
    };
    for (const file of args.html) {
      const body = readFileSync(file, "utf8").trim();
      const [[ours], [theirs], [found]] = [await command.boxes([body]), await chrome.boxes([body]), await compareBodies([body])];
      console.log(`${file}: ${found.length} different`);
      for (const [i, [path, box]] of theirs.entries()) console.log(`  ${path || "body"}\tChrome ${box?.join(" ") ?? "-"}\tours ${ours[i]?.[1]?.join(" ") ?? "-"}`);
      differing += found.length;
    }
    if (args.html.length === 0) {
      const documents = Array.from({ length: args.count }, (_, i) => new Generator(args.seed * 1_000_003 + i, args.kinds).document());
      for (const nodes of documents) checkFloor(nodes, floor);
      const found = await compare(documents);
      const different = documents.filter((_, i) => found[i].length > 0);
      differing = different.length;
      console.log(`${documents.length} documents, ${different.length} different` + (inBoth.size > 0 ? `, ${inBoth.size} more ${args.kinds.includes("direction") ? "from left to right" : "in horizontal text"} as well` : ""));
      const groups = new Map();
      const skipped = args.skip.map((s) => new RegExp(s));
      for (const nodes of different.slice(0, args.shrink)) {
        const reduced = await reduce(nodes, compare, args.kinds.includes("writing-mode"));
        const body = bodyOf(reduced);
        if (skipped.some((s) => s.test(body))) continue;
        const key = signature(reduced);
        if (!groups.has(key)) groups.set(key, new Map());
        groups.get(key).set(body, (await compare([reduced]))[0]);
      }
      for (const [key, bodies] of [...groups].sort((a, b) => b[1].size - a[1].size)) {
        console.log(`\n# ${key} (${bodies.size})`);
        for (const [body, lines] of [...bodies].slice(0, 2)) console.log(`${body}\n  ${lines.slice(0, 4).join("\n  ")}`);
      }
    }
  } finally {
    await Promise.all([command.stop(), chrome.stop()]);
  }
  process.exit(differing > 0 ? 1 : 0);
}

main().catch((e) => {
  console.error(`layout_fuzz.mjs: ${e.stack ?? e.message}`);
  process.exit(2);
});
