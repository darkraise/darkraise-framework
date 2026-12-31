#!/usr/bin/env python3
"""Writes tests/assets/verification/conformance/inference: tiny models with what a reference engine makes of them.

golden.py [--out <folder>] [--check] [family...]

--check writes into a temporary folder and compares every byte with the committed files. The packages are pinned by
PACKAGES; torch comes from https://download.pytorch.org/whl/cpu. The reference runs in each of the instruction sets of
ISAS, so the processor needs AVX-512. Two runs on one machine give equal files.

The models are trained here for some seconds, from random numbers, and the only text they and the cases have is
neutral.json, which was written for this corpus.
"""

import argparse
import concurrent.futures
import contextlib
import hashlib
import importlib.metadata
import io
import json
import multiprocessing
import os
import pickle
import re
import shutil
import struct
import sys
import tempfile

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
CORPUS = os.path.join(ROOT, "tests", "assets", "verification", "conformance", "inference")
PACKAGES = {"ctranslate2": "4.9.5", "numpy": "2.6.0", "sentencepiece": "0.2.3", "torch": "2.16.0+cpu", "transformers": "5.27.1"}
REFERENCE_ISA = "AVX2"
ISAS = [REFERENCE_ISA, "AVX512", "AVX", "GENERIC"]
NOISE_COPIES = 8
LOGITS_TOLERANCE = 1e-4

# A reference value is only stored when rounding noise moves it by less than this, and a negative control only when the
# changed term moves it by more than that.
STABLE = 2e-5
VISIBLE = 2e-3


class Floats:
    """A file of little-endian float32 matrices. A place in it is what the JSON files hold."""

    def __init__(self):
        self.data = bytearray()

    def add(self, matrix):
        import numpy as np

        matrix = np.ascontiguousarray(matrix, dtype="<f4")
        rows, columns = matrix.shape
        place = {"offset": len(self.data), "rows": rows, "columns": columns}
        self.data += matrix.tobytes()
        return place


def number(value):
    """The shortest decimal that gives the same float32."""
    import numpy as np

    return float(str(np.float32(value)))


def write_json(path, value, **options):
    with open(path, "w", encoding="utf-8", newline="\n") as file:
        json.dump(value, file, ensure_ascii=False, **options)
        file.write("\n")


def write_bytes(path, data):
    with open(path, "wb") as file:
        file.write(data)


# ---- model.bin of CTranslate2

CT2_TYPES = ["<f4", "<i1", "<i2", "<i4", "<f2"]


def read_ct2(path):
    """The variables and the aliases of a model.bin."""
    import numpy as np

    with open(path, "rb") as file:
        data = file.read()
    position = 0

    def take(form):
        nonlocal position
        values = struct.unpack_from("<" + form, data, position)
        position += struct.calcsize("<" + form)
        return values[0] if len(values) == 1 else values

    def text():
        nonlocal position
        length = take("H")
        value = data[position : position + length - 1].decode()
        position += length
        return value

    header = (take("I"), text(), take("I"))
    if header != (6, "TransformerSpec", 7):
        raise SystemExit(f"{path} is {header}")
    variables = {}
    for _ in range(take("I")):
        name = text()
        shape = [take("I") for _ in range(take("B"))]
        kind, size = take("B"), take("I")
        dtype = np.dtype(CT2_TYPES[kind])
        variables[name] = np.frombuffer(data, dtype, size // dtype.itemsize, position).reshape(shape).copy()
        position += size
    aliases = [(text(), text()) for _ in range(take("I"))]
    if position != len(data):
        raise SystemExit(f"{path} has {len(data) - position} bytes left over")
    return variables, aliases


def write_ct2(path, variables, aliases):
    def text(value):
        data = value.encode() + b"\0"
        return struct.pack("<H", len(data)) + data

    out = bytearray(struct.pack("<I", 6) + text("TransformerSpec") + struct.pack("<II", 7, len(variables)))
    for name, value in variables.items():
        out += text(name) + struct.pack(f"<B{value.ndim}I", value.ndim, *value.shape)
        out += struct.pack("<BI", CT2_TYPES.index(value.dtype.str.replace("|", "<")), value.nbytes) + value.tobytes()
    out += struct.pack("<I", len(aliases))
    for alias, name in aliases:
        out += text(alias) + text(name)
    write_bytes(path, out)


def changed_copy(folder, target, change):
    """Copies a converted model and lets a function change its variables."""
    shutil.copytree(folder, target)
    variables, aliases = read_ct2(os.path.join(folder, "model.bin"))
    change(variables)
    write_ct2(os.path.join(target, "model.bin"), variables, aliases)
    return target


# ---- running CTranslate2. The instruction set is read once in a process, so each has a process of its own.


def use_isa(isa):
    os.environ["CT2_FORCE_CPU_ISA"] = isa


def translator(folder):
    import ctranslate2

    return ctranslate2.Translator(folder, device="cpu", inter_threads=1, intra_threads=1)


def forced_logits(folder, jobs):
    """The logits of every step while the decoder is given the target of each job; no token is banned."""
    import numpy as np

    with open(os.path.join(folder, "shared_vocabulary.json"), encoding="utf-8") as file:
        tokens = json.load(file)
    model = translator(folder)
    results = []
    for source, target in jobs:
        result = model.translate_batch(
            [[tokens[i] for i in source]],
            target_prefix=[[tokens[i] for i in target]],
            beam_size=1,
            min_decoding_length=0,
            max_decoding_length=len(target) + 1,
            return_logits_vocab=True,
        )[0]
        rows = np.stack([np.asarray(row, dtype=np.float32) for row in result.logits[0]])
        if rows.shape != (len(target) + 1, len(tokens)):
            raise SystemExit(f"{folder}: logits of shape {rows.shape} for {len(target)} target tokens")
        results.append(rows)
    return results


def search(folder, jobs):
    """The hypotheses of each job, best first, as ids with a score."""
    with open(os.path.join(folder, "shared_vocabulary.json"), encoding="utf-8") as file:
        tokens = json.load(file)
    ids = {token: i for i, token in enumerate(tokens)}
    model = translator(folder)
    results = []
    for source, beams, limit, banned in jobs:
        result = model.translate_batch(
            [[tokens[i] for i in source]],
            beam_size=beams,
            num_hypotheses=beams,
            max_decoding_length=limit,
            return_scores=True,
            return_end_token=True,
            suppress_sequences=[[tokens[i]] for i in banned] or None,
        )[0]
        results.append([([ids[t] for t in h], number(s)) for h, s in zip(result.hypotheses, result.scores)])
    return results


@contextlib.contextmanager
def reference_processes():
    context = multiprocessing.get_context("spawn")
    with contextlib.ExitStack() as stack:
        yield {
            isa: stack.enter_context(
                concurrent.futures.ProcessPoolExecutor(1, mp_context=context, initializer=use_isa, initargs=(isa,))
            )
            for isa in ISAS
        }


def distance(actual, expected):
    """The largest difference of a row, relative to the largest value of the row."""
    import numpy as np

    return float((np.abs(actual - expected).max(axis=1) / np.abs(expected).max(axis=1)).max())


# ---- PyTorch's older container, which has five pickles before the raw data


def write_legacy_torch(path, state):
    """What torch.save(..., _use_new_zipfile_serialization=False) writes, with counted instead of address-like storage names."""
    import torch

    storages = {}

    class Pickler(pickle.Pickler):
        def persistent_id(self, value):
            if not isinstance(value, torch.storage.TypedStorage):
                return None
            key = storages.setdefault(value._untyped_storage._cdata, (str(len(storages)), value))[0]
            return ("storage", getattr(torch, value._pickle_storage_type()), key, "cpu", value._size(), None)

    out = io.BytesIO()
    pickle.dump(0x1950A86A20F9469CFC6C, out, protocol=2)
    pickle.dump(1001, out, protocol=2)
    sizes = {"short": 2, "int": 4, "long": 4}
    pickle.dump({"protocol_version": 1001, "little_endian": True, "type_sizes": sizes}, out, protocol=2)
    Pickler(out, protocol=2).dump(state)
    pickle.dump([key for key, _ in storages.values()], out, protocol=2)
    for _, storage in storages.values():
        out.write(struct.pack("<Q", storage._size()))
        out.write(bytes(storage._untyped_storage))
    write_bytes(path, out.getvalue())


# ---- Marian

MARIAN_MARKERS = [f"⦃{kind}{i}⦄" for kind in "TV" for i in range(4)] + ["⦃#ui⦄", "⦃#dialog⦄"]
MARIAN_MODELS = {
    # Like opus-mt: the pad token is the last one, and the converter takes it out.
    "base": {
        "seed": 11,
        "width": 48,
        "heads": 4,
        "ffn": 88,
        "encoderLayers": 2,
        "decoderLayers": 2,
        "activation": "relu",
        "positions": 128,
        "added": [],
        "container": "legacy",
    },
    # Like a model trained further with tokens of its own: they follow the pad token, which stays in the output.
    "markers": {
        "seed": 12,
        "width": 40,
        "heads": 2,
        "ffn": 72,
        "encoderLayers": 3,
        "decoderLayers": 2,
        "activation": "swish",
        "positions": 128,
        "added": MARIAN_MARKERS,
        "container": "zip",
    },
}
MARIAN_TRAINING_STEPS = 400
MARIAN_PAD_BIAS = 9.0
MARIAN_CONTROL_ROWS = 3
MARIAN_FORCED_TOKENS = 16
MARIAN_LOGITS_OF_A_GROUP = 2
MARIAN_SEARCHES = (30, 72)


def train_sentencepiece(lines, size):
    import sentencepiece

    model = io.BytesIO()
    sentencepiece.SentencePieceTrainer.train(
        sentence_iterator=iter(lines),
        model_writer=model,
        vocab_size=size,
        model_type="unigram",
        character_coverage=1.0,
        normalization_rule_name="nmt_nfkc",
        num_threads=1,
        minloglevel=2,
    )
    return model.getvalue()


class MarianTokenizer:
    """The two SentencePiece models, the vocabulary they share, and the words that a model may write."""

    def __init__(self, folder, neutral):
        import sentencepiece

        os.makedirs(folder)
        self.processors = {}
        for name, lines, size in (("source", neutral["russian"], 320), ("target", neutral["english"], 240)):
            data = train_sentencepiece(lines, size)
            write_bytes(os.path.join(folder, f"{name}.spm"), data)
            self.processors[name] = sentencepiece.SentencePieceProcessor(model_proto=data)

        # The first three pieces are <unk>, <s> and </s>.
        pieces = {name: [p.id_to_piece(i) for i in range(3, len(p))] for name, p in self.processors.items()}
        # As in the published models, a few pieces of the source have no word in the vocabulary.
        absent = {piece for piece in pieces["source"][60::120] if piece not in pieces["target"]}
        words = sorted((set(pieces["source"]) | set(pieces["target"])) - absent)
        self.vocabulary = {word: i for i, word in enumerate(["</s>", "<unk>", *words, "<pad>"])}
        self.end, self.unknown, self.pad = 0, 1, self.vocabulary["<pad>"]
        self.target_words = {self.vocabulary[piece] for piece in pieces["target"]}
        write_json(os.path.join(folder, "vocab.json"), self.vocabulary, indent=0)
        write_json(os.path.join(folder, "tokenizer_config.json"), {"source_lang": "ru", "target_lang": "en"})

    def ids(self, name, text):
        processor = self.processors[name]
        return [self.vocabulary.get(processor.id_to_piece(piece), self.unknown) for piece in processor.encode(text)]

    def ids_with_markers(self, name, text):
        """The ids with the end token. A marker is one token, and the text between two markers is read alone."""
        ids = []
        for part in re.split("(⦃[^⦄]*⦄)", text):
            if part in MARIAN_MARKERS:
                ids.append(len(self.vocabulary) + MARIAN_MARKERS.index(part))
            else:
                ids += self.ids(name, part)
        return [*ids, self.end]

    def cases(self, neutral):
        for group, lines in neutral.items():
            for index, line in enumerate(lines):
                case = {"group": group, "line": index}
                for name, processor in self.processors.items():
                    pieces = processor.encode(line)
                    case[name] = {
                        "normalized": processor.normalize(line),
                        "pieces": pieces,
                        "ids": self.ids(name, line),
                        "decoded": processor.decode(pieces),
                    }
                yield case


def with_markers(random, *texts):
    """Puts the same markers at about the same place of each text."""
    kinds = random.choice(["T", "V"], random.integers(1, 4))
    markers = [f"⦃{kind}{list(kinds[:i]).count(kind)}⦄" for i, kind in enumerate(kinds)]
    places = sorted(random.random(len(markers)))
    results = []
    for text in texts:
        words = text.split(" ")
        for marker, place in reversed(list(zip(markers, places))):
            words.insert(round(place * len(words)), marker)
        results.append(" ".join(words))
    return results


def marian_config(shape, size, pad):
    return {
        "activation_function": shape["activation"],
        "architectures": ["MarianMTModel"],
        "bad_words_ids": [[pad]],
        "bos_token_id": 0,
        "d_model": shape["width"],
        "decoder_attention_heads": shape["heads"],
        "decoder_ffn_dim": shape["ffn"],
        "decoder_layers": shape["decoderLayers"],
        "decoder_start_token_id": pad,
        "decoder_vocab_size": size,
        "encoder_attention_heads": shape["heads"],
        "encoder_ffn_dim": shape["ffn"],
        "encoder_layers": shape["encoderLayers"],
        "eos_token_id": 0,
        "forced_eos_token_id": 0,
        "is_encoder_decoder": True,
        "max_position_embeddings": shape["positions"],
        "model_type": "marian",
        "normalize_before": False,
        "normalize_embedding": False,
        "num_hidden_layers": shape["encoderLayers"],
        "pad_token_id": pad,
        "scale_embedding": True,
        "share_encoder_decoder_embeddings": True,
        "static_position_embeddings": True,
        "vocab_size": size,
    }


def train_marian(config, seed, pairs):
    """Trains a model for some seconds on the pairs. Random weights alone repeat one token and never write the end token."""
    import torch
    import transformers

    torch.set_num_threads(1)
    torch.use_deterministic_algorithms(True)
    torch.manual_seed(seed)
    pad = config["pad_token_id"]
    model = transformers.MarianMTModel(transformers.MarianConfig(**config, attn_implementation="eager", dropout=0.0))
    with torch.no_grad():
        model.final_logits_bias.normal_(0.0, 0.7)
        # The first layer is not trained and leaves values so small that the epsilon of the next norm is felt.
        norm = model.model.encoder.layers[0].self_attn_layer_norm
        norm.weight.uniform_(0.002, 0.005)
        norm.bias.normal_(0.0, 0.001)
    for parameter in model.model.encoder.layers[0].parameters():
        parameter.requires_grad_(False)

    def padded(rows, value):
        width = max(map(len, rows))
        return torch.tensor([[*row, *[value] * (width - len(row))] for row in rows])

    sources = padded([source for source, _ in pairs], pad)
    targets = padded([target for _, target in pairs], -100)
    optimizer = torch.optim.Adam([p for p in model.parameters() if p.requires_grad])
    for step in range(MARIAN_TRAINING_STEPS):
        for group in optimizer.param_groups:
            group["lr"] = 5e-3 * min(1.0, (step + 1) / 50) * (1 - step / MARIAN_TRAINING_STEPS)
        loss = model(input_ids=sources, attention_mask=(sources != pad).long(), labels=targets).loss
        optimizer.zero_grad()
        loss.backward()
        optimizer.step()
        # The decoder starts from this row, which is zero in every Marian model.
        with torch.no_grad():
            model.model.shared.weight[pad] = 0
    print(f"  trained to a loss of {loss.item():.3f}", flush=True)
    model.final_logits_bias[0, pad] = MARIAN_PAD_BIAS
    return model.state_dict()


def write_marian_model(folder, tokenizer_folder, shape, tokenizer, pairs):
    """Writes the three forms of a model. CTranslate2's converter reads the weights of the first and makes the other two."""
    import collections

    import ctranslate2
    import torch

    os.makedirs(folder)
    # The converter takes the last row for the pad token, so a model whose last token is another one needs a spare row.
    size = len(tokenizer.vocabulary) + len(shape["added"]) + (1 if shape["added"] else 0)
    config = marian_config(shape, size, tokenizer.pad)
    state = train_marian(config, shape["seed"], pairs)
    if shape["container"] == "zip":
        # Half floats and no position tables, as newer files have them. A tensor that two names share stays shared.
        halves = {value.data_ptr(): value.half() for value in state.values()}
        state = collections.OrderedDict((n, halves[v.data_ptr()]) for n, v in state.items() if "embed_positions" not in n)

    path = os.path.join(folder, "pytorch_model.bin")
    if shape["container"] == "zip":
        torch.save(state, path)
    else:
        write_legacy_torch(path, state)
    loaded = torch.load(path, weights_only=shape["container"] == "zip")
    if list(loaded) != list(state) or not all(torch.equal(loaded[name], state[name]) for name in state):
        raise SystemExit(f"{path} does not hold the tensors that were written")
    write_json(os.path.join(folder, "config.json"), config, indent=2)
    if shape["added"]:
        added = {token: len(tokenizer.vocabulary) + i for i, token in enumerate(shape["added"])}
        write_json(os.path.join(folder, "added_tokens.json"), added, indent=2)

    with tempfile.TemporaryDirectory() as work:
        whole = os.path.join(work, "model")
        shutil.copytree(folder, whole)
        shutil.copytree(tokenizer_folder, whole, dirs_exist_ok=True)
        # transformers no longer reads the older container.
        torch.save({name: value.float() for name, value in state.items()}, os.path.join(whole, "pytorch_model.bin"))
        for form in ("float32", "int8"):
            ctranslate2.converters.TransformersConverter(whole).convert(os.path.join(folder, form), quantization=form)


def check_marian_forms(folder, tokenizer):
    """The rows of the output. The int8 rows must follow from the floats by the rule that the engine has for its own rows."""
    import numpy as np

    floats, aliases = read_ct2(os.path.join(folder, "float32", "model.bin"))
    integers, other = read_ct2(os.path.join(folder, "int8", "model.bin"))
    if aliases != other:
        raise SystemExit(f"{folder}: the forms have other aliases")
    for name, value in floats.items():
        if name + "_scale" in integers:
            largest = np.abs(value).max(axis=1)
            scale = np.float32(127) / np.where(largest == 0, np.float32(127), largest)
            equal = np.array_equal(integers[name + "_scale"], scale)
            equal = equal and np.array_equal(integers[name], np.rint(value * scale[:, None]).astype(np.int8))
        else:
            equal = np.array_equal(integers[name], value)
        if not equal:
            raise SystemExit(f"{folder}: {name} differs between the forms")
    with open(os.path.join(folder, "float32", "shared_vocabulary.json"), encoding="utf-8") as file:
        words = json.load(file)
    if any(words[i] != word for word, i in tokenizer.vocabulary.items() if i < len(words)):
        raise SystemExit(f"{folder}: the converter changed the order of the vocabulary")
    return len(words)


def add_noise(folder, target, seed):
    """Copies a converted model and changes the last bits of its floats, to find results that hang on rounding."""
    import numpy as np

    random = np.random.Generator(np.random.PCG64(seed))

    def change(variables):
        for name, value in variables.items():
            if value.dtype == np.float32 and value.ndim > 0:
                variables[name] = (value * (1 + random.uniform(-2e-7, 2e-7, value.shape))).astype("<f4")

    changed_copy(folder, target, change)


def marian_hidden(folder, jobs):
    """The rows after the embedding and after each layer, by transformers, with its logits."""
    import torch
    import transformers

    config = transformers.AutoConfig.from_pretrained(folder)
    state = torch.load(os.path.join(folder, "pytorch_model.bin"), weights_only=False)
    options = {"dtype": torch.float32, "attn_implementation": "eager"}
    model = transformers.MarianMTModel.from_pretrained(None, config=config, state_dict=state, **options).eval()
    results = []
    for source, target in jobs:
        with torch.no_grad():
            out = model(
                input_ids=torch.tensor([source]),
                decoder_input_ids=torch.tensor([[config.pad_token_id, *target]]),
                output_hidden_states=True,
            )
        encoder, decoder = ([rows[0].numpy() for rows in side] for side in (out.encoder_hidden_states, out.decoder_hidden_states))
        results.append((encoder, decoder, out.logits[0].numpy()))
    return results


def marian_controls(folder, work, shape):
    """Copies of a model, each with one special term left out or taken in the usual wrong way."""
    import numpy as np

    def attribute(suffix, value):
        def change(variables):
            names = [name for name in variables if name.endswith("/" + suffix)]
            if not names:
                raise SystemExit(f"no variable ends in {suffix}")
            for name in names:
                variables[name] = np.array(value, dtype=variables[name].dtype)

        return change

    def table(function):
        def change(variables):
            for name in [name for name in variables if name.endswith("position_encodings/encodings")]:
                variables[name] = function(variables[name])

        return change

    def interleave(value):
        half = value.shape[1] // 2
        return np.stack([value[:, :half], value[:, half:]], axis=2).reshape(value.shape)

    def no_bias(variables):
        variables["decoder/projection/bias"] = np.zeros_like(variables["decoder/projection/bias"])

    changes = {
        "positions-left-out": table(np.zeros_like),
        "positions-interleaved": table(interleave),
        "embedding-not-scaled": attribute("scale_embeddings", 1.0),
        "start-from-end-token": attribute("start_from_zero_embedding", 0),
        "output-bias-left-out": no_bias,
        "other-activation": attribute("activation", 2 if shape["activation"] == "relu" else 0),
        "norm-before": attribute("pre_norm", 1),
        "other-head-count": attribute("num_heads", shape["heads"] // 2),
    }
    for term, change in changes.items():
        yield term, changed_copy(folder, os.path.join(work, term), change)

    target = os.path.join(work, "epsilon-1e-6")
    shutil.copytree(folder, target)
    path = os.path.join(target, "config.json")
    with open(path, encoding="utf-8") as file:
        config = json.load(file)
    write_json(path, {**config, "layer_norm_epsilon": 1e-6})
    yield "epsilon-1e-6", target


def marian_texts(shape, neutral):
    """Texts to train with, and texts to translate in three groups."""
    import numpy as np

    pairs = list(zip(neutral["russian"], neutral["english"]))
    unseen = neutral["russian"][len(pairs) :]
    groups = {
        "trained": [source for source, _ in pairs[::2]],
        "unseen": unseen[::4],
        "long": [" ".join(unseen[i : i + 3]) for i in range(0, 24, 4)],
    }
    if shape["added"]:
        random = np.random.Generator(np.random.PCG64(shape["seed"]))
        pairs += [with_markers(random, *pair) for _ in range(2) for pair in pairs]
        groups = {name: [with_markers(random, text)[0] for text in texts] for name, texts in groups.items()}
        groups["unseen"][0] = "⦃#ui⦄ " + groups["unseen"][0]
    return pairs, groups


def write_marian(folder, neutral):
    floats = Floats()
    tokenizer_folder = os.path.join(folder, "tokenizer")
    tokenizer = MarianTokenizer(tokenizer_folder, neutral)
    models = []
    with tempfile.TemporaryDirectory() as work, reference_processes() as processes:
        for name, shape in MARIAN_MODELS.items():
            print(f"marian, {name}", flush=True)
            pairs, groups = marian_texts(shape, neutral)
            pairs = [(tokenizer.ids_with_markers("source", a), tokenizer.ids_with_markers("target", b)) for a, b in pairs]
            model_folder = os.path.join(folder, name)
            write_marian_model(model_folder, tokenizer_folder, shape, tokenizer, pairs)
            size = check_marian_forms(model_folder, tokenizer)
            added = list(range(len(tokenizer.vocabulary), size))
            writable = {tokenizer.end, *tokenizer.target_words, *added}
            banned = {tokenizer.unknown, tokenizer.pad} & set(range(size))
            entry = {
                "id": name,
                "outputSize": size,
                "end": tokenizer.end,
                "unknown": tokenizer.unknown,
                "pad": tokenizer.pad,
                "added": added,
                "targetVocabulary": sorted(writable),
                "forms": [],
            }
            models.append(entry)
            for form in ("float32", "int8"):
                print(f" {form}", flush=True)
                original = os.path.join(model_folder, form)
                form_work = os.path.join(work, f"{name}-{form}")
                reference = Reference(processes, original, form_work)
                bans = {"whole": sorted(banned), "target": sorted(banned | (set(range(size)) - writable))}
                sources = [(group, text, tokenizer.ids_with_markers("source", text)) for group in groups for text in groups[group]]
                entry["forms"].append({
                    "form": form,
                    **marian_searches(reference, sources, bans, shape["positions"]),
                    **marian_logits(reference, model_folder, sources, bans["whole"], shape, form_work, floats, form == "float32"),
                })
                if form == "float32" and tokenizer.pad in banned:
                    entry["forms"][-1]["padNotBanned"] = marian_pad_control(reference, sources, tokenizer, shape["positions"])

    write_json(
        os.path.join(folder, "expected.json"),
        {"tokenizer": list(tokenizer.cases(neutral)), "models": models},
        separators=(",", ":"),
    )
    write_bytes(os.path.join(folder, "expected.f32"), floats.data)


class Reference:
    """Runs a model in the reference, and tells which results do not hang on rounding."""

    def __init__(self, processes, folder, work):
        self.processes, self.folder = processes, folder
        os.makedirs(work)
        self.noisy = [os.path.join(work, f"noise-{i}") for i in range(NOISE_COPIES)]
        for i, copy in enumerate(self.noisy):
            add_noise(folder, copy, i)

    def run(self, function, jobs, folder=None):
        return self.processes[REFERENCE_ISA].submit(function, folder or self.folder, jobs).result()

    def run_stable(self, function, jobs, near):
        """The result of each job, or None where another instruction set or a noisy copy gives another one."""
        tasks = [self.processes[isa].submit(function, self.folder, jobs) for isa in ISAS]
        tasks += [self.processes[ISAS[i % len(ISAS)]].submit(function, copy, jobs) for i, copy in enumerate(self.noisy)]
        first, *others = [task.result() for task in tasks]
        return [result if all(near(other[i], result) for other in others) else None for i, result in enumerate(first)]


def same_hypotheses(actual, expected):
    return [ids for ids, _ in actual] == [ids for ids, _ in expected] and all(
        abs(a - b) <= STABLE for (_, a), (_, b) in zip(actual, expected)
    )


def length_limit(source, positions):
    return min(2 * len(source) + 32, positions)


def marian_searches(reference, sources, bans, positions):
    variants = [(1, "whole", None), (4, "whole", None), (4, "target", None)]
    cases = [(source, variant) for source in sources for variant in variants]
    cases += [(source, (4, "whole", 5)) for source in sources[:4]]
    jobs = [(ids, beams, limit or length_limit(ids, positions), bans[words]) for (_, _, ids), (beams, words, limit) in cases]
    searches = []
    for ((group, text, ids), (beams, words, _)), job, result in zip(
        cases, jobs, reference.run_stable(search, jobs, same_hypotheses)
    ):
        if result is not None:
            hypotheses = [{"ids": hypothesis, "score": score} for hypothesis, score in result]
            case = {"group": group, "text": text, "source": ids, "beams": beams, "vocabulary": words, "limit": job[2]}
            searches.append({**case, "hypotheses": hypotheses})
    print(f"  {len(searches)} of {len(jobs)} searches are stable", flush=True)
    fewest, most = MARIAN_SEARCHES
    if len(searches) < fewest:
        raise SystemExit("too few searches do not hang on rounding")
    # Taken at equal steps, so that no group is cut off.
    return {"searches": [searches[i * len(searches) // most] for i in range(most)] if len(searches) > most else searches}


def marian_logits(reference, model_folder, sources, banned, shape, work, floats, with_floats):
    """The logits of forced targets; for the float form also the hidden rows and the logits without each special term."""
    greedy = reference.run(search, [(ids, 1, length_limit(ids, shape["positions"]), banned) for _, _, ids in sources])
    jobs = [(ids, [i for i in result[0][0] if i != 0][:MARIAN_FORCED_TOKENS]) for (_, _, ids), result in zip(sources, greedy)]
    results = reference.run_stable(forced_logits, jobs, lambda actual, expected: distance(actual, expected) <= STABLE)
    chosen = []
    for group in dict.fromkeys(group for group, _, _ in sources):
        stable = [i for i, result in enumerate(results) if result is not None and sources[i][0] == group]
        if not stable:
            raise SystemExit(f"no logits of the group {group} are free of rounding")
        chosen += stable[:MARIAN_LOGITS_OF_A_GROUP]
    print(f"  {sum(r is not None for r in results)} of {len(results)} logits are stable", flush=True)

    jobs = [jobs[i] for i in chosen]
    logits = [results[i] for i in chosen]
    cases = [{"source": s, "target": t, "logits": floats.add(rows)} for (s, t), rows in zip(jobs, logits)]
    if not with_floats:
        return {"logits": cases}

    for case, rows, (encoder, decoder, other) in zip(cases, logits, marian_hidden(model_folder, jobs)):
        if distance(other[:, : rows.shape[1]], rows) > STABLE:
            raise SystemExit("transformers and CTranslate2 disagree")
        case["encoder"] = [floats.add(layer) for layer in encoder]
        case["decoder"] = [floats.add(layer) for layer in decoder]

    source, target = jobs[0][0], jobs[0][1][: MARIAN_CONTROL_ROWS - 1]
    controls = []
    for term, folder in marian_controls(reference.folder, work, shape):
        rows = reference.run(forced_logits, [(source, target)], folder)[0]
        changed = distance(rows, logits[0][: len(rows)])
        print(f"  {term} moves the logits by {changed:.4f}", flush=True)
        if changed < VISIBLE:
            raise SystemExit("the changed term is not visible")
        controls.append({"term": term, "source": source, "target": target, "logits": floats.add(rows)})
    return {"logits": cases, "controls": controls}


def marian_pad_control(reference, sources, tokenizer, positions):
    """Searches that end in other ids when the pad token is allowed."""
    results = []
    for bans in ([tokenizer.unknown, tokenizer.pad], [tokenizer.unknown]):
        results.append(reference.run(search, [(ids, 4, length_limit(ids, positions), bans) for _, _, ids in sources]))
    changed = [i for i, (right, wrong) in enumerate(zip(*results)) if right[0][0] != wrong[0][0]]
    print(f"  the pad token changes {len(changed)} of {len(sources)} searches", flush=True)
    if not changed:
        raise SystemExit("the ban on the pad token is not visible")
    return [
        {"source": sources[i][2], "beams": 4, "limit": length_limit(sources[i][2], positions), "ids": results[1][i][0][0]}
        for i in changed[:3]
    ]


# ---- the corpus

FAMILIES = {"marian": write_marian}


def write_family(name, out):
    with open(os.path.join(CORPUS, "neutral.json"), encoding="utf-8") as file:
        neutral = json.load(file)
    folder = os.path.join(out, "cases", name)
    shutil.rmtree(folder, ignore_errors=True)
    os.makedirs(folder)
    FAMILIES[name](folder, neutral)

    files = []
    for parent, _, names in os.walk(folder):
        for file_name in names:
            path = os.path.join(parent, file_name)
            with open(path, "rb") as file:
                digest = hashlib.file_digest(file, "sha256").hexdigest()
            relative = os.path.relpath(path, out).replace(os.sep, "/")
            files.append({"path": relative, "bytes": os.path.getsize(path), "sha256": digest})
    files.sort(key=lambda entry: entry["path"])
    print(f"{name}: {len(files)} files, {sum(entry['bytes'] for entry in files)} bytes")

    path = os.path.join(out, "cases.json")
    index = {"schemaVersion": 1, "families": {}}
    if os.path.exists(path):
        with open(path, encoding="utf-8") as file:
            index = json.load(file)
    index["families"][name] = {
        "packages": PACKAGES,
        "logitsTolerance": LOGITS_TOLERANCE,
        "expected": f"cases/{name}/expected.json",
        "floats": f"cases/{name}/expected.f32",
        "files": files,
    }
    index["families"] = dict(sorted(index["families"].items()))
    write_json(path, index, indent=2)


def compare(name, out):
    """The committed files of a family that a new run does not give again."""
    entries = []
    for folder in (CORPUS, out):
        with open(os.path.join(folder, "cases.json"), encoding="utf-8") as file:
            entries.append(json.load(file)["families"].get(name, {"files": []}))
    committed, fresh = ({entry["path"]: entry["sha256"] for entry in family.pop("files")} for family in entries)
    changed = [path for path in sorted(committed.keys() | fresh.keys()) if committed.get(path) != fresh.get(path)]
    if entries[0] != entries[1]:
        changed.append("cases.json")
    for path, digest in committed.items():
        file_path = os.path.join(CORPUS, *path.split("/"))
        with open(file_path, "rb") as file:
            if hashlib.file_digest(file, "sha256").hexdigest() != digest and path not in changed:
                changed.append(path)
    return changed


def require_packages():
    for package, version in PACKAGES.items():
        try:
            installed = importlib.metadata.version(package)
        except importlib.metadata.PackageNotFoundError:
            installed = "not installed"
        if installed != version:
            raise SystemExit(f"golden.py needs {package}=={version}, which is {installed} here")


def main(argv):
    parser = argparse.ArgumentParser(prog="golden.py")
    parser.add_argument("families", nargs="*", metavar="family", help=", ".join(FAMILIES))
    parser.add_argument("--out", default=CORPUS)
    parser.add_argument("--check", action="store_true")
    args = parser.parse_args(argv)
    for name in args.families:
        if name not in FAMILIES:
            parser.error(f"unknown family {name}")
    require_packages()
    # Nothing here may look for a model on the network.
    os.environ.update(HF_HUB_OFFLINE="1", HF_HUB_DISABLE_PROGRESS_BARS="1", TRANSFORMERS_VERBOSITY="error")

    families = args.families or list(FAMILIES)
    if not args.check:
        for name in families:
            write_family(name, args.out)
        return 0
    with tempfile.TemporaryDirectory() as out:
        for name in families:
            write_family(name, out)
        changed = [path for name in families for path in compare(name, out)]
    for path in changed:
        print(f"{path} differs from the committed file")
    return 1 if changed else 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
