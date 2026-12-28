# Webview verification pages

The pages the webview renderer is compared against headless Chrome with (register entry `webview.pages`, storage git,
gate commit). Everything but `html5lib/` was made for this repository.

| Path | What it is |
|---|---|
| `pages/*.html` | The 15 corpus pages of the review and compare patterns, plus `script-error.html` (a `TypeError` at 14:22) and `report-worst.html` (40 unsupported features, listed in its opening comment), which are not compared with Chrome |
| `blind/*.html` | Six pages written by agents given only an ordinary request; `blind/tally.json` is `tools/webview/feature_tally.py`'s count of what they use |
| `units/<feature>/*.html` | Small pages the layout phases add for their features (`block`, `inline`, …), each at 1280x800 in the light scheme, compared with Chrome as the corpus is |
| `measured/*.txt` | Small flex, grid, block and positioned containers, one to a line, each followed by Chrome 159's boxes at one or more device scales, for `MeasuredBoxesTests`; `tools/webview/measured.mjs` describes the format |
| `*/<page>.variants.json` | The variants each compared page is captured in |
| `html5lib/` | The tree-construction and tokenizer files of [html5lib-tests](https://github.com/html5lib/html5lib-tests) (MIT, `LICENSE`), copied unchanged by `tools/webview/conformance_suites.py html5lib` at the commit `source.json` names; `Html5libTests` runs them, and `expected-failures.txt` lists what fails, with a reason per group |
| `test262/` | `expectations.txt`: what of [test262](https://github.com/tc39/test262) the script engine does not claim, and its known failures by folder. The suite itself is not here; `tools/webview/conformance_suites.py test262` fetches it (`src/Darkraise/Scripting/README.md`, "Conformance"). |
| `assets/` | Every image the pages load, drawn by `tools/webview/make_assets.py` |
| `WebBox.ttf` | The box font of the references, written by `tools/webview/make_box_font.py` |

## Variants

```json
{ "variants": [
  { "name": "light-1280", "viewport": { "width": 1280, "height": 800 }, "colorScheme": "light", "scripts": false },
  { "name": "tab-fbx", "viewport": { "width": 1280, "height": 800 }, "colorScheme": "light", "scripts": true,
    "steps": [{ "click": "#tab-fbx" }] }
] }
```

- `viewport` is 1280x800 or 800x600 and `colorScheme` is `light` or `dark`. Every page has a static `light-1280`
  variant; an 800x600 variant only where the page has a width media query, a dark one only where it queries
  `prefers-color-scheme`.
- `scripts: false` variants load the page with scripts disabled: its markup and style sheets alone. `scripts: true`
  variants run the page's scripts.
- `steps`, in order, after the load: `{ "click": selector }`, `{ "hover": selector }`, `{ "key": name }`,
  `{ "type": { "selector", "text" } }`, `{ "range": { "selector", "value" } }`, `{ "scroll": { "selector": selector or
  "page", "x", "y" } }`, `{ "advance": milliseconds }`. Steps appear only on scripted, sticky or hover pages.
- `probes`, for a variant whose scripts or steps change little: `{ "selector", "at": [x, y] }` is a point from the top left
  of an element's border box whose colour must be within 2 levels of Chrome's. `pixel_compare.py` fails a variant whose
  Chrome capture the variant it goes on from would pass for (the longest beginning of its steps, else the plain page).

## Marks

- `data-check="exact"` on an element: its border box must match Chrome's pixels exactly; `data-check="close"`: within
  2 levels per channel.
- `data-probe` on an element: the sRGB value at its centre must be within 2 levels of Chrome's.

## References

`tools/webview/reference.mjs` writes `<page>.<variant>.boxes.json` beside each compared page, one per variant. Chrome
loads the page headless, offline (no host resolves), in the variant's viewport and colour scheme, in UTC and en-US,
with scripts disabled for `scripts: false`. Before reading anything it adds one style sheet: `WebBox` for every element
and its `::before`, `::after`, `::marker` and `::placeholder`, and `scroll-behavior: auto` (D3: scrolling is instant).
After the load and after each step, every animation and transition is finished (an infinite one cancelled), so the
page shows what D3 renders: an animation's end state, a transition's new value.

- `elements`: every element of the document but `head` and its children, depth first, by path: `/html[1]/body[1]/div[3]`
  counts an element among its siblings of the same name; an `svg` element is listed but not its descendants. `box` is
  `getBoundingClientRect()` rounded to 0.01 CSS px, `[x, y, width, height]` from the viewport's top left (transforms
  applied); `null` when the element has no box (`display: none`, `display: contents`, an `option` of a closed
  `select`). `lines`, on a boxed HTML element other than `textarea`, `select`, `option`, `optgroup`, `script` and
  `style` that has a direct text child holding more than white space: the number of distinct line tops among those
  text children's fragments.
- `probes`: for each `data-probe` element, the sRGB value of the pixel at its box's centre, read from one capture of the
  whole document (so a probe below the fold is read too).
- `scroll`: the page's scroll position when the boxes were read; `chrome`: the version that wrote the file.
- Steps: `click` and `hover` move the mouse to the centre of the first match, which must lie in the viewport, and
  `click` presses and releases the left button there; `key` presses and releases one key (a character, or `Escape`,
  `Enter`, `Tab`, an arrow, `Home`, `End`, `PageUp`, `PageDown`, `Backspace`, `Delete`); `type` focuses the field, puts
  the caret at the end of its value and presses a key per character; `range` sets the value and fires `input` and
  `change`; `scroll` scrolls the page or the element to `x`, `y`; `advance` runs Chrome's virtual time for that many
  milliseconds.

## Scripts

`scripts/<name>.js` are the engine's differential scripts (milestone B): `vm-*` and `lang-*` for the language,
`builtin-*` for the built-ins. `scripts/prelude.js` runs before each and defines `fmt(x)`, a number at 12 significant
digits, `show(v)`, a value with its structure, and `attempt(f)`, what a call gives or the name of what it throws.
`tools/webview/js_expected.mjs` runs each in Node with `TZ=UTC` and an en-US locale and writes `<name>.expected.txt`:
one line per `console.log` call, its arguments through `String()` joined by a space, and `uncaught: <name>` for an
uncaught exception or unhandled rejection. The context holds the ECMAScript built-ins, `console.log` and
`structuredClone` alone.

## Regenerating

- `CHROME=<chrome 159> node tools/webview/measured.mjs` writes the boxes of `measured/`; `--check` compares.
- `python3 tools/webview/make_assets.py` writes `assets/` (needs Pillow 12.3.0); `--check` compares a fresh build with
  the committed files.
- `python3 tools/webview/make_box_font.py` writes `WebBox.ttf` in the pinned fontTools environment of
  `tools/conformance/fonts_generate.py`; `--check` compares.
- `python3 tools/tool-tests.py tools/tests/test_webview_assets.py` checks the font, the images, the pages, their
  variants and marks with the standard library alone, and runs both `--check`s where their tools are installed.
- `node tools/webview/reference.mjs [--page NAME.html]...` writes the references (needs Chrome: `--chrome PATH` or
  `CHROME`, default `/usr/bin/google-chrome`); `--check` compares a fresh run with the committed files; `--screenshots
  DIR` also saves Chrome's viewport per variant, with `<page>.<variant>.regions.json` beside it (the viewport boxes of
  the `data-check` regions and the probes in view with Chrome's values); `--no-references` writes and checks no
  `.boxes.json`.
- `python3 tools/webview/pixel_compare.py run --viewer darkraise-webview.exe --chrome DIR --out DIR` captures every
  variant of the corpus and blind pages with the viewer (`scripts: false` with `--no-scripts`) and applies D15's pixel
  rules against those captures (Windows, the `webview=true` dispatch); `compare A.png B.png [--regions FILE]` compares one
  pair.
- `node tools/webview/js_expected.mjs` writes the scripts' expected output; `--check` compares.
