// Run before every script, by tools/webview/js_expected.mjs in Node and by the engine's differential tests:
// transcendental results are printed at 12 significant digits, so the engines' last-digit differences do not show.
function fmt(x) {
  return typeof x === "number" && Number.isFinite(x) ? String(Number(x.toPrecision(12))) : String(x);
}
// A value with its structure: quoted strings, holes, -0, extra properties of arrays, cycles.
function show(v, outer = []) {
  if (typeof v === "string") return `"${v}"`;
  if (typeof v === "symbol") return "symbol";
  if (typeof v === "function") return `fn ${v.name}`;
  if (v === 0 && 1 / v < 0) return "-0";
  if (typeof v !== "object" || v === null) return `${v}`;
  if (v instanceof Error) return v.name;
  for (const o of outer) if (o === v) return "<cycle>";
  const inside = [...outer, v], parts = [];
  if (Array.isArray(v)) {
    let holes = 0;
    for (let i = 0; i < v.length && parts.length < 100; i++) {
      if (i in v) {
        if (holes) parts[parts.length] = `<${holes} holes>`;
        holes = 0;
        parts[parts.length] = show(v[i], inside);
      } else holes++;
    }
    if (holes) parts[parts.length] = `<${holes} holes>`;
  }
  for (const k in v) {
    if (Array.isArray(v) && `${k >>> 0}` === k) continue;
    if (Object.prototype.hasOwnProperty.call(v, k)) parts[parts.length] = `${k}: ${show(v[k], inside)}`;
  }
  let text = "";
  for (const p of parts) text += (text && ", ") + p;
  return Array.isArray(v) ? `[${text}]` : `{${text}}`;
}
// What a call gives, or the name of what it throws.
function attempt(f) {
  try { return show(f()); } catch (e) { return `!${e.name}`; }
}
