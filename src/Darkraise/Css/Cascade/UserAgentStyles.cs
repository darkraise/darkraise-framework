namespace Darkraise.Css.Cascade;

/// <summary>
/// The user agent sheet: the HTML standard's rendering section trimmed to the supported elements, with the values
/// headless Chrome 150 computes for them (form controls included), read from <c>getComputedStyle</c>. On a form control
/// <c>appearance</c> also says how much of it the user agent draws whatever the page's rules say
/// (<see cref="StyleComputer"/>): <c>-internal-check</c> has no padding or border, <c>-internal-line</c> keeps its line
/// height, <c>-internal-button</c> does while the page leaves its border and background alone, and all compute to
/// <c>auto</c>.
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
        slot { display: contents }
        area, base, basefont, datalist, head, link, meta, noembed, noframes, noscript, param, rp, script, style,
        template, title, [hidden]:not([hidden=until-found i]), input[type=hidden i], dialog:not([open]) { display: none }
        [hidden=until-found i] { content-visibility: hidden }

        body { margin: 8px }
        p, dl { margin-block: 1em }
        blockquote, figure { margin-block: 1em; margin-inline: 40px }
        dd { margin-inline-start: 40px }
        address, cite, dfn, em, i, var { font-style: italic }
        b, strong { font-weight: bolder }
        code, kbd, samp, tt, pre, listing, xmp, plaintext { font-family: monospace }
        pre, listing, xmp, plaintext { white-space: pre; margin-block: 1em }
        big { font-size: larger }
        small, sub, sup { font-size: smaller }
        sub { vertical-align: sub }
        sup { vertical-align: super }
        ruby { display: ruby }
        ruby > rt { display: ruby-text; font-size: 50%; line-height: normal; text-align: start; text-indent: 0 }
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
        hr { color: gray; border-style: inset; border-width: 1px; margin-block: 0.5em; margin-inline: auto; overflow: hidden }
        iframe { border: 2px inset }
        iframe[frameborder="0" i], iframe[frameborder=no i] { border-width: 0 }

        h1 { font-size: 2em; margin-block: 0.67em; font-weight: bold }
        h2 { font-size: 1.5em; margin-block: 0.83em; font-weight: bold }
        h3 { font-size: 1.17em; margin-block: 1em; font-weight: bold }
        h4 { margin-block: 1.33em; font-weight: bold }
        h5 { font-size: 0.83em; margin-block: 1.67em; font-weight: bold }
        h6 { font-size: 0.67em; margin-block: 2.33em; font-weight: bold }

        ul, menu, dir { list-style-type: disc }
        ol { list-style-type: decimal }
        ul, ol, menu, dir { margin-block: 1em; padding-inline-start: 40px }
        :is(ul, ol, menu, dir, dl) :is(ul, ol, menu, dir, dl) { margin-block: 0 }
        :is(ul, ol, menu, dir) :is(ul, menu, dir) { list-style-type: circle }
        :is(ul, ol, menu, dir) :is(ul, ol, menu, dir) :is(ul, menu, dir) { list-style-type: square }
        li { display: list-item }
        ::marker {
          white-space: pre; font-variant-numeric: tabular-nums; text-transform: none; unicode-bidi: isolate
        }

        table { display: table; border-collapse: separate; border-spacing: 2px; box-sizing: border-box; text-indent: initial }
        caption { display: table-caption; text-align: -webkit-center }
        colgroup { display: table-column-group }
        col { display: table-column }
        thead { display: table-header-group; vertical-align: middle }
        tbody { display: table-row-group; vertical-align: middle }
        tfoot { display: table-footer-group; vertical-align: middle }
        table > tr { vertical-align: middle }
        tr { display: table-row; vertical-align: inherit }
        td, th { display: table-cell; vertical-align: inherit; padding: 1px }
        center { text-align: -webkit-center }
        bdi, output, [dir=ltr i], [dir=rtl i], [dir=auto i] { unicode-bidi: isolate }
        bdo, bdo[dir] { unicode-bidi: isolate-override }
        input:is([type=search i], [type=tel i], [type=url i], [type=email i])[dir=auto i], textarea[dir=auto i],
        pre[dir=auto i] { unicode-bidi: plaintext }
        th { font-weight: bold; text-align: -internal-center }

        img, svg, video, canvas { overflow: clip }
        marker { overflow: hidden }

        input, textarea, select, button {
          margin: 0; font: 13.333333px Arial; color: fieldtext; letter-spacing: normal; word-spacing: normal;
          line-height: normal; text-transform: none; text-indent: 0; text-shadow: none; display: inline-block;
          text-align: start; appearance: auto
        }
        input {
          background-color: field; cursor: text; padding: 1px 2px;
          border: 2px inset light-dark(rgb(118, 118, 118), rgb(133, 133, 133))
        }
        input:not([type=image i], [type=checkbox i], [type=radio i], [type=range i]) { overflow: clip }
        input, textarea, select, button, meter, progress, fieldset { writing-mode: horizontal-tb }
        input[type=search i] { box-sizing: border-box }
        input[type=checkbox i], input[type=radio i] {
          box-sizing: border-box; padding: initial; border: initial; cursor: default; background-color: initial;
          appearance: -internal-check
        }
        input[type=checkbox i] { margin: 3px 3px 3px 4px }
        input[type=radio i] { margin: 3px 3px 0 5px }
        input[type=range i] {
          margin: 2px; padding: initial; border: initial; color: rgb(157, 150, 142); cursor: default
        }
        input:is([type=date i], [type=time i], [type=datetime-local i], [type=month i], [type=week i]) {
          padding: 0; padding-inline-start: 1px; cursor: default
        }
        input[type=image i] {
          padding: initial; border: initial; background-color: initial; cursor: pointer; appearance: none
        }
        input[type=file i] {
          padding: initial; border: initial; background-color: initial; cursor: default; white-space: pre;
          align-items: baseline; appearance: none
        }
        input[type=color i] {
          width: 50px; height: 27px; padding: 1px 2px; border: 1px solid buttonborder; background-color: buttonface;
          box-sizing: border-box; cursor: default
        }
        button, input[type=submit i], input[type=button i], input[type=reset i], input[type=file i]::file-selector-button {
          padding: 1px 6px; border: 2px outset buttonborder; background-color: buttonface; color: buttontext;
          text-align: center; box-sizing: border-box; cursor: default
        }
        input[type=submit i], input[type=button i], input[type=reset i], input[type=file i]::file-selector-button {
          white-space: pre; user-select: none; appearance: -internal-button
        }
        input[type=file i]::file-selector-button {
          margin-inline-end: 4px; font: 1em Arial; letter-spacing: normal; word-spacing: normal; text-transform: none;
          text-indent: 0; text-shadow: none; white-space: nowrap; display: inline-block; overflow: clip
        }
        textarea {
          font-family: monospace; padding: 2px; border: 1px solid light-dark(rgb(118, 118, 118), rgb(133, 133, 133));
          background-color: field; white-space: pre-wrap; overflow-wrap: break-word; overflow: auto; resize: both;
          cursor: text
        }
        select {
          border: 1px solid light-dark(rgb(118, 118, 118), rgb(133, 133, 133)); background-color: buttonface;
          white-space: pre; box-sizing: border-box; cursor: default; align-items: center; appearance: -internal-line
        }
        select:is([multiple], [size]:not([size=""], [size="0"], [size="1"])) {
          background-color: field; border-radius: 2px; white-space: nowrap; overflow: hidden scroll;
          vertical-align: text-bottom; align-items: flex-start; appearance: auto
        }
        progress, meter { display: inline-block; box-sizing: border-box; vertical-align: -0.2em; appearance: auto }
        progress { width: 10em; height: 1em }
        meter { width: 5em; height: 1em }
        input:disabled, textarea:disabled {
          color: light-dark(rgb(84, 84, 84), rgb(170, 170, 170)); border-color: rgba(118, 118, 118, 0.3);
          background-color: light-dark(rgba(239, 239, 239, 0.3), rgba(59, 59, 59, 0.3)); cursor: default
        }
        input:is([type=checkbox i], [type=radio i], [type=range i], [type=file i], [type=image i]):disabled {
          background-color: initial
        }
        input[type=range i]:disabled { color: rgb(197, 197, 197) }
        button:disabled, input:is([type=submit i], [type=button i], [type=reset i], [type=color i]):disabled,
        input[type=file i]:disabled::file-selector-button {
          color: light-dark(rgba(16, 16, 16, 0.3), rgba(255, 255, 255, 0.3));
          background-color: light-dark(rgba(239, 239, 239, 0.3), rgba(19, 1, 1, 0.3));
          border-color: light-dark(rgba(118, 118, 118, 0.3), rgba(195, 195, 195, 0.3))
        }
        select:disabled {
          color: light-dark(rgb(128, 128, 128), rgb(170, 170, 170)); border-color: rgba(118, 118, 118, 0.3);
          opacity: 0.7
        }
        fieldset {
          margin-inline: 2px; padding-block: 0.35em 0.625em; padding-inline: 0.75em;
          border: 2px groove buttonface; min-inline-size: min-content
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
        [popover] {
          position: fixed; inset: 0; width: fit-content; height: fit-content; margin: auto; border: solid; padding: 0.25em;
          overflow: auto; background-color: canvas; color: canvastext
        }
        [popover]:not(:popover-open):not(dialog[open]) { display: none }
        dialog:popover-open { display: block }
        dialog::backdrop { position: fixed; inset: 0; background-color: rgba(0, 0, 0, 0.1) }
        :popover-open::backdrop { position: fixed; inset: 0; background-color: transparent; pointer-events: none !important }
        :focus-visible { outline: auto 2px rgb(16, 16, 16) }
        ::placeholder { color: rgb(117, 117, 117) }
        """;

    // What quirks mode adds (HTML §15.3.7 and §15.3.11), and Chrome's bullets of items outside of a list. The colour of a table is the body's text attribute, where it has one
    // (LegacyHints).
    internal const string Quirks = """
        table {
          font-weight: initial; font-style: initial; font-variant: initial; font-size: initial; line-height: initial;
          white-space: initial; text-align: initial; color: canvastext
        }
        form { margin-block-end: 1em }
        li:not(:is(ul, ol, menu, dir) li) { list-style-position: inside }
        input:not([type=image i]), textarea { box-sizing: border-box }
        """;
}
