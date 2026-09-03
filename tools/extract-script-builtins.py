#!/usr/bin/env python3
"""Generate ScriptBuiltins.Generated.cs from RScript's aScriptFun.pas.

Names and arity come from the .pas registration table. Three optional inputs add metadata:
the Russian "Script functions list.txt" (descriptions), RScript's cfg.txt Function block
(parameter names and types), and tools/script-builtin-translations.json (the English column).
None of them is vendored into the repository, so the generated table is committed and this
script is re-run only when one of the sources changes.

Usage:
    python tools/extract-script-builtins.py \
        "D:/Repositories/Personal/Space-Rangers-Universe-Sources/aScriptFun.pas" \
        src/Darkraise/Games/SpaceRanger/Res/Formats/ScriptLang/ScriptBuiltins.Generated.cs \
        --list "D:/Repositories/Personal/Space-Rangers-Universe-Sources/Script functions list.txt" \
        --cfg "D:/Games Modding/SRHD/_tools/RScript_4.15f/cfg.txt" \
        --translations tools/script-builtin-translations.json
"""

import argparse
import json
import re
import sys

# The script-visible name and the Pascal procedure behind it. This registration table, not the
# procedure declarations, is what the language actually exposes.
REGISTRATION = re.compile(r"^\s*va\.Add\('([^']+)',vtExternFun\)\.VExternFun:=(SF_\w+)", re.M)
DECLARATION = re.compile(r"^procedure (SF_\w+)\(av:array of TVarEC; code:TCodeEC\);", re.M)

# av[0] is the RETURN slot -- SF_Rnd writes av[0].VInt and reads av[1], av[2] -- so High(av) is the
# argument count itself, not the count minus one.
EXACT = re.compile(r"[Hh]igh\(av\)\s*<>\s*(\d+)")
# A `< n` guard proves an argument is REQUIRED only when the body raises on it. The same shape
# applies a default -- `if High(av)<2 then flags:=... else flags:=av[2].VInt` -- which proves the
# opposite, so counting every `< n` as a raise makes an optional argument look mandatory.
REQUIRED = re.compile(r"[Hh]igh\(av\)\s*<\s*(\d+)\s*\)?\s*then\s+raise")
MINIMUM = re.compile(r"[Hh]igh\(av\)\s*<\s*(\d+)")
ABOVE = re.compile(r"[Hh]igh\(av\)\s*>\s*(\d+)")
AT_LEAST = re.compile(r"[Hh]igh\(av\)\s*>=\s*(\d+)")
# Reading av[n] is itself proof that n is an argument the body accepts. av[0] is the return slot.
SLOT = re.compile(r"av\[(\d+)\]")

# "Script functions list.txt" (UTF-16, LF): a `Name - description:` line at column 0, then
# `\tN - parameter;` lines. `  Опционально:` flips the rest of the list to optional; a
# `  Примечание:`/`  Важно:` block or any other two-space sub-header ends it.
OPTIONAL_MARK = "\u041e\u043f\u0446\u0438\u043e\u043d\u0430\u043b\u044c\u043d\u043e:"
LIST_ENTRY = re.compile(r"^([A-Za-z_][A-Za-z0-9_]*)\s+-\s+(.+)$")
LIST_PARAM = re.compile(r"^\t(\d+)[^\-]*?\s+-\s+(.+)$")
CYRILLIC = re.compile(r"[\u0400-\u04ff]")

# The share of registered names the Russian list must describe before its output is believed.
# Without a floor a list that moved, or whose names no longer match the registration table,
# parses to nothing and the generator writes a table with no descriptions at all and exits 0.
# The fixture slice describes five of its six names, so a share rather than a count keeps the
# golden honest too.
MIN_DESCRIBED_SHARE = 0.5

# cfg.txt Function block rows: `\t3=<ret>\t~<Name>\t~<args>\t~<trailing note>`.
CFG_PRIMITIVES = {"str", "int", "dword", "float", "boolean"}


def bodies(source):
    marks = [(m.group(1), m.start()) for m in DECLARATION.finditer(source)]
    spans = {}
    for index, (name, start) in enumerate(marks):
        end = marks[index + 1][1] if index + 1 < len(marks) else len(source)
        spans[name] = source[start:end]
    return spans


def arity(body):
    exact = [int(v) for v in EXACT.findall(body)]
    if exact:
        n = max(exact)
        return n, n

    required = [int(v) for v in REQUIRED.findall(body)]

    # Every slot the body guards or indexes is an argument it accepts. "> n" reads av[n + 1];
    # ">= n" and a bare `< n` default guard both read av[n].
    readable = (
        [int(v) for v in MINIMUM.findall(body)]
        + [int(v) + 1 for v in ABOVE.findall(body)]
        + [int(v) for v in AT_LEAST.findall(body)]
        + [n for n in (int(v) for v in SLOT.findall(body)) if n > 0]
    )

    if not required and not readable:
        # Nothing raises and nothing is indexed: the arity is genuinely unknown, never "takes none".
        return -1, -1

    low = max(required) if required else 0
    return low, max([low] + readable)


def positional_name(index):
    return chr(ord("a") + index) if index < 26 else "p%d" % (index + 1)


def trim(text):
    return text.rstrip().rstrip(";.:").rstrip()


def parse_list(path):
    """{name: (description, [(parameter description, optional)])} from the Russian list."""
    with open(path, encoding="utf-16") as handle:
        lines = handle.read().replace("\r\n", "\n").split("\n")

    entries = {}
    index = 0
    while index < len(lines):
        line = lines[index]
        index += 1
        if not line or line[0].isspace():
            continue
        match = LIST_ENTRY.match(line)
        if match is None:
            continue
        name = match.group(1)
        description = trim(match.group(2))
        params, optional, closed = [], False, False
        # The entry owns every following indented line, up to the next column-0 line or a blank.
        while index < len(lines) and lines[index] and lines[index][0] in " \t":
            indented = lines[index]
            index += 1
            if closed:
                continue
            if indented.strip() == OPTIONAL_MARK:
                optional = True
                continue
            param = LIST_PARAM.match(indented)
            if param is not None:
                # Parameter ordinals run 1, 2, 3 ...; a number out of sequence is a value
                # enumeration (`\t0 - пираты;` under GalaxyDiffLevels), not an argument.
                if int(param.group(1)) != len(params) + 1:
                    closed = True
                    continue
                params.append((trim(param.group(2)), optional))
                continue
            if indented.startswith("\t"):
                continue
            # A two-space sub-header ("  Типы проектов:", "  Примечание: …") ends the arguments.
            closed = True
        # CurInfo is listed twice; the first entry wins.
        entries.setdefault(name, (description, params))
    return entries


def split_cfg_args(text):
    """Split a cfg argument list on top-level commas, reporting which tokens were bracketed."""
    tokens, buffer, angle, square, opened_at = [], "", 0, 0, 0
    for char in text:
        if char == "," and angle == 0:
            tokens.append((buffer, opened_at))
            buffer, opened_at = "", square
            continue
        if char == "<":
            angle += 1
        elif char == ">":
            angle = max(0, angle - 1)
        elif char == "[":
            square += 1
            if buffer.strip() == "":
                opened_at = square
        elif char == "]":
            square = max(0, square - 1)
        buffer += char
    tokens.append((buffer, opened_at))

    result = []
    for token, depth in tokens:
        cleaned = token.replace("[", "").replace("]", "").strip()
        if cleaned:
            result.append((cleaned, depth > 0))
    return result


def parse_cfg(path):
    """{name: (return type or None, [(name, type or None, optional)])} from cfg.txt."""
    with open(path, encoding="cp1251") as handle:
        lines = handle.read().replace("\r\n", "\n").split("\n")

    rows = {}
    inside = False
    for line in lines:
        stripped = line.strip()
        if not inside:
            inside = stripped == "Function {"
            continue
        if stripped == "}":
            break
        fields = line.split("~")
        if len(fields) < 3 or "=" not in fields[0]:
            continue
        rows.setdefault(fields[1].strip(), []).append((fields[0].split("=", 1)[1].strip(), split_cfg_args(fields[2])))

    signatures = {}
    for name, variants in rows.items():
        # ShipMoney, GetData, SetData, CountIn and ItemCost each get a getter row and a setter row.
        # The longest argument list is the fullest signature; the return type is whichever row has one.
        _, args = max(variants, key=lambda variant: len(variant[1]))
        returns = next((ret for ret, _ in variants if ret), None)
        params = []
        for index, (token, optional) in enumerate(args):
            if token.startswith("<") or token in CFG_PRIMITIVES:
                params.append((positional_name(index), token, optional))
            else:
                params.append((token, None, optional))
        signatures[name] = (returns, params)
    return signatures


def build(entries, listed, cfg):
    """Merge the sources into [(name, min, max, return, ru, [(name, type, ru, optional)])]."""
    merged = []
    for name, low, high in entries:
        description, list_params = listed.get(name, (None, []))
        returns, cfg_shape = cfg.get(name, (None, []))

        # cfg.txt carries the types and the real argument names, but it is the older and shorter
        # reference: for thirteen builtins it stops before the Russian list does (Hit documents
        # three arguments where cfg names one). Take cfg's shape as far as it goes and let the list
        # extend it, rather than letting the shorter source truncate the longer one.
        shape = list(cfg_shape)
        for index in range(len(cfg_shape), len(list_params)):
            shape.append((positional_name(index), None, list_params[index][1]))

        params = []
        for index, (param_name, param_type, optional) in enumerate(shape):
            russian = list_params[index][0] if index < len(list_params) else None
            if index < len(list_params) and list_params[index][1]:
                optional = True
            # Everything at or past the registered minimum arity is optional by construction.
            if low >= 0 and index >= low:
                optional = True
            params.append((param_name, param_type, russian, optional))
        merged.append((name, low, high, returns, description, params))
    return merged


def skeleton(merged):
    """The side-file shape for every builtin the Russian list describes."""
    return {
        name: {
            "description": description,
            "verified": False,
            "params": [russian for _, _, russian, _ in params],
        }
        for name, _low, _high, _returns, description, params in merged
        if description is not None
    }


def check_translations(merged, translations):
    known = {name for name, _l, _h, _r, _d, _p in merged}
    problems = []
    for name in sorted(translations):
        if name not in known:
            problems.append("%s: not a registered builtin" % name)
    for name, _low, _high, _returns, description, params in merged:
        if description is None:
            continue
        entry = translations.get(name)
        if entry is None:
            problems.append("%s: missing from the side file" % name)
            continue
        english = entry.get("description")
        if not isinstance(english, str) or not english.strip():
            problems.append("%s: 'description' must be a non-empty string" % name)
        elif CYRILLIC.search(english):
            problems.append("%s: 'description' still holds Cyrillic text" % name)
        english_params = entry.get("params", [])
        if not isinstance(english_params, list) or len(english_params) != len(params):
            found = len(english_params) if isinstance(english_params, list) else "a non-list"
            problems.append("%s: 'params' must hold %d entries, found %s" % (name, len(params), found))
            continue
        for index, value in enumerate(english_params):
            if value is None:
                continue
            if not isinstance(value, str):
                problems.append("%s: params[%d] must be a string or null" % (name, index))
            elif CYRILLIC.search(value):
                problems.append("%s: params[%d] still holds Cyrillic text" % (name, index))
    return problems


def literal(text):
    if text is None:
        return "null"
    return '"%s"' % text.replace("\\", "\\\\").replace('"', '\\"')


def render(merged, translations):
    lines = [
        "// <auto-generated />",
        "// Generated by tools/extract-script-builtins.py. Do not edit by hand.",
        "// Sources: aScriptFun.pas (names, arity), Script functions list.txt (Russian text),",
        "// RScript cfg.txt Function block (parameter names and types),",
        "// tools/script-builtin-translations.json (English text).",
        "namespace Darkraise.Games.SpaceRanger.Res.Formats.ScriptLang;",
        "",
        "internal static class ScriptBuiltinTable",
        "{",
        "    internal static readonly ScriptBuiltin[] Entries =",
        "    [",
    ]
    for name, low, high, returns, russian, params in merged:
        entry = translations.get(name, {})
        english = entry.get("description")
        english_params = entry.get("params", [])
        header = '        new("%s", %d, %d)' % (name, low, high)
        members = []
        if returns is not None:
            members.append("            ReturnType = %s," % literal(returns))
        if english is not None:
            members.append("            DescriptionEn = %s," % literal(english))
        if russian is not None:
            members.append("            DescriptionRu = %s," % literal(russian))
        if bool(entry.get("verified", False)):
            members.append("            EnglishVerified = true,")
        if params:
            members.append("            Parameters =")
            members.append("            [")
            for index, (param_name, param_type, param_ru, optional) in enumerate(params):
                param_en = english_params[index] if index < len(english_params) else None
                members.append(
                    "                new(%s, %s, %s, %s, %s),"
                    % (
                        literal(param_name),
                        literal(param_type),
                        literal(param_en),
                        literal(param_ru),
                        "true" if optional else "false",
                    )
                )
            members.append("            ],")
        if not members:
            lines.append(header + ",")
            continue
        lines.append(header)
        lines.append("        {")
        lines.extend(members)
        lines.append("        },")
    lines += ["    ];", "}", ""]
    return "\n".join(lines)


def main():
    parser = argparse.ArgumentParser(description="Generate ScriptBuiltins.Generated.cs.")
    parser.add_argument("pas", help="path to aScriptFun.pas")
    parser.add_argument("target", help="path of the generated .cs file")
    parser.add_argument("--list", dest="list_path", help="path to 'Script functions list.txt' (UTF-16)")
    parser.add_argument("--cfg", dest="cfg_path", help="path to RScript's cfg.txt")
    parser.add_argument("--translations", dest="translations_path", help="path to the English side file")
    parser.add_argument("--dump-untranslated", dest="dump_path", help="write the entries still needing English and stop")
    args = parser.parse_args()

    # The .pas file is CP1251: its comments are Russian and a UTF-8 read raises.
    with open(args.pas, encoding="cp1251", errors="replace") as handle:
        source = handle.read()

    spans = bodies(source)
    entries = []
    for name, symbol in REGISTRATION.findall(source):
        low, high = arity(spans.get(symbol, ""))
        entries.append((name, low, high))
    entries.sort(key=lambda entry: entry[0])

    listed = parse_list(args.list_path) if args.list_path else {}
    cfg = parse_cfg(args.cfg_path) if args.cfg_path else {}
    # A name either source knows but the .pas never registers is not part of the language.
    registered = {name for name, _low, _high in entries}
    listed = {name: value for name, value in listed.items() if name in registered}
    cfg = {name: value for name, value in cfg.items() if name in registered}

    merged = build(entries, listed, cfg)

    translations = {}
    if args.translations_path:
        with open(args.translations_path, encoding="utf-8") as handle:
            translations = json.load(handle)

    if args.dump_path:
        pending = {name: value for name, value in skeleton(merged).items() if name not in translations}
        with open(args.dump_path, "w", encoding="utf-8", newline="\n") as handle:
            json.dump(pending, handle, ensure_ascii=False, indent=2, sort_keys=True)
            handle.write("\n")
        print("%d entries still need English -> %s" % (len(pending), args.dump_path))
        return 0

    if args.list_path:
        share = len(listed) / len(registered) if registered else 0.0
        if share < MIN_DESCRIBED_SHARE:
            print(
                "error: %s described only %d of %d registered builtins (%.0f%%); expected at least %.0f%%."
                % (args.list_path, len(listed), len(registered), share * 100, MIN_DESCRIBED_SHARE * 100),
                file=sys.stderr,
            )
            print("error: the list is missing, truncated, or no longer matches the .pas registrations.", file=sys.stderr)
            return 1

    if listed:
        problems = check_translations(merged, translations)
        if problems:
            for problem in problems[:20]:
                print("error: " + problem, file=sys.stderr)
            if len(problems) > 20:
                print("error: ... and %d more" % (len(problems) - 20), file=sys.stderr)
            print("Run again with --dump-untranslated to write the entries still needing English.", file=sys.stderr)
            return 1

    with open(args.target, "w", encoding="utf-8", newline="\r\n") as handle:
        handle.write(render(merged, translations))

    fixed_count = sum(1 for _n, low, high, _r, _d, _p in merged if low >= 0 and low == high)
    ranged = sum(1 for _n, low, high, _r, _d, _p in merged if low >= 0 and low != high)
    unknown = sum(1 for _n, low, _h, _r, _d, _p in merged if low < 0)
    described = sum(1 for _n, _l, _h, _r, description, _p in merged if description is not None)
    print(
        "%d builtins: %d fixed, %d ranged, %d unknown; %d described, %d typed from cfg.txt"
        % (len(merged), fixed_count, ranged, unknown, described, len(cfg))
    )
    return 0


if __name__ == "__main__":
    sys.exit(main())
