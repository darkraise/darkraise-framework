namespace Darkraise.Css.Cascade;

/// <summary>
/// The user agent sheet: the HTML standard's rendering section trimmed to the supported elements, with the values
/// headless Chrome 150 computes for them (form controls included), read from <c>getComputedStyle</c>.
/// </summary>
internal static class UserAgentStyles
{
    // Not here, because the page runtime or layout does them: the closed details element's content (Chrome hides it
    // through a slot, so an author display rule cannot show it) and the presentational attributes (width and height on
    // images and tables, which StyleEngine maps). The focus ring is Chrome's outline: auto, drawn as a solid line.
    internal const string Sheet = """
        html, address, blockquote, body, center, dialog, div, figure, figcaption, footer, form, header, hr, legend,
        listing, main, p, plaintext, pre, search, xmp, article, aside, h1, h2, h3, h4, h5, h6, hgroup, nav, section,
        details, summary, fieldset, dl, dt, dd, ul, ol, menu, dir, optgroup, option { display: block }
        area, base, basefont, datalist, head, link, meta, noembed, noframes, noscript, param, rp, script, style,
        template, title, [hidden], input[type=hidden i], dialog:not([open]) { display: none }

        body { margin: 8px }
        p, dl { margin-block: 1em }
        blockquote, figure { margin: 1em 40px }
        dd { margin-inline-start: 40px }
        address, cite, dfn, em, i, var { font-style: italic }
        b, strong { font-weight: bolder }
        code, kbd, samp, tt, pre, listing, xmp, plaintext { font-family: monospace }
        pre, listing, xmp, plaintext { white-space: pre; margin-block: 1em }
        big { font-size: larger }
        small, sub, sup { font-size: smaller }
        sub { vertical-align: sub }
        sup { vertical-align: super }
        s, strike, del { text-decoration: line-through }
        u, ins { text-decoration: underline }
        abbr[title], acronym[title] { text-decoration: dotted underline }
        mark { background-color: mark; color: marktext }
        nobr { white-space: nowrap }
        label { cursor: default }
        a:any-link { color: linktext; text-decoration: underline; cursor: pointer }
        a:any-link:active { color: activetext }
        q::before { content: open-quote }
        q::after { content: close-quote }
        hr { color: gray; border-style: inset; border-width: 1px; margin: 0.5em auto; overflow: hidden }

        h1 { font-size: 2em; margin-block: 0.67em; font-weight: bold }
        h2 { font-size: 1.5em; margin-block: 0.83em; font-weight: bold }
        h3 { font-size: 1.17em; margin-block: 1em; font-weight: bold }
        h4 { margin-block: 1.33em; font-weight: bold }
        h5 { font-size: 0.83em; margin-block: 1.67em; font-weight: bold }
        h6 { font-size: 0.67em; margin-block: 2.33em; font-weight: bold }

        ul, menu, dir { list-style-type: disc }
        ol { list-style-type: decimal }
        ul, ol, menu, dir { margin-block: 1em; padding-inline-start: 40px }
        :is(ul, ol, menu, dir) :is(ul, ol, menu, dir) { margin-block: 0 }
        :is(ul, ol, menu, dir) :is(ul, menu, dir) { list-style-type: circle }
        :is(ul, ol, menu, dir) :is(ul, ol, menu, dir) :is(ul, menu, dir) { list-style-type: square }
        li { display: list-item }
        ::marker { white-space: pre; font-variant-numeric: tabular-nums; text-transform: none }

        table { display: table; border-collapse: separate; border-spacing: 2px; box-sizing: border-box; text-indent: initial }
        caption { display: table-caption; text-align: center }
        colgroup { display: table-column-group }
        col { display: table-column }
        thead { display: table-header-group; vertical-align: middle }
        tbody { display: table-row-group; vertical-align: middle }
        tfoot { display: table-footer-group; vertical-align: middle }
        table > tr { vertical-align: middle }
        tr { display: table-row; vertical-align: inherit }
        td, th { display: table-cell; vertical-align: inherit; padding: 1px }
        center { text-align: -webkit-center }
        th { font-weight: bold; text-align: -internal-center }

        img, svg, video, canvas { overflow: clip }

        input, textarea, select, button {
          margin: 0; font: 13.333333px Arial; color: fieldtext; letter-spacing: normal; word-spacing: normal;
          line-height: normal; text-transform: none; text-indent: 0; text-shadow: none; display: inline-block;
          text-align: start; appearance: auto
        }
        input { background-color: field; cursor: text; padding: 1px 2px; border: 2px inset rgb(118, 118, 118) }
        input:not([type=image i], [type=checkbox i], [type=radio i], [type=range i]) { overflow: clip }
        input[type=search i] { box-sizing: border-box }
        input[type=checkbox i] {
          margin: 3px 3px 3px 4px; box-sizing: border-box; padding: initial; border: initial; cursor: default;
          background-color: initial
        }
        input[type=radio i] {
          margin: 3px 3px 0 5px; box-sizing: border-box; padding: initial; border: initial; cursor: default;
          background-color: initial
        }
        input[type=range i] { margin: 2px; padding: initial; border: initial; color: rgb(157, 150, 142); cursor: default }
        input[type=color i] {
          padding: 1px 2px; border: 1px solid; background-color: buttonface; box-sizing: border-box; cursor: default
        }
        button, input[type=submit i], input[type=button i], input[type=reset i] {
          padding: 1px 6px; border: 2px outset buttonborder; background-color: buttonface; color: buttontext;
          text-align: center; box-sizing: border-box; cursor: default
        }
        input[type=submit i], input[type=button i], input[type=reset i] { white-space: pre }
        textarea {
          font-family: monospace; padding: 2px; border: 1px solid rgb(118, 118, 118); background-color: field;
          white-space: pre-wrap; overflow-wrap: break-word; overflow: auto; resize: both; cursor: text
        }
        select {
          border: 1px solid rgb(118, 118, 118); background-color: buttonface; white-space: pre; box-sizing: border-box;
          cursor: default
        }
        progress, meter { display: inline-block; box-sizing: border-box; vertical-align: -0.2em }
        fieldset {
          margin-inline: 2px; padding-block: 0.35em 0.625em; padding-inline: 0.75em;
          border: 2px groove rgb(239, 239, 239); min-inline-size: min-content
        }
        legend { padding-inline: 2px }

        details > summary:first-of-type { display: list-item; list-style: disclosure-closed inside }
        details[open] > summary:first-of-type { list-style-type: disclosure-open }
        dialog {
          position: absolute; inset-inline: 0; width: fit-content; height: fit-content; margin: auto; border: solid;
          padding: 1em; background-color: canvas; color: canvastext
        }
        dialog:modal {
          position: fixed; overflow: auto; inset-block: 0; max-width: calc(100% - 6px - 2em);
          max-height: calc(100% - 6px - 2em)
        }
        dialog::backdrop { position: fixed; inset: 0; background-color: rgba(0, 0, 0, 0.1) }
        :focus-visible { outline: auto 2px rgb(16, 16, 16) }
        ::placeholder { color: rgb(117, 117, 117) }
        """;
}
