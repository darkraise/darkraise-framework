using Darkraise.Web;

namespace Darkraise.Tests.Web.Page;

// Small programs of the shape that bundlers write, with the code that they add of their own.
[Trait("Category", "Webview")]
public sealed class WebPageBundleTests
{
    private const string Site = "https://site.test/";

    private static FakeNetwork Network(string html, params (string Address, string Text)[] files)
    {
        FakeNetwork network = new FakeNetwork().Html(Site, html);
        foreach ((string address, string text) in files)
            network.Give(address, address.EndsWith(".css", StringComparison.Ordinal) ? "text/css" : "text/javascript", text);
        return network;
    }

    private static NetworkPage Run(FakeNetwork network)
    {
        NetworkPage page = network.Page();
        page.View.LoadAsync(new WebNavigation { Address = Site });
        page.Settle();
        return page;
    }

    // Vite 5: an entry with its polyfill of modulepreload, a vendor chunk, and a route with a style sheet of its own that is
    // loaded when it is first shown.
    [Fact]
    public void A_vite_build_shows_its_first_route_and_loads_the_next_with_its_sheet()
    {
        FakeNetwork network = Network(
            """
            <!doctype html><html lang="en"><head><meta charset="UTF-8" />
            <script type="module" crossorigin src="/assets/index-BqX1.js"></script>
            <link rel="modulepreload" crossorigin href="/assets/vendor-C2dE.js">
            <link rel="stylesheet" crossorigin href="/assets/index-D3.css"></head>
            <body><div id="app"></div></body></html>
            """,
            (
                Site + "assets/index-BqX1.js",
                """
                const __vite__mapDeps=(i,m=__vite__mapDeps,d=(m.f||(m.f=["assets/About-E4.js","assets/vendor-C2dE.js","assets/About-F5.css"])))=>i.map(i=>d[i]);
                import{h as t,m as w}from"./vendor-C2dE.js";(function(){const e=document.createElement("link").relList;if(e&&e.supports&&e.supports("modulepreload"))return;for(const n of document.querySelectorAll('link[rel="modulepreload"]'))r(n);new MutationObserver(n=>{for(const o of n)if(o.type==="childList")for(const s of o.addedNodes)s.tagName==="LINK"&&s.rel==="modulepreload"&&r(s)}).observe(document,{childList:!0,subtree:!0});function i(n){const o={};return n.integrity&&(o.integrity=n.integrity),n.referrerPolicy&&(o.referrerPolicy=n.referrerPolicy),n.crossOrigin==="use-credentials"?o.credentials="include":n.crossOrigin==="anonymous"?o.credentials="omit":o.credentials="same-origin",o}function r(n){if(n.ep)return;n.ep=!0;const o=i(n);fetch(n.href,o)}})();
                const y="modulepreload",E=function(e){return"/"+e},c={},v=function(i,r,n){let o=Promise.resolve();if(r&&r.length>0){let u=function(l){return Promise.all(l.map(f=>Promise.resolve(f).then(p=>({status:"fulfilled",value:p}),p=>({status:"rejected",reason:p}))))};document.getElementsByTagName("link");const a=document.querySelector("meta[property=csp-nonce]"),d=(a==null?void 0:a.nonce)||(a==null?void 0:a.getAttribute("nonce"));o=u(r.map(l=>{if(l=E(l),l in c)return;c[l]=!0;const f=l.endsWith(".css"),p=f?'[rel="stylesheet"]':"";if(document.querySelector(`link[href="${l}"]${p}`))return;const m=document.createElement("link");if(m.rel=f?"stylesheet":y,f||(m.as="script"),m.crossOrigin="",m.href=l,d&&m.setAttribute("nonce",d),document.head.appendChild(m),f)return new Promise((g,b)=>{m.addEventListener("load",g),m.addEventListener("error",()=>b(new Error(`Unable to preload CSS for ${l}`)))})}))}function s(u){const a=new Event("vite:preloadError",{cancelable:!0});if(a.payload=u,window.dispatchEvent(a),!a.defaultPrevented)throw u}return o.then(u=>{for(const a of u||[])a.status==="rejected"&&s(a.reason);return i().catch(s)})};
                const P=()=>v(()=>import("./About-E4.js"),__vite__mapDeps([0,1,2])),x=()=>t("button",{id:"go",onClick:async()=>{const e=await P();w(document.querySelector("#app"),e.default())}},"About");
                w(document.querySelector("#app"),x());
                """
            ),
            (
                Site + "assets/vendor-C2dE.js",
                """
                function h(e,n,...t){const r=document.createElement(e);for(const[o,s]of Object.entries(n||{}))o.startsWith("on")?r.addEventListener(o.slice(2).toLowerCase(),s):r.setAttribute(o,s);return r.append(...t),r}
                /**
                * @license
                */const m=(e,n)=>{e.replaceChildren(n)};export{h,m};
                """
            ),
            (Site + "assets/index-D3.css", "#go{color:#010203}"),
            (
                Site + "assets/About-E4.js",
                """import{h as o}from"./vendor-C2dE.js";const e={class:"about"},s=()=>o("h1",e,"About us");export{s as default};"""
            ),
            (Site + "assets/About-F5.css", ".about{color:rgb(4,5,6)}")
        );
        using NetworkPage page = Run(network);
        Assert.Equal("About rgb(1, 2, 3)", page.Eval("go.textContent + ' ' + getComputedStyle(go).color"));
        Assert.True(page.View.IsComplete);

        page.Run("go.click()");
        page.Settle();
        Assert.Equal(
            "<h1 class=\"about\">About us</h1> rgb(4, 5, 6)",
            page.Eval("app.innerHTML + ' ' + getComputedStyle(app.firstChild).color")
        );
        Assert.Equal(
            [
                "",
                "assets/About-E4.js",
                "assets/About-F5.css",
                "assets/index-BqX1.js",
                "assets/index-D3.css",
                "assets/vendor-C2dE.js",
            ],
            network.Asked.Select(address => address[Site.Length..]).Order(StringComparer.Ordinal)
        );
        Assert.Empty(page.Issues);
    }

    // Rollup with format es: chunks that import each other, names given again, and a namespace made by hand.
    [Fact]
    public void A_rollup_build_shares_its_chunks_and_unwraps_a_lazy_one()
    {
        FakeNetwork network = Network(
            """<!doctype html><title>r</title><p id=out></p><script type="module" src="dist/main.js"></script>""",
            (
                Site + "dist/main.js",
                """
                import { s as subscribe, a as setCount, c as count } from './shared-4f1b.js';
                import './side-77aa.js';

                const render = () => { document.getElementById('out').textContent = `count ${count} ${globalThis.side}`; };
                subscribe(render);

                async function main () {
                  const { format } = await import('./lazy-0c2d.js').then(function (n) { return n.l; });
                  setCount(count + 1);
                  document.title = format(count);
                }

                main();

                export { main as default };
                """
            ),
            (
                Site + "dist/shared-4f1b.js",
                """
                let count = 0;
                const listeners = new Set();
                const subscribe = (listener) => { listeners.add(listener); listener(); };
                function setCount(next) { count = next; for (const listener of listeners) listener(); }

                export { setCount as a, count as c, subscribe as s };
                """
            ),
            (Site + "dist/side-77aa.js", "globalThis.side = 'side';\n"),
            (
                Site + "dist/lazy-0c2d.js",
                """
                import { c as count } from './shared-4f1b.js';

                const format = (value) => `${value} of ${count}`;
                var lazy = {};

                var lazy$1 = /*#__PURE__*/Object.freeze({
                  __proto__: null,
                  default: lazy,
                  format: format
                });

                export { format as f, lazy$1 as l };
                //# sourceMappingURL=lazy-0c2d.js.map
                """
            )
        );
        using NetworkPage page = Run(network);
        Assert.Equal("count 1 side|1 of 1", page.Eval("out.textContent + '|' + document.title"));
        Assert.Empty(page.Issues);
    }

    // esbuild with --splitting --format=esm: CommonJS packages behind its helpers, and await at the top level.
    [Fact]
    public void An_esbuild_build_wraps_commonjs_and_awaits_at_the_top()
    {
        FakeNetwork network = Network(
            """<!doctype html><div id=root></div><script type=module src=/out/app.js></script>""",
            (
                Site + "out/app.js",
                """
                import {
                  __toESM,
                  require_util
                } from "./chunk-ZK3TQ2RM.js";

                // src/app.ts
                var import_util = __toESM(require_util(), 1);

                // src/config.ts
                var config = await import("./config-7QHFJ2LM.js");
                var Counter = class {
                  #n = config.start;
                  static name2 = "Counter";
                  get text() {
                    return `${import_util.default.pad(this.#n)} ${config.default?.label ?? "none"}`;
                  }
                };
                document.querySelector("#root").innerHTML = `<b>${new Counter().text}</b>`;
                export {
                  Counter
                };
                """
            ),
            (
                Site + "out/chunk-ZK3TQ2RM.js",
                """
                var __create = Object.create;
                var __defProp = Object.defineProperty;
                var __getOwnPropDesc = Object.getOwnPropertyDescriptor;
                var __getOwnPropNames = Object.getOwnPropertyNames;
                var __getProtoOf = Object.getPrototypeOf;
                var __hasOwnProp = Object.prototype.hasOwnProperty;
                var __commonJS = (cb, mod) => function __require() {
                  return mod || (0, cb[__getOwnPropNames(cb)[0]])((mod = { exports: {} }).exports, mod), mod.exports;
                };
                var __export = (target, all) => {
                  for (var name in all)
                    __defProp(target, name, { get: all[name], enumerable: true });
                };
                var __copyProps = (to, from, except, desc) => {
                  if (from && typeof from === "object" || typeof from === "function") {
                    for (let key of __getOwnPropNames(from))
                      if (!__hasOwnProp.call(to, key) && key !== except)
                        __defProp(to, key, { get: () => from[key], enumerable: !(desc = __getOwnPropDesc(from, key)) || desc.enumerable });
                  }
                  return to;
                };
                var __toESM = (mod, isNodeMode, target) => (target = mod != null ? __create(__getProtoOf(mod)) : {}, __copyProps(
                  isNodeMode || !mod || !mod.__esModule ? __defProp(target, "default", { value: mod, enumerable: true }) : target,
                  mod
                ));

                // node_modules/util/index.js
                var require_util = __commonJS({
                  "node_modules/util/index.js"(exports, module) {
                    "use strict";
                    exports.pad = function(n) {
                      return String(n).padStart(3, "0");
                    };
                  }
                });

                export {
                  __export,
                  __toESM,
                  require_util
                };
                """
            ),
            (
                Site + "out/config-7QHFJ2LM.js",
                """
                import "./chunk-ZK3TQ2RM.js";

                // src/config.json
                var start = 7;
                var config_default = { start, label: "seven" };
                export {
                  config_default as default,
                  start
                };
                """
            )
        );
        using NetworkPage page = Run(network);
        Assert.Equal("<b>007 seven</b>", page.Eval("root.innerHTML"));
        Assert.Empty(page.Issues);
    }

    // A page without a bundler: an import map to a content network whose packages import each other by name.
    [Fact]
    public void Packages_of_a_content_network_find_each_other_by_the_import_map()
    {
        FakeNetwork network = Network(
            """
            <!doctype html><script type="importmap">{"imports":{"view":"https://cdn.test/view@3.1.0/view.mjs","view/":"https://cdn.test/view@3.1.0/"}}</script>
            <main></main><script type="module">
            import { mount } from 'view'; import { state } from 'view/state.mjs';
            const s = state(1); mount(document.querySelector('main'), s, (n) => `n = ${n}`); s.set(2);
            </script>
            """,
            (
                "https://cdn.test/view@3.1.0/view.mjs",
                "import{state as r}from\"view/state.mjs\";export const mount=(e,s,f)=>{s.on(n=>{e.textContent=f(n)})};export{r as ref}"
            ),
            (
                "https://cdn.test/view@3.1.0/state.mjs",
                "export function state(v){const l=[];return{on(f){l.push(f);f(v)},set(n){v=n;l.forEach(f=>f(v))}}}"
            )
        );
        using NetworkPage page = Run(network);
        Assert.Equal("n = 2", page.Eval("document.querySelector('main').textContent"));
        Assert.Equal(3, network.Asked.Count());
        Assert.Empty(page.Issues);
    }
}
