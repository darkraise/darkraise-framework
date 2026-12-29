#!/usr/bin/env python3
"""The outside conformance suites the web renderer is checked against, each at a pinned commit.

  tools/webview/conformance_suites.py html5lib           download the html5lib-tests files the parser is checked with
                                                         into tests/assets/verification/webview/html5lib, refusing a
                                                         file whose SHA-256 is not the one in source.json
  tools/webview/conformance_suites.py html5lib --pin     the same, writing source.json anew (after COMMIT changes)
  tools/webview/conformance_suites.py html5lib --check   no network: exit 1 when a committed file differs from
                                                         source.json, or one is missing or not named there
  tools/webview/conformance_suites.py test262            fetch the pinned test262 commit into artifacts/tools/test262
                                                         (test/language, test/built-ins and harness), never committed;
                                                         git checks the content against the commit's own hash

Html5libTests and Test262Tests run them. Both are data: nothing here runs any of their code.
"""

import argparse
import hashlib
import json
import os
import subprocess
import sys
import urllib.request

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))

# The last commit with the tree-construction tests, which web-platform-tests has kept since.
HTML5LIB = "https://github.com/html5lib/html5lib-tests"
HTML5LIB_COMMIT = "9329e64694e7835d0dcff9811e22856ef6ad16f9"
HTML5LIB_SET = os.path.join(ROOT, "tests", "assets", "verification", "webview", "html5lib")

TREE = """adoption01 adoption02 blocks comments01 doctype01 domjs-unsafe entities01 entities02 foreign-fragment
html5test-com inbody01 isindex main-element math menuitem-element namespace-sensitivity noscript01
pending-spec-changes pending-spec-changes-plain-text-unsafe plain-text-unsafe quirks01 ruby scriptdata01
search-element svg tables01 template tests1 tests2 tests3 tests4 tests5 tests6 tests7 tests8 tests9 tests10 tests11
tests12 tests14 tests15 tests16 tests17 tests18 tests19 tests20 tests21 tests22 tests23 tests24 tests25 tests26
tests_innerHTML_1 tricky01 void-in-phrasing webkit01 webkit02""".split()

# Without namedEntities.test (1.1 MB): named_references.py --check covers every name.
TOKENIZER = """contentModelFlags domjs entities escapeFlag numericEntities pendingSpecChanges test1 test2 test3 test4
unicodeChars unicodeCharsProblematic""".split()

HTML5LIB_FILES = ["LICENSE", *(f"tree-construction/{n}.dat" for n in TREE), *(f"tokenizer/{n}.test" for n in TOKENIZER)]

TEST262 = "https://github.com/tc39/test262"
TEST262_COMMIT = "3bdf15a6e251c469fea90cc613486b84272785a7"
TEST262_FOLDERS = ["harness", "test/built-ins", "test/language"]


def sha256(data):
    return hashlib.sha256(data).hexdigest()


def pins():
    with open(os.path.join(HTML5LIB_SET, "source.json"), encoding="utf-8") as handle:
        return json.load(handle)["files"]


def fetch_html5lib(pin):
    raw = f"https://raw.githubusercontent.com/html5lib/html5lib-tests/{HTML5LIB_COMMIT}"
    known = {} if pin else pins()
    files = {}
    for name in HTML5LIB_FILES:
        with urllib.request.urlopen(f"{raw}/{name}", timeout=60) as response:
            data = response.read()
        files[name] = sha256(data)
        if not pin and known.get(name) != files[name]:
            sys.exit(f"{name}: SHA-256 {files[name]}, source.json has {known.get(name)}")
        path = os.path.join(HTML5LIB_SET, *name.split("/"))
        os.makedirs(os.path.dirname(path), exist_ok=True)
        with open(path, "wb") as handle:
            handle.write(data)
    if pin:
        source = {
            "repository": HTML5LIB,
            "commit": HTML5LIB_COMMIT,
            "licence": "MIT (LICENSE)",
            "note": "Copied unchanged by tools/webview/conformance_suites.py; expected-failures.txt is this repository's.",
            "files": files,
        }
        with open(os.path.join(HTML5LIB_SET, "source.json"), "w", encoding="utf-8", newline="\n") as handle:
            handle.write(json.dumps(source, indent=2) + "\n")
    print(f"html5lib-tests {HTML5LIB_COMMIT[:10]}: {len(files)} files")


def check_html5lib():
    known = pins()
    own = {"source.json", "expected-failures.txt"}
    found = set()
    for folder, _, names in os.walk(HTML5LIB_SET):
        found |= {os.path.relpath(os.path.join(folder, n), HTML5LIB_SET).replace(os.sep, "/") for n in names}
    wrong = [f"{name}: not in source.json" for name in sorted(found - own - set(known))]
    for name, digest in known.items():
        if name not in found:
            wrong.append(f"{name}: missing")
            continue
        with open(os.path.join(HTML5LIB_SET, *name.split("/")), "rb") as handle:
            if sha256(handle.read()) != digest:
                wrong.append(f"{name}: differs from its SHA-256")
    print("\n".join(wrong) or f"{len(known)} files as pinned")
    return 1 if wrong else 0


def fetch_test262():
    target = os.path.join(ROOT, "artifacts", "tools", "test262")
    os.makedirs(target, exist_ok=True)

    def git(*arguments):
        subprocess.run(["git", "-C", target, *arguments], check=True, timeout=900)

    if not os.path.isdir(os.path.join(target, ".git")):
        git("init", "-q")
        git("remote", "add", "origin", TEST262)
    git("config", "core.autocrlf", "false")
    git("sparse-checkout", "set", *TEST262_FOLDERS)
    git("fetch", "-q", "--depth", "1", "--filter=blob:none", "origin", TEST262_COMMIT)
    git("-c", "advice.detachedHead=false", "checkout", "-q", "--force", TEST262_COMMIT)
    print(f"test262 {TEST262_COMMIT[:10]} in {target}")


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("suite", choices=["html5lib", "test262"])
    mode = parser.add_mutually_exclusive_group()
    mode.add_argument("--pin", action="store_true")
    mode.add_argument("--check", action="store_true")
    arguments = parser.parse_args()
    if arguments.suite == "test262":
        if arguments.pin or arguments.check:
            parser.error("test262 takes no option")
        return fetch_test262()
    return check_html5lib() if arguments.check else fetch_html5lib(arguments.pin)


if __name__ == "__main__":
    sys.exit(main())
