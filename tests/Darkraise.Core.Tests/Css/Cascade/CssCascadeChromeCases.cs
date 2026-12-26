namespace Darkraise.Tests.Css.Cascade;

// Chrome 150's getComputedStyle() for the elements of Fixture, read once in headless Chrome at 1280x800 (a 1280x713
// viewport with --hide-scrollbars) from Fixture and a script that first finishes every animation (cancelling the infinite
// ones, which D3 shows in their base style) and then reads Properties and the custom properties of each element with an
// id and of three pseudo-elements; regenerate them the same way when a case is added. Base is a plain div's values;
// Differences holds, per element, the values that differ from it. Skipped are values that depend on layout.
internal static class CssCascadeChromeCases
{
    internal const string Fixture = """
        <!DOCTYPE html>
        <html lang="en"><head><meta charset="utf-8"><title>t</title>
        <style>
        :root { --accent: rgb(10, 120, 200); --gap: 12px; --big: calc(var(--gap) * 2); --c1: var(--c2); --c2: var(--c1); --nested: var(--accent); --empty:; }
        body { font-family: Georgia, serif; color: rgb(40, 40, 40); }
        #base { }
        .spec p { color: red; } p.lead { color: green; } #s3 { color: purple; } p { color: blue; }
        #imp { color: red !important; } #imp { color: blue; }
        .inh { font-size: 20px; letter-spacing: 0.1em; line-height: 1.5; text-indent: 1em; }
        .inh .child { font-size: 0.5em; }
        .inh .child2 { font-size: 150%; line-height: 2em; }
        #v1 { color: var(--accent); margin-top: var(--gap); padding-top: var(--big); }
        #v2 { color: var(--missing, rgb(1, 2, 3)); background-color: var(--missing2); }
        #v3 { color: var(--c1, rgb(9, 9, 9)); }
        #v4 { --local: 5px; border-top: var(--local) solid var(--nested); }
        #v5 { color: var(--undefined-no-fallback); }
        #v6 { margin: var(--gap) 3px; }
        @media (min-width: 1000px) { #m1 { color: rgb(0, 128, 0); } }
        @media (max-width: 600px) { #m1 { color: rgb(128, 0, 0); } }
        @media (width >= 1200px) and (orientation: landscape) { #m2 { color: rgb(0, 0, 128); } }
        @media (400px <= width <= 700px) { #m2 { color: rgb(1, 1, 1); } }
        @media print { #m3 { color: red; } }
        @media not all and (prefers-color-scheme: dark) { #m3 { background-color: rgb(250, 250, 250); } }
        @media screen and (hover: hover), print { #m4 { font-weight: 300; } }
        @media (prefers-reduced-motion: reduce) { #m4 { font-style: italic; } }
        @supports (display: grid) { #sp1 { color: rgb(0, 100, 0); } }
        @supports (display: nonsense) { #sp1 { color: red; } }
        @supports not (display: nonsense) { #sp2 { color: rgb(0, 0, 100); } }
        @supports (display: grid) and (not (color: blue blue)) { #sp3 { color: rgb(5, 5, 5); } }
        @supports selector(:has(a)) { #sp4 { color: rgb(6, 6, 6); } }
        @keyframes fade { from { opacity: 0; color: red; } to { opacity: 0.5; color: rgb(0, 50, 0); background-color: rgb(1, 1, 1) !important; } }
        @keyframes slide { 0% { margin-left: 10px; } 100% { margin-left: 30px; } }
        #a1 { animation: fade 1s forwards; }
        #a2 { animation: fade 1s infinite forwards; }
        #a3 { animation: fade 1s; }
        #a4 { animation: slide 1s 2 alternate both; }
        #a5 { animation: slide 1s 3 alternate forwards; }
        #a6 { animation: fade 1s forwards; opacity: 0.9 !important; }
        #a7 { animation-name: fade, slide; animation-duration: 1s; animation-fill-mode: forwards; }
        .nest { color: rgb(11, 11, 11); & .inner { color: rgb(22, 22, 22); } &:has(.flag) { font-weight: 700; } .deep & { color: rgb(33, 33, 33); } }
        @media (min-width: 1000px) { .nest .media-in { color: rgb(44, 44, 44); } }
        #cc { color: rgb(200, 0, 0); border: 2px solid; text-shadow: 1px 1px 2px currentcolor; }
        #cc .cc-child { color: rgb(0, 0, 200); text-shadow: inherit; }
        #fw { font-weight: 300; } #fw b { } #fw .lighter { font-weight: lighter; } #fw .bolder2 b { font-weight: bolder; }
        #fw2 { font-weight: 800; } #fw2 b { font-weight: bolder; } #fw2 .l { font-weight: lighter; }
        #abs { position: absolute; display: inline; }
        #flex { display: flex; } #flex span { display: inline; } #flex .ib { display: inline-block; } #flex .inf { display: inline-flex; }
        #contents { display: contents; }
        #bw1 { border-width: 1.6px; border-style: solid; } #bw2 { border-width: 0.3px; border-style: dashed; } #bw3 { border-width: 4px; border-style: none; } #bw4 { border-width: thick; border-style: double; outline: 1.5px dotted; } #bw5 { border-top: 0.75em solid; }
        #rv h1 { font-size: 10px; margin-top: 3px; } #rv h1.r { font-size: revert; margin-top: revert; } #rv .u { color: unset; border-color: unset; } #rv .i { color: initial; } #rv .inh2 { border-top: 1px solid red; } #rv .inh2 span { border-top-color: inherit; }
        #lg { margin-inline-start: 7px; padding-block-end: 3px; inset-inline-start: 4px; }
        #calc { margin-left: calc(2em + 10px); padding-top: max(1em, 30px); font-size: clamp(10px, 2vw, 40px); }
        #lh1 { line-height: 120%; } #lh2 { line-height: 18px; } #lh3 { line-height: normal; }
        #op { opacity: 40%; }
        #sh { box-shadow: 1px 2px 3px 4px rgba(0, 0, 0, 0.5); text-shadow: 2px 2px red; }
        #scheme { color-scheme: dark; color: canvastext; background-color: canvas; }
        #scheme2 { color-scheme: light dark; color: canvastext; }
        #short { margin: 1px 2px; border: 2px dashed rgb(255, 0, 0); font: italic bold 20px/1.2 serif; background: rgb(1, 2, 3); }
        #before::before { content: "x"; color: rgb(7, 7, 7); font-size: 2em; }
        #before::after { content: "y"; }
        #mark li::marker { color: rgb(8, 8, 8); }
        .card:has(img) { border-top-color: rgb(9, 0, 0); border-top-style: solid; }
        [data-x="1"] { color: rgb(1, 0, 1); }
        #ws { white-space: pre-wrap; text-transform: uppercase; text-decoration: underline wavy; vertical-align: 2px; z-index: 3; cursor: pointer; }
        #vp { margin-top: 2vw; padding-top: 10vh; }
        #rem { font-size: 2rem; margin-top: 1rem; }
        #mono { font-family: monospace; font-size: large; } #mono span { font-size: 2em; } #mono2 { font-family: monospace; } #mono2 small { font-size: smaller; } #mono3 { font-size: x-small; font-family: monospace; }
        #vendor { -webkit-transform: none; -moz-appearance: none; transition: color 1s; will-change: transform; zoom: 2; }
        #invalid { color: notacolor; width: -5px; display: inline; }
        #important-inline { color: rgb(3, 3, 3) !important; }
        </style></head>
        <body>
        <div id="base"></div>
        <div class="spec"><p id="s1">a</p><p id="s2" class="lead">b</p><p id="s3" class="lead">c</p></div>
        <p id="s4">d</p>
        <div id="imp"></div>
        <div class="inh" id="inh"><div class="child" id="inh1"></div><div class="child2" id="inh2"><span id="inh3">x</span></div></div>
        <div id="v1"></div><div id="v2"></div><div id="v3"></div><div id="v4"></div><div id="v5"></div><div id="v6"></div>
        <div id="m1"></div><div id="m2"></div><div id="m3"></div><div id="m4"></div>
        <div id="sp1"></div><div id="sp2"></div><div id="sp3"></div><div id="sp4"></div>
        <div id="a1"></div><div id="a2"></div><div id="a3"></div><div id="a4"></div><div id="a5"></div><div id="a6"></div><div id="a7"></div>
        <div class="nest" id="n1"><div class="inner" id="n2"></div><span class="flag"></span><div class="media-in" id="n3"></div></div>
        <div class="deep"><div class="nest" id="n4"></div></div>
        <div id="cc"><div class="cc-child" id="cc1"></div></div>
        <div id="fw"><b id="fw1">b</b><span class="lighter" id="fw3">l</span><span class="bolder2"><b id="fw4">x</b></span></div>
        <div id="fw2"><b id="fw5">b</b><span class="l" id="fw6">l</span></div>
        <span id="abs"></span>
        <div id="flex"><span id="fl1"></span><span class="ib" id="fl2"></span><span class="inf" id="fl3"></span><div id="contents"><span id="fl4"></span></div></div>
        <div id="bw1"></div><div id="bw2"></div><div id="bw3"></div><div id="bw4"></div><div id="bw5"></div>
        <div id="rv"><h1 id="rv1">a</h1><h1 class="r" id="rv2">b</h1><div class="u" id="rv3"></div><div class="i" id="rv4"></div><div class="inh2"><span id="rv5">s</span></div></div>
        <div id="lg"></div><div id="calc"></div>
        <div id="lh1"></div><div id="lh2"></div><div id="lh3"></div><div id="op"></div><div id="sh"></div>
        <div id="scheme"></div><div id="scheme2"></div><div id="short"></div>
        <div id="before"></div>
        <ul id="mark"><li id="li1">a</li></ul>
        <div class="card" id="card1"><img id="img1" width="100" height="50"></div><div class="card" id="card2"></div>
        <div data-x="1" id="dx"></div>
        <div id="ws"></div><div id="vp"></div><div id="rem"></div>
        <div id="mono"><span id="mono1">m</span></div><div id="mono2"><small id="mono4">s</small></div><div id="mono3"></div>
        <pre id="pre1">p</pre><p><code id="code1">c</code></p>
        <div id="vendor"></div><div id="invalid"></div>
        <div id="inline1" style="color: rgb(4, 4, 4); margin-top: 6px"></div>
        <div id="important-inline" style="color: rgb(5, 5, 5)"></div>
        <div id="inline2" style="color: rgb(6, 6, 6) !important" class="spec"></div>
        <div id="inline3" style="color: rgb(7, 7, 7); } div { color: red; font-weight: 900"></div>
        <div id="inline4" style="--k: 9px; padding-top: var(--k)"></div>
        <div hidden id="hid"></div><dialog id="dlg"></dialog><dialog open id="dlg2"></dialog>
        <table><tr><td id="td1" width="40" height="20">t</td><th id="th1">h</th></tr></table>
        <a href="#x" id="link1">l</a><mark id="mk">m</mark><h2 id="h2">h</h2><h5 id="h5">h</h5><blockquote id="bq">q</blockquote><ul><li><ul id="ul2"><li><ul id="ul3"></ul></li></ul></li></ul>
        <input id="in1"><button id="bt1">b</button><input type="checkbox" id="cb1"><textarea id="ta1"></textarea><select id="sel1"><option>a</option></select>
        </body></html>
        """;

    internal static readonly string[] Properties =
    [
        "color",
        "background-color",
        "font-size",
        "font-weight",
        "font-style",
        "font-family",
        "line-height",
        "letter-spacing",
        "display",
        "position",
        "visibility",
        "opacity",
        "border-top-width",
        "border-top-style",
        "border-top-color",
        "border-left-width",
        "border-left-color",
        "outline-width",
        "outline-style",
        "text-shadow",
        "box-shadow",
        "margin-top",
        "margin-left",
        "padding-top",
        "padding-bottom",
        "text-align",
        "text-transform",
        "text-decoration-line",
        "text-decoration-style",
        "white-space",
        "list-style-type",
        "z-index",
        "cursor",
        "text-indent",
        "vertical-align",
        "animation-name",
        "color-scheme",
        "box-sizing",
        "overflow-x",
        "aspect-ratio",
    ];

    internal static readonly Dictionary<string, string> Base = new()
    {
        ["color"] = "rgb(40, 40, 40)",
        ["background-color"] = "rgba(0, 0, 0, 0)",
        ["font-size"] = "16px",
        ["font-weight"] = "400",
        ["font-style"] = "normal",
        ["font-family"] = "Georgia, serif",
        ["line-height"] = "normal",
        ["letter-spacing"] = "normal",
        ["display"] = "block",
        ["position"] = "static",
        ["visibility"] = "visible",
        ["opacity"] = "1",
        ["border-top-width"] = "0px",
        ["border-top-style"] = "none",
        ["border-top-color"] = "rgb(40, 40, 40)",
        ["border-left-width"] = "0px",
        ["border-left-color"] = "rgb(40, 40, 40)",
        ["outline-width"] = "3px",
        ["outline-style"] = "none",
        ["text-shadow"] = "none",
        ["box-shadow"] = "none",
        ["margin-top"] = "0px",
        ["margin-left"] = "0px",
        ["padding-top"] = "0px",
        ["padding-bottom"] = "0px",
        ["text-align"] = "start",
        ["text-transform"] = "none",
        ["text-decoration-line"] = "none",
        ["text-decoration-style"] = "solid",
        ["white-space"] = "normal",
        ["list-style-type"] = "disc",
        ["z-index"] = "auto",
        ["cursor"] = "auto",
        ["text-indent"] = "0px",
        ["vertical-align"] = "baseline",
        ["animation-name"] = "none",
        ["color-scheme"] = "normal",
        ["box-sizing"] = "content-box",
        ["overflow-x"] = "visible",
        ["aspect-ratio"] = "auto",
        ["--accent"] = "rgb(10, 120, 200)",
        ["--gap"] = "12px",
        ["--big"] = "calc(12px * 2)",
        ["--nested"] = "rgb(10, 120, 200)",
    };

    internal static readonly (string Element, string Property)[] Skipped = [("dlg2", "margin-top"), ("dlg2", "margin-left")];

    internal static readonly Dictionary<string, Dictionary<string, string>> Differences = new()
    {
        ["s1"] = new()
        {
            ["color"] = "rgb(255, 0, 0)",
            ["border-top-color"] = "rgb(255, 0, 0)",
            ["border-left-color"] = "rgb(255, 0, 0)",
            ["margin-top"] = "16px",
        },
        ["s2"] = new()
        {
            ["color"] = "rgb(0, 128, 0)",
            ["border-top-color"] = "rgb(0, 128, 0)",
            ["border-left-color"] = "rgb(0, 128, 0)",
            ["margin-top"] = "16px",
        },
        ["s3"] = new()
        {
            ["color"] = "rgb(128, 0, 128)",
            ["border-top-color"] = "rgb(128, 0, 128)",
            ["border-left-color"] = "rgb(128, 0, 128)",
            ["margin-top"] = "16px",
        },
        ["s4"] = new()
        {
            ["color"] = "rgb(0, 0, 255)",
            ["border-top-color"] = "rgb(0, 0, 255)",
            ["border-left-color"] = "rgb(0, 0, 255)",
            ["margin-top"] = "16px",
        },
        ["imp"] = new()
        {
            ["color"] = "rgb(255, 0, 0)",
            ["border-top-color"] = "rgb(255, 0, 0)",
            ["border-left-color"] = "rgb(255, 0, 0)",
        },
        ["inh"] = new()
        {
            ["font-size"] = "20px",
            ["line-height"] = "30px",
            ["letter-spacing"] = "2px",
            ["text-indent"] = "20px",
        },
        ["inh1"] = new()
        {
            ["font-size"] = "10px",
            ["line-height"] = "15px",
            ["letter-spacing"] = "2px",
            ["text-indent"] = "20px",
        },
        ["inh2"] = new()
        {
            ["font-size"] = "30px",
            ["line-height"] = "60px",
            ["letter-spacing"] = "2px",
            ["text-indent"] = "20px",
        },
        ["inh3"] = new()
        {
            ["font-size"] = "30px",
            ["line-height"] = "60px",
            ["letter-spacing"] = "2px",
            ["display"] = "inline",
            ["text-indent"] = "20px",
        },
        ["v1"] = new()
        {
            ["color"] = "rgb(10, 120, 200)",
            ["border-top-color"] = "rgb(10, 120, 200)",
            ["border-left-color"] = "rgb(10, 120, 200)",
            ["margin-top"] = "12px",
            ["padding-top"] = "24px",
        },
        ["v2"] = new()
        {
            ["color"] = "rgb(1, 2, 3)",
            ["border-top-color"] = "rgb(1, 2, 3)",
            ["border-left-color"] = "rgb(1, 2, 3)",
        },
        ["v3"] = new()
        {
            ["color"] = "rgb(9, 9, 9)",
            ["border-top-color"] = "rgb(9, 9, 9)",
            ["border-left-color"] = "rgb(9, 9, 9)",
        },
        ["v4"] = new()
        {
            ["border-top-width"] = "5px",
            ["border-top-style"] = "solid",
            ["border-top-color"] = "rgb(10, 120, 200)",
            ["--local"] = "5px",
        },
        ["v5"] = [],
        ["v6"] = new() { ["margin-top"] = "12px", ["margin-left"] = "3px" },
        ["m1"] = new()
        {
            ["color"] = "rgb(0, 128, 0)",
            ["border-top-color"] = "rgb(0, 128, 0)",
            ["border-left-color"] = "rgb(0, 128, 0)",
        },
        ["m2"] = new()
        {
            ["color"] = "rgb(0, 0, 128)",
            ["border-top-color"] = "rgb(0, 0, 128)",
            ["border-left-color"] = "rgb(0, 0, 128)",
        },
        ["m3"] = new() { ["background-color"] = "rgb(250, 250, 250)" },
        ["m4"] = [],
        ["sp1"] = new()
        {
            ["color"] = "rgb(0, 100, 0)",
            ["border-top-color"] = "rgb(0, 100, 0)",
            ["border-left-color"] = "rgb(0, 100, 0)",
        },
        ["sp2"] = new()
        {
            ["color"] = "rgb(0, 0, 100)",
            ["border-top-color"] = "rgb(0, 0, 100)",
            ["border-left-color"] = "rgb(0, 0, 100)",
        },
        ["sp3"] = new()
        {
            ["color"] = "rgb(5, 5, 5)",
            ["border-top-color"] = "rgb(5, 5, 5)",
            ["border-left-color"] = "rgb(5, 5, 5)",
        },
        ["sp4"] = new()
        {
            ["color"] = "rgb(6, 6, 6)",
            ["border-top-color"] = "rgb(6, 6, 6)",
            ["border-left-color"] = "rgb(6, 6, 6)",
        },
        ["a1"] = new()
        {
            ["color"] = "rgb(0, 50, 0)",
            ["opacity"] = "0.5",
            ["border-top-color"] = "rgb(0, 50, 0)",
            ["border-left-color"] = "rgb(0, 50, 0)",
            ["animation-name"] = "fade",
        },
        ["a2"] = new() { ["animation-name"] = "fade" },
        ["a3"] = new() { ["animation-name"] = "fade" },
        ["a4"] = new() { ["margin-left"] = "10px", ["animation-name"] = "slide" },
        ["a5"] = new() { ["margin-left"] = "30px", ["animation-name"] = "slide" },
        ["a6"] = new()
        {
            ["color"] = "rgb(0, 50, 0)",
            ["opacity"] = "0.9",
            ["border-top-color"] = "rgb(0, 50, 0)",
            ["border-left-color"] = "rgb(0, 50, 0)",
            ["animation-name"] = "fade",
        },
        ["a7"] = new()
        {
            ["color"] = "rgb(0, 50, 0)",
            ["opacity"] = "0.5",
            ["border-top-color"] = "rgb(0, 50, 0)",
            ["border-left-color"] = "rgb(0, 50, 0)",
            ["margin-left"] = "30px",
            ["animation-name"] = "fade, slide",
        },
        ["n1"] = new()
        {
            ["color"] = "rgb(11, 11, 11)",
            ["font-weight"] = "700",
            ["border-top-color"] = "rgb(11, 11, 11)",
            ["border-left-color"] = "rgb(11, 11, 11)",
        },
        ["n2"] = new()
        {
            ["color"] = "rgb(22, 22, 22)",
            ["font-weight"] = "700",
            ["border-top-color"] = "rgb(22, 22, 22)",
            ["border-left-color"] = "rgb(22, 22, 22)",
        },
        ["n3"] = new()
        {
            ["color"] = "rgb(44, 44, 44)",
            ["font-weight"] = "700",
            ["border-top-color"] = "rgb(44, 44, 44)",
            ["border-left-color"] = "rgb(44, 44, 44)",
        },
        ["n4"] = new()
        {
            ["color"] = "rgb(33, 33, 33)",
            ["border-top-color"] = "rgb(33, 33, 33)",
            ["border-left-color"] = "rgb(33, 33, 33)",
        },
        ["cc"] = new()
        {
            ["color"] = "rgb(200, 0, 0)",
            ["border-top-width"] = "2px",
            ["border-top-style"] = "solid",
            ["border-top-color"] = "rgb(200, 0, 0)",
            ["border-left-width"] = "2px",
            ["border-left-color"] = "rgb(200, 0, 0)",
            ["text-shadow"] = "rgb(200, 0, 0) 1px 1px 2px",
        },
        ["cc1"] = new()
        {
            ["color"] = "rgb(0, 0, 200)",
            ["border-top-color"] = "rgb(0, 0, 200)",
            ["border-left-color"] = "rgb(0, 0, 200)",
            ["text-shadow"] = "rgb(0, 0, 200) 1px 1px 2px",
        },
        ["fw"] = new() { ["font-weight"] = "300" },
        ["fw1"] = new() { ["display"] = "inline" },
        ["fw3"] = new() { ["font-weight"] = "100", ["display"] = "inline" },
        ["fw4"] = new() { ["display"] = "inline" },
        ["fw2"] = new() { ["font-weight"] = "800" },
        ["fw5"] = new() { ["font-weight"] = "900", ["display"] = "inline" },
        ["fw6"] = new() { ["font-weight"] = "700", ["display"] = "inline" },
        ["abs"] = new() { ["position"] = "absolute" },
        ["flex"] = new() { ["display"] = "flex" },
        ["fl1"] = [],
        ["fl2"] = [],
        ["fl3"] = new() { ["display"] = "flex" },
        ["contents"] = new() { ["display"] = "contents" },
        ["fl4"] = [],
        ["bw1"] = new()
        {
            ["border-top-width"] = "1px",
            ["border-top-style"] = "solid",
            ["border-left-width"] = "1px",
        },
        ["bw2"] = new()
        {
            ["border-top-width"] = "1px",
            ["border-top-style"] = "dashed",
            ["border-left-width"] = "1px",
        },
        ["bw3"] = [],
        ["bw4"] = new()
        {
            ["border-top-width"] = "5px",
            ["border-top-style"] = "double",
            ["border-left-width"] = "5px",
            ["outline-width"] = "1px",
            ["outline-style"] = "dotted",
        },
        ["bw5"] = new() { ["border-top-width"] = "12px", ["border-top-style"] = "solid" },
        ["rv"] = [],
        ["rv1"] = new()
        {
            ["font-size"] = "10px",
            ["font-weight"] = "700",
            ["margin-top"] = "3px",
        },
        ["rv2"] = new()
        {
            ["font-size"] = "32px",
            ["font-weight"] = "700",
            ["margin-top"] = "21.44px",
        },
        ["rv3"] = [],
        ["rv4"] = new()
        {
            ["color"] = "rgb(0, 0, 0)",
            ["border-top-color"] = "rgb(0, 0, 0)",
            ["border-left-color"] = "rgb(0, 0, 0)",
        },
        ["rv5"] = new() { ["display"] = "inline", ["border-top-color"] = "rgb(255, 0, 0)" },
        ["lg"] = new() { ["margin-left"] = "7px", ["padding-bottom"] = "3px" },
        ["calc"] = new()
        {
            ["font-size"] = "25.6px",
            ["margin-left"] = "61.2px",
            ["padding-top"] = "30px",
        },
        ["lh1"] = new() { ["line-height"] = "19.2px" },
        ["lh2"] = new() { ["line-height"] = "18px" },
        ["lh3"] = [],
        ["op"] = new() { ["opacity"] = "0.4" },
        ["sh"] = new() { ["text-shadow"] = "rgb(255, 0, 0) 2px 2px 0px", ["box-shadow"] = "rgba(0, 0, 0, 0.5) 1px 2px 3px 4px" },
        ["scheme"] = new()
        {
            ["color"] = "rgb(255, 255, 255)",
            ["background-color"] = "rgb(18, 18, 18)",
            ["border-top-color"] = "rgb(255, 255, 255)",
            ["border-left-color"] = "rgb(255, 255, 255)",
            ["color-scheme"] = "dark",
        },
        ["scheme2"] = new()
        {
            ["color"] = "rgb(0, 0, 0)",
            ["border-top-color"] = "rgb(0, 0, 0)",
            ["border-left-color"] = "rgb(0, 0, 0)",
            ["color-scheme"] = "light dark",
        },
        ["short"] = new()
        {
            ["background-color"] = "rgb(1, 2, 3)",
            ["font-size"] = "20px",
            ["font-weight"] = "700",
            ["font-style"] = "italic",
            ["font-family"] = "serif",
            ["line-height"] = "24px",
            ["border-top-width"] = "2px",
            ["border-top-style"] = "dashed",
            ["border-top-color"] = "rgb(255, 0, 0)",
            ["border-left-width"] = "2px",
            ["border-left-color"] = "rgb(255, 0, 0)",
            ["margin-top"] = "1px",
            ["margin-left"] = "2px",
        },
        ["before"] = [],
        ["mark"] = new() { ["margin-top"] = "16px" },
        ["li1"] = new() { ["display"] = "list-item" },
        ["card1"] = new()
        {
            ["border-top-width"] = "3px",
            ["border-top-style"] = "solid",
            ["border-top-color"] = "rgb(9, 0, 0)",
        },
        ["img1"] = new()
        {
            ["display"] = "inline",
            ["overflow-x"] = "clip",
            ["aspect-ratio"] = "auto 100 / 50",
        },
        ["card2"] = [],
        ["dx"] = new()
        {
            ["color"] = "rgb(1, 0, 1)",
            ["border-top-color"] = "rgb(1, 0, 1)",
            ["border-left-color"] = "rgb(1, 0, 1)",
        },
        ["ws"] = new()
        {
            ["text-transform"] = "uppercase",
            ["text-decoration-line"] = "underline",
            ["text-decoration-style"] = "wavy",
            ["white-space"] = "pre-wrap",
            ["z-index"] = "3",
            ["cursor"] = "pointer",
            ["vertical-align"] = "2px",
        },
        ["vp"] = new() { ["margin-top"] = "25.6px", ["padding-top"] = "71.3px" },
        ["rem"] = new() { ["font-size"] = "32px", ["margin-top"] = "16px" },
        ["mono"] = new() { ["font-family"] = "monospace" },
        ["mono1"] = new()
        {
            ["font-size"] = "32px",
            ["font-family"] = "monospace",
            ["display"] = "inline",
        },
        ["mono2"] = new() { ["font-size"] = "13px", ["font-family"] = "monospace" },
        ["mono4"] = new()
        {
            ["font-size"] = "10.8333px",
            ["font-family"] = "monospace",
            ["display"] = "inline",
        },
        ["mono3"] = new() { ["font-size"] = "10px", ["font-family"] = "monospace" },
        ["pre1"] = new()
        {
            ["font-size"] = "13px",
            ["font-family"] = "monospace",
            ["margin-top"] = "13px",
            ["white-space"] = "pre",
        },
        ["code1"] = new()
        {
            ["color"] = "rgb(0, 0, 255)",
            ["font-size"] = "13px",
            ["font-family"] = "monospace",
            ["display"] = "inline",
            ["border-top-color"] = "rgb(0, 0, 255)",
            ["border-left-color"] = "rgb(0, 0, 255)",
        },
        ["vendor"] = [],
        ["invalid"] = new() { ["display"] = "inline" },
        ["inline1"] = new()
        {
            ["color"] = "rgb(4, 4, 4)",
            ["border-top-color"] = "rgb(4, 4, 4)",
            ["border-left-color"] = "rgb(4, 4, 4)",
            ["margin-top"] = "6px",
        },
        ["important-inline"] = new()
        {
            ["color"] = "rgb(3, 3, 3)",
            ["border-top-color"] = "rgb(3, 3, 3)",
            ["border-left-color"] = "rgb(3, 3, 3)",
        },
        ["inline2"] = new()
        {
            ["color"] = "rgb(6, 6, 6)",
            ["border-top-color"] = "rgb(6, 6, 6)",
            ["border-left-color"] = "rgb(6, 6, 6)",
        },
        ["inline3"] = new()
        {
            ["color"] = "rgb(7, 7, 7)",
            ["border-top-color"] = "rgb(7, 7, 7)",
            ["border-left-color"] = "rgb(7, 7, 7)",
        },
        ["inline4"] = new() { ["padding-top"] = "9px", ["--k"] = "9px" },
        ["hid"] = new() { ["display"] = "none" },
        ["dlg"] = new()
        {
            ["color"] = "rgb(0, 0, 0)",
            ["background-color"] = "rgb(255, 255, 255)",
            ["display"] = "none",
            ["position"] = "absolute",
            ["border-top-width"] = "3px",
            ["border-top-style"] = "solid",
            ["border-top-color"] = "rgb(0, 0, 0)",
            ["border-left-width"] = "3px",
            ["border-left-color"] = "rgb(0, 0, 0)",
            ["margin-top"] = "auto",
            ["margin-left"] = "auto",
            ["padding-top"] = "16px",
            ["padding-bottom"] = "16px",
        },
        ["dlg2"] = new()
        {
            ["color"] = "rgb(0, 0, 0)",
            ["background-color"] = "rgb(255, 255, 255)",
            ["position"] = "absolute",
            ["border-top-width"] = "3px",
            ["border-top-style"] = "solid",
            ["border-top-color"] = "rgb(0, 0, 0)",
            ["border-left-width"] = "3px",
            ["border-left-color"] = "rgb(0, 0, 0)",
            ["margin-left"] = "621px",
            ["padding-top"] = "16px",
            ["padding-bottom"] = "16px",
        },
        ["td1"] = new()
        {
            ["display"] = "table-cell",
            ["padding-top"] = "1px",
            ["padding-bottom"] = "1px",
            ["vertical-align"] = "middle",
        },
        ["th1"] = new()
        {
            ["font-weight"] = "700",
            ["display"] = "table-cell",
            ["padding-top"] = "1px",
            ["padding-bottom"] = "1px",
            ["text-align"] = "center",
            ["vertical-align"] = "middle",
        },
        ["link1"] = new()
        {
            ["color"] = "rgb(0, 0, 238)",
            ["display"] = "inline",
            ["border-top-color"] = "rgb(0, 0, 238)",
            ["border-left-color"] = "rgb(0, 0, 238)",
            ["text-decoration-line"] = "underline",
            ["cursor"] = "pointer",
        },
        ["mk"] = new()
        {
            ["color"] = "rgb(0, 0, 0)",
            ["background-color"] = "rgb(255, 255, 0)",
            ["display"] = "inline",
            ["border-top-color"] = "rgb(0, 0, 0)",
            ["border-left-color"] = "rgb(0, 0, 0)",
        },
        ["h2"] = new()
        {
            ["font-size"] = "24px",
            ["font-weight"] = "700",
            ["margin-top"] = "19.92px",
        },
        ["h5"] = new()
        {
            ["font-size"] = "13.28px",
            ["font-weight"] = "700",
            ["margin-top"] = "22.1776px",
        },
        ["bq"] = new() { ["margin-top"] = "16px", ["margin-left"] = "40px" },
        ["ul2"] = new() { ["list-style-type"] = "circle" },
        ["ul3"] = new() { ["list-style-type"] = "square" },
        ["in1"] = new()
        {
            ["color"] = "rgb(0, 0, 0)",
            ["background-color"] = "rgb(255, 255, 255)",
            ["font-size"] = "13.3333px",
            ["font-family"] = "Arial",
            ["display"] = "inline-block",
            ["border-top-width"] = "2px",
            ["border-top-style"] = "inset",
            ["border-top-color"] = "rgb(118, 118, 118)",
            ["border-left-width"] = "2px",
            ["border-left-color"] = "rgb(118, 118, 118)",
            ["padding-top"] = "1px",
            ["padding-bottom"] = "1px",
            ["cursor"] = "text",
            ["overflow-x"] = "clip",
        },
        ["bt1"] = new()
        {
            ["color"] = "rgb(0, 0, 0)",
            ["background-color"] = "rgb(239, 239, 239)",
            ["font-size"] = "13.3333px",
            ["font-family"] = "Arial",
            ["display"] = "inline-block",
            ["border-top-width"] = "2px",
            ["border-top-style"] = "outset",
            ["border-top-color"] = "rgb(0, 0, 0)",
            ["border-left-width"] = "2px",
            ["border-left-color"] = "rgb(0, 0, 0)",
            ["padding-top"] = "1px",
            ["padding-bottom"] = "1px",
            ["text-align"] = "center",
            ["cursor"] = "default",
            ["box-sizing"] = "border-box",
        },
        ["cb1"] = new()
        {
            ["color"] = "rgb(0, 0, 0)",
            ["font-size"] = "13.3333px",
            ["font-family"] = "Arial",
            ["display"] = "inline-block",
            ["border-top-color"] = "rgb(0, 0, 0)",
            ["border-left-color"] = "rgb(0, 0, 0)",
            ["margin-top"] = "3px",
            ["margin-left"] = "4px",
            ["cursor"] = "default",
            ["box-sizing"] = "border-box",
        },
        ["ta1"] = new()
        {
            ["color"] = "rgb(0, 0, 0)",
            ["background-color"] = "rgb(255, 255, 255)",
            ["font-size"] = "13.3333px",
            ["font-family"] = "monospace",
            ["display"] = "inline-block",
            ["border-top-width"] = "1px",
            ["border-top-style"] = "solid",
            ["border-top-color"] = "rgb(118, 118, 118)",
            ["border-left-width"] = "1px",
            ["border-left-color"] = "rgb(118, 118, 118)",
            ["padding-top"] = "2px",
            ["padding-bottom"] = "2px",
            ["white-space"] = "pre-wrap",
            ["cursor"] = "text",
            ["overflow-x"] = "auto",
        },
        ["sel1"] = new()
        {
            ["color"] = "rgb(0, 0, 0)",
            ["background-color"] = "rgb(239, 239, 239)",
            ["font-size"] = "13.3333px",
            ["font-family"] = "Arial",
            ["display"] = "inline-block",
            ["border-top-width"] = "1px",
            ["border-top-style"] = "solid",
            ["border-top-color"] = "rgb(118, 118, 118)",
            ["border-left-width"] = "1px",
            ["border-left-color"] = "rgb(118, 118, 118)",
            ["white-space"] = "pre",
            ["cursor"] = "default",
            ["box-sizing"] = "border-box",
        },
        ["before::before"] = new()
        {
            ["color"] = "rgb(7, 7, 7)",
            ["font-size"] = "32px",
            ["display"] = "inline",
            ["border-top-color"] = "rgb(7, 7, 7)",
            ["border-left-color"] = "rgb(7, 7, 7)",
            ["--accent"] = "",
            ["--gap"] = "",
            ["--big"] = "",
            ["--nested"] = "",
        },
        ["before::after"] = new()
        {
            ["display"] = "inline",
            ["--accent"] = "",
            ["--gap"] = "",
            ["--big"] = "",
            ["--nested"] = "",
        },
        ["li1::marker"] = new()
        {
            ["color"] = "rgb(8, 8, 8)",
            ["display"] = "inline-block",
            ["border-top-color"] = "rgb(8, 8, 8)",
            ["border-left-color"] = "rgb(8, 8, 8)",
            ["white-space"] = "pre",
            ["--accent"] = "",
            ["--gap"] = "",
            ["--big"] = "",
            ["--nested"] = "",
        },
    };
}
