/**
 * Generates IconKind.cs and IconData.cs from Lucide SVG icon files.
 *
 * Usage: node tools/generate-icons.mjs <path-to-lucide-icons-dir> [output-dir]
 *   e.g. node tools/generate-icons.mjs /tmp/node_modules/lucide-static/icons src/Darkraise.WpfEx/Controls
 */
import { readFileSync, readdirSync, writeFileSync } from 'fs';
import { join, basename } from 'path';

const iconsDir = process.argv[2];
if (!iconsDir) {
  console.error('Usage: node generate-icons.mjs <path-to-lucide-icons-dir> [output-dir]');
  process.exit(1);
}

// ── SVG element → path conversion ───────────────────────────────────

function circleToPath(cx, cy, r) {
  const top = cy - r;
  const bot = cy + r;
  return `M${cx},${top} A${r},${r} 0 0 1 ${cx},${bot} A${r},${r} 0 0 1 ${cx},${top}`;
}

function ellipseToPath(cx, cy, rx, ry) {
  const top = cy - ry;
  const bot = cy + ry;
  return `M${cx},${top} A${rx},${ry} 0 0 1 ${cx},${bot} A${rx},${ry} 0 0 1 ${cx},${top}`;
}

function rectToPath(x, y, w, h, rx, ry) {
  rx = rx || 0;
  ry = ry || rx;
  if (rx === 0 && ry === 0) {
    return `M${x},${y} L${x + w},${y} L${x + w},${y + h} L${x},${y + h} Z`;
  }
  const r = Math.min(rx, w / 2, h / 2);
  return `M${x + r},${y} L${x + w - r},${y} A${r},${r} 0 0 1 ${x + w},${y + r} L${x + w},${y + h - r} A${r},${r} 0 0 1 ${x + w - r},${y + h} L${x + r},${y + h} A${r},${r} 0 0 1 ${x},${y + h - r} L${x},${y + r} A${r},${r} 0 0 1 ${x + r},${y} Z`;
}

function lineToPath(x1, y1, x2, y2) {
  return `M${x1},${y1} L${x2},${y2}`;
}

function pointsToPath(pointsStr, close) {
  const nums = pointsStr.trim().split(/[\s,]+/).map(Number);
  const parts = [];
  for (let i = 0; i < nums.length; i += 2) {
    parts.push(i === 0 ? `M${nums[i]},${nums[i + 1]}` : `L${nums[i]},${nums[i + 1]}`);
  }
  if (close) parts.push('Z');
  return parts.join(' ');
}

function attr(el, name) {
  const m = el.match(new RegExp(`${name}\\s*=\\s*"([^"]*)"`));
  return m ? m[1] : null;
}

function numAttr(el, name, def = 0) {
  const v = attr(el, name);
  return v !== null ? parseFloat(v) : def;
}

/**
 * Fix leading lowercase 'm' in concatenated path segments.
 * When a segment starts with 'm' (relative moveto), convert to 'M' (absolute)
 * and insert explicit 'l' for any implicit relative lineto coordinates.
 */
function fixRelativeMoveTo(pathData) {
  if (!pathData.startsWith('m')) return pathData;
  const mContent = pathData.substring(1).trimStart();
  const numPat = /^([+-]?(?:\d+\.?\d*|\.\d+)(?:e[+-]?\d+)?)\s*,?\s*([+-]?(?:\d+\.?\d*|\.\d+)(?:e[+-]?\d+)?)/i;
  const match = mContent.match(numPat);
  if (!match) return 'M' + pathData.substring(1);
  const x = match[1];
  const y = match[2];
  const rest = mContent.substring(match[0].length);
  if (rest.trim().length === 0) return `M${x} ${y}`;
  const firstChar = rest.trim()[0];
  if (/[a-zA-Z]/.test(firstChar)) return `M${x} ${y}${rest}`;
  return `M${x} ${y}l${rest}`;
}

function parseSvg(svgContent) {
  const segments = [];
  const elementRegex = /<(path|circle|ellipse|rect|line|polyline|polygon)\s+([^/]*?)\/?\s*>/g;
  let m;
  while ((m = elementRegex.exec(svgContent)) !== null) {
    const tag = m[1];
    const el = m[0];
    switch (tag) {
      case 'path': {
        const d = attr(el, 'd');
        if (d) segments.push(d.trim());
        break;
      }
      case 'circle': {
        segments.push(circleToPath(numAttr(el, 'cx'), numAttr(el, 'cy'), numAttr(el, 'r')));
        break;
      }
      case 'ellipse': {
        segments.push(ellipseToPath(numAttr(el, 'cx'), numAttr(el, 'cy'), numAttr(el, 'rx'), numAttr(el, 'ry')));
        break;
      }
      case 'rect': {
        segments.push(rectToPath(numAttr(el, 'x'), numAttr(el, 'y'), numAttr(el, 'width'), numAttr(el, 'height'), numAttr(el, 'rx'), numAttr(el, 'ry')));
        break;
      }
      case 'line': {
        segments.push(lineToPath(numAttr(el, 'x1'), numAttr(el, 'y1'), numAttr(el, 'x2'), numAttr(el, 'y2')));
        break;
      }
      case 'polyline': {
        const pts = attr(el, 'points');
        if (pts) segments.push(pointsToPath(pts, false));
        break;
      }
      case 'polygon': {
        const pts = attr(el, 'points');
        if (pts) segments.push(pointsToPath(pts, true));
        break;
      }
    }
  }
  const fixed = segments.map((s, i) => fixRelativeMoveTo(s, i === 0));
  return fixed.join(' ');
}

// ── Name conversion ─────────────────────────────────────────────────

function kebabToPascal(name) {
  return name.split('-').map(part => {
    if (part.length === 0) return '';
    return part[0].toUpperCase() + part.substring(1);
  }).join('');
}

// ── Main ────────────────────────────────────────────────────────────

const svgFiles = readdirSync(iconsDir)
  .filter(f => f.endsWith('.svg'))
  .sort();

console.log(`Found ${svgFiles.length} SVG files`);

const allIcons = [];
const nameSet = new Set();
let parseErrors = 0;

for (const file of svgFiles) {
  const lucideName = basename(file, '.svg');
  const svgContent = readFileSync(join(iconsDir, file), 'utf-8');
  const pathData = parseSvg(svgContent);

  if (!pathData || pathData.trim().length === 0) {
    console.warn(`  WARN: No path data for ${lucideName}`);
    parseErrors++;
    continue;
  }

  const pascalName = kebabToPascal(lucideName);

  if (nameSet.has(pascalName)) {
    // Name collision (e.g. alias SVGs) — skip duplicates
    continue;
  }
  nameSet.add(pascalName);
  allIcons.push({ lucideName, pascalName, pathData });
}

console.log(`Icons: ${allIcons.length}`);
console.log(`Parse errors: ${parseErrors}`);

// ── Generate IconKind.cs ────────────────────────────────────────────

const enumLines = [];
enumLines.push('namespace Darkraise.WpfEx.Controls;');
enumLines.push('');
enumLines.push('/// <summary>');
enumLines.push('/// Defines the available built-in icon kinds for <see cref="DarkraiseIcon"/>.');
enumLines.push('/// All icons sourced from Lucide Icons (https://lucide.dev).');
enumLines.push('/// </summary>');
enumLines.push('public enum IconKind');
enumLines.push('{');
enumLines.push('    /// <summary>No icon.</summary>');
enumLines.push('    None = 0,');
enumLines.push('');

// Group alphabetically by first letter
let currentLetter = '';
for (const icon of allIcons) {
  const letter = icon.pascalName[0].toUpperCase();
  if (letter !== currentLetter) {
    if (currentLetter) enumLines.push('');
    enumLines.push(`    // ── ${letter}`);
    currentLetter = letter;
  }
  enumLines.push(`    /// <summary>Lucide: ${icon.lucideName}</summary>`);
  enumLines.push(`    ${icon.pascalName},`);
}

enumLines.push('}');
enumLines.push('');

// ── Generate IconData.cs ────────────────────────────────────────────

function escapePathForCSharp(pathData) {
  if (!pathData) return 'null';
  const escaped = pathData.replace(/\\/g, '\\\\').replace(/"/g, '\\"');
  if (escaped.length <= 120) return `"${escaped}"`;
  const parts = [];
  let remaining = escaped;
  while (remaining.length > 110) {
    let breakPos = remaining.lastIndexOf(' ', 110);
    if (breakPos < 40) breakPos = 110;
    parts.push(remaining.substring(0, breakPos));
    remaining = remaining.substring(breakPos);
  }
  parts.push(remaining);
  if (parts.length === 1) return `"${parts[0]}"`;
  return parts.map((p, i) => {
    if (i === 0) return `"${p}" +`;
    if (i === parts.length - 1) return `            "${p}"`;
    return `            "${p}" +`;
  }).join('\n');
}

const dataLines = [];
dataLines.push('// Icon path data sourced from Lucide Icons (https://lucide.dev)');
dataLines.push('// License: ISC License (https://github.com/lucide-icons/lucide/blob/main/LICENSE)');
dataLines.push('//');
dataLines.push('// Copyright (c) for portions of Lucide are held by Cole Bemis 2013-2022');
dataLines.push('// as part of Feather (MIT License).');
dataLines.push('// All other copyright (c) for Lucide are held by Lucide Contributors 2022.');
dataLines.push('//');
dataLines.push('// Auto-generated by tools/generate-icons.mjs — do not edit manually.');
dataLines.push('// All paths use a 24x24 coordinate space with stroke-based rendering.');
dataLines.push('');
dataLines.push('namespace Darkraise.WpfEx.Controls;');
dataLines.push('');
dataLines.push('/// <summary>');
dataLines.push('/// Internal store of Lucide icon path data for each <see cref="IconKind"/>.');
dataLines.push('/// </summary>');
dataLines.push('internal static class IconData');
dataLines.push('{');
dataLines.push('    internal static string? GetPathData(IconKind kind) => kind switch');
dataLines.push('    {');
dataLines.push('        IconKind.None => null,');
dataLines.push('');

for (const icon of allIcons) {
  const val = escapePathForCSharp(icon.pathData);
  if (val.includes('\n')) {
    dataLines.push(`        IconKind.${icon.pascalName} =>`);
    dataLines.push(`            ${val},`);
  } else {
    dataLines.push(`        IconKind.${icon.pascalName} => ${val},`);
  }
}

dataLines.push('');
dataLines.push('        _ => null,');
dataLines.push('    };');
dataLines.push('}');
dataLines.push('');

// ── Write output ────────────────────────────────────────────────────
const outDir = join(process.argv[3] || 'src/Darkraise.WpfEx/Controls');
writeFileSync(join(outDir, 'IconKind.cs'), enumLines.join('\n'), 'utf-8');
writeFileSync(join(outDir, 'IconData.cs'), dataLines.join('\n'), 'utf-8');

console.log(`\nGenerated:`);
console.log(`  ${join(outDir, 'IconKind.cs')} (${allIcons.length} icons + None)`);
console.log(`  ${join(outDir, 'IconData.cs')}`);
