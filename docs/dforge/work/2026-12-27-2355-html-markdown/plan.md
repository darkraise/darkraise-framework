# HTML parsing, its sanitizer, and Markdown

**Asked:** the text part of wave G of the media programme: Markdown to a tree and to harmless HTML (R79), and an HTML sanitizer that can be trusted with it (R74).

**Branch:** `feat/imaging-markdown`, on `feat/imaging-djvu`. Nothing is pushed (owner, 2026-12-26).

## Decisions

- D1: the HTML parser is written anew after the standard. The old one gave another tree than browsers in 949 of the 1,973 tree tests of web-platform-tests, and a sanitizer is only as good as its parser. Documents may give other trees than before. Three parser options that did nothing any more are gone; no sibling repository used them.
- D2: the sanitizer's lists follow HtmlSanitizer and DOMPurify. Forms, scripts and links to scripts are never kept, whatever the options say.
- D3: Markdown follows cmark and cmark-gfm. Fifteen of GitHub's examples differ by name (`src/Darkraise/Documents/README.md` says why).
- D4: scripts, processing instructions and `selectedcontent` in HTML are not built.

## Checks

| Check | Result (2026-12-27 and 28, Linux x64) |
|---|---|
| tree tests of web-platform-tests | 1,823 run, all right |
| token tests of html5lib | 6,913 run, all right |
| CommonMark 0.31.2 with regressions | 691 examples, all right |
| 6,390 cleaned pages in Chrome | none ran or loaded anything |
| unit tests of HTML, Markdown and Web | 1,404 run, 0 failed |
| fuzz `html-parse` at `0e6f979eb8` | clean, 6,055,953 runs in 1,498 s |
| fuzz `markdown-read` at `b8dc811186` | clean, 8,442,674 runs in 1,501 s, after one finding (an empty file had no line) |
| Windows, macOS, Arm, the NativeAOT app | not run yet |

The campaigns are not in the ledger yet: they are taken at the wave's end, with those of the other targets.

## Review

One independent review of `a3fe88445c`: ten findings, fixed in `2cfda0615b` and `0e6f979eb8`: four of work or memory that grew with the square of the input, forms and script links that options could let through, text of tags with a colon, text after raw tags, options that other elements hold, `Html(markup)`, and scripts whose end would come too early.
