// Run before every script, by tools/webview/js_expected.mjs in Node and by the engine's differential tests:
// transcendental results are printed at 12 significant digits, so the engines' last-digit differences do not show.
function fmt(x) {
  return typeof x === "number" && Number.isFinite(x) ? String(Number(x.toPrecision(12))) : String(x);
}
