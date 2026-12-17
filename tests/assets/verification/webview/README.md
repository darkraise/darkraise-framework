# Webview verification pages

The pages the webview renderer is compared against headless Chrome with (register entry `webview.pages`, storage git,
gate commit). Everything here was made for this repository; nothing is copied from outside.

| Path | What it is |
|---|---|
| `pages/*.html` | The 15 corpus pages of the review and compare patterns, plus `script-error.html` (a `TypeError` at 14:22) and `report-worst.html` (40 unsupported features, listed in its opening comment), which are not compared with Chrome |
| `blind/*.html` | Six pages written by agents given only an ordinary request; `blind/tally.json` is `tools/webview/feature_tally.py`'s count of what they use |
| `*/<page>.variants.json` | The variants each compared page is captured in |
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
- `scripts: false` variants load the page with scripts disabled: they are the static layout milestone A compares.
  `scripts: true` variants run the page's scripts (milestone B).
- `steps`, in order, after the load: `{ "click": selector }`, `{ "hover": selector }`, `{ "key": name }`,
  `{ "type": { "selector", "text" } }`, `{ "range": { "selector", "value" } }`, `{ "scroll": { "selector": selector or
  "page", "x", "y" } }`, `{ "advance": milliseconds }`. Steps appear only on scripted, sticky or hover pages.

## Marks

- `data-check="exact"` on an element: its border box must match Chrome's pixels exactly; `data-check="close"`: within
  2 levels per channel.
- `data-probe` on an element: the sRGB value at its centre must be within 2 levels of Chrome's.

## Regenerating

- `python3 tools/webview/make_assets.py` writes `assets/` (needs Pillow 12.3.0); `--check` compares a fresh build with
  the committed files.
- `python3 tools/webview/make_box_font.py` writes `WebBox.ttf` in the pinned fontTools environment of
  `tools/conformance/fonts_generate.py`; `--check` compares.
- `python3 tools/tool-tests.py tools/tests/test_webview_assets.py` checks the font, the images, the pages, their
  variants and marks with the standard library alone, and runs both `--check`s where their tools are installed.
