#!/usr/bin/env python3
"""Compares darklm with CTranslate2 or llama.cpp on the same model and machine. Prints JSON with numbers only, never a text.

compare.py speed   MODEL PAIRS.json --darklm PROGRAM [--threads N] [--rounds N] [--rows N] [--sorted | --given]
compare.py quality MODEL PAIRS.json --darklm PROGRAM [--threads N] [--rows N]
compare.py terms   MODEL PAIRS.json --darklm PROGRAM [--threads N] [--rows N]
compare.py read    MODEL.gguf TEXT --darklm PROGRAM --llama-bench PROGRAM --tokens N [--threads N | --gpu] [--rounds N]
compare.py write   MODEL.gguf TEXT --darklm PROGRAM --llama-bench PROGRAM [--threads N | --gpu] [--rounds N]
compare.py embed   MODEL TEXTS.json --reference MODEL.gguf --darklm PROGRAM --llama-bench PROGRAM --tokens N [--threads N]

PAIRS.json is an object of texts and their translations, UTF-8, or UTF-16 with a byte order mark. Of 500 rows, 300 have
tags or values and 200 have none; they are drawn with a fixed seed. A text goes to CTranslate2 as darklm gives it to its
own engine: each tag and value as one of the model's marker tokens.

speed    runs both engines in turns, so each ratio has its reference directly before it. CTranslate2 gets 32 texts a
         call, in the given order and sorted by length, and its time is that of the calls alone. The time of darklm
         also has the tokenizer, the checks and the second tries. PROGRAM can be a list with commas; the first is the
         one that the ratios are for.
quality  counts equal translations, beside those of CTranslate2 with its other instruction sets, and gives chrF++, also
         of the texts whose tags and values both engines kept, and the number of those texts for each engine. White space
         beside a tag or a value counts nowhere, because the model never sees it.
terms    finds rows with a term of the same file inside, and translates them as they are and with each term as a value
         whose translation is put back.

read     compares how fast a prompt is read: N random tokens by llama-bench, and TEXT by darklm, which should be as long;
         the result has its tokens. On a card llama.cpp goes without cooperative matrices and integer products.
write    compares how fast 64 tokens are written behind a short TEXT; llama-bench starts with nothing.
embed    compares how fast texts become vectors. llama-bench reads one text of N tokens at a time, and darklm all TEXTS.
         Each of the two is the best of five in a round.

The first three need the packages of PACKAGES. PROGRAM is a native build of samples/Darkraise.Inference.Cli.
"""

import argparse
import collections
import importlib.metadata
import json
import multiprocessing
import os
import random
import re
import subprocess
import sys
import tempfile
import time

PACKAGES = {"ctranslate2": "4.9.5", "sacrebleu": "2.6.0", "sentencepiece": "0.2.3"}
SEED = 7
BATCH = 32
BEAMS = 4
ISAS = ["AVX2", "AVX512", "AVX"]
REPETITIONS = 5
WRITTEN = 64

# As SpaceRangerText has them, but for formulas inside formulas.
FORMAT_TAG = re.compile(r"<(?:br|clr|clrEnd|color=[^<>]*|/color)>", re.IGNORECASE)
TOKEN = re.compile(r"</?[A-Za-z0-9_\s]*(?:=[^<>]*)?>|\[[pd][0-9]+\]|\[d[0-9]+:[^\[\]]*\]|\{[^{}]*\}")
MARKER = re.compile("⦃[^⦄]*⦄")


def read_pairs(path):
    with open(path, "rb") as file:
        data = file.read()
    encoding = "utf-16" if data[:2] in (b"\xff\xfe", b"\xfe\xff") else "utf-8-sig"
    return list(json.loads(data.decode(encoding)).items())


def draw_rows(pairs, count):
    shuffled = pairs[:]
    random.Random(SEED).shuffle(shuffled)
    with_tokens = count * 3 // 5
    rows = [pair for pair in shuffled if TOKEN.search(pair[0])][:with_tokens]
    rows += [pair for pair in shuffled if not TOKEN.search(pair[0])][: count - with_tokens]
    random.Random(SEED).shuffle(rows)
    return rows


def protect(text):
    """The text with markers, and the tag or value of each marker in their order."""
    counts = collections.Counter()
    kept = {}

    def replace(match):
        kind = "T" if FORMAT_TAG.fullmatch(match[0]) else "V"
        marker = f"⦃{kind}{counts[kind]}⦄"
        counts[kind] += 1
        kept[marker] = match[0]
        return marker

    return TOKEN.sub(replace, text), kept


def bare(text):
    return re.sub(rf"\s*({TOKEN.pattern})\s*", lambda match: match[1], text).strip()


class Reference:
    """CTranslate2 as the owner's worker calls it."""

    def __init__(self, model, threads):
        import ctranslate2
        import sentencepiece

        self.source = sentencepiece.SentencePieceProcessor(model_file=os.path.join(model, "source.spm"))
        self.target = sentencepiece.SentencePieceProcessor(model_file=os.path.join(model, "target.spm"))
        with open(os.path.join(model, "added_tokens.json"), encoding="utf-8") as file:
            self.markers = set(json.load(file))
        self.translator = ctranslate2.Translator(
            model, device="cpu", compute_type="int8", inter_threads=1, intra_threads=threads
        )

    def encode(self, text):
        pieces = []
        place = 0
        for match in MARKER.finditer(text):
            if match[0] in self.markers:
                pieces += self.source.encode(text[place : match.start()], out_type=str)
                pieces.append(match[0])
                place = match.end()
        pieces += self.source.encode(text[place:], out_type=str)
        return pieces[:511] + ["</s>"]

    def translate(self, sources):
        results = []
        for i in range(0, len(sources), BATCH):
            results += self.translator.translate_batch(
                sources[i : i + BATCH], beam_size=BEAMS, max_input_length=512, max_decoding_length=512
            )
        return [result.hypotheses[0] for result in results]

    def decode(self, pieces):
        return self.target.decode([piece for piece in pieces if piece not in ("</s>", "<pad>", "<unk>")])


def reference_translations(isa, model, threads, texts):
    """The pieces and the text of each translation, with the kernels of one instruction set."""
    os.environ["CT2_FORCE_CPU_ISA"] = isa
    reference = Reference(model, threads)
    pieces = reference.translate([reference.encode(protect(text)[0]) for text in texts])
    return [(row, reference.decode(row)) for row in pieces]


def run_darklm(program, command, model, texts, threads, *options):
    with tempfile.TemporaryDirectory() as folder:
        path = os.path.join(folder, "texts.json")
        with open(path, "w", encoding="utf-8") as file:
            json.dump(texts, file, ensure_ascii=False)
        arguments = [path] if command == "bench" else ["--file", path]
        done = subprocess.run(
            [program, command, model, *arguments, "--space-rangers", "--threads", str(threads), "--beams", str(BEAMS), *options],
            stdout=subprocess.PIPE,
            stderr=subprocess.PIPE,
            check=False,
        )
    # 1 says that some text has no translation, which the output shows too.
    if done.returncode not in (0, 1) or not done.stdout:
        sys.exit(f"{program} {command} ended with {done.returncode}")
    return json.loads(done.stdout)


def translate(program, model, texts, threads):
    return [text or "" for text in run_darklm(program, "translate", model, texts, threads)]


def share(part, whole):
    return round(part / whole, 4) if whole else None


def chrf(translations, references):
    import sacrebleu

    score = sacrebleu.corpus_chrf([bare(text) for text in translations], [[bare(text) for text in references]], word_order=2)
    return round(score.score, 2)


def speed(options, rows):
    texts = [text for text, _ in rows]
    reference = Reference(options.model, options.threads)
    sources = [reference.encode(protect(text)[0]) for text in texts]
    by_length = sorted(sources, key=len)
    orders = {"givenOrder": sources, "sorted": by_length}
    if options.order:
        orders = {options.order: orders[options.order]}
    reference.translate(sources[:BATCH])
    programs = options.darklm.split(",")
    rounds = []
    for _ in range(options.rounds):
        result = {"load": round(os.getloadavg()[0], 1)}
        for name, order in orders.items():
            clock, processor = time.perf_counter(), time.process_time()
            reference.translate(order)
            result[name] = {
                "textsPerSecond": round(len(texts) / (time.perf_counter() - clock), 2),
                "processorSeconds": round(time.process_time() - processor, 1),
            }
        for number, program in enumerate(programs):
            measured = run_darklm(program, "bench", options.model, texts, options.threads, "--rounds", "1")
            result["darklm" if number == 0 else os.path.basename(os.path.dirname(program))] = {
                "textsPerSecond": measured["bestTextsPerSecond"],
                "processorSeconds": round(measured["rounds"][0]["processorSeconds"], 1),
                "loadSeconds": measured["loadSeconds"],
                "failed": measured["failed"],
            }
            result.setdefault("device", measured["device"])
        for name in orders:
            result[f"timesAsFastAs.{name}"] = round(
                result["darklm"]["textsPerSecond"] / result[name]["textsPerSecond"], 2
            )
        rounds.append(result)
    return {
        "texts": len(texts),
        "sourceTokens": sum(map(len, sources)),
        "threads": options.threads,
        "rounds": rounds,
        "best": {name: max(result[f"timesAsFastAs.{name}"] for result in rounds) for name in orders},
        "bestTextsPerSecond": max(result["darklm"]["textsPerSecond"] for result in rounds),
    }


def quality(options, rows):
    texts = [text for text, _ in rows]
    context = multiprocessing.get_context("spawn")
    pieces, decoded = {}, {}
    for isa in ISAS:
        # The instruction set is chosen once in a process.
        with context.Pool(1) as pool:
            result = pool.apply(reference_translations, (isa, options.model, options.threads, texts))
        pieces[isa] = [row for row, _ in result]
        decoded[isa] = [text for _, text in result]
    own = translate(options.darklm, options.model, texts, options.threads)

    protected = [protect(text)[1] for text in texts]
    with_tokens = [i for i, kept in enumerate(protected) if kept]
    restored = {
        isa: [MARKER.sub(lambda match, kept=kept: kept.get(match[0], ""), text) for text, kept in zip(decoded[isa], protected)]
        for isa in ISAS
    }
    first = ISAS[0]

    def intact(translations):
        return sum(is_kept(texts[i], translations[i]) for i in with_tokens)

    both = [i for i, text in enumerate(texts) if is_kept(text, own[i]) and is_kept(text, restored[first][i])]

    def equal(a, b):
        return sum(bare(x) == bare(y) for x, y in zip(a, b))

    references = [translation for _, translation in rows]
    return {
        "texts": len(texts),
        "textsWithTokens": len(with_tokens),
        "equalTo": {
            f"{first} of the reference": {
                "darklm": equal(own, restored[first]),
                **{f"{isa} of the reference": equal(restored[isa], restored[first]) for isa in ISAS[1:]},
            }
        },
        "equalIdsTo": {
            f"{first} of the reference": {
                f"{isa} of the reference": sum(a == b for a, b in zip(pieces[isa], pieces[first])) for isa in ISAS[1:]
            }
        },
        "chrF++": {
            "darklm": chrf(own, references),
            **{f"{isa} of the reference": chrf(restored[isa], references) for isa in ISAS},
        },
        "chrF++OfTextsThatBothKept": {
            "texts": len(both),
            **{
                name: chrf([rows_of[i] for i in both], [references[i] for i in both])
                for name, rows_of in {"darklm": own, f"{first} of the reference": restored[first]}.items()
            },
        },
        "tokensKept": {
            "darklm": intact(own),
            **{f"{isa} of the reference": intact(restored[isa]) for isa in ISAS},
        },
        "darklmWithoutTranslation": own.count(""),
    }


def is_kept(text, translation):
    wanted, written = TOKEN.findall(text), TOKEN.findall(translation)
    tags = [[token for token in tokens if FORMAT_TAG.fullmatch(token)] for tokens in (wanted, written)]
    return sorted(wanted) == sorted(written) and tags[0] == tags[1]


def find_terms(pairs):
    """Names of up to three words with a pattern for their inflected forms, by the first letters of that pattern."""
    terms = collections.defaultdict(list)
    for source, target in pairs:
        words = source.split()
        if (
            1 <= len(words) <= 3
            and re.fullmatch(r"[А-ЯЁ][А-Яа-яЁё\- ]{3,}", source)
            and re.fullmatch(r"[A-Z][A-Za-z'\- ]{2,}", target)
        ):
            stems = [re.sub("[аеёийоуыьэюя]{1,2}$", "", word) if len(word) > 4 else word for word in words]
            pattern = r"\s+".join(re.escape(stem) + "[а-яё]{0,3}" for stem in stems) + r"(?![\w-])"
            terms[stems[0][:3]].append((source, target, re.compile(pattern)))
    for some in terms.values():
        # A longer term wins over one inside it.
        some.sort(key=lambda term: (-len(term[0]), term[0]))
    return terms


def mark_terms(text, known):
    """The text with a value in the place of each term, and the terms: as they stand there, their source, their target."""
    uses, parts = [], []
    place = 0
    for word in re.finditer(r"(?<![\w-])[А-ЯЁ][А-Яа-яЁё]*", text):
        if word.start() < place:
            continue
        for source, target, pattern in known.get(word[0][:3], ()):
            if match := pattern.match(text, word.start()):
                parts += [text[place : match.start()], f"<Term{len(uses)}>"]
                uses.append((match[0], source, target))
                place = match.end()
                break
    return "".join(parts) + text[place:], uses


def terms(options, pairs):
    known = find_terms(pairs)
    shuffled = pairs[:]
    random.Random(SEED).shuffle(shuffled)
    found = []
    seen = agreed = 0
    for text, reference in shuffled:
        marked, uses = mark_terms(text, known)
        # A row that is a term as a whole gets its translation without the model.
        if not uses or len(text.split()) < 5 or re.search("<Term", text):
            continue
        seen += len(uses)
        hits = [contains(reference, target) for _, _, target in uses]
        agreed += sum(hits)
        if all(hits) and len(found) < options.rows:
            found.append((text, marked, reference, uses))

    plain = translate(options.darklm, options.model, [text for text, _, _, _ in found], options.threads)
    forced = translate(options.darklm, options.model, [marked for _, marked, _, _ in found], options.threads)
    forced = [
        re.sub(r"<Term(\d+)>", lambda match, uses=uses: uses[int(match[1])][2], text)
        for text, (_, _, _, uses) in zip(forced, found)
    ]
    references = [reference for _, _, reference, _ in found]
    result = {
        "terms": sum(map(len, known.values())),
        "usesInAllTexts": seen,
        "usesWhoseReferenceHasTheTranslation": agreed,
        "textsCompared": len(found),
    }
    inflected = [any(form != source for form, source, _ in uses) for _, _, _, uses in found]
    for name, chosen in {
        "all": range(len(found)),
        "asInTheGlossary": [i for i, other in enumerate(inflected) if not other],
        "inflected": [i for i, other in enumerate(inflected) if other],
    }.items():
        targets = [(i, target) for i in chosen for _, _, target in found[i][3]]
        result[name] = {
            "texts": len(chosen),
            "terms": len(targets),
            "found.asItIs": share(sum(contains(plain[i], target) for i, target in targets), len(targets)),
            "found.asValues": share(sum(contains(forced[i], target) for i, target in targets), len(targets)),
            "chrF++.asItIs": chrf([plain[i] for i in chosen], [references[i] for i in chosen]) if chosen else None,
            "chrF++.asValues": chrf([forced[i] for i in chosen], [references[i] for i in chosen]) if chosen else None,
        }
    result["withoutTranslation"] = {"asItIs": plain.count(""), "asValues": forced.count("")}
    return result


def run_json(command, changes=None):
    done = subprocess.run(
        command, stdout=subprocess.PIPE, stderr=subprocess.PIPE, check=False, env={**os.environ, **(changes or {})}
    )
    if done.returncode != 0:
        sys.exit(f"{command[0]} ended with {done.returncode}: {done.stderr.decode(errors='replace')[-500:]}")
    return json.loads(done.stdout)


def llama_bench(options, model, *arguments):
    """The tokens per second of the best repetition."""
    device = ["-ngl", "99"] if options.gpu else ["-ngl", "0", "-dev", "none", "-t", str(options.threads)]
    changes = {"LD_LIBRARY_PATH": os.path.dirname(os.path.abspath(options.llama_bench))}
    if options.command == "read":
        for name in ("COOPMAT", "COOPMAT2", "INTEGER_DOT_PRODUCT"):
            changes[f"GGML_VK_DISABLE_{name}"] = "1"
    command = [options.llama_bench, "-m", model, "-o", "json", "-r", str(REPETITIONS), *device, *arguments]
    return max(run_json(command, changes)[0]["samples_ts"])


def against_llama(options):
    reads, writes = ("0", str(WRITTEN)) if options.command == "write" else (str(options.tokens), "0")
    reference = ["-p", reads, "-n", writes]
    if options.command == "embed":
        # One text at a time, or the batch would be one long text.
        reference += ["-embd", "1", "-b", reads, "-ub", reads]
    own = [options.darklm, "bench", options.model, options.texts, "--rounds", str(REPETITIONS)]
    own += ["--require-gpu"] if options.gpu else ["--threads", str(options.threads)]
    if options.command != "embed":
        own += ["--max-tokens", str(WRITTEN)]
    key = {"read": "promptTokensPerSecond", "write": "answerTokensPerSecond", "embed": "tokensPerSecond"}[options.command]
    rounds = []
    for _ in range(options.rounds):
        load = round(os.getloadavg()[0], 1)
        theirs = llama_bench(options, options.reference or options.model, *reference)
        measured = run_json(own)
        ours = max(result[key] for result in measured["rounds"])
        rounds.append(
            {
                "load": load,
                "llama.cpp": round(theirs, 1),
                "darklm": ours,
                "ratio": round(ours / theirs, 2),
                "tokens": measured["tokens"] if options.command == "embed" else measured["rounds"][0]["promptTokens"],
                "loadSeconds": measured["loadSeconds"],
            }
        )
    return {"device": measured["device"], "rounds": rounds, "worst": min(result["ratio"] for result in rounds)}


def contains(text, term):
    return re.search(rf"(?<!\w){re.escape(term)}", text, re.IGNORECASE) is not None


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("command", choices=["speed", "quality", "terms", "read", "write", "embed"])
    parser.add_argument("model")
    parser.add_argument("texts")
    parser.add_argument("--darklm", required=True)
    parser.add_argument("--threads", type=int, default=4)
    parser.add_argument("--rounds", type=int, default=5)
    parser.add_argument("--rows", type=int, default=500)
    order = parser.add_mutually_exclusive_group()
    order.add_argument("--given", dest="order", action="store_const", const="givenOrder")
    order.add_argument("--sorted", dest="order", action="store_const", const="sorted")
    parser.add_argument("--llama-bench")
    parser.add_argument("--reference")
    parser.add_argument("--tokens", type=int)
    parser.add_argument("--gpu", action="store_true")
    options = parser.parse_args()

    if options.command in ("read", "write", "embed"):
        needed = ["llama_bench"] + ["tokens"] * (options.command != "write") + ["reference"] * (options.command == "embed")
        for name in needed:
            if getattr(options, name) is None:
                parser.error(f"{options.command} needs --{name.replace('_', '-')}")
        print(json.dumps(against_llama(options), indent=2))
        return

    for package, version in PACKAGES.items():
        installed = importlib.metadata.version(package)
        if installed != version:
            sys.exit(f"{package} is {installed}; the reference is {version}")
    pairs = read_pairs(options.texts)
    if options.command == "terms":
        result = terms(options, pairs)
    else:
        result = (speed if options.command == "speed" else quality)(options, draw_rows(pairs, options.rows))
    print(json.dumps(result, indent=2, ensure_ascii=False))


if __name__ == "__main__":
    main()
