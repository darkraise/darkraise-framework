# Darkraise.Web.Command

`darkraise-webpage` loads a local HTML page through `WebPage` and prints one thing about it. It runs on Windows, Linux and
macOS, publishes with NativeAOT, needs no package and is not packed. It never uses the network: only local files, `data:`
addresses and the answers of a recording are read.

```
darkraise-webpage [--size WxH] [--scheme light|dark] [--wait MS] [--fonts DIR] [--shaped] [--max-chars N]
                  [--no-page-fonts|--linux-lines] [--replay DIR] [--picture-height N] [--also OUTPUT=FILE]...
                  boxes|lines|text|markdown|report|picture|--eval SCRIPT  PAGE.html|ADDRESS|--batch
darkraise-webpage --to DIR sections BOOK
```

| Output | What is printed |
|---|---|
| `boxes` | a line per element: its path (`/html[1]/body[1]/div[2]`), a tab, then `x y width height` of its border box from the viewport's top left, or `-` for an element without a box; `head` and what an `svg` holds are left out |
| `lines` | the same, then how many lines the element's own text is on and, for an inline element, the rectangle of each of its parts, with `;` between them |
| `text` | the text shown, a line per block; the cells of a table row are separated by tabs |
| `markdown` | headings, lists, links, images, tables, code, quotations, bold, emphasis and struck text; the first row of a table is its head |
| `report` | a line per issue: severity, kind, place and message, separated by tabs |
| `picture` | an HTML file of its own that a browser draws as the page's top `--picture-height` pixels (3000): for the eye, not exact |
| `--eval SCRIPT` | the script's value: an object as JSON, anything else as its text |

`sections` takes a book of any format that `BookFile` opens, writes each section to a folder as the HTML its pages are laid out
from, with the book's other files beside it, and prints the sections' files in reading order. `tools/webview/book_compare.mjs`
opens them in Chrome.

Text and Markdown come from the laid out page: hidden elements, what a closed `details` holds and what is `visibility: hidden`
are left out, and generated text, `text-transform` and a table's row order are as shown. The values of form fields are left out.
A table that holds another table is taken for a page layout, and its cells for blocks. Markdown goes by element names, so bold
text that only a style makes bold is plain.

- `--size` is the viewport in CSS pixels, 1280x800 by default; `--scheme` the preferred colour scheme.
- `--wait MS` moves the page's clock, and with it the time of day, on by that time (at most 600000) and runs the timers and frames due in it, without waiting
  for it. What the page computes meanwhile is not part of that time. CSS animations and transitions always show their end.
- `--fonts DIR` measures text with the font files in a folder and those below it instead of the system's. Each run of text is
  measured with one font by its characters' widths: no shaping, kerning or fallback for characters it lacks, so that line
  breaks can differ from a browser's.
  The fonts a page brings along are shaped and still used for what it sets in them; `--no-page-fonts` leaves them out.
  `--linux-lines` puts their baselines where Chrome on Linux has them, a pixel higher where a descent rounds down, and measures
  them at a size cut to 1/64 px as it does, for a comparison with it.
- `--shaped` sets the text as the pages of a book are set, with the same fonts: kerning, ligatures, the letter forms of each
  script, other fonts of the folder for the characters one lacks, and the line breaks of Unicode.
- `--max-chars N` cuts the output after that many characters, a million by default.
- `--replay DIR` takes the address of a web page instead of a file and answers every request of it from a recording that
  `tools/webview/sites.mjs` made: `DIR/index.json` and `DIR/bodies`. Redirects, cookies (in memory) and the rules between sites
  are those of the real network, but no connection is ever opened: an address that is not in the recording has no server, and
  `report` lists it as `not recorded`, after what the page's scripts wrote
  to the console (`console`). Several answers to one address are given in their order, and the last one from then on. The time
  of day starts at the index's `recorded`, and `Math.random` gives the same numbers in every run.
- `--also OUTPUT=FILE` writes another output of the same page to a file; give it as often as needed. `picture` scrolls the
  page through first, so it comes last.
- The picture has the display list's boxes, borders, rounded corners, shadows, gradients, clips, layers and images, and the text
  with the fonts it was measured with at its places, that in a font of the page
  and, with `--shaped`, all of it as outlines. Leave `--fonts` out for the system's. A picture is not cut by `--max-chars`.
- `--batch` reads the pages' paths from the input, a line each. After a page's output come a line end and the line
  `== CODE PATH`; the output is flushed there, so that a program can ask for one page after another.

| Exit code | Meaning |
|---|---|
| 0 | done |
| 1 | the page could not be opened |
| 2 | the arguments are wrong, or no font was found |
| 3 | the script of `--eval` failed; its error is on the error output |
| 4 | the page stopped updating, or its timers took over a minute; what there is was printed |
| 5 | the output was cut |

With `--batch` the exit code is the highest of the pages' codes.

The sources are compiled into `darkraise-core-tests` too, whose `Web/Command` tests run them in process.
