#!/usr/bin/env python3
"""Tallies the web features a set of HTML pages uses and what of it lies beyond the renderer's supported floor
(tools/webview/floor.json, from D3, D4, D9 and the DOM surface of docs/dforge/plans/2026-12-17-webview.md).

  python3 tools/webview/feature_tally.py [--out FILE] [--no-js] [PAGE_OR_FOLDER ...]

Paths default to tests/assets/verification/webview/blind. CSS (from <style>, style="" and local stylesheets) and HTML
are scanned here: properties, value functions, keyword values of a few layout properties, at-rules, pseudo-classes,
pseudo-elements, attribute operators, combinators and nesting, elements (inputs by type). JavaScript (inline scripts
and on* handler attributes) goes to feature_tally.mjs, which parses it with acorn at a pinned version, installed on
first use into artifacts/tools/acorn (git-ignored; needs Node.js and npm). Member names are counted wherever they
appear, so the list over-approximates the DOM surface; names the page itself defines (object literal keys and class
members, never assigned members, which are mostly DOM properties) are listed apart.

Prints the beyond-floor items with the pages that use each; --out writes the whole tally as JSON.
"""

import argparse
import html.parser
import json
import os
import re
import shutil
import subprocess
import sys

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
HERE = os.path.dirname(os.path.abspath(__file__))
FLOOR = os.path.join(HERE, "floor.json")
DEFAULT_PAGES = os.path.join(ROOT, "tests", "assets", "verification", "webview", "blind")
ACORN = "acorn@8.14.1"
TOOL = os.path.join(ROOT, "artifacts", "tools", "acorn")
ACORN_MODULE = os.path.join(TOOL, "node_modules", "acorn", "dist", "acorn.mjs")

LEGACY_PSEUDO_ELEMENTS = {"before", "after", "first-line", "first-letter"}
JS_TYPES = {"", "text/javascript", "application/javascript", "module"}


class PageScanner(html.parser.HTMLParser):
    def __init__(self):
        super().__init__(convert_charrefs=True)
        self.elements = set()
        self.styles = []
        self.inline_styles = []
        self.stylesheets = []
        self.scripts = []
        self.handlers = []
        self.external_scripts = []
        self._capture = None
        self._buffer = []

    def handle_starttag(self, tag, attrs):
        attributes = {name: value or "" for name, value in attrs}
        name = tag
        if tag == "input":
            name = f"input:{attributes.get('type', 'text').lower() or 'text'}"
        self.elements.add(name)
        if "style" in attributes:
            self.inline_styles.append(attributes["style"])
        for attribute, value in attributes.items():
            if attribute.startswith("on") and len(attribute) > 2:
                self.handlers.append((attribute, value))
        if tag == "link" and "stylesheet" in attributes.get("rel", "").lower().split():
            self.stylesheets.append(attributes.get("href", ""))
        if tag == "style":
            self._capture, self._buffer = "style", []
        if tag == "script":
            if "src" in attributes:
                self.external_scripts.append(attributes["src"])
            script_type = attributes.get("type", "").lower()
            if script_type in JS_TYPES:
                self._capture, self._buffer = ("module" if script_type == "module" else "script"), []
            else:
                self._capture, self._buffer = "data", []

    def handle_endtag(self, tag):
        if tag in ("style", "script") and self._capture is not None:
            text = "".join(self._buffer)
            if self._capture == "style":
                self.styles.append(text)
            elif self._capture in ("script", "module") and text.strip():
                self.scripts.append((self._capture, text))
            self._capture, self._buffer = None, []

    def handle_data(self, data):
        if self._capture is not None:
            self._buffer.append(data)


def strip_comments(css):
    return re.sub(r"/\*.*?\*/", "", css, flags=re.S)


def split_top(text, start, stops):
    """Reads from start to the first of stops at depth 0 outside strings; returns (chunk, index of the stop or len)."""
    depth = 0
    i = start
    quote = None
    while i < len(text):
        c = text[i]
        if quote:
            if c == "\\":
                i += 2
                continue
            if c == quote:
                quote = None
        elif c in "\"'":
            quote = c
        elif c in "([":
            depth += 1
        elif c in ")]":
            depth = max(0, depth - 1)
        elif depth == 0 and c in stops:
            return text[start:i], i
        i += 1
    return text[start:], len(text)


class CssTally:
    def __init__(self):
        self.properties = set()
        self.functions = set()
        self.at_rules = set()
        self.pseudo_classes = set()
        self.pseudo_elements = set()
        self.attribute_operators = set()
        self.combinators = set()
        self.keywords = {}
        self.nesting = False

    def declarations(self, text):
        for part in self._split_declarations(text):
            self.declaration(part)

    @staticmethod
    def _split_declarations(text):
        i = 0
        while i < len(text):
            chunk, i = split_top(text, i, ";")
            i += 1
            if chunk.strip():
                yield chunk

    def declaration(self, chunk):
        if ":" not in chunk:
            return
        name, value = chunk.split(":", 1)
        name = name.strip().lower()
        if not re.fullmatch(r"-?-?[a-zA-Z][a-zA-Z0-9-]*", name):
            return
        value = re.sub(r"!\s*important\s*$", "", value.strip(), flags=re.I).strip()
        if name.startswith("--"):
            self.properties.add("--*")
        else:
            self.properties.add(name)
        for function in re.findall(r"([a-zA-Z-][a-zA-Z0-9-]*)\(", value):
            self.functions.add(function if function.startswith("--") else function.lower())
        if not name.startswith("--") and re.fullmatch(r"[a-zA-Z-]+(\s+[a-zA-Z-]+)?", value):
            self.keywords.setdefault(name, set()).update(word.lower() for word in value.split())

    def sheet(self, css, in_keyframes=False):
        css = strip_comments(css)
        self._block(css, 0, in_keyframes)

    def _block(self, text, i, in_keyframes):
        while i < len(text):
            while i < len(text) and text[i] in " \t\r\n;":
                i += 1
            if i >= len(text):
                return i
            if text[i] == "}":
                return i + 1
            if text[i] == "@":
                match = re.match(r"@(-?[a-zA-Z][a-zA-Z0-9-]*)", text[i:])
                name = match.group(1).lower() if match else ""
                self.at_rules.add(name)
                prelude, stop = split_top(text, i + 1 + len(name), ";{}")
                for function in re.findall(r"([a-zA-Z-][a-zA-Z0-9-]*)\(", prelude):
                    if name in ("supports", "media", "import"):
                        self.functions.add(function.lower())
                if stop < len(text) and text[stop] == "{":
                    if name in ("font-face", "page", "counter-style", "property", "font-feature-values"):
                        body, end = split_top(text, stop + 1, "}")
                        self.declarations(body)
                        i = end + 1
                    else:
                        i = self._block(text, stop + 1, name.endswith("keyframes"))
                else:
                    i = stop + 1
                continue
            chunk, stop = split_top(text, i, ";{}")
            if stop < len(text) and text[stop] == "{":
                if not in_keyframes:
                    self.selector(chunk)
                i = self._rule_body(text, stop + 1)
            else:
                self.declaration(chunk)
                i = stop + 1 if stop < len(text) and text[stop] == ";" else stop
        return i

    def _rule_body(self, text, i):
        while i < len(text):
            while i < len(text) and text[i] in " \t\r\n;":
                i += 1
            if i >= len(text):
                return i
            if text[i] == "}":
                return i + 1
            if text[i] == "@":
                i = self._block_at(text, i)
                continue
            chunk, stop = split_top(text, i, ";{}")
            if stop < len(text) and text[stop] == "{":
                self.nesting = True
                self.selector(chunk)
                i = self._rule_body(text, stop + 1)
            else:
                self.declaration(chunk)
                i = stop + 1 if stop < len(text) and text[stop] == ";" else stop
        return i

    def _block_at(self, text, i):
        match = re.match(r"@(-?[a-zA-Z][a-zA-Z0-9-]*)", text[i:])
        name = match.group(1).lower() if match else ""
        self.at_rules.add(name)
        self.nesting = True
        prelude, stop = split_top(text, i + 1 + len(name), ";{}")
        if stop < len(text) and text[stop] == "{":
            return self._rule_body(text, stop + 1)
        return stop + 1

    def selector(self, text):
        text = re.sub(r"\"(?:\\.|[^\"\\])*\"|'(?:\\.|[^'\\])*'", '""', text)
        for attribute in re.findall(r"\[([^\]]*)\]", text):
            operator = re.search(r"([~|^$*]?=)", attribute)
            self.attribute_operators.add(operator.group(1) if operator else "presence")
        text = re.sub(r"\[[^\]]*\]", "[]", text)
        if "&" in text:
            self.nesting = True
        for match in re.finditer(r"(::?)(-?[a-zA-Z][a-zA-Z0-9-]*)", text):
            colons, name = match.group(1), match.group(2).lower()
            if colons == "::" or name in LEGACY_PSEUDO_ELEMENTS:
                self.pseudo_elements.add(name)
            else:
                self.pseudo_classes.add(name)
        for compound in text.split(","):
            stripped = re.sub(r"\([^()]*\)", "()", compound.strip())
            for combinator in (">", "+", "~"):
                if combinator in stripped:
                    self.combinators.add(combinator)
            if re.search(r"[\w\])*]\s+[\w.#\[:*&]", stripped):
                self.combinators.add("descendant")


def scan_page(path):
    with open(path, encoding="utf-8") as handle:
        source = handle.read()
    scanner = PageScanner()
    scanner.feed(source)
    scanner.close()
    css = CssTally()
    for sheet in scanner.styles:
        css.sheet(sheet)
    for inline in scanner.inline_styles:
        css.declarations(strip_comments(inline))
    remote_stylesheets = []
    for href in scanner.stylesheets:
        if re.match(r"^[a-zA-Z][a-zA-Z0-9+.-]*:|^//", href):
            remote_stylesheets.append(href)
            continue
        local = os.path.join(os.path.dirname(path), href.split("?")[0].split("#")[0])
        if os.path.isfile(local):
            with open(local, encoding="utf-8") as handle:
                css.sheet(handle.read())
    scripts = [{"kind": "script" if kind == "script" else "module", "source": text} for kind, text in scanner.scripts]
    scripts += [{"kind": "handler", "source": text, "attribute": name} for name, text in scanner.handlers]
    return {
        "elements": scanner.elements,
        "css": css,
        "scripts": scripts,
        "handlers": {name for name, _ in scanner.handlers},
        "externalScripts": scanner.external_scripts,
        "remoteStylesheets": remote_stylesheets,
    }


def install_acorn():
    if os.path.isfile(ACORN_MODULE):
        return
    npm = shutil.which("npm")
    if npm is None:
        sys.exit("feature_tally: npm is not on PATH (or pass --no-js)")
    os.makedirs(TOOL, exist_ok=True)
    subprocess.run([npm, "install", "--prefix", TOOL, "--no-save", "--no-audit", "--no-fund", ACORN], check=True, timeout=600)


def analyse_scripts(scripts, builtins):
    node = shutil.which("node")
    if node is None:
        sys.exit("feature_tally: node is not on PATH (or pass --no-js)")
    payload = json.dumps({"acorn": ACORN_MODULE, "builtins": builtins, "scripts": scripts})
    result = subprocess.run(
        [node, os.path.join(HERE, "feature_tally.mjs")], input=payload, capture_output=True, text=True, timeout=300
    )
    if result.returncode != 0:
        sys.exit(f"feature_tally: feature_tally.mjs failed: {result.stderr.strip()}")
    return json.loads(result.stdout)


def camel_to_css(name):
    return re.sub(r"[A-Z]", lambda m: "-" + m.group(0).lower(), name)


def collect(paths):
    pages = []
    for path in paths:
        if os.path.isdir(path):
            pages += sorted(os.path.join(path, name) for name in os.listdir(path) if name.endswith(".html"))
        else:
            pages.append(path)
    return pages


def add(table, category, name, page):
    table.setdefault(category, {}).setdefault(name, set()).add(page)


def tally(pages, floor, with_js=True):
    used = {}
    scripts = []
    for path in pages:
        page = os.path.basename(path)
        scan = scan_page(path)
        css = scan["css"]
        for category, values in (
            ("css.properties", css.properties),
            ("css.functions", css.functions),
            ("css.atRules", css.at_rules),
            ("css.pseudoClasses", css.pseudo_classes),
            ("css.pseudoElements", css.pseudo_elements),
            ("css.attributeOperators", css.attribute_operators),
            ("css.combinators", css.combinators),
            ("html.elements", scan["elements"]),
            ("js.handlerAttributes", scan["handlers"]),
            ("network.scripts", scan["externalScripts"]),
            ("network.stylesheets", scan["remoteStylesheets"]),
        ):
            for value in values:
                add(used, category, value, page)
        for property_name, words in css.keywords.items():
            for word in words:
                add(used, "css.keywords", f"{property_name}: {word}", page)
        if css.nesting:
            add(used, "css.nesting", "nesting", page)
        for script in scan["scripts"]:
            scripts.append({"page": page, "kind": "handler" if script["kind"] == "handler" else "script",
                            "source": script["source"], "module": script["kind"] == "module"})
    builtin_members = []
    if with_js and scripts:
        analysis = analyse_scripts(scripts, floor["js"]["builtinObjects"])
        builtin_members = analysis["builtinMembers"]
        declared = {}
        for script, result in zip(scripts, analysis["scripts"]):
            declared.setdefault(script["page"], set()).update(result.get("declared", []))
        for script, result in zip(scripts, analysis["scripts"]):
            page = script["page"]
            if script["module"]:
                add(used, "js.syntax", "module", page)
            if "error" in result:
                add(used, "js.parseErrors", result["error"], page)
                continue
            for category in ("syntax", "members", "events"):
                for value in result[category]:
                    add(used, f"js.{category}", value, page)
            for value in result["globals"]:
                if value not in declared[page]:
                    add(used, "js.globals", value, page)
            for value in result["definedMembers"]:
                add(used, "js.definedMembers", value, page)
    for attribute, pages_using in used.get("js.handlerAttributes", {}).items():
        for page in pages_using:
            add(used, "js.events", attribute[2:], page)
    return used, builtin_members


def beyond_floor(used, floor, builtin_members):
    css, js = floor["css"], floor["js"]
    supported_properties = set(css["properties"]) | set(css["ignoredProperties"])
    style_names = {name for name in supported_properties if not name.startswith("-")}
    defined = set(used.get("js.definedMembers", {}))
    functions = {name.lower() for name in css["functions"]}

    def property_ok(name):
        if name == "--*" or name in supported_properties:
            return True
        match = re.match(r"-(webkit|moz|ms|o)-(.+)", name)
        return bool(match) and match.group(2) in supported_properties

    def keyword_ok(entry):
        name, word = entry.split(": ", 1)
        allowed = css["keywords"].get(name)
        return allowed is None or word in allowed or word in css["globalKeywords"]

    def member_class(name):
        if name in js["domMembers"] or (name.startswith("on") and name[2:] in js["events"]):
            return "dom"
        if name in builtin_members:
            return "builtin"
        if camel_to_css(name) in style_names:
            return "style"
        if name in defined:
            return "page-defined"
        return "other"

    checks = {
        "css.properties": property_ok,
        "css.functions": lambda f: f.lower() in functions,
        "css.atRules": lambda a: a in css["atRules"] or a in css["ignoredAtRules"],
        "css.pseudoClasses": lambda p: p in css["pseudoClasses"],
        "css.pseudoElements": lambda p: p in css["pseudoElements"],
        "css.keywords": keyword_ok,
        "html.elements": lambda e: e.split(":")[0] not in floor["html"]["unsupportedElements"],
        "js.syntax": lambda s: s not in js["excludedSyntax"],
        "js.globals": lambda g: g in js["globals"],
        "js.members": lambda m: member_class(m) != "other",
        "js.events": lambda e: e in js["events"] or e in js["acceptedEvents"],
        "js.parseErrors": lambda _: False,
        "network.scripts": lambda _: False,
        "network.stylesheets": lambda _: False,
    }
    beyond = {}
    for category, check in checks.items():
        for name, pages in used.get(category, {}).items():
            if not check(name):
                beyond.setdefault(category, {})[name] = pages
    members = {}
    for name in used.get("js.members", {}):
        members.setdefault(member_class(name), []).append(name)
    return beyond, {key: sorted(value) for key, value in sorted(members.items())}


def as_json(table):
    return {category: {name: sorted(pages) for name, pages in sorted(values.items())}
            for category, values in sorted(table.items())}


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("paths", nargs="*", help="HTML pages or folders of them (default: the blind pages)")
    parser.add_argument("--out", help="write the whole tally as JSON to this file")
    parser.add_argument("--no-js", action="store_true", help="skip the JavaScript scan (no Node.js needed)")
    args = parser.parse_args()
    with open(FLOOR, encoding="utf-8") as handle:
        floor = json.load(handle)
    pages = collect(args.paths or [DEFAULT_PAGES])
    if not pages:
        sys.exit("feature_tally: no HTML pages found")
    if not args.no_js:
        install_acorn()
    used, builtin_members = tally(pages, floor, with_js=not args.no_js)
    beyond, members = beyond_floor(used, floor, builtin_members)
    result = {
        "pages": [os.path.basename(page) for page in pages],
        "used": as_json(used),
        "beyondFloor": as_json(beyond),
        "memberClasses": members,
    }
    if args.out:
        with open(args.out, "w", encoding="utf-8") as handle:
            json.dump(result, handle, indent=1, sort_keys=False)
            handle.write("\n")
    print(f"{len(pages)} pages")
    if not beyond:
        print("nothing beyond the floor")
    for category, values in sorted(beyond.items()):
        print(f"{category}:")
        for name, pages_using in sorted(values.items(), key=lambda item: (-len(item[1]), item[0])):
            print(f"  {name}  ({len(pages_using)}: {', '.join(sorted(pages_using))})")
    if members.get("page-defined"):
        print(f"js.members defined by the pages themselves (not counted beyond the floor): {', '.join(members['page-defined'])}")


if __name__ == "__main__":
    main()
