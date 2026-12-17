"""Generates DefaultCdfs.cs, the AV1 encoder's default CDF tables, from the pinned libaom built by avif_build.py.

    python3 tools/conformance/av1_cdf_tables.py [--out FILE] [--digest]

The layout is FRAME_CONTEXT's (av1/common/entropymode.h, with nmv_context and segmentation_probs expanded), read from
the headers; the values are what libaom's own av1_default_coef_probs, av1_init_mode_probs and av1_init_mv_probs write
into a FRAME_CONTEXT, once per coefficient q context, printed by a program compiled against the pinned source. That
reads the AOM_CDF* initialisers exactly as C does (zero fill, brace elision) without a second parser of them.

--digest prints the SHA-256 of the four default frame contexts (q contexts 0 to 3, each FRAME_CONTEXT's CDF words up
to `initialized` as little-endian uint16) and writes nothing; RangeEncoderTests holds that value as a literal."""

import argparse
import hashlib
import json
import os
import re
import shutil
import subprocess
import sys
import tempfile

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)

import avif_build  # noqa: E402

REPOSITORY = os.path.dirname(os.path.dirname(HERE))
DEFAULT_OUT = os.path.join(REPOSITORY, "src", "Darkraise", "Imaging", "Codecs", "Avif", "Av1", "Entropy", "DefaultCdfs.cs")
COEF_LAST = "coeff_br_cdf"
VALUES_PER_LINE = 16


class TableError(Exception):
    pass


def strip_comments(text):
    return re.sub(r"//[^\n]*", "", re.sub(r"/\*.*?\*/", "", text, flags=re.S))


def struct_fields(text, opening, closing):
    """The (type, name, [dimension expressions]) of the struct whose body follows `opening` and ends at `closing`."""
    text = strip_comments(text)
    start = text.find(opening)
    end = text.find(closing, start)
    if start < 0 or end < 0:
        raise TableError(f"no struct {opening!r} ... {closing!r}")
    body = text[text.index("{", start) + 1:end]
    fields = []
    for declaration in body.split(";"):
        declaration = " ".join(declaration.split())
        if not declaration:
            continue
        match = re.fullmatch(r"(struct \w+|\w+) (\w+)((?: ?\[[^\]]+\])*)", declaration)
        if not match:
            raise TableError(f"unreadable field {declaration!r}")
        dims = [d.strip() for d in re.findall(r"\[([^\]]+)\]", match.group(3))]
        fields.append((match.group(1), match.group(2), dims))
    return fields


def pascal(path):
    return "".join(part[:1].upper() + part[1:] for part in re.split(r"[._\[\]]+", path) if part)


def leaves(source):
    """Every CDF array of FRAME_CONTEXT in declaration order: (C path, index dimensions, CDF size expression)."""
    def read(relative):
        with open(os.path.join(source, relative), encoding="utf-8") as f:
            return f.read()

    mv = read("av1/common/entropymv.h")
    structs = {
        "nmv_component": struct_fields(mv, "typedef struct {\n  aom_cdf_prob classes_cdf", "} nmv_component;"),
        "nmv_context": struct_fields(mv, "typedef struct {\n  aom_cdf_prob joints_cdf", "} nmv_context;"),
        "struct segmentation_probs": struct_fields(read("av1/common/seg_common.h"), "struct segmentation_probs {", "};"),
    }
    frame = struct_fields(read("av1/common/entropymode.h"), "typedef struct frame_contexts {", "} FRAME_CONTEXT;")

    result = []

    def expand(prefix, fields):
        for kind, name, dims in fields:
            path = f"{prefix}{name}"
            if kind == "aom_cdf_prob":
                result.append((path, dims[:-1], dims[-1]))
            elif kind in structs:
                if not dims:
                    expand(path + ".", structs[kind])
                elif len(dims) == 1 and dims[0].isdigit():
                    for i in range(int(dims[0])):
                        expand(f"{path}[{i}].", structs[kind])
                else:
                    raise TableError(f"{path}: struct array dimensions {dims} are not one literal")
            elif kind == "int" and name == "initialized" and not dims:
                return
            else:
                raise TableError(f"{path}: unexpected type {kind}")
        if prefix == "":
            raise TableError("FRAME_CONTEXT has no `initialized` field")

    expand("", frame)
    return result


def q_thresholds(source):
    with open(os.path.join(source, "av1/common/entropy.c"), encoding="utf-8") as f:
        body = re.search(r"static int get_q_ctx\(int q\) \{(.*?)\n\}", f.read(), re.S)
    if not body:
        raise TableError("entropy.c has no get_q_ctx")
    pairs = [(int(q), int(c)) for q, c in re.findall(r"if \(q <= (\d+)\) return (\d+);", body.group(1))]
    if [c for _, c in pairs] != list(range(len(pairs))) or not re.search(rf"return {len(pairs)};", body.group(1)):
        raise TableError(f"get_q_ctx has an unexpected shape: {pairs}")
    return [q for q, _ in pairs]


def dump_program(cdfs, qs):
    lines = [
        "#include <stddef.h>",
        "#include <stdio.h>",
        "#include <string.h>",
        '#include "av1/common/av1_common_int.h"',
        '#include "av1/common/entropy.h"',
        '#include "av1/common/entropymode.h"',
        '#include "av1/common/entropymv.h"',
        "static AV1_COMMON cm;",
        "static FRAME_CONTEXT fc;",
        "int main(void) {",
        '  const size_t words = offsetof(FRAME_CONTEXT, initialized) / sizeof(aom_cdf_prob);',
        '  printf("{\\"words\\": %zu, \\"leaves\\": [", words);',
    ]
    for index, (path, dims, size) in enumerate(cdfs):
        dim_format = ", ".join("%ld" for _ in dims)
        dim_args = "".join(f", (long)({d})" for d in dims)
        lines.append(
            f'  printf("{", " if index else ""}{{\\"offset\\": %zu, \\"size\\": %zu, \\"dims\\": [{dim_format}], '
            f'\\"cdf\\": %ld}}", (size_t)((const char *)&fc.{path} - (const char *)&fc) / sizeof(aom_cdf_prob), '
            f'sizeof(fc.{path}) / sizeof(aom_cdf_prob){dim_args}, (long)({size}));')
    lines += [
        '  printf("], \\"contexts\\": [");',
        f"  const int qs[] = {{{', '.join(str(q) for q in qs)}}};",
        "  cm.fc = &fc;",
        f"  for (int c = 0; c < {len(qs)}; ++c) {{",
        "    memset(&fc, 0, sizeof(fc));",
        "    cm.quant_params.base_qindex = qs[c];",
        "    av1_default_coef_probs(&cm);",
        "    av1_init_mode_probs(&fc);",
        "    av1_init_mv_probs(&cm);",
        "    const aom_cdf_prob *w = (const aom_cdf_prob *)&fc;",
        '    printf(c ? ", [" : "[");',
        '    for (size_t i = 0; i < words; ++i) printf(i ? ",%u" : "%u", w[i]);',
        '    printf("]");',
        "  }",
        '  printf("]}\\n");',
        "  return 0;",
        "}",
    ]
    return "\n".join(lines) + "\n"


def read_tables(pins=None):
    pins = pins or avif_build.load_pins()
    problems = avif_build.check(pins)
    if problems:
        raise TableError("; ".join(problems) + " (run python3 tools/conformance/avif_build.py)")
    source = avif_build.source_dir("libaom", pins)
    cdfs = leaves(source)
    thresholds = q_thresholds(source)
    qs = [0] + [q + 1 for q in thresholds]
    with tempfile.TemporaryDirectory() as work:
        program = os.path.join(work, "cdf_dump.c")
        with open(program, "w", encoding="utf-8") as f:
            f.write(dump_program(cdfs, qs))
        binary = os.path.join(work, "cdf_dump")
        avif_build.compile_program(program, binary, ("libaom.a",), True, pins)
        dump = json.loads(subprocess.run([binary], capture_output=True, text=True, check=True, timeout=60).stdout)

    tables = []
    at = 0
    for (path, _, size_expr), leaf in zip(cdfs, dump["leaves"], strict=True):
        count = 1
        for d in leaf["dims"]:
            count *= d
        if leaf["offset"] != at or leaf["size"] != count * leaf["cdf"]:
            raise TableError(f"{path}: offset {leaf['offset']} size {leaf['size']} does not follow word {at} "
                             f"as {leaf['dims']} x {leaf['cdf']} ({size_expr})")
        tables.append({"path": path, "offset": at, "dims": leaf["dims"], "cdf": leaf["cdf"]})
        at += leaf["size"]
    if at != dump["words"]:
        raise TableError(f"the CDF arrays cover {at} words of FRAME_CONTEXT's {dump['words']}")
    coef_end = next(t["offset"] + t["cdf"] * product(t["dims"]) for t in tables if t["path"] == COEF_LAST)
    contexts = dump["contexts"]
    if any(c[coef_end:] != contexts[0][coef_end:] for c in contexts):
        raise TableError("the default CDFs after the coefficient tables differ between q contexts")
    return {"libaom": pins["libaom"]["version"], "tables": tables, "thresholds": thresholds, "coef_end": coef_end,
            "contexts": contexts}


def product(values):
    result = 1
    for v in values:
        result *= v
    return result


def digest(data):
    h = hashlib.sha256()
    for words in data["contexts"]:
        h.update(b"".join(w.to_bytes(2, "little") for w in words))
    return h.hexdigest()


def wrap(expression):
    return f"({expression})" if " " in expression else expression


def rows(values, indent):
    out = []
    for i in range(0, len(values), VALUES_PER_LINE):
        out.append(indent + ", ".join(str(v) for v in values[i:i + VALUES_PER_LINE]) + ",")
    return out


def render(data):
    version = data["libaom"]
    words = len(data["contexts"][0])
    coef_end = data["coef_end"]
    lines = [
        f"// Origin: https://aomedia.googlesource.com/aom/+/refs/tags/v{version} av1/common/entropymode.c, "
        "av1/common/token_cdfs.h, av1/common/entropymv.c, av1/common/entropy.c",
        f"// Version: libaom {version}, ported to C#.",
        "// Licence: BSD 2-Clause with the Alliance for Open Media Patent License 1.0 (THIRD-PARTY-NOTICES.md).",
        "// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for "
        "internal use",
        "// and public NuGet distribution.",
        "",
        "// Generated by tools/conformance/av1_cdf_tables.py from the pinned libaom; do not edit.",
        "",
        "namespace Darkraise.Imaging.Codecs.Avif.Av1.Entropy;",
        "",
        "// libaom's FRAME_CONTEXT as one array of CDF words in declaration order; each accessor is the CDF array of",
        "// the same name, indexed as in C, and spans CDF_SIZE(n) words: n - 1 inverse cumulative probabilities, 0, and",
        "// the adaptation counter.",
        "internal sealed class FrameContext",
        "{",
        f"    internal const int Length = {words};",
        "",
        "    internal FrameContext(ushort[] words)",
        "    {",
        "        Words = words;",
        "    }",
        "",
        "    internal ushort[] Words { get; }",
    ]
    for table in data["tables"]:
        dims = table["dims"]
        cdf = table["cdf"]
        parameters = ", ".join(f"int i{k}" for k in range(len(dims)))
        index = ""
        for k, d in enumerate(dims):
            index = f"i{k}" if k == 0 else f"{wrap(index)} * {d} + i{k}"
        start = str(table["offset"]) if not dims else f"{wrap(index)} * {cdf}"
        start = start if not dims or table["offset"] == 0 else f"{table['offset']} + {start}"
        lines += [
            "",
            f"    // {table['path']}{''.join(f'[{d}]' for d in dims)}[{cdf}]",
            f"    internal Span<ushort> {pascal(table['path'])}({parameters}) => Words.AsSpan({start}, {cdf});",
        ]
    lines += [
        "}",
        "",
        "internal static class DefaultCdfs",
        "{",
        f"    private const int CoefficientWords = {coef_end};",
        "",
        "    // A fresh frame context holding every default CDF; the coefficient CDFs are those of base_qindex's q context",
        "    // (get_q_ctx in av1/common/entropy.c).",
        "    internal static FrameContext Create(int baseQIndex)",
        "    {",
        "        var words = new ushort[FrameContext.Length];",
        "        Coefficients(QContext(baseQIndex)).CopyTo(words);",
        "        Modes.CopyTo(words.AsSpan(CoefficientWords));",
        "        return new FrameContext(words);",
        "    }",
        "",
        "    internal static int QContext(int baseQIndex) =>",
    ]
    for k, q in enumerate(data["thresholds"]):
        lines.append(f"        baseQIndex <= {q} ? {k} :")
    lines.append(f"        {len(data['thresholds'])};")
    lines += [
        "",
        "    private static ReadOnlySpan<ushort> Coefficients(int qContext) =>",
        "        qContext switch",
        "        {",
    ]
    for k in range(len(data["contexts"])):
        label = f"{k}" if k < len(data["contexts"]) - 1 else "_"
        lines.append(f"            {label} => Coefficients{k},")
    lines += ["        };"]
    for k, words_k in enumerate(data["contexts"]):
        lines += ["", "    // csharpier-ignore", f"    private static ReadOnlySpan<ushort> Coefficients{k} =>", "    ["]
        lines += rows(words_k[:coef_end], "        ")
        lines += ["    ];"]
    lines += ["", "    // csharpier-ignore", "    private static ReadOnlySpan<ushort> Modes =>", "    ["]
    lines += rows(data["contexts"][0][coef_end:], "        ")
    lines += ["    ];", "}"]
    return "\n".join(lines) + "\n"


def main(argv):
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--out", default=DEFAULT_OUT)
    parser.add_argument("--digest", action="store_true")
    args = parser.parse_args(argv)
    try:
        data = read_tables()
    except (TableError, avif_build.BuildError, subprocess.SubprocessError, json.JSONDecodeError) as error:
        print(f"av1_cdf_tables: {error}", file=sys.stderr)
        return 1
    if args.digest:
        print(digest(data))
        return 0
    with open(args.out, "w", encoding="utf-8", newline="\n") as f:
        f.write(render(data))
    if shutil.which("csharpier"):
        subprocess.run(["csharpier", "format", args.out], check=True, capture_output=True, timeout=300)
    else:
        print(f"av1_cdf_tables: csharpier is not on PATH; {args.out} is unformatted", file=sys.stderr)
    print(args.out)
    print(digest(data))
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
