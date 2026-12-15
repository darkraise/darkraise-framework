#!/usr/bin/env python3
"""Generates the fonts corpus conformance/fonts: the cases and fontTools' reading of each.

    fonts_generate.py --out <dir>

writes the corpus into <dir>, which must not exist. The first stage, under the system Python and its standard library,
fetches every pin of PINS, FONTS and fonts_w3c.json into the conformance cache (each checked against its SHA-256, or
a W3C file against its git blob hash), creates a virtual environment with the pinned fontTools and brotli wheels
(--require-hashes), builds FreeType and font_reference.c, and builds Google's woff2_compress and woff2_decompress. The
second stage runs inside that environment (--stage2): it writes the cases, renames every modified font whose project
declares a Reserved Font Name, takes fontTools' reading of every face into references/<face>.json.gz, checks the Type1,
CFF and CFF2 outlines against FreeType's, and writes cases.json and source.json.

A case is one file; its faces each name a reference. A WOFF, WOFF2 or collection case names the references of the faces
it was made from, after the generator checked that fontTools reads it the same way, and lists in tableHashes the tables
whose decoded bytes differ (WOFF2's rebuilt tables are hashed from woff2_decompress's output). A W3C case and a
malformed case name no reference but an expectation. Network access is needed on the first run.
"""
import argparse
import base64
import concurrent.futures
import gzip
import hashlib
import io
import json
import os
import re
import shutil
import struct
import subprocess
import sys
import tarfile
import tempfile
import zipfile

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)

from generate import GenerateError, download, file_sha256, run, unpack_library, write_json  # noqa: E402

W3C_LIST = os.path.join(HERE, "fonts_w3c.json")
REFERENCE_SOURCE = os.path.join(HERE, "font_reference.c")
BUILD_TIMEOUT_SECONDS = 1200
REFERENCE_TIMEOUT_SECONDS = 300

# The reference and the tools the generator builds. Wheel hashes cover the CPython versions a host or runner may have.
PINS = {
    "fonttools": {
        "name": "fontTools", "version": "4.69.1", "licence": "MIT",
        "requirement": "fonttools==4.69.1",
        "hashes": ["20e9dfac71694d9eeae48bb53c877bdf43b914794d69a769940728a1929cc835"],
    },
    "brotli": {
        "name": "Brotli (Python)", "version": "1.2.1", "licence": "MIT",
        "requirement": "brotli==1.2.1",
        "hashes": [
            "4b9dd0173ca5e01d1eb307d3c184fe8c09bdc168ede560889b1018d216d38c61",
            "264fd5b200f6f6170cb551a4b9fcaabf8aa846ddaefe72db4d5f49f9d3743df9",
            "a998857af4fcd19920bdf5f30f0f1a23f38472a703d33e49168cd4fd32438377",
        ],
    },
    "freetype": {
        "name": "FreeType", "version": "2.15.0", "licence": "FreeType License (FTL)",
        "url": "https://download.savannah.gnu.org/releases/freetype/freetype-2.15.0.tar.xz",
        "sha256": "93cd47eb719c325107f2d3cf087d06299e944c3b48a40b55537302304dea1dd5", "size": 2716928,
    },
    "woff2": {
        # 1.0.2 lacks the overlapSimpleBitmap the WOFF2 decoder must read (added in 2022, released in 1.0.3).
        "name": "Google woff2", "version": "1.0.3", "licence": "MIT",
        "url": "https://github.com/google/woff2/archive/refs/tags/v1.0.3.tar.gz",
        "sha256": "d57762026a77a83f85f6fac7b73fbf431e3258305cdfd8497447bad5b36f36c3", "size": 39135,
    },
    "brotli-c": {
        "name": "Brotli (C, for woff2)", "version": "1.2.1", "licence": "MIT",
        "url": "https://github.com/google/brotli/archive/refs/tags/v1.2.1.tar.gz",
        "sha256": "98d35d11a78dc453aebb7d10c3748f3f73ff78c8267c0dc697b8631f67bf7e8f", "size": 646598,
    },
}

NOTO = "https://raw.githubusercontent.com/notofonts/notofonts.github.io/0e03236297f1d4827976821753e93efc2bce365a/fonts/"
NOTO_CJK = "https://raw.githubusercontent.com/notofonts/noto-cjk/f8d157532fbfaeda587e826d4cd5b21a49186f7c/Sans/"
ROBOTO_FLEX = "https://raw.githubusercontent.com/googlefonts/roboto-flex/04263028f0fe6dbb0cac9df9fc69e3dd69668b26/"
HEROS = "https://www.gust.org.pl/projects/e-foundry/tex-gyre/heros/qhv2.004bas.zip"
# The fetched fonts and licence texts: id -> (project, url, sha256, member of a zip archive or None).
FONTS = {
    "noto-sans-ttf": ("noto", NOTO + "NotoSans/hinted/ttf/NotoSans-Regular.ttf",
                      "478c558ea716033cd60c03438f628dfa75694dcf6b5f6d505a2f05fd2b4f3823", None),
    "noto-sans-otf": ("noto", NOTO + "NotoSans/unhinted/otf/NotoSans-Regular.otf",
                      "bfb44de2c2031c391ff856943fe8f105ebb5d725cb9a04d493d211d5bbd5c21b", None),
    "noto-serif-ttf": ("noto", NOTO + "NotoSerif/hinted/ttf/NotoSerif-Regular.ttf",
                       "19e72cd8d595fae5bd74a5206f5d938512e1183d4fed7abb1ec1be1d7efa5f88", None),
    "noto-licence": ("noto", NOTO + "LICENSE",
                     "f2095b08bed08b23a6fe26112fcd679a2bee3f002eef077eb05d215ed1051bd8", None),
    "noto-cjk-otf": ("noto-cjk", NOTO_CJK + "SubsetOTF/JP/NotoSansJP-Regular.otf",
                     "dff723ba59d57d136764a04b9b2d03205544f7cd785a711442d6d2d085ac5073", None),
    "noto-cjk-vf": ("noto-cjk", NOTO_CJK + "Variable/OTF/Subset/NotoSansJP-VF.otf",
                    "85e5ef353081175fb9f764f037c550dd4b5ad913cb030c0de98a5d4d4018014b", None),
    "noto-cjk-licence": ("noto-cjk", NOTO_CJK + "LICENSE",
                         "6a73f9541c2de74158c0e7cf6b0a58ef774f5a780bf191f2d7ec9cc53efe2bf2", None),
    "roboto-flex": ("roboto-flex",
                    ROBOTO_FLEX + "fonts/RobotoFlex%5BGRAD,XOPQ,XTRA,YOPQ,YTAS,YTDE,YTFI,YTLC,YTUC,opsz,slnt,wdth,wght%5D.ttf",
                    "94a7ea95ccee28c54885a507e3cc0a534ce41ec61d413935df0e07261a7ffe63", None),
    "roboto-flex-licence": ("roboto-flex", ROBOTO_FLEX + "OFL.txt",
                            "454ec26838f2b8f2e2588e759dd3742577e0d305d3359a7b81c86641fcab7d21", None),
    "heros-pfb": ("tex-gyre", HEROS, "c4433fb32d0c9d88bdae92e9c6cd8ae9d8b4c70e2dac9cd68c2a1d4bca597c14",
                  "fonts/type1/public/tex-gyre/qhvr.pfb"),
    "heros-licence": ("tex-gyre", HEROS, "c4433fb32d0c9d88bdae92e9c6cd8ae9d8b4c70e2dac9cd68c2a1d4bca597c14",
                      "doc/fonts/tex-gyre/GUST-FONT-LICENSE.txt"),
    "heros-readme": ("tex-gyre", HEROS, "c4433fb32d0c9d88bdae92e9c6cd8ae9d8b4c70e2dac9cd68c2a1d4bca597c14",
                     "doc/fonts/tex-gyre/README-TeX-Gyre-Heros.txt"),
}
# Each project's licence: the licence texts shipped under cases/licences/, and its name.
PROJECTS = {
    "noto": {"licence": "SIL Open Font License 1.1", "texts": {"noto-licence": "noto-ofl.txt"}},
    "noto-cjk": {"licence": "SIL Open Font License 1.1", "texts": {"noto-cjk-licence": "noto-cjk-ofl.txt"}},
    "roboto-flex": {"licence": "SIL Open Font License 1.1", "texts": {"roboto-flex-licence": "roboto-flex-ofl.txt"}},
    # The GUST Font License requests that derived fonts and their files be renamed; LPPL 1.3c requires new file names.
    "tex-gyre": {"licence": "GUST Font License (LPPL 1.3c)", "renameDerived": True,
                 "texts": {"heros-licence": "gust-font-license.txt", "heros-readme": "readme-tex-gyre-heros.txt"}},
}
W3C_LICENCE_URL = "https://www.w3.org/copyright/software-license-2023/"
# The licence w3c/woff's LICENSE.md names, as published at W3C_LICENCE_URL (in effect since 1 January 2023).
W3C_LICENCE_TEXT = """W3C Software and Document license - 2023 version
https://www.w3.org/copyright/software-license-2023/

This work is being provided by the copyright holders under the following license.

License

By obtaining and/or copying this work, you (the licensee) agree that you have read, understood, and will comply with
the following terms and conditions.

Permission to copy, modify, and distribute this work, with or without modification, for any purpose and without fee
or royalty is hereby granted, provided that you include the following on ALL copies of the work or portions thereof,
including modifications:

- The full text of this NOTICE in a location viewable to users of the redistributed or derivative work.
- Any pre-existing intellectual property disclaimers, notices, or terms and conditions. If none exist, the W3C
  software and document short notice should be included.
- Notice of any changes or modifications, through a copyright statement on the new code or document such as "This
  software or document includes material copied from or derived from [title and URI of the W3C document]. Copyright
  (c) [$year-of-document] World Wide Web Consortium. https://www.w3.org/copyright/software-license-2023/"

Disclaimers

THIS WORK IS PROVIDED "AS IS," AND COPYRIGHT HOLDERS MAKE NO REPRESENTATIONS OR WARRANTIES, EXPRESS OR IMPLIED,
INCLUDING BUT NOT LIMITED TO, WARRANTIES OF MERCHANTABILITY OR FITNESS FOR ANY PARTICULAR PURPOSE OR THAT THE USE OF
THE SOFTWARE OR DOCUMENT WILL NOT INFRINGE ANY THIRD PARTY PATENTS, COPYRIGHTS, TRADEMARKS OR OTHER RIGHTS.

COPYRIGHT HOLDERS WILL NOT BE LIABLE FOR ANY DIRECT, INDIRECT, SPECIAL OR CONSEQUENTIAL DAMAGES ARISING OUT OF ANY USE
OF THE SOFTWARE OR DOCUMENT.

The name and trademarks of copyright holders may NOT be used in advertising or publicity pertaining to the work
without specific, written prior permission. Title to copyright in this work will at all times remain with copyright
holders.
"""

# D11's tolerances, in font units (normalized coordinates in their own -1..1 space).
TOLERANCES = {"integer": 0, "cff": 1 / 1024, "type1": 1 / 1024, "scaledComposite": 1 / 1024, "variation": 1 / 64,
              "normalized": 1 / 8192}
# The commit gate's byte budget for cases/ and references/ (D12).
BYTE_BUDGET = 25 * 1000 * 1000
CJK_TEXT = ("".join(chr(c) for c in range(0x20, 0x7F)) + "、。「」ー" + "".join(chr(c) for c in range(0x3041, 0x3094))
            + "".join(chr(c) for c in range(0x30A1, 0x30F7)) + "日本語文字漢東京葛辻")


def cache_root():
    return os.environ.get("DARKRAISE_CONFORMANCE_CACHE") or os.path.expanduser("~/.cache/darkraise-conformance")


def fetch(url, sha256):
    """The cached copy of url, fetched on first use and checked against sha256 every time."""
    os.makedirs(cache_root(), exist_ok=True)
    name = os.path.basename(url.split("?")[0]).split("%")[0] or "file"
    cached = os.path.join(cache_root(), f"{sha256}-{name}")
    if os.path.isfile(cached) and file_sha256(cached) == sha256:
        return cached
    partial = cached + ".partial"
    download(url, partial, max_time=600)
    got = file_sha256(partial)
    if got != sha256:
        os.remove(partial)
        raise GenerateError(f"{url}: sha256 {got} does not match the pin {sha256}")
    os.replace(partial, cached)
    return cached


def git_blob_sha1(data):
    return hashlib.sha1(b"blob %d\0" % len(data) + data).hexdigest()


def fetch_blob(repository, commit, path, blob):
    """A file of a GitHub repository at a commit, cached by its git blob hash and checked against it."""
    directory = os.path.join(cache_root(), "fonts-w3c")
    os.makedirs(directory, exist_ok=True)
    cached = os.path.join(directory, blob)
    if os.path.isfile(cached):
        with open(cached, "rb") as f:
            if git_blob_sha1(f.read()) == blob:
                return cached
    partial = f"{cached}.{os.getpid()}.partial"
    download(f"https://raw.githubusercontent.com/{repository}/{commit}/{path}", partial, max_time=120)
    with open(partial, "rb") as f:
        got = git_blob_sha1(f.read())
    if got != blob:
        os.remove(partial)
        raise GenerateError(f"{repository}/{path}: git blob {got} does not match the pin {blob}")
    os.replace(partial, cached)
    return cached


def fetch_inputs():
    """Fetches every font, licence and W3C file; returns {id: path} and the W3C list with each file's local path."""
    paths = {}
    for key, (_, url, sha256, member) in FONTS.items():
        archive = fetch(url, sha256)
        if member is None:
            paths[key] = archive
            continue
        unpacked = os.path.join(cache_root(), f"{sha256}-members")
        target = os.path.join(unpacked, *member.split("/"))
        if not os.path.isfile(target):
            with zipfile.ZipFile(archive) as z:
                data = z.read(member)
            os.makedirs(os.path.dirname(target), exist_ok=True)
            with open(target + ".partial", "wb") as f:
                f.write(data)
            os.replace(target + ".partial", target)
        paths[key] = target

    with open(W3C_LIST, encoding="utf-8") as f:
        w3c = json.load(f)
    jobs = []
    for suite in w3c.values():
        licence, blob = suite["licence"]
        jobs.append((suite, "licence", licence, blob))
        for name, blob in suite["files"]:
            jobs.append((suite, name, f"{suite['directory']}/{name}", blob))
    unique = {job[3]: job for job in jobs}
    with concurrent.futures.ThreadPoolExecutor(max_workers=16) as pool:
        fetched = dict(zip(unique, pool.map(lambda job: fetch_blob(job[0]["repository"], job[0]["commit"], job[2],
                                                                   job[3]), unique.values())))
    for suite, name, _, blob in jobs:
        suite.setdefault("local", {})[name] = fetched[blob]
    return paths, w3c


def build_freetype():
    """FreeType built static from the pinned archive and font_reference.c linked against it; returns the tool's path."""
    pin = PINS["freetype"]
    key = hashlib.sha256((pin["sha256"] + "\n" + file_sha256(REFERENCE_SOURCE)).encode()).hexdigest()[:16]
    root = os.path.join(cache_root(), f"fonts-freetype-{key}")
    tool = os.path.join(root, "font_reference")
    if os.path.isfile(tool):
        return tool
    work = tempfile.mkdtemp(dir=cache_root(), prefix=".fonts-freetype-")
    try:
        tree = unpack_library(fetch(pin["url"], pin["sha256"]), os.path.join(work, "src"))
        prefix = os.path.join(work, "prefix")
        run([os.path.join(tree, "configure"), f"--prefix={prefix}", "--disable-shared", "--enable-static",
             "--without-zlib", "--without-bzip2", "--without-png", "--without-harfbuzz", "--without-brotli"],
            timeout=BUILD_TIMEOUT_SECONDS, cwd=tree)
        run(["make", "-j", str(min(os.cpu_count() or 2, 8))], timeout=BUILD_TIMEOUT_SECONDS, cwd=tree)
        run(["make", "install"], timeout=BUILD_TIMEOUT_SECONDS, cwd=tree)
        built = os.path.join(work, "font_reference")
        run(["cc", "-O2", "-o", built, REFERENCE_SOURCE, f"-I{os.path.join(prefix, 'include', 'freetype2')}",
             os.path.join(prefix, "lib", "libfreetype.a"), "-lm"], timeout=BUILD_TIMEOUT_SECONDS)
        os.makedirs(root, exist_ok=True)
        shutil.copy2(built, tool + ".partial")
        os.replace(tool + ".partial", tool)
    finally:
        shutil.rmtree(work, ignore_errors=True)
    return tool


def build_woff2():
    """woff2_compress and woff2_decompress compiled from the pinned woff2 and brotli archives with one cc or c++ call
    per source file; returns their paths."""
    woff2, brotli = PINS["woff2"], PINS["brotli-c"]
    key = hashlib.sha256((woff2["sha256"] + "\n" + brotli["sha256"]).encode()).hexdigest()[:16]
    root = os.path.join(cache_root(), f"fonts-woff2-{key}")
    tools = {name: os.path.join(root, name) for name in ("woff2_compress", "woff2_decompress")}
    if all(os.path.isfile(path) for path in tools.values()):
        return tools
    work = tempfile.mkdtemp(dir=cache_root(), prefix=".fonts-woff2-")
    try:
        woff2_tree = unpack_library(fetch(woff2["url"], woff2["sha256"]), os.path.join(work, "woff2"))
        brotli_tree = unpack_library(fetch(brotli["url"], brotli["sha256"]), os.path.join(work, "brotli"))
        include = ["-I", os.path.join(brotli_tree, "c", "include"), "-I", os.path.join(woff2_tree, "include")]
        objects = []
        for part in ("common", "enc", "dec"):
            folder = os.path.join(brotli_tree, "c", part)
            for name in sorted(os.listdir(folder)):
                if name.endswith(".c"):
                    obj = os.path.join(work, f"brotli-{part}-{name[:-2]}.o")
                    run(["cc", "-O2", "-c", *include, "-o", obj, os.path.join(folder, name)], timeout=BUILD_TIMEOUT_SECONDS)
                    objects.append(obj)
        for name in ("font", "glyph", "normalize", "table_tags", "transform", "variable_length", "woff2_common",
                     "woff2_enc", "woff2_dec", "woff2_out"):
            obj = os.path.join(work, f"woff2-{name}.o")
            run(["c++", "-O2", "-std=c++11", "-c", *include, "-o", obj, os.path.join(woff2_tree, "src", f"{name}.cc")],
                timeout=BUILD_TIMEOUT_SECONDS)
            objects.append(obj)
        os.makedirs(root, exist_ok=True)
        for name, path in tools.items():
            built = os.path.join(work, name)
            run(["c++", "-O2", "-std=c++11", *include, "-o", built, os.path.join(woff2_tree, "src", f"{name}.cc"),
                 *objects], timeout=BUILD_TIMEOUT_SECONDS)
            shutil.copy2(built, path + ".partial")
            os.replace(path + ".partial", path)
    finally:
        shutil.rmtree(work, ignore_errors=True)
    return tools


def make_venv():
    """A virtual environment with the pinned fontTools and brotli wheels; returns its Python."""
    lines = [f"{PINS[k]['requirement']} " + " ".join(f"--hash=sha256:{h}" for h in PINS[k]["hashes"])
             for k in ("fonttools", "brotli")]
    requirements = "\n".join(lines) + "\n"
    tag = f"cp{sys.version_info.major}{sys.version_info.minor}"
    key = hashlib.sha256((requirements + tag).encode()).hexdigest()[:16]
    root = os.path.join(cache_root(), f"fonts-venv-{key}")
    python = os.path.join(root, "bin", "python")
    marker = os.path.join(root, ".complete")
    if os.path.isfile(marker):
        return python
    shutil.rmtree(root, ignore_errors=True)
    run([sys.executable, "-m", "venv", root], timeout=BUILD_TIMEOUT_SECONDS)
    req = os.path.join(root, "requirements.txt")
    with open(req, "w", encoding="utf-8") as f:
        f.write(requirements)
    run([python, "-m", "pip", "install", "--quiet", "--disable-pip-version-check", "--no-deps", "--only-binary",
         ":all:", "--require-hashes", "-r", req], timeout=BUILD_TIMEOUT_SECONDS)
    with open(marker, "w", encoding="utf-8") as f:
        f.write(requirements)
    return python


def main(argv):
    parser = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    parser.add_argument("--out", required=True)
    parser.add_argument("--stage2", help=argparse.SUPPRESS)
    args = parser.parse_args(argv)
    if args.stage2:
        with open(args.stage2, encoding="utf-8") as f:
            return stage2(args.out, json.load(f))
    out = os.path.abspath(args.out)
    if os.path.lexists(out):
        print(f"fonts_generate.py: out exists: {out}", file=sys.stderr)
        return 2
    try:
        paths, w3c = fetch_inputs()
        tools = {"freetype": build_freetype(), **build_woff2()}
        python = make_venv()
        os.makedirs(os.path.dirname(out) or ".", exist_ok=True)
        work = tempfile.mkdtemp(dir=os.path.dirname(out), prefix=".fonts-generate-")
        try:
            job = os.path.join(work, "job.json")
            with open(job, "w", encoding="utf-8") as f:
                json.dump({"paths": paths, "w3c": w3c, "tools": tools, "work": work}, f)
            env = dict(os.environ, SOURCE_DATE_EPOCH="0", PYTHONHASHSEED="0")
            result = subprocess.run([python, "-I", os.path.abspath(__file__), "--out", out, "--stage2", job],
                                    env=env, timeout=7200)
            if result.returncode != 0:
                shutil.rmtree(out, ignore_errors=True)
                return result.returncode
        finally:
            shutil.rmtree(work, ignore_errors=True)
    except (GenerateError, subprocess.TimeoutExpired, OSError) as error:
        print(f"::error::fonts_generate.py: {error}", file=sys.stderr)
        shutil.rmtree(out, ignore_errors=True)
        return 1
    return 0


# ---------------------------------------------------------------------------------------------------------------------
# Stage 2: runs inside the pinned environment.


def stage2(out, job):
    try:
        Generator(out, job).run()
    except GenerateError as error:
        print(f"::error::fonts_generate.py: {error}", file=sys.stderr)
        return 1
    return 0


def number(value):
    """A coordinate or metric as JSON writes it: an integer when integral, else rounded to six decimals."""
    if isinstance(value, bool):
        return value
    if isinstance(value, int):
        return value
    value = round(float(value), 6)
    return int(value) if value == int(value) else value


class Generator:
    def __init__(self, out, job):
        self.out = out
        self.paths = job["paths"]
        self.w3c = job["w3c"]
        self.tools = job["tools"]
        self.work = job["work"]
        self.cases = []
        self.excluded = []
        self.references = {}   # face reference path -> the reading written there
        self.readings = {}     # case id -> [face reading]
        self.renamed = {}

    def run(self):
        import fontTools

        if fontTools.version != PINS["fonttools"]["version"]:
            raise GenerateError(f"fontTools {fontTools.version} is not the pinned {PINS['fonttools']['version']}")
        os.makedirs(os.path.join(self.out, "cases", "licences"))
        os.makedirs(os.path.join(self.out, "references"))
        self.reserved = self.reserved_names()
        self.write_licences()
        self.static_cases()
        self.variable_cases()
        self.type1_cases()
        self.synthetic_cases()
        self.container_cases()
        self.small_cases()
        self.w3c_cases()
        self.malformed_cases()
        self.check_budget()
        cases = sorted(self.cases, key=lambda case: case["id"])
        write_json(os.path.join(self.out, "cases.json"), {
            "schemaVersion": 1,
            "tolerances": {k: number(v) for k, v in TOLERANCES.items()},
            "cases": cases,
            "excluded": sorted(self.excluded, key=lambda entry: entry["id"]),
        })
        write_json(os.path.join(self.out, "source.json"), self.source_document())

    # -- licences and names ------------------------------------------------------------------------------------------

    def reserved_names(self):
        """Each project's Reserved Font Names, declared in its licence texts or its fonts' name records 0 and 13."""
        from fontTools.ttLib import TTFont

        pattern = re.compile(r"with Reserved Font Names?\s+(.+?)(?:\.\s|\.$|$)", re.M)
        found = {project: set() for project in PROJECTS}
        for key, (project, _, _, _) in FONTS.items():
            path = self.paths[key]
            texts = []
            if key.endswith("-licence") or key.endswith("-readme"):
                with open(path, encoding="utf-8", errors="replace") as f:
                    texts.append(f.read())
            elif path.endswith((".ttf", ".otf")):
                font = TTFont(path, lazy=True)
                texts += [record.toUnicode() for record in font["name"].names if record.nameID in (0, 13)]
            for text in texts:
                for match in pattern.finditer(text):
                    found[project].update(n.strip(" '\"") for n in re.split(r",|\band\b", match.group(1)) if n.strip(" '\""))
        return {project: sorted(names) for project, names in found.items()}

    def write_licences(self):
        for project in PROJECTS.values():
            for key, name in project["texts"].items():
                shutil.copyfile(self.paths[key], os.path.join(self.out, "cases", "licences", name))
        with open(os.path.join(self.out, "cases", "licences", "w3c-software-and-document-license-2023.txt"), "w",
                  encoding="utf-8", newline="\n") as f:
            f.write(W3C_LICENCE_TEXT)
        for key, name in (("woff1", "w3c-woff-repository-license.md"), ("woff2", "web-platform-tests-license.md")):
            shutil.copyfile(self.w3c[key]["local"]["licence"], os.path.join(self.out, "cases", "licences", name))

    def must_rename(self, project):
        return bool(self.reserved[project]) or PROJECTS[project].get("renameDerived", False)

    def rename_sfnt(self, font, old_family, new_family, case_id):
        """Rewrites every name record and CFF name that carries the family; the copyright (0), licence (13, 14) and
        trademark (7) records keep their text."""
        old_ps, new_ps = old_family.replace(" ", ""), new_family.replace(" ", "")
        for record in font["name"].names:
            if record.nameID in (0, 7, 13, 14):
                continue
            text = record.toUnicode()
            renamed = text.replace(old_family, new_family).replace(old_ps, new_ps)
            if renamed != text:
                record.string = renamed
        if "CFF " in font:
            cff = font["CFF "].cff
            cff.fontNames = [name.replace(old_ps, new_ps) for name in cff.fontNames]
            top = cff.topDictIndex[0]
            for attr in ("FullName", "FamilyName"):
                if hasattr(top, attr):
                    setattr(top, attr, getattr(top, attr).replace(old_family, new_family).replace(old_ps, new_ps))
            for fd in getattr(top, "FDArray", []) or []:
                if hasattr(fd, "FontName"):
                    fd.FontName = fd.FontName.replace(old_ps, new_ps)
        for record in font["name"].names:
            if record.nameID not in (0, 7, 13, 14) and old_ps in record.toUnicode().replace(" ", ""):
                raise GenerateError(f"{case_id}: name {record.nameID} still holds {old_family}")
        self.renamed[case_id] = {"from": old_family, "to": new_family}

    # -- cases -------------------------------------------------------------------------------------------------------

    def case_path(self, rel):
        path = os.path.join(self.out, *rel.split("/"))
        os.makedirs(os.path.dirname(path), exist_ok=True)
        return path

    def copy_case(self, key, rel):
        shutil.copyfile(self.paths[key], self.case_path(rel))
        return rel

    def add(self, case_id, rel, case_class, faces, extra=None, origin=None):
        """Records a case whose faces were read here: writes each face's reference and computes its features."""
        entry = {"id": case_id, "file": rel, "class": case_class}
        features = set()
        face_entries = []
        for index, reading in enumerate(faces):
            ref = f"references/{case_id}.json.gz" if len(faces) == 1 else f"references/{case_id}-{index}.json.gz"
            self.write_reference(ref, reading)
            features |= set(reading.pop("_features", []))
            face_entries.append({"reference": ref})
        entry["features"] = sorted(features)
        entry["faces"] = face_entries
        if origin:
            entry["origin"] = origin
        if extra:
            entry.update(extra)
        self.cases.append(entry)
        self.readings[case_id] = faces
        return entry

    def add_derived(self, case_id, rel, case_class, sources, readings, decoded_tables, features, extra=None):
        """Records a case read the same way as the faces it was made from (sources: one [case id, face index] per
        face): checks it, and lists the tables whose decoded bytes differ from the source face's."""
        faces = []
        for (source_id, source_index), reading, tables in zip(sources, readings, decoded_tables):
            source = self.case(source_id)["faces"][source_index]
            expected = self.references[source["reference"]]
            differences = compare_readings(expected, json.loads(json.dumps(
                {k: v for k, v in reading.items() if not k.startswith("_")})), ignore_tables=True)
            if differences:
                raise GenerateError(f"{case_id}: fontTools reads it unlike {source_id}: {differences[:5]}")
            face = {"reference": source["reference"]}
            hashes = {tag: digest for tag, digest in sorted(tables.items()) if expected["tables"].get(tag) != digest}
            missing = sorted(set(expected["tables"]) - set(tables))
            # A WOFF2 encoder drops DSIG, whose signature its transforms would invalidate; nothing else may go.
            if set(missing) - {"DSIG"} or (missing and case_class not in ("woff2", "woff2-collection")):
                raise GenerateError(f"{case_id}: decoded tables lack {missing}")
            if hashes:
                face["tableHashes"] = hashes
            if missing:
                face["absentTables"] = missing
            faces.append(face)
        entry = {"id": case_id, "file": rel, "class": case_class, "features": sorted(features), "faces": faces}
        if extra:
            entry.update(extra)
        self.cases.append(entry)
        return entry

    def case(self, case_id):
        return next(case for case in self.cases if case["id"] == case_id)

    def write_reference(self, rel, reading):
        stored = {k: v for k, v in reading.items() if not k.startswith("_")}
        data = json.dumps(stored, separators=(",", ":"), sort_keys=True).encode()
        with open(self.case_path(rel), "wb") as f:
            with gzip.GzipFile(filename="", mode="wb", fileobj=f, compresslevel=9, mtime=0) as z:
                z.write(data)
        self.references[rel] = json.loads(data)

    def static_cases(self):
        from fontTools.ttLib import TTFont
        from fontTools import subset

        for case_id, key, rel, case_class in (
                ("noto-sans-ttf", "noto-sans-ttf", "cases/truetype/noto-sans-regular.ttf", "truetype"),
                ("noto-serif-ttf", "noto-serif-ttf", "cases/truetype/noto-serif-regular.ttf", "truetype"),
                ("noto-sans-otf", "noto-sans-otf", "cases/cff/noto-sans-regular.otf", "cff")):
            self.copy_case(key, rel)
            face = read_sfnt(TTFont(self.case_path(rel)), self.case_path(rel))
            self.add(case_id, rel, case_class, [face], origin=key)
            if case_class == "cff":
                self.cross_check(case_id, rel, 0, face)

        # The bare CFF program of Noto Sans, as a PDF FontFile3 holds it.
        rel = "cases/cff/noto-sans-regular.cff"
        font = TTFont(self.case_path("cases/cff/noto-sans-regular.otf"))
        with open(self.case_path(rel), "wb") as f:
            f.write(font.reader["CFF "])
        face = read_bare_cff(self.case_path(rel))
        self.add("noto-sans-cff-bare", rel, "bare-cff", [face], extra={"format": "Cff"}, origin="noto-sans-otf")
        self.cross_check("noto-sans-cff-bare", rel, 0, face)

        # A CID-keyed subset of Noto Sans CJK JP with vmtx and VORG.
        options = subset.Options()
        options.name_IDs = ["*"]
        options.name_languages = ["*"]
        options.name_legacy = True
        options.notdef_outline = True
        options.layout_features = ["*"]
        options.drop_tables = []
        options.recalc_timestamp = False
        for case_id, key, rel, case_class in (
                ("noto-sans-jp-cid", "noto-cjk-otf", "cases/cff/darkraise-test-jp-regular.otf", "cid-cff"),
                ("noto-sans-jp-cff2", "noto-cjk-vf", "cases/cff2/darkraise-test-jp-vf.otf", "cff2")):
            font = TTFont(self.paths[key], recalcTimestamp=False)
            subsetter = subset.Subsetter(options)
            subsetter.populate(text=CJK_TEXT)
            subsetter.subset(font)
            if self.must_rename("noto-cjk"):
                self.rename_sfnt(font, "Noto Sans JP", "Darkraise Test JP", case_id)
            font.save(self.case_path(rel), reorderTables=True)
            face = read_sfnt(TTFont(self.case_path(rel)), self.case_path(rel))
            self.add(case_id, rel, case_class, [face], origin=key)
            self.cross_check(case_id, rel, 0, face)

    def variable_cases(self):
        from fontTools.ttLib import TTFont

        rel = self.copy_case("roboto-flex", "cases/variable/roboto-flex.ttf")
        face = read_sfnt(TTFont(self.case_path(rel)), self.case_path(rel))
        self.add("roboto-flex", rel, "variable-truetype", [face], origin="roboto-flex")

    def type1_cases(self):
        from fontTools.t1Lib import T1Font, writeOther

        rel = self.copy_case("heros-pfb", "cases/type1/qhvr.pfb")
        face = read_type1(self.case_path(rel), "PFB")
        self.add("heros-pfb", rel, "type1-pfb", [face], origin="heros-pfb")
        self.cross_check("heros-pfb", rel, 0, face)

        # The derived Type1 files carry new font and file names, as the GUST Font License asks.
        font = T1Font(self.paths["heros-pfb"], kind="PFB")
        font.parse()
        rename_type1(font, "TeXGyreHeros", "DarkraiseTestHeros", "TeX Gyre Heros", "Darkraise Test Heros")
        self.renamed["heros-pfa"] = self.renamed["heros-stream"] = {"from": "TeX Gyre Heros", "to": "Darkraise Test Heros"}
        data = font.createData()
        for case_id, rel, case_class, dohex in (
                ("heros-pfa", "cases/type1/darkraise-test-heros-regular.pfa", "type1-pfa", True),
                ("heros-stream", "cases/type1/darkraise-test-heros-regular.t1", "type1-stream", False)):
            writeOther(self.case_path(rel), data, dohex=dohex)
            face = read_type1(self.case_path(rel), "OTHER")
            self.add(case_id, rel, case_class, [face], origin="heros-pfb")
            self.cross_check(case_id, rel, 0, face)

    def synthetic_cases(self):
        for case_id, rel, builder in (
                ("synth-cmap-unicode", "cases/synthetic/cmap-unicode.ttf", build_cmap_unicode),
                ("synth-cmap-last-resort", "cases/synthetic/cmap-last-resort.ttf", build_cmap_last_resort),
                ("synth-cmap-symbol", "cases/synthetic/cmap-symbol.ttf", build_cmap_symbol),
                ("synth-cmap-mac-roman", "cases/synthetic/cmap-mac-roman.ttf", build_cmap_mac_roman),
                ("synth-composite", "cases/synthetic/composite.ttf", build_composite),
                ("synth-cff-operators", "cases/synthetic/cff-operators.otf", build_cff_operators),
                ("synth-avar2", "cases/synthetic/avar2.ttf", build_avar2),
                ("synth-post1", "cases/synthetic/post1.ttf", build_post1),
                ("synth-cff2-vsindex", "cases/synthetic/cff2-vsindex.otf", build_cff2_vsindex)):
            from fontTools.ttLib import TTFont

            builder(self.case_path(rel))
            face = read_sfnt(TTFont(self.case_path(rel)), self.case_path(rel))
            extra = {}
            if case_id == "synth-avar2":
                extra["warnings"] = ["avar"]
            self.add(case_id, rel, "synthetic", [face], extra=extra or None)
            if "CFF " in face["tables"] or "CFF2" in face["tables"]:
                self.cross_check(case_id, rel, 0, face)

        rel = "cases/synthetic/post25.ttf"
        staged = os.path.join(self.work, "post25.ttf")
        names = build_post25(staged)
        shutil.copyfile(staged, self.case_path(rel))
        face = read_sfnt(load_post25(staged, names), self.case_path(rel))
        face["_features"] = sorted(set(face["_features"]) - {"post-format-3"} | {"post-format-2.5"})
        face["glyphNames"] = names
        face["tables"] = sfnt_tables_of(TTFont(self.case_path(rel), lazy=True))
        self.add("synth-post25", rel, "synthetic", [face],
                 extra={"note": "fontTools reads no post 2.5: the glyph names are the generator's, from Apple's standard order"})

        from fontTools.ttLib import TTFont

        rel = "cases/synthetic/type1-seac.pfa"
        build_type1_seac(self.paths["heros-pfb"], self.case_path(rel))
        face = read_type1(self.case_path(rel), "OTHER")
        self.add("synth-type1-seac", rel, "synthetic", [face], origin="heros-pfb")
        self.cross_check("synth-type1-seac", rel, 0, face)

    def container_cases(self):
        from fontTools.ttLib import TTFont, TTCollection

        work = os.path.join(self.work, "containers")
        os.makedirs(work, exist_ok=True)
        for source_id, stem in (("noto-sans-ttf", "noto-sans-regular-ttf"), ("noto-sans-otf", "noto-sans-regular-otf"),
                                ("roboto-flex", "roboto-flex"), ("noto-sans-jp-cid", "darkraise-test-jp-regular")):
            source = self.case_path(self.case(source_id)["file"])
            for flavor in ("woff", "woff2"):
                rel = f"cases/woff/{stem}.{flavor}"
                font = TTFont(source, recalcTimestamp=False)
                font.flavor = flavor
                features = {flavor}
                if flavor == "woff2":
                    from fontTools.ttLib import woff2

                    transforms = {"glyf", "loca"}
                    # hmtx's transform drops side bearings equal to xMin: Noto Sans meets its condition.
                    if source_id == "noto-sans-ttf":
                        transforms.add("hmtx")
                    woff2.compress(source, self.case_path(rel),
                                   transform_tables=transforms if "glyf" in font else None)
                    flags = woff2_transformed(self.case_path(rel))
                    features |= {f"woff2-transform-{tag.strip()}" for tag in flags}
                    tables = decoded_tables(self.woff2_decompress(rel, work))
                else:
                    font.save(self.case_path(rel), reorderTables=True)
                    tables = sfnt_tables_of(TTFont(self.case_path(rel)))
                reading = read_sfnt(TTFont(self.case_path(rel)), self.case_path(rel))
                features |= set(reading.pop("_features"))
                self.add_derived(f"{source_id}-{flavor}", rel, flavor, [(source_id, 0)], [reading], [tables], features)

        for case_id, rel, members, case_class in (
                ("noto-sans-serif-ttc", "cases/collections/noto-sans-serif.ttc", ("noto-sans-ttf", "noto-serif-ttf"), "ttc"),
                ("noto-sans-jp-otc", "cases/collections/noto-sans-jp.otc", ("noto-sans-otf", "noto-sans-jp-cid"), "otc")):
            collection = TTCollection()
            collection.fonts = [TTFont(self.case_path(self.case(m)["file"]), recalcTimestamp=False) for m in members]
            collection.save(self.case_path(rel), shareTables=True)
            readings, tables = [], []
            for index in range(len(members)):
                font = TTFont(self.case_path(rel), fontNumber=index)
                readings.append(read_sfnt(font, self.case_path(rel), face_index=index))
                tables.append(sfnt_tables_of(font))
            features = {case_class, "collection"} | {f for r in readings for f in r.pop("_features")}
            self.add_derived(case_id, rel, case_class, [(m, 0) for m in members], readings, tables, features)
            if case_class == "otc":
                for index in range(len(members)):
                    self.cross_check(case_id, rel, index, readings[index])

        # A WOFF2 collection made by Google's compressor; its faces read as the source TTC's.
        source = self.case_path("cases/collections/noto-sans-serif.ttc")
        staged = os.path.join(work, "noto-sans-serif.ttc")
        shutil.copyfile(source, staged)
        run([self.tools["woff2_compress"], staged], timeout=REFERENCE_TIMEOUT_SECONDS)
        rel = "cases/collections/noto-sans-serif.woff2"
        shutil.copyfile(os.path.join(work, "noto-sans-serif.woff2"), self.case_path(rel))
        # fontTools reads no WOFF2 collection: its faces are read from woff2_decompress's output.
        decoded = self.woff2_decompress(rel, work)
        readings, tables = [], []
        for index in range(2):
            readings.append(read_sfnt(TTFont(decoded, fontNumber=index), decoded, face_index=index))
            tables.append(decoded_tables(decoded, index))
        features = {"woff2", "woff2-collection", "collection"} | {f for r in readings for f in r.pop("_features")}
        self.add_derived("noto-sans-serif-woff2-collection", rel, "woff2-collection",
                         [("noto-sans-ttf", 0), ("noto-serif-ttf", 0)], readings, tables, features,
                         extra={"compressor": "woff2_compress"})

    def small_cases(self):
        """Small subsets of the corpus's fonts, a few kilobytes each: the malformed cases are cut from them, and the
        fuzz targets and the AOT checks take them as seeds and embedded fonts."""
        from fontTools.ttLib import TTFont, TTCollection
        from fontTools import subset
        from fontTools.t1Lib import T1Font, writeOther

        def subset_font(source, text, rename=None):
            options = subset.Options()
            options.name_IDs = ["*"]
            options.name_languages = ["*"]
            options.notdef_outline = True
            options.glyph_names = True
            options.layout_features = []
            options.recalc_timestamp = False
            font = TTFont(source, recalcTimestamp=False)
            subsetter = subset.Subsetter(options)
            subsetter.populate(text=text)
            subsetter.subset(font)
            if rename:
                self.rename_sfnt(font, *rename)
            return font

        def add_sfnt(case_id, rel, case_class, font, origin):
            font.save(self.case_path(rel), reorderTables=True)
            face = read_sfnt(TTFont(self.case_path(rel)), self.case_path(rel))
            face["_features"].append("small")
            self.add(case_id, rel, case_class, [face], origin=origin)
            if face["format"] != "TrueType":
                self.cross_check(case_id, rel, 0, face)

        jp = ("Noto Sans JP", "Darkraise Test JP") if self.must_rename("noto-cjk") else None
        for case_id, source, text, rel, case_class, rename in (
                ("small-sans-ttf", "cases/truetype/noto-sans-regular.ttf", "Aa!\u00e9", "cases/small/noto-sans-small.ttf",
                 "truetype", None),
                ("small-serif-ttf", "cases/truetype/noto-serif-regular.ttf", "Aa!\u00e9", "cases/small/noto-serif-small.ttf",
                 "truetype", None),
                ("small-sans-otf", "cases/cff/noto-sans-regular.otf", "Aa!\u00e9", "cases/small/noto-sans-small.otf", "cff",
                 None),
                ("small-flex", "cases/variable/roboto-flex.ttf", "Aa\u00e9", "cases/small/roboto-flex-small.ttf",
                 "variable-truetype", None),
                ("small-jp-cid", "cases/cff/darkraise-test-jp-regular.otf", "A\u3042\u30a2\u65e5\u3002",
                 "cases/small/darkraise-test-jp-small.otf", "cid-cff", None),
                ("small-jp-cff2", "cases/cff2/darkraise-test-jp-vf.otf", "A\u3042\u65e5", "cases/small/darkraise-test-jp-vf-small.otf",
                 "cff2", None)):
            add_sfnt(case_id, rel, case_class, subset_font(self.case_path(source), text, rename), source)
        del jp

        rel = "cases/small/noto-sans-small.cff"
        with open(self.case_path(rel), "wb") as f:
            f.write(TTFont(self.case_path("cases/small/noto-sans-small.otf")).reader["CFF "])
        face = read_bare_cff(self.case_path(rel))
        face["_features"].append("small")
        self.add("small-sans-cff-bare", rel, "bare-cff", [face], extra={"format": "Cff"}, origin="small-sans-otf")
        self.cross_check("small-sans-cff-bare", rel, 0, face)

        # Heros with five glyphs and every Subrs entry, renamed as the GUST Font License asks.
        font = T1Font(self.paths["heros-pfb"], kind="PFB")
        font.parse()
        rename_type1(font, "TeXGyreHeros", "DarkraiseTestHerosSmall", "TeX Gyre Heros", "Darkraise Test Heros Small")
        charstrings = font.font["CharStrings"]
        for name in [n for n in charstrings.keys() if n not in (".notdef", "A", "a", "exclam", "eacute", "acute", "e")]:
            del charstrings[name]
        from fontTools.encodings.StandardEncoding import StandardEncoding

        font.font["Encoding"] = StandardEncoding
        rel = "cases/small/darkraise-test-heros-small.pfa"
        writeOther(self.case_path(rel), font.createData(), dohex=True)
        self.renamed["small-heros-pfa"] = {"from": "TeX Gyre Heros", "to": "Darkraise Test Heros Small"}
        face = read_type1(self.case_path(rel), "OTHER")
        face["_features"].append("small")
        self.add("small-heros-pfa", rel, "type1-pfa", [face], origin="heros-pfb")
        self.cross_check("small-heros-pfa", rel, 0, face)

        work = os.path.join(self.work, "small")
        os.makedirs(work, exist_ok=True)
        source = self.case_path("cases/small/noto-sans-small.ttf")
        for flavor in ("woff", "woff2"):
            from fontTools.ttLib import woff2

            rel = f"cases/small/noto-sans-small.{flavor}"
            if flavor == "woff2":
                woff2.compress(source, self.case_path(rel), transform_tables={"glyf", "loca"})
                tables = decoded_tables(self.woff2_decompress(rel, work))
            else:
                font = TTFont(source, recalcTimestamp=False)
                font.flavor = flavor
                font.save(self.case_path(rel), reorderTables=True)
                tables = sfnt_tables_of(TTFont(self.case_path(rel)))
            reading = read_sfnt(TTFont(self.case_path(rel)), self.case_path(rel))
            features = {flavor, "small"} | set(reading.pop("_features"))
            self.add_derived(f"small-sans-{flavor}", rel, flavor, [("small-sans-ttf", 0)], [reading], [tables], features)

        # Only as a bare CFF, the form a PDF embeds: FreeType scales an sfnt-wrapped one twice.
        wrapped = os.path.join(self.work, "cid-fd-matrix.otf")
        build_cid_fd_matrix(self.case_path("cases/small/darkraise-test-jp-small.otf"), wrapped)
        bare = "cases/synthetic/cid-fd-matrix.cff"
        with open(self.case_path(bare), "wb") as f:
            f.write(TTFont(wrapped).reader["CFF "])
        face = read_bare_cff(self.case_path(bare))
        self.add("synth-cid-fd-matrix-bare", bare, "synthetic", [face], extra={"format": "Cff"}, origin="small-jp-cid")
        self.cross_check("synth-cid-fd-matrix-bare", bare, 0, face, scaled=True)

        rel = "cases/small/noto-sans-serif-small.ttc"
        collection = TTCollection()
        collection.fonts = [TTFont(self.case_path(self.case(m)["file"]), recalcTimestamp=False)
                            for m in ("small-sans-ttf", "small-serif-ttf")]
        collection.save(self.case_path(rel), shareTables=True)
        readings, tables = [], []
        for index in range(2):
            font = TTFont(self.case_path(rel), fontNumber=index)
            readings.append(read_sfnt(font, self.case_path(rel), face_index=index))
            tables.append(sfnt_tables_of(font))
        features = {"ttc", "collection", "small"} | {f for r in readings for f in r.pop("_features")}
        self.add_derived("small-sans-serif-ttc", rel, "ttc", [("small-sans-ttf", 0), ("small-serif-ttf", 0)], readings,
                         tables, features)

    def woff2_decompress(self, rel, work):
        staged = os.path.join(work, os.path.basename(rel))
        shutil.copyfile(self.case_path(rel), staged)
        run([self.tools["woff2_decompress"], staged], timeout=REFERENCE_TIMEOUT_SECONDS)
        return os.path.splitext(staged)[0] + ".ttf"

    def w3c_cases(self):
        for key, case_class, extension in (("woff1", "w3c-woff", ".woff"), ("woff2", "w3c-woff2", ".woff2")):
            suite = self.w3c[key]
            for name, _ in suite["files"]:
                if not name.endswith(".xht"):
                    continue
                with open(suite["local"][name], encoding="utf-8") as f:
                    page = f.read()
                stem = name[:-4]
                case_id = f"{case_class}-{stem}"
                source = re.search(r'src:\s*url\("([^"]+)"\)', page)
                test = re.findall(r'<div class="test">([^<]*)</div>', page)
                if not source or not source.group(1).endswith(extension) or len(test) != 1 or test[0] not in ("P", "F"):
                    self.excluded.append({"id": case_id, "page": f"{suite['directory']}/{name}",
                                          "reason": "the page loads no single test font with a P or F test glyph"})
                    continue
                font_name = source.group(1)
                if font_name not in suite["local"]:
                    raise GenerateError(f"{name}: names {font_name}, which the pinned list lacks")
                rel = f"cases/w3c/{key}/{os.path.basename(font_name)}"
                shutil.copyfile(suite["local"][font_name], self.case_path(rel))
                assertion = re.search(r'<meta name="assert" content="([^"]*)"', page)
                self.cases.append({
                    "id": case_id, "file": rel, "class": case_class, "features": [case_class],
                    "expect": "accept" if test[0] == "P" else "refuse",
                    "page": f"{suite['repository']}@{suite['commit'][:12]}:{suite['directory']}/{name}",
                    "assert": assertion.group(1) if assertion else "",
                })

    def malformed_cases(self):
        for case_id, source_id, mutate, expect in malformed_list(self):
            data = mutate()
            extension = os.path.splitext(self.case(source_id)["file"])[1] if source_id else ".bin"
            rel = f"cases/malformed/{case_id}{extension}"
            with open(self.case_path(rel), "wb") as f:
                f.write(data)
            kind = "warning" if "warning" in expect else {"MalformedFileException": "malformed",
                                                          "UnsupportedFormatException": "unsupported",
                                                          "ImageLimitExceededException": "limit"}[expect["exception"]]
            stage = "load" if "warning" in expect else expect["stage"]
            entry = {"id": f"malformed-{case_id}", "file": rel, "class": "malformed",
                     "features": sorted({f"malformed-{kind}", f"malformed-stage-{stage}"}), "expect": expect}
            if source_id:
                entry["from"] = source_id
                if "format" in self.case(source_id):
                    entry["format"] = self.case(source_id)["format"]
            self.cases.append(entry)

    def case_bytes(self, case_id):
        with open(self.case_path(self.case(case_id)["file"]), "rb") as f:
            return bytearray(f.read())

    # -- FreeType ----------------------------------------------------------------------------------------------------

    def cross_check(self, case_id, rel, face_index, reading, scaled=False):
        """Compares FreeType's unhinted outlines and advances of a CFF, CFF2 or Type1 face with fontTools' reading at
        the default location; any difference beyond the tolerance stops the run. scaled reads FreeType's outlines at
        the reading's units per em in pixels (1/64 unit steps), for the faces whose unscaled outlines FreeType gives
        in other units."""
        out = os.path.join(self.work, f"freetype-{case_id}-{face_index}.txt")
        command = [self.tools["freetype"], self.case_path(rel), str(face_index), out]
        if scaled:
            command.append(f"scaled={reading['unitsPerEm']}")
        result = subprocess.run(command, capture_output=True, text=True, timeout=REFERENCE_TIMEOUT_SECONDS)
        if result.returncode != 0:
            raise GenerateError(f"{case_id}: FreeType refused face {face_index}: {result.stderr.strip()}")
        tolerance = TOLERANCES["type1"] if reading["format"] == "Type1" else TOLERANCES["cff"]
        if scaled:
            tolerance += 1 / 64
        default = reading["locations"][0]
        with open(out, encoding="utf-8") as f:
            rows = [line.rstrip("\n").split("\t") for line in f]
        if len(rows) != reading["glyphCount"]:
            raise GenerateError(f"{case_id}: FreeType has {len(rows)} glyphs, fontTools {reading['glyphCount']}")
        problems = []
        names = reading.get("glyphNames")
        by_name = {name: gid for gid, name in enumerate(names)} if names else None
        # FreeType numbers a bare CID-keyed CFF's glyphs by CID.
        by_cid = ({cid: gid for gid, cid in enumerate(reading["cff"]["cids"])}
                  if not reading["tables"] and "cids" in reading.get("cff", {}) else None)
        for row in rows:
            gid, name, advance, outline = int(row[0]), row[1], float(row[2]), row[3]
            if by_cid is not None:
                gid = by_cid[gid]
            elif by_name is not None and name != "-":
                if name not in by_name:
                    problems.append(f"glyph {name}: fontTools has no glyph of that name")
                    continue
                gid = by_name[name]
            ours = normalize_closing(default["outlines"][gid])
            theirs = normalize_closing(parse_freetype(outline))
            if not outlines_agree(ours, theirs, tolerance):
                problems.append(f"glyph {gid} ({name}): fontTools {ours[:24]} FreeType {theirs[:24]}")
            if abs(default["advances"][gid] - advance) > tolerance + 0.5:
                problems.append(f"glyph {gid} ({name}): advance fontTools {default['advances'][gid]} FreeType {advance}")
        if problems:
            raise GenerateError(f"{case_id}: FreeType disagrees with fontTools on {len(problems)} glyphs: {problems[:4]}")
        self.case(case_id)["freetype"] = "agrees"

    # -- documents ---------------------------------------------------------------------------------------------------

    def check_budget(self):
        total = 0
        for folder in ("cases", "references"):
            for root, _, files in os.walk(os.path.join(self.out, folder)):
                total += sum(os.path.getsize(os.path.join(root, name)) for name in files)
        if total > BYTE_BUDGET:
            raise GenerateError(f"cases/ and references/ hold {total} bytes, over the budget of {BYTE_BUDGET}")
        self.total_bytes = total

    def source_document(self):
        fonts = []
        for key, (project, url, sha256, member) in FONTS.items():
            entry = {"id": key, "project": project, "url": url, "sha256": sha256,
                     "licence": PROJECTS[project]["licence"]}
            if member:
                entry["member"] = member
            text = PROJECTS[project]["texts"].get(key)
            if text:
                entry["licenceText"] = f"cases/licences/{text}"
            fonts.append(entry)
        return {
            "reference": {k: {kk: vv for kk, vv in v.items() if kk != "requirement"} for k, v in PINS.items()},
            "fonts": fonts,
            "projects": {name: {"licence": p["licence"], "reservedFontNames": self.reserved[name],
                                "licenceTexts": [f"cases/licences/{t}" for t in p["texts"].values()]}
                         for name, p in PROJECTS.items()},
            "renamed": self.renamed,
            "w3c": {key: {"repository": s["repository"], "commit": s["commit"], "directory": s["directory"],
                          "licence": ("W3C Software and Document License (" + W3C_LICENCE_URL + ")" if key == "woff1"
                                      else "3-Clause BSD License (web-platform-tests)"),
                          "licenceTexts": (["cases/licences/w3c-woff-repository-license.md",
                                            "cases/licences/w3c-software-and-document-license-2023.txt"]
                                           if key == "woff1" else ["cases/licences/web-platform-tests-license.md"]),
                          "list": "tools/conformance/fonts_w3c.json"}
                    for key, s in self.w3c.items()},
            "bytes": self.total_bytes,
            "byteBudget": BYTE_BUDGET,
        }


# -- readings ----------------------------------------------------------------------------------------------------------


def recording_pen_class():
    from fontTools.pens.basePen import BasePen

    class RecordingPen(BasePen):
        """Records M, L, Q, C and Z with each quadratic segment explicit, implied on-curve points included."""

        def __init__(self, glyph_set=None):
            super().__init__(glyph_set)
            self.ops = []

        def _moveTo(self, p):
            self.ops += ["M", number(p[0]), number(p[1])]

        def _lineTo(self, p):
            self.ops += ["L", number(p[0]), number(p[1])]

        def _qCurveToOne(self, p1, p2):
            self.ops += ["Q", number(p1[0]), number(p1[1]), number(p2[0]), number(p2[1])]

        def _curveToOne(self, p1, p2, p3):
            self.ops += ["C", *(number(v) for p in (p1, p2, p3) for v in p)]

        def _closePath(self):
            self.ops.append("Z")

        def _endPath(self):
            self.ops.append("E")

    return RecordingPen


def control_box(ops):
    xs, ys, i = [], [], 0
    while i < len(ops):
        op = ops[i]
        count = {"M": 2, "L": 2, "Q": 4, "C": 6}.get(op, 0)
        values = ops[i + 1:i + 1 + count]
        xs += values[0::2]
        ys += values[1::2]
        i += 1 + count
    return [min(xs), min(ys), max(xs), max(ys)] if xs else None


def table_hash(data):
    return hashlib.sha256(data).hexdigest()


def sfnt_tables_of(font):
    return {tag: table_hash(font.reader[tag]) for tag in font.reader.keys()}


def decoded_tables(path, face_index=0):
    from fontTools.ttLib import TTFont

    return sfnt_tables_of(TTFont(path, fontNumber=face_index, lazy=True))


def woff2_transformed(path):
    """The tags of a WOFF2 file's tables stored with a transform (version 0 for glyf and loca, 1 for hmtx)."""
    from fontTools.ttLib.woff2 import WOFF2Reader

    with open(path, "rb") as f:
        reader = WOFF2Reader(f)
        return sorted(tag for tag, entry in reader.tables.items() if entry.transformed)


def has_point_matching(glyf, name, seen=()):
    glyph = glyf[name]
    if not glyph.isComposite():
        return False
    # fontTools keeps only the behavioural flags of a decompiled component: a point-matched one has firstPt, not x.
    for component in glyph.components:
        if hasattr(component, "firstPt"):
            return True
        if component.glyphName not in seen and has_point_matching(glyf, component.glyphName, seen + (name,)):
            return True
    return False


def draw_flattened(font, name):
    """A static TrueType glyph drawn from getCoordinates, which resolves point matching that the pen protocol cannot,
    shifted by lsb - xMin as the glyph set shifts it."""
    from fontTools.ttLib.tables._g_l_y_f import Glyph
    from fontTools.ttLib.tables import ttProgram

    glyf = font["glyf"]
    source = glyf[name]
    coordinates, end_points, flags = source.getCoordinates(glyf)
    simple = Glyph()
    simple.numberOfContours = len(end_points)
    simple.coordinates = coordinates
    simple.endPtsOfContours = list(end_points)
    simple.flags = flags
    simple.program = ttProgram.Program()
    simple.program.fromBytecode(b"")
    offset = font["hmtx"][name][1] - source.xMin if hasattr(source, "xMin") else 0
    pen = recording_pen_class()()
    simple.draw(pen, glyf, offset)
    return pen.ops


def name_records(font):
    records = []
    for record in font["name"].names:
        try:
            value = record.toUnicode()
        except UnicodeDecodeError:
            value = None
        entry = {"platform": record.platformID, "encoding": record.platEncID, "language": record.langID,
                 "nameId": record.nameID}
        if value is None:
            entry["bytes"] = base64.b64encode(record.string if isinstance(record.string, bytes)
                                              else record.string.encode("utf-16-be")).decode()
        else:
            entry["value"] = value
        records.append(entry)
    return records


def cmap_reading(font, features):
    from fontTools.ttLib.tables._c_m_a_p import cmap_format_14

    cmap = font["cmap"]
    subtables = []
    for table in cmap.tables:
        entry = {"platform": table.platformID, "encoding": table.platEncID, "format": table.format,
                 "language": getattr(table, "language", 0)}
        features.add(f"cmap-format-{table.format}")
        if isinstance(table, cmap_format_14):
            default, non_default = [], []
            for selector, pairs in sorted(table.uvsDict.items()):
                for code, name in sorted(pairs):
                    if name is None:
                        default.append([selector, code])
                    else:
                        non_default.append([selector, code, font.getGlyphID(name)])
            entry["defaultVariations"] = default
            entry["nonDefaultVariations"] = non_default
        else:
            entry["mappings"] = [[code, font.getGlyphID(name)] for code, name in sorted(table.cmap.items())]
        subtables.append(entry)
    best = None
    for pair in ((3, 10), (0, 6), (0, 4), (3, 1), (0, 3), (0, 2), (0, 1), (0, 0)):
        index = next((i for i, t in enumerate(cmap.tables) if (t.platformID, t.platEncID) == pair), None)
        if index is not None:
            best = index
            break
    if best is None:
        features.add("cmap-no-best")
    pairs = {(t.platformID, t.platEncID) for t in cmap.tables}
    if (3, 0) in pairs:
        features.add("cmap-symbol")
    if pairs == {(1, 0)}:
        features.add("cmap-mac-roman-only")
    return subtables, best


def metrics_fields(font):
    """The raw metric fields Metrics is built from, keyed table.field."""
    fields = {}
    if "hhea" in font:
        for name in ("ascent", "descent", "lineGap", "caretSlopeRise", "caretSlopeRun", "caretOffset"):
            fields[f"hhea.{name}"] = getattr(font["hhea"], name)
    if "vhea" in font:
        for name in ("ascent", "descent", "lineGap"):
            fields[f"vhea.{name}"] = getattr(font["vhea"], name)
    if "OS/2" in font:
        os2 = font["OS/2"]
        for name in ("sTypoAscender", "sTypoDescender", "sTypoLineGap", "usWinAscent", "usWinDescent",
                     "yStrikeoutSize", "yStrikeoutPosition", "ySubscriptXSize", "ySubscriptYSize",
                     "ySubscriptXOffset", "ySubscriptYOffset", "ySuperscriptXSize", "ySuperscriptYSize",
                     "ySuperscriptXOffset", "ySuperscriptYOffset"):
            fields[f"OS/2.{name}"] = getattr(os2, name)
        if os2.version >= 2:
            fields["OS/2.sxHeight"] = os2.sxHeight
            fields["OS/2.sCapHeight"] = os2.sCapHeight
    if "post" in font:
        fields["post.underlinePosition"] = font["post"].underlinePosition
        fields["post.underlineThickness"] = font["post"].underlineThickness
    return fields


def axis_locations(font):
    """The recorded locations: the default, each named instance and two off-instance locations (user space)."""
    fvar = font["fvar"]
    axes = fvar.axes
    locations = [("default", {a.axisTag: a.defaultValue for a in axes})]
    for index, instance in enumerate(fvar.instances):
        locations.append((f"instance-{index}", dict(instance.coordinates)))
    off1, off2 = {}, {}
    for a in axes:
        up = a.maxValue - a.defaultValue
        down = a.defaultValue - a.minValue
        off1[a.axisTag] = a.defaultValue + 0.37 * up if up else a.defaultValue - 0.37 * down
        off2[a.axisTag] = a.defaultValue - 0.61 * down if down else a.defaultValue + 0.61 * up
    locations += [("off-0", off1), ("off-1", off2)]
    return locations


def normalized_location(font, user):
    """fontTools' normalization; an avar version 2 table contributes only its version 1 segment maps (D7)."""
    from fontTools.varLib.models import normalizeLocation, piecewiseLinearMap

    if "avar" in font and getattr(font["avar"], "majorVersion", 1) == 2:
        axes = {a.axisTag: (a.minValue, a.defaultValue, a.maxValue) for a in font["fvar"].axes}
        location = normalizeLocation(user, axes)
        segments = font["avar"].segments
        return {tag: piecewiseLinearMap(v, segments[tag]) if tag in segments else v for tag, v in location.items()}
    return font.normalizeLocation(user)


def read_sfnt(font, path, face_index=0):
    """fontTools' reading of one sfnt face (D11)."""
    from fontTools.ttLib.tables._g_l_y_f import USE_MY_METRICS
    from fontTools.varLib.mvar import MVAR_ENTRIES
    from fontTools.varLib.varStore import VarStoreInstancer

    features = set()
    glyph_order = font.getGlyphOrder()
    count = font["maxp"].numGlyphs
    head = font["head"]
    upem = head.unitsPerEm
    is_cff = "CFF " in font
    is_cff2 = "CFF2" in font
    reading = {
        "format": "Cff2" if is_cff2 else "Cff" if is_cff else "TrueType",
        "faceIndex": face_index,
        "unitsPerEm": upem,
        "fontMatrix": [number(1 / upem), 0, 0, number(1 / upem), 0, 0],
        "bounds": [head.xMin, head.yMin, head.xMax, head.yMax],
        "glyphCount": count,
        "tables": sfnt_tables_of(font),
    }
    name = font["name"]
    reading["names"] = {
        "family": name.getDebugName(1), "subfamily": name.getDebugName(2),
        "typographicFamily": name.getDebugName(16), "typographicSubfamily": name.getDebugName(17),
        "fullName": name.getDebugName(4), "postScriptName": name.getDebugName(6), "version": name.getDebugName(5),
        "records": name_records(font),
    }
    os2 = font["OS/2"] if "OS/2" in font else None
    reading["style"] = {
        "weightClass": os2.usWeightClass if os2 else None, "widthClass": os2.usWidthClass if os2 else None,
        "fsSelection": os2.fsSelection if os2 else None, "fsType": os2.fsType if os2 else None,
        "macStyle": head.macStyle, "isFixedPitch": font["post"].isFixedPitch if "post" in font else None,
        "italicAngle": number(font["post"].italicAngle) if "post" in font else None,
    }
    reading["cmaps"], reading["bestCmap"] = cmap_reading(font, features)

    post = font["post"] if "post" in font else None
    if post is not None:
        features.add(f"post-format-{number(post.formatType)}")
    if is_cff and not hasattr(font["CFF "].cff.topDictIndex[0], "ROS"):
        reading["glyphNames"] = list(glyph_order)
    elif post is not None and post.formatType in (1.0, 2.0) and not is_cff:
        mapping = getattr(post, "mapping", {})
        reading["glyphNames"] = [mapping.get(g, g) for g in glyph_order]
    else:
        reading["glyphNames"] = None

    for tag in ("vhea", "vmtx", "VORG", "fvar", "avar", "gvar", "HVAR", "VVAR", "MVAR", "STAT", "cvt ", "fpgm", "prep"):
        if tag in font:
            features.add(f"table-{tag.strip()}")
    if "avar" in font and getattr(font["avar"], "majorVersion", 1) == 2:
        features.add("avar-version-2")

    if "glyf" in font:
        glyf = font["glyf"]
        instructions = {}
        for gid, g in enumerate(glyph_order):
            glyph = glyf[g]
            if hasattr(glyph, "program") and glyph.program.getBytecode():
                instructions[str(gid)] = glyph.program.getBytecode().hex()
            if glyph.isComposite():
                features.add("glyf-composite")
                for component in glyph.components:
                    # The decompiled component keeps its matrix and match points as attributes, not as flags.
                    transform = getattr(component, "transform", None)
                    if transform is not None:
                        features.add("glyf-composite-scaled")
                        if transform[0][1] or transform[1][0]:
                            features.add("glyf-composite-2x2")
                        elif transform[0][0] != transform[1][1]:
                            features.add("glyf-composite-xy-scale")
                    if hasattr(component, "firstPt"):
                        features.add("glyf-composite-point-matching")
                    if component.flags & USE_MY_METRICS:
                        features.add("glyf-use-my-metrics")
                    if glyf[component.glyphName].isComposite():
                        features.add("glyf-composite-nested")
            elif glyph.numberOfContours > 0:
                glyph.expand(glyf)
                start = 0
                for end in glyph.endPtsOfContours:
                    if not any(f & 1 for f in glyph.flags[start:end + 1]):
                        features.add("glyf-contour-all-off-curve")
                    start = end + 1
                if any(f & 0x40 for f in glyph.flags):
                    features.add("glyf-overlap-flag")
        reading["instructions"] = instructions
        if instructions:
            features.add("glyf-instructions")
    if is_cff or is_cff2:
        reading["cff"] = cff_section(font["CFF2" if is_cff2 else "CFF "].cff, glyph_order, features, is_cff2)

    if "VORG" in font:
        vorg = font["VORG"]
        reading["verticalOrigins"] = [vorg.VOriginRecords.get(g, vorg.defaultVertOriginY) for g in glyph_order]

    if "fvar" in font:
        fvar = font["fvar"]
        reading["axes"] = [{"tag": a.axisTag, "min": number(a.minValue), "default": number(a.defaultValue),
                            "max": number(a.maxValue), "flags": a.flags, "nameId": a.axisNameID} for a in fvar.axes]
        reading["namedInstances"] = [{"subfamilyNameId": i.subfamilyNameID,
                                      "postScriptNameId": getattr(i, "postscriptNameID", 0xFFFF),
                                      "coordinates": {k: number(v) for k, v in i.coordinates.items()}}
                                     for i in fvar.instances]
        if fvar.instances:
            features.add("named-instances")
        locations = axis_locations(font)
        if "gvar" in font:
            gvar_features(font, features)
    else:
        reading["axes"], reading["namedInstances"] = [], []
        locations = [("default", {})]

    base_metrics = metrics_fields(font)
    recorded = []
    pen_class = recording_pen_class()
    for label, user in locations:
        normalized = normalized_location(font, user) if user else {}
        glyph_set = font.getGlyphSet(location=normalized or None, normalized=True)
        outlines, boxes, advances, lsbs, heights, tsbs = [], [], [], [], [], []
        for g in glyph_order:
            glyph = glyph_set[g]
            if "glyf" in font and not user and has_point_matching(font["glyf"], g):
                ops = draw_flattened(font, g)
            else:
                pen = pen_class(glyph_set)
                glyph.draw(pen)
                ops = pen.ops
            outlines.append(ops)
            boxes.append(control_box(ops))
            advances.append(number(glyph.width))
            lsbs.append(number(glyph.lsb))
            if getattr(glyph, "height", None) is not None:
                heights.append(number(glyph.height))
                tsbs.append(number(glyph.tsb))
        metrics = dict(base_metrics)
        if user and "MVAR" in font:
            instancer = VarStoreInstancer(font["MVAR"].table.VarStore, font["fvar"].axes, normalized)
            for record in font["MVAR"].table.ValueRecord:
                if record.ValueTag in MVAR_ENTRIES:
                    table, field = MVAR_ENTRIES[record.ValueTag]
                    key = f"{table}.{field}"
                    if key in metrics:
                        metrics[key] = metrics[key] + instancer[record.VarIdx]
        entry = {"label": label, "user": {k: number(v) for k, v in sorted(user.items())},
                 "normalized": {a["tag"]: number(normalized.get(a["tag"], 0)) for a in reading["axes"]},
                 "advances": advances, "leftSideBearings": lsbs, "metrics": {k: number(v) for k, v in metrics.items()},
                 "outlines": outlines, "boxes": boxes}
        if heights:
            entry["advanceHeights"] = heights
            entry["topSideBearings"] = tsbs
        recorded.append(entry)
    reading["locations"] = recorded
    if len(recorded) > 1:
        features.add("variation-locations")
    reading["_features"] = sorted(features)
    return reading


def gvar_features(font, features):
    gvar = font["gvar"]
    for variations in gvar.variations.values():
        for variation in variations:
            if any(d is None for d in variation.coordinates):
                features.add("gvar-iup")
            for start, peak, end in variation.axes.values():
                if (start, end) != ((min(peak, 0), max(peak, 0))):
                    features.add("gvar-intermediate-region")
        if len(features) > 0 and {"gvar-iup", "gvar-intermediate-region"} <= features:
            break


def charstring_operators(charstring):
    charstring.decompile()
    program = charstring.program
    return program, [token for token in program if isinstance(token, str)]


def cff_section(cff, glyph_order, features, is_cff2):
    top = cff.topDictIndex[0]
    section = {}
    cid = hasattr(top, "ROS")
    if cid:
        features.add("cff-cid")
        registry, ordering, supplement = top.ROS
        section["ros"] = [registry, ordering, supplement]
        section["cids"] = [int(g[3:]) if g.startswith("cid") else 0 for g in glyph_order]
    elif not is_cff2:
        section["charset"] = list(glyph_order)
        encoding = getattr(top, "Encoding", "StandardEncoding")
        if isinstance(encoding, str):
            section["encoding"] = encoding
            features.add(f"cff-encoding-{encoding}")
        else:
            section["encoding"] = {str(code): name for code, name in enumerate(encoding) if name != ".notdef"}
            features.add("cff-encoding-custom")
    fd_array = getattr(top, "FDArray", None)
    if fd_array is not None and (cid or is_cff2):
        select = getattr(top, "FDSelect", None)
        section["fdIndex"] = [select[i] for i in range(len(glyph_order))] if select is not None else [0] * len(glyph_order)
        if len(fd_array) > 1:
            features.add("cff-fdselect")
        section["fdArray"] = []
        for fd in fd_array:
            entry = {"localSubrs": len(getattr(fd.Private, "Subrs", []) or [])}
            if hasattr(fd, "FontMatrix") and not is_cff2:
                entry["fontMatrix"] = [number(v) for v in fd.FontMatrix]
                features.add("cff-fd-matrix")
            if hasattr(fd, "FontName"):
                entry["fontName"] = fd.FontName
            section["fdArray"].append(entry)
        privates = [fd.Private for fd in fd_array]
    else:
        privates = [top.Private]
        section["localSubrs"] = len(getattr(top.Private, "Subrs", []) or [])
    section["globalSubrs"] = len(cff.GlobalSubrs)
    if section["globalSubrs"]:
        features.add("cff-global-subrs")
    if any(getattr(p, "Subrs", None) for p in privates):
        features.add("cff-local-subrs")
    font_dict = {}
    for key in ("FontMatrix", "FontBBox", "FullName", "FamilyName", "Weight", "ItalicAngle", "isFixedPitch",
                "UnderlinePosition", "UnderlineThickness", "CharstringType", "CIDCount", "version", "Notice"):
        if key in getattr(top, "rawDict", {}) or (hasattr(top, key) and key in ("FontMatrix", "FontBBox")):
            value = getattr(top, key)
            font_dict[key] = [number(v) for v in value] if isinstance(value, list) else (
                number(value) if isinstance(value, (int, float)) else value)
    if not is_cff2:
        font_dict["FontName"] = cff.fontNames[0]
        font_dict["defaultWidthX"] = [number(getattr(p, "defaultWidthX", 0)) for p in privates]
        font_dict["nominalWidthX"] = [number(getattr(p, "nominalWidthX", 0)) for p in privates]
    section["fontDict"] = font_dict
    operators = set()
    for name in glyph_order:
        operators.update(charstring_operators(top.CharStrings[name])[1])
        program = top.CharStrings[name].program
        if not is_cff2 and program and program[-1] == "endchar":
            arguments = [t for t in program[:-1] if not isinstance(t, str)]
            if not any(isinstance(t, str) for t in program[:-1]) and len(arguments) >= 4:
                features.add("cff-endchar-accent")
    for subrs in [cff.GlobalSubrs] + [getattr(p, "Subrs", None) or [] for p in privates]:
        for charstring in subrs:
            operators.update(charstring_operators(charstring)[1])
    for op in ("flex", "hflex", "hflex1", "flex1", "hintmask", "cntrmask", "blend", "vsindex", "hstemhm", "vstemhm"):
        if op in operators:
            features.add(f"cff-op-{op}")
    if is_cff2:
        features.add("cff2")
    return section


def read_bare_cff(path):
    """fontTools' reading of a bare CFF font program (a PDF FontFile3 stream)."""
    from fontTools.cffLib import CFFFontSet

    cff = CFFFontSet()
    with open(path, "rb") as f:
        # The font set reads lazily from the stream it was given.
        cff.decompile(io.BytesIO(f.read()), otFont=None)
    top = cff.topDictIndex[0]
    glyph_order = top.charset
    features = {"bare-cff"}
    matrix = list(top.FontMatrix)
    fd_array = getattr(top, "FDArray", None)
    if hasattr(top, "ROS") and fd_array is not None and hasattr(fd_array[0], "FontMatrix"):
        # A CID-keyed font's glyphs are drawn through their FD's matrix composed with the top dictionary's.
        matrix = compose_matrix(fd_array[0].FontMatrix, matrix)
    upem = round(1 / matrix[0])
    matrix = [number(v) for v in matrix]
    reading = {
        "format": "Cff", "faceIndex": 0, "unitsPerEm": upem, "fontMatrix": matrix,
        "bounds": [number(v) for v in top.FontBBox], "glyphCount": len(glyph_order), "tables": {},
        "names": {"family": getattr(top, "FamilyName", None), "fullName": getattr(top, "FullName", None),
                  "postScriptName": cff.fontNames[0], "weight": getattr(top, "Weight", None)},
        "style": {"italicAngle": number(getattr(top, "ItalicAngle", 0)),
                  "isFixedPitch": number(getattr(top, "isFixedPitch", 0))},
        "cmaps": [], "bestCmap": None, "glyphNames": list(glyph_order), "axes": [], "namedInstances": [],
    }
    reading["cff"] = cff_section(cff, glyph_order, features, False)
    pen_class = recording_pen_class()
    outlines, boxes, advances = [], [], []
    for name in glyph_order:
        charstring = top.CharStrings[name]
        pen = pen_class(top.CharStrings)
        charstring.draw(pen)
        outlines.append(pen.ops)
        boxes.append(control_box(pen.ops))
        advances.append(number(charstring.width))
    reading["locations"] = [{"label": "default", "user": {}, "normalized": {}, "advances": advances,
                             "outlines": outlines, "boxes": boxes}]
    reading["_features"] = sorted(features)
    return reading


def rename_type1(font, old_ps, new_ps, old_family, new_family):
    font.font["FontName"] = font.font["FontName"].replace(old_ps, new_ps)
    info = font.font["FontInfo"]
    for key in ("FullName", "FamilyName"):
        if key in info:
            info[key] = info[key].replace(old_family, new_family)


def type1_glyph_order(charstrings):
    """FreeType's Type1 glyph order: the CharStrings dictionary's order with .notdef moved to index 0."""
    names = list(charstrings.keys())
    if ".notdef" in names and names[0] != ".notdef":
        index = names.index(".notdef")
        names[0], names[index] = names[index], names[0]
    return names


def read_type1(path, kind):
    """fontTools' reading of a Type1 font (D11); glyph ids follow type1_glyph_order."""
    from fontTools.t1Lib import T1Font
    from fontTools import agl
    from fontTools.encodings.StandardEncoding import StandardEncoding

    font = T1Font(path, kind=kind)
    font.parse()
    top = font.font
    charstrings = top["CharStrings"]
    glyph_order = type1_glyph_order(charstrings)
    features = {"type1"}
    matrix = [number(v) for v in top["FontMatrix"]]
    info = top.get("FontInfo", {})
    private = top["Private"]
    encoding = top.get("Encoding")
    reading = {
        "format": "Type1", "faceIndex": 0, "unitsPerEm": round(1 / top["FontMatrix"][0]), "fontMatrix": matrix,
        "bounds": [number(v) for v in top["FontBBox"]], "glyphCount": len(glyph_order), "tables": {},
        "names": {"family": info.get("FamilyName"), "fullName": info.get("FullName"), "postScriptName": top["FontName"],
                  "weight": info.get("Weight")},
        "style": {"italicAngle": number(info.get("ItalicAngle", 0)), "isFixedPitch": bool(info.get("isFixedPitch", False))},
        "cmaps": [], "bestCmap": None, "glyphNames": glyph_order, "axes": [], "namedInstances": [],
    }
    if encoding == StandardEncoding or encoding == "StandardEncoding":
        reading_encoding = "StandardEncoding"
        features.add("type1-encoding-standard")
    else:
        reading_encoding = {str(code): name for code, name in enumerate(encoding) if name != ".notdef"}
        features.add("type1-encoding-custom")
    unicode_map = {}
    for gid, name in enumerate(glyph_order):
        text = agl.toUnicode(name)
        if len(text) == 1 and ord(text) not in unicode_map:
            unicode_map[ord(text)] = gid
    reading["type1"] = {
        "encoding": reading_encoding,
        "subrs": len(private.get("Subrs", [])),
        "lenIV": private.get("lenIV", 4),
        "fontDict": {k: ([number(x) for x in v] if isinstance(v, list) else number(v) if isinstance(v, (int, float))
                         else v) for k, v in top.items()
                     if k in ("FontName", "FontType", "PaintType", "FontMatrix", "FontBBox", "UniqueID", "StrokeWidth")},
        "fontInfo": {k: (number(v) if isinstance(v, (int, float)) and not isinstance(v, bool) else v)
                     for k, v in info.items()},
        "unicodeMap": [[code, gid] for code, gid in sorted(unicode_map.items())],
    }
    # The OtherSubrs each Subrs entry calls: Subrs 1 starts flex (OtherSubrs 1), Subrs 4 replaces hints (3).
    others = []
    for subr in private.get("Subrs", []):
        subr.decompile()
        p = subr.program
        others.append({p[i - 1] for i, t in enumerate(p) if t == "callothersubr" and i and isinstance(p[i - 1], int)})
    pen_class = recording_pen_class()
    outlines, boxes, advances = [], [], []
    for name in glyph_order:
        charstring = charstrings[name]
        pen = pen_class(charstrings)
        charstring.draw(pen)
        outlines.append(pen.ops)
        boxes.append(control_box(pen.ops))
        advances.append(number(charstring.width))
        program = charstring.program
        for i, token in enumerate(program):
            if token == "seac":
                features.add("type1-seac")
            elif token == "div":
                features.add("type1-div")
            elif token == "callothersubr":
                features.add("type1-othersubrs")
            elif token == "callsubr" and i > 0 and isinstance(program[i - 1], int):
                features.add("type1-subrs")
                called = others[program[i - 1]] if 0 <= program[i - 1] < len(others) else set()
                if 1 in called:
                    features.add("type1-flex")
                if 3 in called:
                    features.add("type1-hint-replacement")
    reading["locations"] = [{"label": "default", "user": {}, "normalized": {}, "advances": advances,
                             "outlines": outlines, "boxes": boxes}]
    reading["_features"] = sorted(features)
    return reading


def compare_readings(expected, actual, ignore_tables):
    """The fields where two readings differ (exactly; both come from fontTools)."""
    problems = []
    for key in sorted(set(expected) | set(actual)):
        if key.startswith("_") or key == "faceIndex" or (ignore_tables and key == "tables"):
            continue
        if expected.get(key) != actual.get(key):
            problems.append(key)
    return problems


def parse_freetype(text):
    ops, tokens, i = [], text.split(), 0
    while i < len(tokens):
        op = tokens[i]
        count = {"M": 2, "L": 2, "Q": 4, "C": 6, "Z": 0}[op]
        ops.append(op)
        ops += [float(v) for v in tokens[i + 1:i + 1 + count]]
        i += 1 + count
    return ops


def normalize_closing(ops):
    """Contours as point lists per segment, with a last line back to the contour's start removed: FreeType draws
    that line, fontTools' closePath leaves it implied."""
    contours, current, start, i = [], [], None, 0
    while i < len(ops):
        op = ops[i]
        count = {"M": 2, "L": 2, "Q": 4, "C": 6}.get(op, 0)
        values = ops[i + 1:i + 1 + count]
        if op == "M":
            current = [("M", tuple(values))]
            start = tuple(values)
        elif op in ("Z", "E"):
            if len(current) > 1 and current[-1][0] == "L" and current[-1][1] == start:
                current.pop()
            contours.append(current)
            current = []
        else:
            current.append((op, tuple(values)))
        i += 1 + count
    if current:
        contours.append(current)
    return contours


def outlines_agree(a, b, tolerance):
    """Contour by contour within the tolerance, in any contour order: FreeType's CFF seac draws the accent's contours
    before the base's, fontTools the base's first."""
    if len(a) != len(b):
        return False
    key = lambda contour: [(op, tuple(round(v) for v in values)) for op, values in contour]  # noqa: E731
    a, b = sorted(a, key=key), sorted(b, key=key)
    for ca, cb in zip(a, b):
        if len(ca) != len(cb):
            return False
        for (oa, va), (ob, vb) in zip(ca, cb):
            if oa != ob or len(va) != len(vb) or any(abs(x - y) > tolerance for x, y in zip(va, vb)):
                return False
    return True


# -- synthetic fonts ---------------------------------------------------------------------------------------------------


def font_builder(glyph_order, cff=False, upem=1000, family="Darkraise Synthetic"):
    from fontTools.fontBuilder import FontBuilder

    builder = FontBuilder(upem, isTTF=not cff)
    builder.setupGlyphOrder(glyph_order)
    builder.setupHead(created=0, modified=0, fontRevision=1.0)
    builder.setupNameTable({"familyName": family, "styleName": "Regular",
                            "uniqueFontIdentifier": f"{family.replace(' ', '')}-Regular",
                            "fullName": f"{family} Regular", "psName": f"{family.replace(' ', '')}-Regular",
                            "version": "Version 1.000"})
    return builder


def square_glyph(x0=100, y0=0, x1=500, y1=700):
    from fontTools.pens.ttGlyphPen import TTGlyphPen

    pen = TTGlyphPen(None)
    pen.moveTo((x0, y0))
    pen.lineTo((x0, y1))
    pen.lineTo((x1, y1))
    pen.lineTo((x1, y0))
    pen.closePath()
    return pen.glyph()


def finish_glyf(builder, glyphs, glyph_order, cmap, post_format=2):
    builder.setupGlyf(glyphs)
    metrics = {}
    glyf = builder.font["glyf"]
    for name in glyph_order:
        glyph = glyf[name]
        glyph.recalcBounds(glyf)
        metrics[name] = (600, getattr(glyph, "xMin", 0))
    builder.setupHorizontalMetrics(metrics)
    builder.setupHorizontalHeader(ascent=800, descent=-200)
    builder.setupCharacterMap(cmap or {})
    builder.setupOS2(sTypoAscender=800, sTypoDescender=-200, usWinAscent=800, usWinDescent=200)
    builder.setupPost(keepGlyphNames=post_format == 2)


def build_simple_font(path, glyph_order, cmap_builder):
    builder = font_builder(glyph_order)
    glyphs = {name: square_glyph(100 + 10 * i, 0, 500, 700) for i, name in enumerate(glyph_order)}
    finish_glyf(builder, glyphs, glyph_order, cmap={})
    cmap_builder(builder.font, glyph_order)
    builder.save(path)


def set_cmap(font, subtables):
    """subtables: (platform, encoding, format, {code: glyph name}) or format 14 with {selector: [(code, name)]}."""
    from fontTools.ttLib import newTable
    from fontTools.ttLib.tables._c_m_a_p import CmapSubtable

    cmap = newTable("cmap")
    cmap.tableVersion = 0
    cmap.tables = []
    for platform, encoding, fmt, mapping in subtables:
        table = CmapSubtable.newSubtable(fmt)
        table.platformID, table.platEncID, table.language = platform, encoding, 0
        if fmt == 14:
            table.cmap = {}
            table.uvsDict = mapping
        else:
            table.cmap = dict(mapping)
        cmap.tables.append(table)
    font["cmap"] = cmap


def build_cmap_unicode(path):
    order = [".notdef", "A", "B", "C", "alpha", "kana", "emoji", "variant"]

    def cmap(font, glyphs):
        bmp = {0x41: "A", 0x42: "B", 0x43: "C", 0x3B1: "alpha", 0x30A2: "kana", 0x845B: "kana"}
        full = {**bmp, 0x1F600: "emoji", 0x1F601: "emoji"}
        set_cmap(font, [
            (0, 3, 4, bmp), (0, 4, 12, full), (0, 5, 14, {0xFE00: [(0x41, None), (0x42, "variant")],
                                                         0xE0100: [(0x845B, "variant")]}),
            (1, 0, 0, {0x41: "A", 0x42: "B", 0x43: "C"}),
            (1, 1, 2, {0x41: "A", 0x8341: "kana", 0x8342: "B"}),
            (3, 1, 6, {0x41: "A", 0x42: "B", 0x43: "C"}),
            (3, 10, 12, full),
        ])
    build_simple_font(path, order, cmap)


def build_cmap_last_resort(path):
    order = [".notdef", "A", "last"]

    def cmap(font, glyphs):
        mapping = {code: "last" for code in range(0x0400, 0x0500)}
        mapping.update({code: "A" for code in range(0x10000, 0x10010)})
        set_cmap(font, [(0, 6, 13, mapping), (3, 1, 4, {0x41: "A"})])
    build_simple_font(path, order, cmap)


def build_cmap_symbol(path):
    order = [".notdef", "space", "one", "two"]

    def cmap(font, glyphs):
        set_cmap(font, [(3, 0, 4, {0xF020: "space", 0xF031: "one", 0xF032: "two"})])
    build_simple_font(path, order, cmap)


def build_cmap_mac_roman(path):
    order = [".notdef", "A", "Adieresis", "bullet"]

    def cmap(font, glyphs):
        set_cmap(font, [(1, 0, 0, {0x41: "A", 0x80: "Adieresis", 0xA5: "bullet"})])
    build_simple_font(path, order, cmap)


def build_composite(path):
    """Composite glyphs: offsets, a scale, an x and y scale, a 2x2 matrix, point matching, USE_MY_METRICS, nesting,
    and an all-off-curve contour."""
    from fontTools.pens.ttGlyphPen import TTGlyphPen
    from fontTools.ttLib.tables._g_l_y_f import Glyph, GlyphComponent, USE_MY_METRICS, ARGS_ARE_XY_VALUES
    from fontTools.ttLib.tables import ttProgram

    order = [".notdef", "base", "dot", "circle", "offset", "scaled", "scaledxy", "twobytwo", "matched", "metrics",
             "nested"]
    glyphs = {".notdef": square_glyph(), "base": square_glyph(100, 0, 500, 700), "dot": square_glyph(0, 0, 100, 100)}
    pen = TTGlyphPen(None)
    pen.qCurveTo((300, 0), (500, 200), (500, 400), (300, 600), (100, 400), (100, 200), None)
    pen.closePath()
    glyphs["circle"] = pen.glyph()
    glyphs["base"].program = ttProgram.Program()
    glyphs["base"].program.fromAssembly(["PUSHB[ ]", "1", "SRP0[ ]"])

    def composite(*components):
        glyph = Glyph()
        glyph.numberOfContours = -1
        glyph.components = list(components)
        return glyph

    def component(name, x=0, y=0, transform=None, flags=0):
        c = GlyphComponent()
        c.glyphName = name
        c.x, c.y = x, y
        c.flags = flags | ARGS_ARE_XY_VALUES
        if transform is not None:
            c.transform = transform
        return c

    glyphs["offset"] = composite(component("base"), component("dot", 200, 750))
    glyphs["scaled"] = composite(component("base", 0, 0, [[0.5, 0], [0, 0.5]]))
    glyphs["scaledxy"] = composite(component("base", 10, 20, [[0.75, 0], [0, 1.25]]))
    glyphs["twobytwo"] = composite(component("base", 0, 0, [[0.9, 0.2], [-0.3, 1.1]]))
    matched = GlyphComponent()
    matched.glyphName, matched.firstPt, matched.secondPt, matched.flags = "dot", 2, 0, 0
    glyphs["matched"] = composite(component("base"), matched)
    glyphs["metrics"] = composite(component("base", 0, 0, flags=USE_MY_METRICS), component("dot", 400, 0))
    glyphs["nested"] = composite(component("offset", 50, 0), component("circle", 600, 0))

    builder = font_builder(order)
    builder.setupGlyf(glyphs)
    glyf = builder.font["glyf"]
    metrics = {}
    for index, name in enumerate(order):
        glyph = glyf[name]
        glyph.recalcBounds(glyf)
        metrics[name] = (600 + 10 * index, getattr(glyph, "xMin", 0))
    builder.setupHorizontalMetrics(metrics)
    builder.setupHorizontalHeader(ascent=800, descent=-200)
    builder.setupCharacterMap({0x41 + i: name for i, name in enumerate(order[1:])})
    builder.setupOS2(sTypoAscender=800, sTypoDescender=-200, usWinAscent=800, usWinDescent=200)
    builder.setupPost(keepGlyphNames=True)
    builder.save(path)


def build_post25(path):
    """A font whose post table is format 2.5; returns the glyph names it encodes."""
    from fontTools.ttLib.standardGlyphOrder import standardGlyphOrder

    names = [".notdef", "space", "A", "B", "C", "a", "dollar", "zero"]
    codes = {0x20: "space", 0x41: "A", 0x42: "B", 0x43: "C", 0x61: "a", 0x24: "dollar", 0x30: "zero"}
    build_simple_font(path, names, lambda font, glyphs: set_cmap(font, [(3, 1, 4, codes)]))
    with open(path, "rb") as f:
        data = bytearray(f.read())
    header = bytearray(data[table_offset(data, "post"):table_offset(data, "post") + 32])
    twin = bytearray(data)
    header[0:4] = b"\x00\x02\x50\x00"
    offsets = bytes((standardGlyphOrder.index(n) - i) & 0xFF for i, n in enumerate(names))
    replace_table(data, "post", bytes(header) + struct.pack(">H", len(names)) + offsets)
    header[0:4] = b"\x00\x03\x00\x00"
    replace_table(twin, "post", bytes(header))
    with open(path, "wb") as f:
        f.write(data)
    with open(path + ".format3", "wb") as f:
        f.write(twin)
    return names


def load_post25(path, names):
    """The twin build_post25 wrote, whose post table is format 3 (fontTools reads no 2.5), with the names set; the
    caller hashes the case's own tables."""
    from fontTools.ttLib import TTFont

    font = TTFont(path + ".format3")
    font.setGlyphOrder(list(names))
    return font


def build_cff_operators(path):
    """A CFF font whose charstrings use flex, hflex, hflex1, flex1, hstemhm, hintmask, cntrmask and an endchar
    accent, with a local and a global subroutine."""
    from fontTools.misc.psCharStrings import T2CharString
    from fontTools.cffLib import SubrsIndex, GlobalSubrsIndex

    order = [".notdef", "A", "acute", "Aacute", "flexes", "hinted", "subroutines"]
    programs = {
        ".notdef": [500, "endchar"],
        "A": [600, 0, 0, "rmoveto", 300, 700, "rlineto", 300, -700, "rlineto", "endchar"],
        "acute": [300, 100, 600, "rmoveto", 100, 150, "rlineto", 50, -50, "rlineto", "endchar"],
        "Aacute": [600, 0, 100, 65, 194, "endchar"],
        "flexes": [700, 50, 50, "rmoveto",
                   100, 20, 100, 0, 100, -20, 100, -20, 100, 0, 100, 20, 50, "flex",
                   100, 100, 30, 100, 100, 100, 100, "hflex",
                   100, 10, 100, 0, 100, 100, 100, -10, 100, "hflex1",
                   -100, 50, -100, 50, -100, 0, -100, 0, -100, -50, -100, "flex1",
                   0, -300, "rlineto", "endchar"],
        "hinted": [600, 0, 50, 600, 50, "hstemhm", 100, 50, 300, 50, "vstemhm", "hintmask", bytes([0xF0]),
                   100, 0, "rmoveto", 50, 700, "rlineto", "cntrmask", bytes([0xA0]), "hintmask", bytes([0x50]),
                   300, 0, "rlineto", 0, -700, "rlineto", "endchar"],
        "subroutines": [600, 100, 100, "rmoveto", -107, "callsubr", -107, "callgsubr", "endchar"],
    }
    builder = font_builder(order, cff=True)
    charstrings = {name: T2CharString(program=program) for name, program in programs.items()}
    builder.setupCFF("DarkraiseSynthetic-Regular", {"FullName": "Darkraise Synthetic Regular"}, charstrings, {})
    cff = builder.font["CFF "].cff
    top = cff.topDictIndex[0]
    local = SubrsIndex()
    local.append(T2CharString(program=[200, 0, "rlineto", 0, 200, "rlineto", "return"]))
    top.Private.Subrs = local
    cff.GlobalSubrs = GlobalSubrsIndex()
    cff.GlobalSubrs.append(T2CharString(program=[-200, 0, "rlineto", "return"]))
    for charstring in list(top.CharStrings.values()) + list(local) + list(cff.GlobalSubrs):
        charstring.private = top.Private
        charstring.globalSubrs = cff.GlobalSubrs
    from fontTools.pens.boundsPen import BoundsPen

    metrics = {}
    for name in order:
        bounds = BoundsPen(top.CharStrings)
        top.CharStrings[name].draw(bounds)
        metrics[name] = (programs[name][0], bounds.bounds[0] if bounds.bounds else 0)
    builder.setupHorizontalMetrics(metrics)
    builder.setupHorizontalHeader(ascent=800, descent=-200)
    builder.setupCharacterMap({0x41: "A", 0xB4: "acute", 0xC1: "Aacute", 0x46: "flexes", 0x48: "hinted",
                               0x53: "subroutines"})
    builder.setupOS2(sTypoAscender=800, sTypoDescender=-200, usWinAscent=800, usWinDescent=200)
    builder.setupPost(keepGlyphNames=False)
    builder.save(path)


def build_avar2(path):
    """A variable TrueType font with one axis whose avar table is version 2."""
    from fontTools.pens.ttGlyphPen import TTGlyphPen
    from fontTools.ttLib.tables.TupleVariation import TupleVariation
    from fontTools.designspaceLib import AxisMappingDescriptor

    order = [".notdef", "A"]
    builder = font_builder(order)
    glyphs = {".notdef": square_glyph(), "A": square_glyph(100, 0, 500, 700)}
    finish_glyf(builder, glyphs, order, cmap={0x41: "A"})
    axes = [("wght", 100, 400, 900, "Weight"), ("wdth", 50, 100, 200, "Width")]
    builder.setupFvar(axes, [{"location": {"wght": 700, "wdth": 100}, "stylename": "Bold"}])
    variations = {"A": [TupleVariation({"wght": (0, 1, 1)}, [(10, 0), (10, 0), (-10, 0), (-10, 0), (0, 0), (20, 0),
                                                               (0, 0), (0, 0)]),
                        TupleVariation({"wdth": (0, 1, 1)}, [(0, 0), (0, 0), (40, 0), (40, 0), (0, 0), (40, 0),
                                                               (0, 0), (0, 0)])]}
    builder.setupGvar(variations)
    mappings = [AxisMappingDescriptor(inputLocation={"wght": 900}, outputLocation={"wght": 900, "wdth": 150})]
    from fontTools.designspaceLib import AxisDescriptor
    descriptors = []
    for tag, minimum, default, maximum, name in axes:
        axis = AxisDescriptor()
        # FontBuilder.setupAvar keys axes by name, and the mappings name axes the same way.
        axis.tag, axis.name, axis.minimum, axis.default, axis.maximum = tag, tag, minimum, default, maximum
        axis.map = [(minimum, minimum), (default, default), (maximum, maximum)] if tag == "wdth" else [
            (100, 100), (400, 400), (700, 600), (900, 900)]
        descriptors.append(axis)
    builder.setupAvar(descriptors, mappings)
    builder.save(path)


def build_type1_seac(source, path):
    """Heros with one more glyph, a seac of A and acute, renamed as the GUST Font License asks."""
    from fontTools.t1Lib import T1Font, writeOther
    from fontTools.misc.psCharStrings import T1CharString

    font = T1Font(source, kind="PFB")
    font.parse()
    rename_type1(font, "TeXGyreHeros", "DarkraiseTestHerosSeac", "TeX Gyre Heros", "Darkraise Test Heros Seac")
    charstrings = font.font["CharStrings"]
    subrs = font.font["Private"]["Subrs"]
    seac = T1CharString(program=[0, 667, "hsbw", 0, 150, 180, 65, 194, "seac"], subrs=subrs)
    seac.compile()
    charstrings["Aacute.seac"] = seac
    # Flex through Subrs 0 to 2 (OtherSubrs 0 to 2): the reference point, six points, then the end call.
    flex = T1CharString(program=[0, 600, "hsbw", 100, 100, "rmoveto", 1, "callsubr",
                                 150, 0, "rmoveto", 2, "callsubr", -100, 20, "rmoveto", 2, "callsubr",
                                 50, 10, "rmoveto", 2, "callsubr", 50, 0, "rmoveto", 2, "callsubr",
                                 50, 0, "rmoveto", 2, "callsubr", 50, -10, "rmoveto", 2, "callsubr",
                                 50, -20, "rmoveto", 2, "callsubr", 50, 400, 100, 0, "callsubr",
                                 0, 300, "rlineto", -300, 0, "rlineto", "closepath", "endchar"], subrs=subrs)
    flex.compile()
    charstrings["flex.glyph"] = flex
    writeOther(path, font.createData(), dohex=True)


def build_post1(path):
    """A font whose glyph order is Apple's standard order and whose post table is format 1."""
    from fontTools.ttLib.standardGlyphOrder import standardGlyphOrder

    order = list(standardGlyphOrder)
    builder = font_builder(order)
    glyphs = {name: square_glyph(100, 0, 500, 700) for name in order}
    finish_glyf(builder, glyphs, order, cmap={0x41: "A", 0x42: "B", 0x61: "a"})
    builder.font["post"].formatType = 1.0
    builder.save(path)


def build_cff2_vsindex(path):
    """A CFF2 font whose item variation store has two VarData entries: glyph A blends through the first, glyph B
    selects the second with vsindex."""
    from fontTools.misc.psCharStrings import T2CharString
    from fontTools.varLib.builder import buildVarRegionList, buildVarData, buildVarStore
    from fontTools.cffLib import VarStoreData

    order = [".notdef", "A", "B"]
    builder = font_builder(order, cff=True)
    builder.setupFvar([("wght", 100, 400, 900, "Weight")], [{"location": {"wght": 700}, "stylename": "Bold"}])
    programs = {
        ".notdef": [100, 0, "rmoveto", 300, 0, "rlineto", 0, 700, "rlineto"],
        "A": [100, 0, "rmoveto", 300, 50, 1, "blend", 700, "rlineto", 300, -700, "rlineto"],
        "B": [1, "vsindex", 100, 0, "rmoveto", 400, 40, -20, 1, "blend", 0, "rlineto", 0, 700, "rlineto",
              -400, 0, "rlineto"],
    }
    builder.setupCFF2({name: T2CharString(program=program) for name, program in programs.items()})
    regions = [{"wght": (0, 1, 1)}, {"wght": (0, 0.5, 1)}]
    region_list = buildVarRegionList(regions, ["wght"])
    store = VarStoreData(otVarStore=buildVarStore(region_list, [buildVarData([0], None, optimize=False),
                                                                buildVarData([0, 1], None, optimize=False)]))
    top = builder.font["CFF2"].cff.topDictIndex[0]
    top.VarStore = store
    for font_dict in top.FDArray:
        font_dict.Private.vstore = store
    builder.setupHorizontalMetrics({name: (600, 100) for name in order})
    builder.setupHorizontalHeader(ascent=800, descent=-200)
    builder.setupCharacterMap({0x41: "A", 0x42: "B"})
    builder.setupOS2(sTypoAscender=800, sTypoDescender=-200, usWinAscent=800, usWinDescent=200)
    builder.setupPost(keepGlyphNames=False)
    builder.font.recalcBBoxes = False
    builder.save(path)


def build_cid_fd_matrix(source, path):
    """The CID-keyed subset with the matrices of Adobe's CID-keyed fonts: the top dictionary's FontMatrix the identity,
    each FD's 1/1000. The composition is 1/1000, so the outlines stay in font units."""
    from fontTools.ttLib import TTFont

    font = TTFont(source, recalcTimestamp=False)
    top = font["CFF "].cff.topDictIndex[0]
    top.FontMatrix = [1, 0, 0, 1, 0, 0]
    for font_dict in top.FDArray:
        font_dict.FontMatrix = [0.001, 0, 0, 0.001, 0, 0]
    font.save(path, reorderTables=True)


def compose_matrix(inner, outer):
    """The CFF matrix that applies inner, then outer."""
    a, b, c, d, e, f = inner
    A, B, C, D, E, F = outer
    return [a * A + b * C, a * B + b * D, c * A + d * C, c * B + d * D, e * A + f * C + E, e * B + f * D + F]


# -- malformed fonts ---------------------------------------------------------------------------------------------------


def sfnt_directory(data, base=0):
    count = struct.unpack_from(">H", data, base + 4)[0]
    tables = {}
    for i in range(count):
        entry = base + 12 + 16 * i
        tag = bytes(data[entry:entry + 4]).decode("latin-1")
        _, offset, length = struct.unpack_from(">III", data, entry + 4)
        tables[tag] = (offset, length, entry)
    return tables


def table_offset(data, tag):
    return sfnt_directory(data)[tag][0]


def replace_table(data, tag, payload):
    """Appends payload at the end of an sfnt and points tag's directory entry at it."""
    _, _, entry = sfnt_directory(data)[tag]
    while len(data) % 4:
        data.append(0)
    offset = len(data)
    data += payload
    struct.pack_into(">II", data, entry + 8, offset, len(payload))


def set_entry(data, tag, offset=None, length=None):
    old_offset, old_length, entry = sfnt_directory(data)[tag]
    struct.pack_into(">II", data, entry + 8, old_offset if offset is None else offset,
                     old_length if length is None else length)


def glyph_offsets(data):
    tables = sfnt_directory(data)
    long_format = struct.unpack_from(">h", data, tables["head"][0] + 50)[0] == 1
    count = struct.unpack_from(">H", data, tables["maxp"][0] + 4)[0]
    loca = tables["loca"][0]
    if long_format:
        return [struct.unpack_from(">I", data, loca + 4 * i)[0] for i in range(count + 1)], long_format
    return [2 * struct.unpack_from(">H", data, loca + 2 * i)[0] for i in range(count + 1)], long_format


def malformed_list(generator):
    """The malformed cases: (id, source case id or None, mutation, expectation). The expectation is D9's contract:
    the exception type and its stage (load, or the glyph whose outline fails), or the dropped table's warning."""
    from fontTools.ttLib import TTFont

    def load(exception):
        return {"exception": exception, "stage": "load"}

    def glyph(exception, gid):
        return {"exception": exception, "stage": "glyph", "glyph": gid}

    def warning(tag):
        return {"warning": tag}

    sans = lambda: generator.case_bytes("small-sans-ttf")  # noqa: E731
    composite_font = generator.case_path(generator.case("synth-composite")["file"])
    composite_order = TTFont(composite_font).getGlyphOrder()

    def truncated_header():
        return sans()[:8]

    def unknown_signature():
        data = sans()
        data[0:4] = b"ABCD"
        return data

    def directory_truncated():
        data = sans()
        return data[:12 + 16 * struct.unpack_from(">H", data, 4)[0] - 8]

    def too_many_tables():
        # Padded so that 1,025 directory entries fit: the table cap is the only thing wrong.
        data = sans() + bytes(16 * 1025)
        struct.pack_into(">H", data, 4, 1025)
        return data

    def table_past_end():
        data = sans()
        set_entry(data, "glyf", offset=len(data))
        return data

    def missing(tag):
        def mutate():
            data = sans()
            entry = sfnt_directory(data)[tag][2]
            data[entry:entry + 4] = (tag[:3] + "X").encode()
            return data
        return mutate

    def loca_past_glyf():
        data = sans()
        offsets, long_format = glyph_offsets(data)
        tables = sfnt_directory(data)
        target = 2
        value = tables["glyf"][1] + 64
        if long_format:
            struct.pack_into(">I", data, tables["loca"][0] + 4 * target, value)
        else:
            struct.pack_into(">H", data, tables["loca"][0] + 2 * target, value // 2)
        return data

    sans_font = TTFont(generator.case_path(generator.case("small-sans-ttf")["file"]))
    a_gid = sans_font.getGlyphID("A")

    def glyph_points_overrun():
        data = sans()
        offsets, _ = glyph_offsets(data)
        start = sfnt_directory(data)["glyf"][0] + offsets[a_gid]
        contours = struct.unpack_from(">h", data, start)[0]
        struct.pack_into(">H", data, start + 10 + 2 * (contours - 1), 0xFFF0)
        return data

    def composite_cycle():
        with open(composite_font, "rb") as f:
            data = bytearray(f.read())
        offsets, _ = glyph_offsets(data)
        gid = composite_order.index("offset")
        start = sfnt_directory(data)["glyf"][0] + offsets[gid]
        struct.pack_into(">H", data, start + 10 + 2, gid)
        return data

    def composite_depth():
        path = os.path.join(generator.work, "composite-depth.ttf")
        build_composite_chain(path, 17)
        with open(path, "rb") as f:
            return bytearray(f.read())

    def table_garbled(tag, at, value, fmt=">H", case="small-sans-ttf"):
        def mutate():
            data = generator.case_bytes(case)
            struct.pack_into(fmt, data, sfnt_directory(data)[tag][0] + at, value)
            return data
        return mutate

    def table_short(tag, length, case):
        def mutate():
            data = generator.case_bytes(case)
            set_entry(data, tag, length=length)
            return data
        return mutate

    def post_bad():
        data = sans()
        post = sfnt_directory(data)["post"][0]
        struct.pack_into(">H", data, post + 32, 0xFFFF)
        return data

    def cff_index_past_end():
        data = generator.case_bytes("small-sans-cff-bare")
        from fontTools.cffLib import CFFFontSet
        cff = CFFFontSet()
        cff.decompile(io.BytesIO(bytes(data)), otFont=None)
        offset = cff.topDictIndex[0].rawDict["CharStrings"]
        struct.pack_into(">H", data, offset, 0xFFFF)
        return data

    def cff_font(programs, subrs=None):
        def mutate():
            path = os.path.join(generator.work, "cff-malformed.otf")
            build_cff_font(path, programs, subrs)
            with open(path, "rb") as f:
                return bytearray(f.read())
        return mutate

    heros = lambda: generator.case_bytes("small-heros-pfa")  # noqa: E731

    def type1_eexec_truncated():
        data = heros()
        eexec = data.find(b"currentfile eexec") + 18
        return data[:eexec + (len(data) - eexec) // 3]

    def type1_multiple_master():
        data = heros()
        at = data.find(b"/FontName")
        return data[:at] + b"/BlendDesignPositions [[0] [1]] def\n/WeightVector [0.5 0.5] def\n" + data[at:]

    def type1_cid():
        return bytearray(b"%!PS-Adobe-3.0 Resource-CIDFont\n%%DocumentNeededResources: ProcSet (CIDInit)\n"
                         b"/CIDInit /ProcSet findresource begin\n20 dict begin\n/CIDFontName /DarkraiseTestCID def\n"
                         b"/CIDFontType 0 def\n/CIDSystemInfo 3 dict dup begin /Registry (Adobe) def /Ordering "
                         b"(Identity) def /Supplement 0 def end def\n/FontMatrix [0.001 0 0 0.001 0 0] def\n"
                         b"/CIDCount 1 def\nend\n%%EndResource\n%%EOF\n")

    nested_seac = os.path.join(generator.work, "nested-seac.pfa")
    nested_seac_gid = build_type1_nested_seac(generator.paths["heros-pfb"], nested_seac)

    def type1_nested_seac():
        with open(nested_seac, "rb") as f:
            return bytearray(f.read())

    def woff_bad_zlib():
        data = generator.case_bytes("small-sans-woff")
        count = struct.unpack_from(">H", data, 12)[0]
        for i in range(count):
            entry = 44 + 20 * i
            tag, offset, comp, orig = struct.unpack_from(">4sIII", data, entry)
            if tag == b"glyf":
                for j in range(offset + 2, offset + min(comp, 64)):
                    data[j] ^= 0x5A
        return data

    def woff_orig_short():
        data = generator.case_bytes("small-sans-woff")
        count = struct.unpack_from(">H", data, 12)[0]
        for i in range(count):
            entry = 44 + 20 * i
            tag, offset, comp, orig = struct.unpack_from(">4sIII", data, entry)
            if tag == b"glyf":
                struct.pack_into(">I", data, entry + 12, orig // 2)
        return data

    def woff2_bad_brotli():
        data = generator.case_bytes("small-sans-woff2")
        middle = len(data) // 2
        for j in range(middle, middle + 64):
            data[j] ^= 0xA5
        return data

    def woff2_compressed_short():
        data = generator.case_bytes("small-sans-woff2")
        struct.pack_into(">I", data, 20, struct.unpack_from(">I", data, 20)[0] // 2)
        return data

    def ttc_offset_past_end():
        data = generator.case_bytes("small-sans-serif-ttc")
        struct.pack_into(">I", data, 16, len(data) + 16)
        return data

    def ttc_too_many_faces():
        data = generator.case_bytes("small-sans-serif-ttc")
        struct.pack_into(">I", data, 8, 257)
        return data

    return [
        ("truncated-header", "small-sans-ttf", truncated_header, load("MalformedFileException")),
        ("unknown-signature", "small-sans-ttf", unknown_signature, load("UnsupportedFormatException")),
        ("directory-truncated", "small-sans-ttf", directory_truncated, load("MalformedFileException")),
        ("too-many-tables", "small-sans-ttf", too_many_tables, load("ImageLimitExceededException")),
        ("table-past-end", "small-sans-ttf", table_past_end, load("MalformedFileException")),
        ("missing-head", "small-sans-ttf", missing("head"), load("MalformedFileException")),
        ("missing-maxp", "small-sans-ttf", missing("maxp"), load("MalformedFileException")),
        ("loca-past-glyf", "small-sans-ttf", loca_past_glyf, load("MalformedFileException")),
        ("hhea-no-metrics", "small-sans-ttf", table_garbled("hhea", 34, 0), load("MalformedFileException")),
        ("glyph-points-overrun", "small-sans-ttf", glyph_points_overrun, glyph("MalformedFileException", a_gid)),
        ("composite-cycle", "synth-composite", composite_cycle,
         glyph("MalformedFileException", composite_order.index("offset"))),
        ("composite-depth", None, composite_depth, glyph("ImageLimitExceededException", 18)),
        ("name-count-past-end", "small-sans-ttf", table_garbled("name", 2, 0x7FFF), warning("name")),
        ("post-index-past-end", "small-sans-ttf", post_bad, warning("post")),
        ("os2-short", "small-sans-ttf", table_short("OS/2", 10, "small-sans-ttf"), warning("OS/2")),
        ("vmtx-short", "small-jp-cid", table_short("vmtx", 4, "small-jp-cid"), warning("vmtx")),
        ("vorg-count-past-end", "small-jp-cid", table_garbled("VORG", 6, 0x7FFF, case="small-jp-cid"),
         warning("VORG")),
        ("fvar-axes-past-end", "small-flex", table_garbled("fvar", 8, 0x7FFF, case="small-flex"), warning("fvar")),
        ("gvar-data-past-end", "small-flex",
         table_garbled("gvar", 16, 0x7FFFFFF0, fmt=">I", case="small-flex"), warning("gvar")),
        ("cff-charstrings-past-end", "small-sans-cff-bare", cff_index_past_end, load("MalformedFileException")),
        ("cff-subr-out-of-range", None, cff_font({"bad": [500, 0, 0, "rmoveto", 50, "callsubr", "endchar"]}),
         glyph("MalformedFileException", 1)),
        ("cff-subr-recursion", None,
         cff_font({"loop": [500, 0, 0, "rmoveto", -107, "callsubr", "endchar"]}, subrs=[[-107, "callsubr", "return"]]),
         glyph("ImageLimitExceededException", 1)),
        ("type1-eexec-truncated", "small-heros-pfa", type1_eexec_truncated, load("MalformedFileException")),
        ("type1-multiple-master", "small-heros-pfa", type1_multiple_master, load("UnsupportedFormatException")),
        ("type1-cid-keyed", None, type1_cid, load("UnsupportedFormatException")),
        ("type1-nested-seac", None, type1_nested_seac, glyph("MalformedFileException", nested_seac_gid)),
        ("woff-bad-zlib", "small-sans-woff", woff_bad_zlib, load("MalformedFileException")),
        ("woff-orig-length-short", "small-sans-woff", woff_orig_short, load("MalformedFileException")),
        ("woff2-bad-brotli", "small-sans-woff2", woff2_bad_brotli, load("MalformedFileException")),
        ("woff2-compressed-length-short", "small-sans-woff2", woff2_compressed_short, load("MalformedFileException")),
        ("ttc-offset-past-end", "small-sans-serif-ttc", ttc_offset_past_end, load("MalformedFileException")),
        ("ttc-too-many-faces", "small-sans-serif-ttc", ttc_too_many_faces, load("ImageLimitExceededException")),
    ]


def build_composite_chain(path, depth):
    """Glyph 1 is a simple square; glyph k + 1 is a composite of glyph k, so glyph depth + 1 nests depth levels."""
    from fontTools.ttLib.tables._g_l_y_f import Glyph, GlyphComponent, ARGS_ARE_XY_VALUES

    order = [".notdef", "base"] + [f"level{i}" for i in range(1, depth + 1)]
    glyphs = {".notdef": square_glyph(), "base": square_glyph()}
    for i in range(1, depth + 1):
        component = GlyphComponent()
        component.glyphName = "base" if i == 1 else f"level{i - 1}"
        component.x, component.y, component.flags = 1, 0, ARGS_ARE_XY_VALUES
        glyph = Glyph()
        glyph.numberOfContours = -1
        glyph.components = [component]
        glyphs[f"level{i}"] = glyph
    builder = font_builder(order)
    finish_glyf(builder, glyphs, order, cmap={0x41: f"level{depth}"})
    builder.save(path)


def build_cff_font(path, programs, subrs=None):
    from fontTools.misc.psCharStrings import T2CharString
    from fontTools.cffLib import SubrsIndex

    order = [".notdef"] + list(programs)
    builder = font_builder(order, cff=True)
    charstrings = {".notdef": T2CharString(program=[500, "endchar"])}
    charstrings.update({name: T2CharString(program=program) for name, program in programs.items()})
    builder.setupCFF("DarkraiseMalformed-Regular", {}, charstrings, {})
    if subrs:
        top = builder.font["CFF "].cff.topDictIndex[0]
        index = SubrsIndex()
        for program in subrs:
            index.append(T2CharString(program=program))
        top.Private.Subrs = index
    builder.setupHorizontalMetrics({name: (500, 0) for name in order})
    builder.setupHorizontalHeader(ascent=800, descent=-200)
    builder.setupCharacterMap({0x41: order[1]})
    builder.setupOS2()
    builder.setupPost(keepGlyphNames=False)
    # Recalculating the bounding box would run the broken charstrings.
    builder.font.recalcBBoxes = False
    builder.save(path)


def build_type1_nested_seac(source, path):
    """Heros where A is itself a seac and Aacute.seac is a seac on A: a seac whose base is a seac (D9: malformed)."""
    from fontTools.t1Lib import T1Font, writeOther
    from fontTools.misc.psCharStrings import T1CharString

    font = T1Font(source, kind="PFB")
    font.parse()
    rename_type1(font, "TeXGyreHeros", "DarkraiseTestHerosNested", "TeX Gyre Heros", "Darkraise Test Heros Nested")
    charstrings = font.font["CharStrings"]
    subrs = font.font["Private"]["Subrs"]
    for name, program in (("A", [0, 667, "hsbw", 0, 0, 0, 66, 194, "seac"]),
                          ("Aacute.seac", [0, 667, "hsbw", 0, 150, 180, 65, 194, "seac"])):
        charstring = T1CharString(program=program, subrs=subrs)
        charstring.compile()
        charstrings[name] = charstring
    writeOther(path, font.createData(), dohex=True)
    return type1_glyph_order(charstrings).index("Aacute.seac")


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
