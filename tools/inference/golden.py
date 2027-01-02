#!/usr/bin/env python3
"""Writes tests/assets/verification/conformance/inference: tiny models with what a reference engine makes of them.

golden.py [--out <folder>] [--check] [family...]

--check writes into a temporary folder and compares every byte with the committed files. The packages are pinned by
PACKAGES; torch comes from https://download.pytorch.org/whl/cpu. The reference of the translators runs in each of the
instruction sets of ISAS, so the processor needs AVX-512. Two runs on one machine give equal files.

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
PACKAGES = {
    "decoders": {
        "gguf": "0.19.0",
        "numpy": "2.6.0",
        "safetensors": "0.8.0",
        "torch": "2.16.0+cpu",
        "transformers": "5.27.1",
    },
    "embedders": {
        "gguf": "0.19.0",
        "numpy": "2.6.0",
        "safetensors": "0.8.0",
        "sentence-transformers": "6.3.0",
        "sentencepiece": "0.2.3",
        "tokenizers": "0.23.3",
        "torch": "2.16.0+cpu",
        "transformers": "5.27.1",
    },
    "marian": {"ctranslate2": "4.9.5", "numpy": "2.6.0", "sentencepiece": "0.2.3", "torch": "2.16.0+cpu", "transformers": "5.27.1"},
    "encoders": {
        "numpy": "2.6.0",
        "onnx": "1.24.0",
        "onnxruntime": "1.32.0",
        "safetensors": "0.8.0",
        "sentencepiece": "0.2.3",
        "tokenizers": "0.23.3",
        "torch": "2.16.0+cpu",
        "transformers": "5.27.1",
    },
}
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


# ---- models that label words and texts, and one that corrects

ENCODER_SHAPE = {
    "hidden_size": 32,
    "num_hidden_layers": 2,
    "num_attention_heads": 4,
    "intermediate_size": 64,
    "hidden_dropout_prob": 0.0,
    "attention_probs_dropout_prob": 0.0,
}
ENCODER_WORDS = re.compile(r"\w+(?:'\w+)?|[^\w\s]")
WORD_LABELS = ["O", "B-PER", "I-PER", "B-LOC", "I-LOC"]
TEXT_LABELS = ["calm", "angry", "glad"]
EDIT_LABELS = [
    "$KEEP",
    "$DELETE",
    "@@UNKNOWN@@",
    "$MERGE_SPACE",
    "$APPEND_,",
    "$TRANSFORM_CASE_CAPITAL",
    "$TRANSFORM_VERB_sg_pl",
    "$TRANSFORM_SUF_ый_ой",
    "$TRANSFORM_SWAP_1_тся_ться",
]
EDIT_TRAINING_STEPS = 300
EDIT_CASES_OF_A_LABEL = 2


def wordpiece_tokenizer(lines, size):
    """A tokenizer.json as that of a cased BERT, with every character of the lines and their most frequent words."""
    import collections

    import tokenizers

    characters = sorted({c for line in lines for c in line if not c.isspace()})
    words = collections.Counter(w for line in lines for w in re.findall(r"\w+", line) if len(w) > 1)
    vocabulary = ["[PAD]", "[UNK]", "[CLS]", "[SEP]", "[MASK]", *characters, *("##" + c for c in characters if c.isalnum())]
    vocabulary += [word for word, _ in sorted(words.items(), key=lambda entry: (-entry[1], entry[0]))][: size - len(vocabulary)]
    ids = {piece: i for i, piece in enumerate(vocabulary)}
    tokenizer = tokenizers.Tokenizer(tokenizers.models.WordPiece(ids, unk_token="[UNK]"))
    tokenizer.normalizer = tokenizers.normalizers.BertNormalizer(lowercase=False)
    tokenizer.pre_tokenizer = tokenizers.pre_tokenizers.BertPreTokenizer()
    tokenizer.post_processor = tokenizers.processors.TemplateProcessing(
        single="[CLS] $A [SEP]", special_tokens=[("[CLS]", ids["[CLS]"]), ("[SEP]", ids["[SEP]"])]
    )
    tokenizer.decoder = tokenizers.decoders.WordPiece()
    tokenizer.add_special_tokens(vocabulary[:5])
    return tokenizer


def unigram_tokenizer(lines, size):
    """A tokenizer.json as that of XLM-RoBERTa, but without its table of characters, which has 300 KB."""
    import tokenizers
    from sentencepiece import sentencepiece_model_pb2

    trained = sentencepiece_model_pb2.ModelProto.FromString(train_sentencepiece(lines, size))
    pieces = [("<s>", 0.0), ("<pad>", 0.0), ("</s>", 0.0), ("<unk>", 0.0)]
    pieces += [(piece.piece, number(piece.score)) for piece in trained.pieces[3:]] + [("<mask>", 0.0)]
    tokenizer = tokenizers.Tokenizer(tokenizers.models.Unigram(pieces, unk_id=3, byte_fallback=False))
    tokenizer.pre_tokenizer = tokenizers.pre_tokenizers.Sequence(
        [tokenizers.pre_tokenizers.WhitespaceSplit(), tokenizers.pre_tokenizers.Metaspace()]
    )
    tokenizer.post_processor = tokenizers.processors.TemplateProcessing(
        single="<s> $A </s>", special_tokens=[("<s>", 0), ("</s>", 2)]
    )
    tokenizer.decoder = tokenizers.decoders.Metaspace()
    tokenizer.add_special_tokens([pieces[i][0] for i in (0, 1, 2, 3, -1)])
    return tokenizer


def start_torch(seed):
    import torch

    torch.set_num_threads(1)
    torch.use_deterministic_algorithms(True)
    torch.manual_seed(seed)
    return torch


def scatter(model):
    """Random weights as they are made leave every term of the network too small to be seen in the logits."""
    import torch

    with torch.no_grad():
        for name, parameter in model.named_parameters():
            if "LayerNorm.weight" in name:
                parameter.uniform_(0.6, 1.4)
            elif name.endswith("bias"):
                parameter.normal_(0.0, 0.3)
            else:
                parameter.normal_(0.0, 0.5 if "embeddings" in name else 0.35)
    return model.eval()


def encoder_logits(model, ids):
    """The logits of a text, which 64-bit numbers have to give as well."""
    import copy

    import torch

    with torch.no_grad():
        exact = copy.deepcopy(model).double()(torch.tensor([ids])).logits[0].float()
        logits = model(torch.tensor([ids])).logits[0]
    logits, exact = (rows.reshape(-1, rows.shape[-1]).numpy() for rows in (logits, exact))
    if distance(logits, exact) > STABLE:
        raise SystemExit("the logits of an encoder hang on rounding")
    return logits


def encoder_controls(model, offset):
    """Copies of a model with one term of the network changed."""
    import copy

    import torch

    def changed(term, change):
        other = copy.deepcopy(model)
        with torch.no_grad():
            change(other.base_model)
        return term, other

    def swish(network):
        for layer in network.encoder.layer:
            layer.intermediate.intermediate_act_fn = torch.nn.SiLU()

    def move(network):
        rows = network.embeddings.position_embeddings.weight
        rows.copy_(torch.roll(rows, offset or 1, 0))

    yield changed("the activation", swish)
    yield changed("the first row of the positions", move)
    yield changed("the row of the first type", lambda n: n.embeddings.token_type_embeddings.weight.zero_())
    yield changed("the norm of the embedding", lambda n: setattr(n.embeddings, "LayerNorm", torch.nn.Identity()))


def label_words(tokenizer, text, logits):
    """What a word gets: the label of the first token that has a part of it."""
    import numpy as np

    offsets = tokenizer.encode(text).offsets
    words = []
    for word in ENCODER_WORDS.finditer(text):
        token = next(i for i, (start, end) in enumerate(offsets) if start < word.end() and end > word.start())
        row = np.exp(logits[token] - logits[token].max())
        label = int(row.argmax())
        words.append([word.start(), word.end() - word.start(), label, number(row[label] / row.sum())])
    return words


def write_random_encoder(folder, tokenizer, kind, network, labels, texts, seed, floats):
    """A model with random weights, which is as good as a trained one for holding the arithmetic of an engine."""
    import numpy as np
    import transformers

    start_torch(seed)
    offset = 2 if kind == "XLMRoberta" else 0
    config = getattr(transformers, kind + "Config")(
        **ENCODER_SHAPE,
        vocab_size=tokenizer.get_vocab_size(),
        max_position_embeddings=64 + offset,
        pad_token_id=offset // 2,
        type_vocab_size=1 if offset else 2,
        layer_norm_eps=1e-5 if offset else 1e-12,
        id2label=dict(enumerate(labels)),
        label2id={label: i for i, label in enumerate(labels)},
        attn_implementation="eager",
    )
    model = scatter(getattr(transformers, f"{kind}For{network}Classification")(config))
    # One of the models is stored in 16 bits, and computed in 32 as an engine does it.
    if kind == "Bert" and network == "Sequence":
        model.half().save_pretrained(folder)
        model.float()
    else:
        model.save_pretrained(folder)

    cases = []
    for text in texts:
        ids = tokenizer.encode(text).ids
        logits = encoder_logits(model, ids)
        case = {"text": text, "tokens": ids, "logits": floats.add(logits)}
        if network == "Token":
            case["words"] = label_words(tokenizer, text, logits)
        cases.append(case)
    controls = []
    for term, other in encoder_controls(model, offset):
        logits = encoder_logits(other, cases[0]["tokens"])
        moved = distance(logits, np.frombuffer(floats.data, "<f4")[cases[0]["logits"]["offset"] // 4 :][: logits.size].reshape(logits.shape))
        print(f"  {term} moves the logits by {moved:.4f}", flush=True)
        if moved < VISIBLE:
            raise SystemExit("the changed term is not visible")
        controls.append({"term": term, "logits": floats.add(logits)})
    return {"id": os.path.basename(folder), "labels": labels, "cases": cases, "controls": controls}


def damaged_sentences(lines):
    """Sentences with an error, the label of each of their words and what is right. The first label is that of the start."""
    for line in lines:
        words = ENCODER_WORDS.findall(line)
        keep = ["$KEEP"] * (len(words) + 1)
        yield words, keep, line, None

        def one(i, replacement, label):
            damaged = words[:i] + replacement + words[i + 1 :]
            labels = ["$KEEP"] * (len(damaged) + 1)
            labels[i + 1] = label
            return damaged, labels, line, label

        for i, word in enumerate(words):
            if word == "," and i > 1:
                damaged = words[:i] + words[i + 1 :]
                yield damaged, ["$KEEP"] * i + ["$APPEND_,"] + ["$KEEP"] * (len(damaged) - i), line, "$APPEND_,"
            elif word.endswith("ться"):
                yield one(i, [word[:-4] + "тся"], "$TRANSFORM_SWAP_1_тся_ться")
            elif word.endswith("ой") and len(word) > 4:
                yield one(i, [word[:-2] + "ый"], "$TRANSFORM_SUF_ый_ой")
            elif word.endswith("ят") and len(word) > 4:
                yield one(i, [word[:-2] + "ит"], "$TRANSFORM_VERB_sg_pl")
            elif i == 0:
                yield one(i, [word.lower()], "$TRANSFORM_CASE_CAPITAL")
            elif len(word) == 8:
                yield one(i, [word[:4], word[4:]], "$MERGE_SPACE")
            elif len(word) == 2 and word.isalpha():
                damaged = words[: i + 1] + words[i:]
                yield damaged, ["$KEEP"] * (i + 2) + ["$DELETE"] + ["$KEEP"] * (len(damaged) - i - 2), line, "$DELETE"


def spaced(words):
    return re.sub(r" ([.,;:!?])", r"\1", " ".join(words))


def write_corrector(folder, tokenizer, lines, seed, floats):
    """A model in the form of the published GECToR ones, trained for some seconds to correct these lines."""
    import numpy as np
    import onnxruntime
    import transformers

    torch = start_torch(seed)
    lines = [line for line in lines if all(len(w) < 15 for w in ENCODER_WORDS.findall(line)) and "-" not in line]
    sentences = list(damaged_sentences(lines))
    encoded = [tokenizer.encode(words, is_pretokenized=True) for words, _, _, _ in sentences]
    places = []
    for encoding in encoded:
        seen = {}
        for token, word in enumerate(encoding.word_ids):
            seen.setdefault(-1 if token == 0 else word, token)
        places.append([token for word, token in sorted((w, t) for w, t in seen.items() if w is not None)])

    config = transformers.BertConfig(**ENCODER_SHAPE, vocab_size=tokenizer.get_vocab_size(), max_position_embeddings=64)

    class Tagger(torch.nn.Module):
        def __init__(self):
            super().__init__()
            self.encoder = transformers.BertModel(config, add_pooling_layer=False)
            self.labels_head = torch.nn.Linear(config.hidden_size, len(EDIT_LABELS))
            self.detect_head = torch.nn.Linear(config.hidden_size, 2)

        def forward(self, input_ids, attention_mask):
            rows = self.encoder(input_ids=input_ids, attention_mask=attention_mask).last_hidden_state
            return self.labels_head(rows), self.detect_head(rows)

    class Exported(torch.nn.Module):
        def __init__(self, m):
            super().__init__()
            self.m = m

        def forward(self, input_ids, attention_mask):
            return self.m(input_ids, attention_mask)

    tagger = Tagger()
    width = max(len(encoding.ids) for encoding in encoded)
    ids = torch.tensor([encoding.ids + [0] * (width - len(encoding.ids)) for encoding in encoded])
    wanted = torch.full(ids.shape, -100)
    for row, (_, labels, _, _) in enumerate(sentences):
        for token, label in zip(places[row], labels, strict=True):
            wanted[row, token] = EDIT_LABELS.index(label)
    weights = torch.ones(len(EDIT_LABELS))
    weights[0] = 0.3
    optimizer = torch.optim.Adam(tagger.parameters())
    mask = (ids != 0).long()
    for step in range(EDIT_TRAINING_STEPS):
        for group in optimizer.param_groups:
            group["lr"] = 8e-3 * min(1.0, (step + 1) / 30) * (1 - step / EDIT_TRAINING_STEPS)
        labels, detection = tagger(ids, mask)
        loss = torch.nn.functional.cross_entropy(labels.transpose(1, 2), wanted, weight=weights)
        is_wrong = torch.where(wanted > 0, 1, wanted)
        loss = loss + torch.nn.functional.cross_entropy(detection.transpose(1, 2), is_wrong)
        optimizer.zero_grad()
        loss.backward()
        optimizer.step()
    print(f"  trained {len(sentences)} sentences to a loss of {loss.item():.3f}", flush=True)
    tagger.eval()

    os.makedirs(folder)
    example = (ids[:2], mask[:2])
    names = ["input_ids", "attention_mask"], ["logits_labels", "logits_d"]
    with contextlib.redirect_stdout(io.StringIO()), contextlib.redirect_stderr(io.StringIO()):
        torch.onnx.export(
            Exported(tagger),
            example,
            os.path.join(folder, "model.onnx"),
            input_names=names[0],
            output_names=names[1],
            dynamic_axes={name: {0: "batch", 1: "tokens"} for name in sum(names, [])},
            opset_version=17,
            dynamo=False,
        )
    write_json(
        os.path.join(folder, "config.json"),
        {
            "language": "ru",
            "tokenizer": "wordpiece",
            "id2label": {str(i): label for i, label in enumerate(EDIT_LABELS)},
            "d_id2label": {"0": "$CORRECT", "1": "$INCORRECT"},
            "keep_label": "$KEEP",
            "incorrect_label": "$INCORRECT",
            "start_token": "$START",
        },
    )
    write_json(os.path.join(folder, "gector-meta.json"), {"defaults": {"keep_confidence": 0.0, "min_error_prob": 0.6}})
    write_json(os.path.join(folder, "language-rules.json"), {"stripTrailingTerminator": False, "virtualTerminator": True})
    verbs = sorted({word for line in lines for word in ENCODER_WORDS.findall(line) if word.endswith("ят")})
    write_bytes(
        os.path.join(folder, "verb-form-vocab.txt"),
        "".join(f"{word[:-2]}ит_{word}:sg_pl\n" for word in verbs).encode(),
    )
    tokenizer.save(os.path.join(folder, "tokenizer.json"))

    options = onnxruntime.SessionOptions()
    options.intra_op_num_threads = 1
    session = onnxruntime.InferenceSession(
        os.path.join(folder, "model.onnx"), options, providers=["CPUExecutionProvider"]
    )

    def read(row):
        tokens = np.array([encoded[row].ids])
        return [rows[0] for rows in session.run(names[1], {"input_ids": tokens, "attention_mask": np.ones_like(tokens)})]

    def is_learned(row):
        rows = torch.tensor(read(row)[0][places[row]]).softmax(1)
        best = rows.max(1)
        return bool((best.values > 0.9).all()) and [EDIT_LABELS[i] for i in best.indices] == sentences[row][1]

    clean = {line: row for row, (_, _, line, label) in enumerate(sentences) if label is None}
    cases, corrections, seen = [], [], dict.fromkeys([None, *EDIT_LABELS], 0)
    for row, (words, _, line, label) in enumerate(sentences):
        if seen[label] == EDIT_CASES_OF_A_LABEL or not is_learned(row) or not is_learned(clean[line]):
            continue
        seen[label] += 1
        corrections.append({"text": spaced(words), "corrected": line})
        if seen[label] == 1:
            labels, detection = read(row)
            with torch.no_grad():
                exact = [rows[0].numpy() for rows in tagger(ids[row : row + 1, : len(labels)], mask[row : row + 1, : len(labels)])]
            if max(distance(labels, exact[0]), distance(detection, exact[1])) > STABLE:
                raise SystemExit("torch and onnxruntime disagree")
            cases.append(
                {"tokens": encoded[row].ids, "logits": floats.add(labels), "detection": floats.add(detection)}
            )
    missing = [label for label in (None, *EDIT_LABELS[1:2], *EDIT_LABELS[3:]) if not seen[label]]
    if missing:
        raise SystemExit(f"the model did not learn {missing}")
    return {"id": os.path.basename(folder), "labels": EDIT_LABELS, "cases": cases, "corrections": corrections}


def write_encoders(folder, neutral):
    lines = neutral["russian"] + neutral["english"]
    texts = [neutral["russian"][4], neutral["russian"][21], neutral["english"][3], "Я."]
    wordpiece, unigram = wordpiece_tokenizer(lines, 420), unigram_tokenizer(lines, 320)
    floats = Floats()
    models = []
    for seed, (name, kind, network) in enumerate(
        [
            ("bert-words", "Bert", "Token"),
            ("bert-texts", "Bert", "Sequence"),
            ("xlm-roberta-words", "XLMRoberta", "Token"),
            ("xlm-roberta-texts", "XLMRoberta", "Sequence"),
        ]
    ):
        print(name, flush=True)
        tokenizer = wordpiece if kind == "Bert" else unigram
        labels = WORD_LABELS if network == "Token" else TEXT_LABELS
        target = os.path.join(folder, name)
        models.append(write_random_encoder(target, tokenizer, kind, network, labels, texts, 40 + seed, floats))
        tokenizer.save(os.path.join(target, "tokenizer.json"))
    print("gector", flush=True)
    models.append(write_corrector(os.path.join(folder, "gector"), wordpiece, neutral["russian"][:40], 50, floats))
    write_json(os.path.join(folder, "expected.json"), {"models": models})
    write_bytes(os.path.join(folder, "expected.f32"), floats.data)


# ---- models that make vectors of texts

EMBEDDER_LENGTH = 60
EMBEDDER_DIMENSIONS = 12
DECODER_HEAD = 12
QWEN_PATTERN = (
    r"(?i:'s|'t|'re|'ve|'m|'ll|'d)|[^\r\n\p{L}\p{N}]?\p{L}+|\p{N}| ?[^\s\p{L}\p{N}]+[\r\n]*|\s*[\r\n]+|\s+(?!\S)|\s+"
)
# The flags of older files, and the name of newer ones.
EMBEDDERS = {
    "bert-mean": (
        "Bert",
        {"pooling_mode_cls_token": False, "pooling_mode_mean_tokens": True, "pooling_mode_max_tokens": False},
        {"query": "query: ", "passage": "passage: "},
    ),
    "xlm-roberta-first": ("XLMRoberta", {"pooling_mode_cls_token": True, "pooling_mode_mean_tokens": False}, None),
    "xlm-roberta-last": ("XLMRoberta", {"pooling_mode": "lasttoken"}, {"web_search_query": "find: ", "document": ""}),
    "xlm-roberta-mean": ("XLMRoberta", {"pooling_mode": ["mean"]}, None),
}


def write_embedder_files(folder, tokenizer, pooling, prompts, marks, dense=(), has_length=True):
    """What sentence-transformers wants beside a model of transformers."""
    kinds = ["Transformer", "Pooling", *["Dense"] * len(dense), "Normalize"]
    modules = []
    for i, (kind, path) in enumerate((kind, f"{i}_{kind}" if i else "") for i, kind in enumerate(kinds)):
        modules.append({"idx": i, "name": str(i), "path": path, "type": f"sentence_transformers.models.{kind}"})
    os.makedirs(os.path.join(folder, "1_Pooling"))
    tokenizer.save(os.path.join(folder, "tokenizer.json"))
    files = {
        "modules.json": modules,
        "1_Pooling/config.json": {"word_embedding_dimension": ENCODER_SHAPE["hidden_size"], **pooling},
        "tokenizer_config.json": {"tokenizer_class": "PreTrainedTokenizerFast", **marks},
    }
    if has_length:
        files["sentence_bert_config.json"] = {"max_seq_length": EMBEDDER_LENGTH, "do_lower_case": False}
    if prompts is not None:
        files["config_sentence_transformers.json"] = {"prompts": prompts, "default_prompt_name": None}
    for i, rows in enumerate(dense, 2):
        import safetensors.torch

        os.makedirs(os.path.join(folder, f"{i}_Dense"))
        safetensors.torch.save_file({"linear.weight": rows}, os.path.join(folder, f"{i}_Dense", "model.safetensors"))
        files[f"{i}_Dense/config.json"] = {
            "in_features": rows.shape[1],
            "out_features": rows.shape[0],
            "bias": False,
            "activation_function": "torch.nn.modules.linear.Identity",
        }
    for name, content in files.items():
        write_json(os.path.join(folder, name), content, indent=2)


def text_vector(model, text, **options):
    """The vector of a text, which 64-bit numbers have to give as well."""
    import copy

    import numpy as np

    found, exact = (
        network.encode([text], convert_to_numpy=True, show_progress_bar=False, **options).astype(np.float32)
        for network in (model, copy.deepcopy(model).double())
    )
    if distance(found, exact) > STABLE:
        raise SystemExit("a vector hangs on rounding")
    return found


def write_embedder(folder, tokenizer, kind, pooling, prompts, texts, seed, floats):
    import transformers

    start_torch(seed)
    offset = 2 if kind == "XLMRoberta" else 0
    config = getattr(transformers, kind + "Config")(
        **ENCODER_SHAPE,
        vocab_size=tokenizer.get_vocab_size(),
        max_position_embeddings=64 + offset,
        pad_token_id=1,
        type_vocab_size=1 if offset else 2,
        layer_norm_eps=1e-5 if offset else 1e-12,
    )
    scatter(getattr(transformers, kind + "Model")(config)).save_pretrained(folder)
    marks = {"bos_token": "<s>", "cls_token": "<s>", "eos_token": "</s>", "sep_token": "</s>", "pad_token": "<pad>"}
    write_embedder_files(folder, tokenizer, pooling, prompts, marks)
    return embedder_cases(folder, tokenizer, prompts, texts, floats, lambda network: encoder_controls(network, offset))


def embedder_cases(folder, tokenizer, prompts, texts, floats, network_controls):
    """What sentence-transformers makes of texts with the files of a model."""
    import copy

    import sentence_transformers

    model = sentence_transformers.SentenceTransformer(
        folder, device="cpu", local_files_only=True, model_kwargs={"attn_implementation": "eager", "dtype": "float32"}
    )

    jobs = [(None, text, "") for text in texts]
    for purpose, names in (("query", ("query", "web_search_query")), ("document", ("document", "passage", "corpus"))):
        jobs += [(purpose, texts[0], prompts[name]) for name in names if name in (prompts or {})][:1]
    cases = []
    for purpose, text, prompt in jobs:
        ids = tokenizer.encode(prompt + text).ids
        if model.preprocess([prompt + text])["input_ids"][0].tolist() != ids:
            raise SystemExit("the reference reads other tokens")
        # Cutting a vector takes its length away, and the reference gives it again only when asked.
        shortened = text_vector(model, text, prompt=prompt, truncate_dim=EMBEDDER_DIMENSIONS, normalize_embeddings=True)
        vector = text_vector(model, text, prompt=prompt)
        cases.append(
            {"input": purpose, "text": text, "tokens": ids, "vector": floats.add(vector), "shortened": floats.add(shortened)}
        )

    first = text_vector(model, texts[0])
    others = []
    for term, network in network_controls(model[0].model):
        other = copy.deepcopy(model)
        other[0].model = network
        others.append((term, other))
    for mode in ("cls", "mean", "lasttoken"):
        if mode != model[1].pooling_mode:
            other = copy.deepcopy(model)
            other[1] = sentence_transformers.sentence_transformer.modules.Pooling(
                model[0].model.config.hidden_size, pooling_mode=mode
            )
            others.append((f"the pooling {mode}", other))
    if len(model) > 3:
        # Without them the vector would be longer, and is cut here.
        other = copy.deepcopy(model)
        for i in range(len(model) - 2, 1, -1):
            del other[i]
        other.insert(2, first_numbers(first.shape[1]))
        others.append(("the dense layers", other))
    other = copy.deepcopy(model)
    del other[len(model) - 1]
    others.append(("the length of the vector", other))
    controls = []
    for term, other in others:
        vector = text_vector(other, texts[0])
        moved = distance(vector, first)
        print(f"  {term} moves the vector by {moved:.4f}", flush=True)
        if moved < VISIBLE:
            raise SystemExit("the changed term is not visible")
        controls.append({"term": term, "vector": floats.add(vector)})
    return {"id": os.path.basename(folder), "cases": cases, "controls": controls}


def first_numbers(count):
    """A part of a model that keeps the first numbers of a vector."""
    import torch

    class Kept(torch.nn.Module):
        def forward(self, features):
            return {**features, "sentence_embedding": features["sentence_embedding"][:, :count]}

    return Kept()


# Decoders without their output. The positions are more than are ever read, as in the published models.
POOLED_SHAPE = {"hidden_size": 32, "num_attention_heads": 4, "num_key_value_heads": 1, "max_position_embeddings": 32768}
POOLED_DENSE = (48, 24)
POOLED_MODELS = {
    "qwen3-last": (
        "Qwen3",
        {"rope_parameters": {"rope_type": "default", "rope_theta": 1e6}, "tie_word_embeddings": True},
        "bfloat16",
        {"query": "Find the answer\nText:", "document": ""},
    ),
    "gemma3-mean": (
        "Gemma3",
        {
            "num_hidden_layers": 7,
            "sliding_window": 6,
            "use_bidirectional_attention": True,
            "query_pre_attn_scalar": DECODER_HEAD,
            "max_position_embeddings": 128,
        },
        "float32",
        {"query": "task: find | query: ", "document": "title: none | text: "},
    ),
    # Every layer sees the whole text, and the settings still name a window and its base.
    "gemma3-last": (
        "Gemma3",
        {"layer_types": ["full_attention"] * 3, "sliding_window": 6, "query_pre_attn_scalar": DECODER_HEAD},
        "bfloat16",
        {"web_search_query": "Find the answer\nText: "},
    ),
}


def frequent_pairs(words, count):
    """The pairs of neighbours that are most frequent in words, each of which is a list of pieces."""
    import collections

    pairs = collections.Counter(pair for word in words for pair in zip(word, word[1:]))
    return [pair for pair, _ in sorted(pairs.items(), key=lambda entry: (-entry[1], entry[0]))[:count]]


def byte_tokenizer(lines):
    """A tokenizer.json as that of Qwen3-Embedding, with a token for each byte and for some pairs."""
    import tokenizers

    cutter = tokenizers.pre_tokenizers.Sequence(
        [
            tokenizers.pre_tokenizers.Split(tokenizers.Regex(QWEN_PATTERN), "isolated"),
            tokenizers.pre_tokenizers.ByteLevel(add_prefix_space=False, use_regex=False),
        ]
    )
    merges = frequent_pairs([list(word) for line in lines for word, _ in cutter.pre_tokenize_str(line)], 40)
    pieces = [*sorted(tokenizers.pre_tokenizers.ByteLevel.alphabet()), *("".join(pair) for pair in merges)]
    tokenizer = tokenizers.Tokenizer(tokenizers.models.BPE({piece: i for i, piece in enumerate(pieces)}, merges))
    tokenizer.normalizer = tokenizers.normalizers.NFC()
    tokenizer.pre_tokenizer = cutter
    tokenizer.add_special_tokens(["<|endoftext|>", "<|im_end|>"])
    # The end that the template names is not that of a chat.
    tokenizer.post_processor = tokenizers.processors.Sequence(
        [
            tokenizers.processors.ByteLevel(trim_offsets=False),
            tokenizers.processors.TemplateProcessing(
                single="$A <|endoftext|>", special_tokens=[("<|endoftext|>", tokenizer.token_to_id("<|endoftext|>"))]
            ),
        ]
    )
    tokenizer.decoder = tokenizers.decoders.ByteLevel()
    return tokenizer


def gemma_tokenizer(lines):
    """A tokenizer.json as that of Gemma 3, with a token for each character and for some pairs."""
    import tokenizers

    lines = [line.replace(" ", "\u2581") for line in lines]
    merges = frequent_pairs([list(line) for line in lines], 40)
    signs = ["<pad>", "<eos>", "<bos>", "<unk>"]
    runs = ["\n", "\n\n", "\u2581\u2581"]
    pieces = [*signs, *runs, *(f"<0x{value:02X}>" for value in range(256))]
    pieces += [*sorted({"\u2581", *(c for line in lines for c in line)}), *("".join(pair) for pair in merges)]
    # The runs come before every other pair, as in the published files.
    merges = [("\n", "\n"), ("\u2581", "\u2581"), *merges]
    tokenizer = tokenizers.Tokenizer(
        tokenizers.models.BPE(
            {piece: i for i, piece in enumerate(pieces)}, merges, unk_token="<unk>", fuse_unk=True, byte_fallback=True
        )
    )
    tokenizer.normalizer = tokenizers.normalizers.Replace(" ", "\u2581")
    tokenizer.pre_tokenizer = tokenizers.pre_tokenizers.Split(" ", "merged_with_previous")
    tokenizer.post_processor = tokenizers.processors.TemplateProcessing(
        single="<bos> $A <eos>", special_tokens=[("<bos>", 2), ("<eos>", 1)]
    )
    tokenizer.decoder = tokenizers.decoders.Sequence(
        [
            tokenizers.decoders.Replace("\u2581", " "),
            tokenizers.decoders.ByteFallback(),
            tokenizers.decoders.Fuse(),
        ]
    )
    tokenizer.add_special_tokens(signs)
    tokenizer.add_tokens([tokenizers.AddedToken(run, normalized=False) for run in runs])
    return tokenizer


def add_gguf_tokenizer(writer, tokenizer, kind):
    """The notes that llama.cpp's converter makes of a tokenizer.json."""
    import gguf

    parts = json.loads(tokenizer.to_str())
    added = {token["id"]: token["special"] for token in parts["added_tokens"]}
    pieces = [tokenizer.id_to_token(i) for i in range(tokenizer.get_vocab_size())]
    merges = parts["model"]["merges"]
    types = [gguf.TokenType.NORMAL] * len(pieces)
    for i, is_special in added.items():
        types[i] = gguf.TokenType.CONTROL if is_special else gguf.TokenType.USER_DEFINED
    if kind == "Qwen3":
        writer.add_tokenizer_model("gpt2")
        writer.add_tokenizer_pre("qwen2")
        writer.add_token_merges([" ".join(pair) for pair in merges])
        writer.add_eos_token_id(tokenizer.token_to_id("<|endoftext|>"))
        writer.add_add_bos_token(False)
    else:
        for i, piece in enumerate(pieces):
            if re.fullmatch("<0x[0-9A-F]{2}>", piece):
                types[i] = gguf.TokenType.BYTE
            elif i in added:
                pieces[i] = piece.replace("\u2581", " ")
        writer.add_tokenizer_model("llama")
        writer.add_add_space_prefix(False)
        ranks = {"".join(pair): rank for rank, pair in enumerate(merges, 1)}
        writer.add_token_scores([-float(ranks.get(piece, 0)) for piece in pieces])
        writer.add_bos_token_id(tokenizer.token_to_id("<bos>"))
        writer.add_eos_token_id(tokenizer.token_to_id("<eos>"))
        writer.add_unk_token_id(tokenizer.token_to_id("<unk>"))
        writer.add_add_bos_token(True)
    writer.add_add_eos_token(True)
    writer.add_token_list(pieces)
    writer.add_token_types(types)


def pooled_controls(causal, kind, settings, network):
    """Copies of a decoder with one term changed that only matters for vectors, or that they alone have."""
    import copy

    import torch

    def with_settings(**others):
        import transformers

        other = getattr(transformers, kind + "ForCausalLM")(decoder_config(kind, {**settings, **others}))
        other.load_state_dict(causal.state_dict())
        return other.model.eval()

    other = copy.deepcopy(network)
    other.norm = torch.nn.Identity()
    yield "the norm behind the layers", other
    if settings.get("use_bidirectional_attention"):
        yield "the tokens that follow", with_settings(use_bidirectional_attention=False)
        yield "the half of the window", with_settings(sliding_window=2 * settings["sliding_window"])
        yield "the last token of the window", with_settings(sliding_window=settings["sliding_window"] - 2)
        return
    other = copy.deepcopy(network)
    if kind == "Gemma3":
        other.config.use_bidirectional_attention = True
        layers = {"layer_types": ["sliding_attention"] * 3}
        yield "the layers without a window", with_settings(**layers)
        yield "the base of the layers without a window", with_settings(**layers, sliding_window=4096)
    else:
        other.config.is_causal = False
    yield "the tokens that follow, which are not seen", other


def write_pooled(folder, name, tokenizer, texts, seed, floats):
    """A decoder that makes vectors, as a folder and, where there are such files, as a GGUF."""
    import copy

    import gguf
    import torch
    import transformers

    kind, settings, dtype, prompts = POOLED_MODELS[name]
    rotary = {"full_attention": plain_rotary(1e6), "sliding_attention": plain_rotary(10000.0)}
    settings = {
        **POOLED_SHAPE,
        "vocab_size": tokenizer.get_vocab_size(),
        **({"rope_parameters": rotary, "hidden_activation": "gelu_pytorch_tanh"} if kind == "Gemma3" else {}),
        **settings,
    }
    start_torch(seed)
    causal = getattr(transformers, kind + "ForCausalLM")(decoder_config(kind, settings))
    causal = scatter_decoder(causal, kind, dtype)
    target = os.path.join(folder, name)
    copy.deepcopy(causal.model).to(getattr(torch, dtype)).save_pretrained(target)
    write_older_config(os.path.join(target, "config.json"), settings["rope_parameters"], keeps_layers="layer_types" in settings)
    dense = []
    if name == "gemma3-mean":
        for columns, rows in zip((POOLED_SHAPE["hidden_size"], *POOLED_DENSE), POOLED_DENSE):
            dense.append(torch.empty(rows, columns).normal_(0.0, 0.25))
    mode = name.rpartition("-")[2]
    pooling = {"pooling_mode_mean_tokens": mode == "mean", "pooling_mode_lasttoken": mode == "last", "include_prompt": True}
    marks = {"eos_token": "<|im_end|>", "pad_token": "<|endoftext|>"}
    if kind == "Gemma3":
        marks = {"bos_token": "<bos>", "eos_token": "<eos>", "pad_token": "<pad>", "unk_token": "<unk>"}
    write_embedder_files(target, tokenizer, pooling, prompts, marks, dense, has_length=False)

    def add_notes(writer):
        add_gguf_tokenizer(writer, tokenizer, kind)
        writer.add_pooling_type(gguf.PoolingType.MEAN if mode == "mean" else gguf.PoolingType.LAST)
        if kind == "Gemma3":
            writer.add_rope_freq_base_swa(10000.0)
        for i, rows in enumerate(dense, 2):
            writer.add_dense_features_dims(f"dense_{i}", rows.shape[1], rows.shape[0])
            writer.add_tensor(f"dense_{i}.weight", rows.numpy())

    if name != "gemma3-last":
        full = settings["rope_parameters"].get("full_attention", settings["rope_parameters"])
        architecture = "gemma-embedding" if kind == "Gemma3" else None
        write_decoder_gguf(target + ".gguf", causal, kind, full, dtype, architecture, add_notes)
    return embedder_cases(
        target, tokenizer, prompts, texts, floats, lambda network: pooled_controls(causal, kind, settings, network)
    )


def write_embedders(folder, neutral):
    texts = [neutral["russian"][4], neutral["russian"][21], neutral["english"][3], "Я.", ""]
    tokenizer = unigram_tokenizer(neutral["russian"] + neutral["english"], 320)
    floats = Floats()
    models = []
    for seed, (name, (kind, pooling, prompts)) in enumerate(EMBEDDERS.items()):
        print(name, flush=True)
        models.append(write_embedder(os.path.join(folder, name), tokenizer, kind, pooling, prompts, texts, 70 + seed, floats))
    lines = neutral["russian"] + neutral["english"]
    tokenizers = {"Qwen3": byte_tokenizer(lines), "Gemma3": gemma_tokenizer(lines)}
    # The line breaks and spaces of a caller are tokens of their own in the one, and words in the other.
    texts.append(f"{texts[1]}\n\n{texts[2]}  {texts[3]}")
    for seed, (name, (kind, *_)) in enumerate(POOLED_MODELS.items(), 80):
        print(name, flush=True)
        models.append(write_pooled(folder, name, tokenizers[kind], texts, seed, floats))
    write_json(os.path.join(folder, "expected.json"), {"models": models})
    write_bytes(os.path.join(folder, "expected.f32"), floats.data)


# ---- language models

# The heads together are wider than a row between two layers, and keys and values have fewer of them.
DECODER_SHAPE = {
    "vocab_size": 96,
    "hidden_size": 48,
    "intermediate_size": 64,
    "num_hidden_layers": 3,
    "num_attention_heads": 6,
    "num_key_value_heads": 2,
    "head_dim": DECODER_HEAD,
    "max_position_embeddings": 128,
}
DECODER_LENGTHS = (40, 17, 1)
SHORTER_LENGTHS = (24, 13, 1)
LLAMA3_ROTARY = {
    "rope_type": "llama3",
    "rope_theta": 500.0,
    "factor": 8.0,
    "low_freq_factor": 1.0,
    "high_freq_factor": 4.0,
    "original_max_position_embeddings": 48,
}
HUNYUAN_ROTARY = {
    "rope_type": "dynamic",
    "rope_theta": 10000.0,
    "alpha": 1000.0,
    "factor": 1.0,
    "beta_fast": 32,
    "beta_slow": 1,
    "mscale": 1.0,
    "mscale_all_dim": 1.0,
}


def plain_rotary(theta):
    return {"rope_type": "default", "rope_theta": theta}


# The sixth layer sees the whole text, and the longest text is several windows long.
GEMMA3_SETTINGS = {
    "num_hidden_layers": 7,
    "sliding_window": 6,
    "hidden_activation": "gelu_pytorch_tanh",
    "tie_word_embeddings": True,
    "rope_parameters": {
        "full_attention": {"rope_type": "linear", "rope_theta": 1e6, "factor": 8.0},
        "sliding_attention": plain_rotary(10000.0),
    },
}
# Three layers with a recurrent state and one with attention, whose heads are turned in part.
QWEN35_SETTINGS = {
    "hidden_size": 32,
    "intermediate_size": 40,
    "num_hidden_layers": 4,
    "num_attention_heads": 3,
    "num_key_value_heads": 1,
    "linear_conv_kernel_dim": 4,
    "linear_key_head_dim": 8,
    "linear_value_head_dim": 8,
    "linear_num_key_heads": 2,
}
# The models with images around them, which the engine leaves out.
QWEN35_VISION = {
    "depth": 1,
    "hidden_size": 8,
    "intermediate_size": 8,
    "num_heads": 1,
    "out_hidden_size": 32,
    "num_position_embeddings": 4,
    "patch_size": 2,
    "temporal_patch_size": 1,
}
GEMMA3_VISION = {
    "model_type": "siglip_vision_model",
    "hidden_size": 8,
    "intermediate_size": 8,
    "num_hidden_layers": 1,
    "num_attention_heads": 1,
    "image_size": 28,
    "patch_size": 14,
}


# For each model its class, its settings, the type of its weights in model.safetensors, and whether its config.json has the
# rotary positions as versions of transformers before 5 wrote them. Every published model so far is of these.
DECODER_MODELS = {
    "llama": ("Llama", {"rope_parameters": plain_rotary(10000.0)}, "float32", True),
    "llama3": ("Llama", {"rope_parameters": LLAMA3_ROTARY, "tie_word_embeddings": True}, "bfloat16", True),
    "mistral": ("Mistral", {"rope_parameters": plain_rotary(1e6), "sliding_window": None, "head_dim": None}, "float16", False),
    "qwen2": ("Qwen2", {"rope_parameters": plain_rotary(1e6), "head_dim": None}, "float32", False),
    "qwen3": ("Qwen3", {"rope_parameters": plain_rotary(1e6), "tie_word_embeddings": True}, "bfloat16", True),
    "hunyuan": (
        "HunYuanDenseV1",
        {"rope_parameters": HUNYUAN_ROTARY, "tie_word_embeddings": True, "max_position_embeddings": 262144},
        "float32",
        True,
    ),
    # A GGUF file cannot say that the scale of the attention has nothing to do with the heads.
    "gemma3": ("Gemma3", {**GEMMA3_SETTINGS, "query_pre_attn_scalar": 20}, "bfloat16", True),
    "gemma3-wrapped": ("Gemma3", {**GEMMA3_SETTINGS, "query_pre_attn_scalar": 12}, "float16", False),
    "qwen3_5": (
        "Qwen3_5",
        {
            **QWEN35_SETTINGS,
            "linear_num_value_heads": 2,
            "rope_parameters": {**plain_rotary(1e4), "partial_rotary_factor": 0.5},
            "tie_word_embeddings": True,
        },
        "bfloat16",
        False,
    ),
    # Two heads of values for each of the keys.
    "qwen3_5-wrapped": (
        "Qwen3_5",
        {
            **QWEN35_SETTINGS,
            "head_dim": 16,
            "linear_num_value_heads": 4,
            "rope_parameters": {**plain_rotary(1e4), "partial_rotary_factor": 0.25},
        },
        "float16",
        False,
    ),
}
FOLDERS_ALONE = {"gemma3"}


def decoder_config(kind, settings):
    import transformers

    settings = {**DECODER_SHAPE, "rms_norm_eps": 1e-5, **settings}
    return getattr(transformers, kind + ("TextConfig" if kind in ("Gemma3", "Qwen3_5") else "Config"))(
        **{name: value for name, value in settings.items() if name != "head_dim" or value is not None},
        bos_token_id=1,
        eos_token_id=2,
        pad_token_id=None,
        attn_implementation="eager",
    )


def head_width(config):
    return getattr(config, "head_dim", None) or config.hidden_size // config.num_attention_heads


def scatter_decoder(model, kind, dtype):
    """Random weights that leave every term of the network visible, as the numbers that a file of the type holds."""
    import torch

    with torch.no_grad():
        for name, parameter in model.named_parameters():
            if kind == "Qwen3_5" and "norm" in name:
                # All but those within the recurrent layers are stored less 1.
                parameter.uniform_(*((0.6, 1.4) if "linear_attn" in name else (-0.4, 0.4)))
            elif name.endswith("A_log"):
                # What is kept fades within one token in some heads and within a hundred in others.
                parameter.uniform_(-4.0, 0.0)
            elif "norm" in name:
                # Gemma adds 1 to them. Its last one makes up for the small output matrix.
                is_last = name == "model.norm.weight"
                parameter.uniform_(*((0.6, 1.4) if kind != "Gemma3" else (4.0, 6.0) if is_last else (-0.4, 0.4)))
            elif kind == "Gemma3" and "embed" in name:
                # It is multiplied by 7 and is the output too, so with more every token would be followed by itself.
                parameter.normal_(0.0, 0.1)
            elif kind == "Qwen3_5" and name == "lm_head.weight":
                # Few rows, so more of them need a likeliest token that stands out.
                parameter.normal_(0.0, 0.75)
            else:
                parameter.normal_(0.0, 0.5 if name.endswith("bias") or "embed" in name else 0.25)
            parameter.copy_(parameter.to(getattr(torch, dtype)))
    return model.eval()


def decoder_rows(model, ids):
    """The rows after the embedding, after each layer and after the last norm, and the logits."""
    import copy

    import torch

    def run(network):
        rows = []
        text = getattr(network.model, "language_model", network.model)
        modules = [text.embed_tokens, *text.layers, text.norm]
        hooks = [module.register_forward_hook(lambda _, __, result: rows.append(result[0])) for module in modules]
        with torch.no_grad():
            logits = network(torch.tensor([ids]), use_cache=False).logits[0]
        for hook in hooks:
            hook.remove()
        return [matrix.reshape(len(ids), -1).float().numpy() for matrix in [*rows, logits]]

    *hidden, logits = run(model)
    for rows, exact in zip([*hidden, logits], run(copy.deepcopy(model).double())):
        if distance(rows, exact) > STABLE:
            raise SystemExit("the rows of a language model hang on rounding")
    return hidden, logits


def decoder_controls(model, kind, settings):
    """Copies of a model with one term of the network changed, or taken in the usual wrong way."""
    import copy

    import torch

    def changed(change):
        other = copy.deepcopy(model)
        with torch.no_grad():
            change(other)
        return other

    def with_settings(**others):
        import transformers

        other = getattr(transformers, kind + "ForCausalLM")(decoder_config(kind, {**settings, **others}))
        other.load_state_dict(model.state_dict())
        return other.eval()

    def with_rotary(rotary):
        return with_settings(rope_parameters=rotary)

    def neighbours(other):
        config = other.config
        for layer in other.model.layers:
            attention = layer.self_attn
            for product, heads in ((attention.q_proj, config.num_attention_heads), (attention.k_proj, config.num_key_value_heads)):
                for parameter in product.parameters():
                    parameter.copy_(gguf_pairs(parameter, heads))

    def halves_as_blocks(other):
        for layer in other.model.layers:
            if hasattr(layer, "self_attn"):
                weight = layer.self_attn.q_proj.weight
                halves = weight.reshape(2, -1, other.config.head_dim, weight.shape[1]).swapaxes(0, 1)
                weight.copy_(halves.reshape(weight.shape))

    def recurrent(change):
        def each(other):
            for layer in other.model.layers:
                if hasattr(layer, "linear_attn"):
                    change(layer.linear_attn)

        return each

    def other_sharing(part):
        rows = gguf_value_rows(part.in_proj_qkv.weight, model.config)
        part.in_proj_qkv.weight.copy_(rows)

    @contextlib.contextmanager
    def without_lengths():
        import importlib

        module = importlib.import_module(type(model).__module__)
        original = module.l2norm
        module.l2norm = lambda x, **options: x
        try:
            yield
        finally:
            module.l2norm = original

    def other_activation(other):
        for layer in other.model.layers:
            # What the norm behind it leaves of the other form of the same curve is too little to see.
            layer.mlp.act_fn = torch.nn.SiLU() if kind == "Gemma3" else torch.nn.GELU()

    def without_biases(other):
        for layer in other.model.layers:
            for product in (layer.self_attn.q_proj, layer.self_attn.k_proj, layer.self_attn.v_proj):
                product.bias.zero_()

    def change_head_norms(other, norm):
        names = ("q_norm", "k_norm") if kind == "Qwen3" else ("query_layernorm", "key_layernorm")
        for layer in other.model.layers:
            for name in names:
                norm(getattr(layer.self_attn, name))

    def moved_norms():
        """The norms of the heads on the other side of the rotation."""
        import importlib

        module = importlib.import_module(type(model).__module__)
        original = module.apply_rotary_pos_emb
        other = copy.deepcopy(model)
        norms = []
        for layer in other.model.layers:
            attention = layer.self_attn
            if kind == "Qwen3":
                norms.append((attention.q_norm, attention.k_norm))
                attention.q_norm = attention.k_norm = torch.nn.Identity()
            else:
                norms.append((attention.query_layernorm, attention.key_layernorm))
                attention.query_layernorm = attention.key_layernorm = torch.nn.Identity()

        @contextlib.contextmanager
        def patched():
            calls = [0]

            def rotate(q, k, *args, **options):
                of_q, of_k = norms[calls[0] % len(norms)]
                calls[0] += 1
                of_q, of_k = of_q.to(q.dtype), of_k.to(k.dtype)
                if kind == "Qwen3":
                    q, k = original(q, k, *args, **options)
                    return of_q(q), of_k(k)
                return original(of_q(q), of_k(k), *args, **options)

            module.apply_rotary_pos_emb = rotate
            try:
                yield
            finally:
                module.apply_rotary_pos_emb = original

        return other, patched()

    def without_norm(name):
        def change(other):
            for layer in other.model.layers:
                setattr(layer, name, torch.nn.Identity())

        return change

    def norms_as_stored(other):
        for name, parameter in other.named_parameters():
            if "norm" in name:
                parameter.sub_(1.0)

    rotary = settings["rope_parameters"]
    if kind == "Qwen3_5":
        yield "the activation of the gate", changed(other_activation), contextlib.nullcontext()
        for term, change in (
            ("the order of the queries and the gate", halves_as_blocks),
            ("the 1 that is added to the norms", norms_as_stored),
            ("the norm without a 1", recurrent(lambda part: part.norm.weight.add_(1.0))),
        ):
            yield term, changed(change), contextlib.nullcontext()
        yield "the part of a head that is turned", with_rotary({**rotary, "partial_rotary_factor": 1.0}), contextlib.nullcontext()
        if settings["linear_num_value_heads"] == settings["linear_num_key_heads"]:
            return
        yield "the base of the rotary positions", with_rotary({**rotary, "rope_theta": 100.0}), contextlib.nullcontext()
        for term, change in (
            ("the sharing of the heads of keys", other_sharing),
            ("the order of the convolution", lambda part: part.conv1d.weight.copy_(part.conv1d.weight.flip(-1))),
            ("the activation behind the convolution", lambda part: setattr(part, "activation", "gelu")),
            ("the activation of the gate behind the rule", lambda part: setattr(part.norm, "activation", "gelu")),
            ("the share that is written", lambda part: part.in_proj_b.weight.zero_()),
            ("the share that is kept", lambda part: part.in_proj_a.weight.zero_()),
            ("the bias of what is kept", lambda part: part.dt_bias.zero_()),
            ("the rates", lambda part: part.A_log.zero_()),
        ):
            yield term, changed(recurrent(change)), contextlib.nullcontext()
        yield "the length of the queries and keys", copy.deepcopy(model), without_lengths()
        return
    yield "the pairs of the rotary positions", changed(neighbours), contextlib.nullcontext()
    yield "the activation of the gate", changed(other_activation), contextlib.nullcontext()
    if kind == "Gemma3":
        full, local = rotary["full_attention"], rotary["sliding_attention"]
        scaled = {name: value for name, value in full.items() if name != "rope_theta"}
        for term, other in (
            ("the window", with_settings(sliding_window=DECODER_SHAPE["max_position_embeddings"])),
            ("the base of the layers with a window", with_rotary({**rotary, "sliding_attention": plain_rotary(1e6)})),
            ("the factor", with_rotary({**rotary, "full_attention": plain_rotary(1e6)})),
            ("the factor in the layers with a window", with_rotary({**rotary, "sliding_attention": {**local, **scaled}})),
            ("the scale of the attention", with_settings(query_pre_attn_scalar=8)),
            ("the norm behind the attention", changed(without_norm("post_attention_layernorm"))),
            ("the norm behind the feed-forward part", changed(without_norm("post_feedforward_layernorm"))),
            ("the 1 that is added to the norms", changed(norms_as_stored)),
            ("the scale of the embedding", changed(lambda other: other.model.embed_tokens.embed_scale.fill_(1.0))),
        ):
            yield term, other, contextlib.nullcontext()
        return
    if rotary["rope_type"] == "default":
        yield "the base of the rotary positions", with_rotary(plain_rotary(100.0)), contextlib.nullcontext()
    else:
        yield "the scale of the rotary positions", with_rotary(plain_rotary(rotary["rope_theta"])), contextlib.nullcontext()
    if kind == "Qwen2":
        yield "the biases", changed(without_biases), contextlib.nullcontext()
    if kind in ("Qwen3", "HunYuanDenseV1"):
        ones = changed(lambda other: change_head_norms(other, lambda norm: norm.weight.fill_(1.0)))
        yield "the weights of the norms of the heads", ones, contextlib.nullcontext()
        yield "the place of the norms of the heads", *moved_norms()


def gguf_pairs(rows, heads):
    """The rows of Q or K as the converter of llama.cpp lays them for Llama: the two of a pair beside each other."""
    return rows.reshape(heads, 2, rows.shape[0] // heads // 2, *rows.shape[1:]).swapaxes(1, 2).reshape(rows.shape)


def gguf_value_heads(rows, config):
    """Rows of the heads of values as the converter of llama.cpp lays them: the first of each head of keys, then the second."""
    keys, values = config.linear_num_key_heads, config.linear_num_value_heads
    return rows.reshape(keys, values // keys, -1, *rows.shape[1:]).swapaxes(0, 1).reshape(rows.shape)


def gguf_value_rows(rows, config):
    """The same for rows of queries, keys and values."""
    import torch

    first = 2 * config.linear_num_key_heads * config.linear_key_head_dim
    return torch.cat([rows[:first], gguf_value_heads(rows[first:], config)])


QWEN35_NAMES = {
    "embed_tokens.weight": "token_embd.weight",
    "norm.weight": "output_norm.weight",
    "lm_head.weight": "output.weight",
    "input_layernorm.weight": "attn_norm.weight",
    "post_attention_layernorm.weight": "post_attention_norm.weight",
    "self_attn.q_proj.weight": "attn_q.weight",
    "self_attn.k_proj.weight": "attn_k.weight",
    "self_attn.v_proj.weight": "attn_v.weight",
    "self_attn.o_proj.weight": "attn_output.weight",
    "self_attn.q_norm.weight": "attn_q_norm.weight",
    "self_attn.k_norm.weight": "attn_k_norm.weight",
    "mlp.gate_proj.weight": "ffn_gate.weight",
    "mlp.up_proj.weight": "ffn_up.weight",
    "mlp.down_proj.weight": "ffn_down.weight",
    "linear_attn.in_proj_qkv.weight": "attn_qkv.weight",
    "linear_attn.in_proj_z.weight": "attn_gate.weight",
    "linear_attn.in_proj_b.weight": "ssm_beta.weight",
    "linear_attn.in_proj_a.weight": "ssm_alpha.weight",
    "linear_attn.conv1d.weight": "ssm_conv1d.weight",
    "linear_attn.dt_bias": "ssm_dt.bias",
    "linear_attn.A_log": "ssm_a",
    "linear_attn.norm.weight": "ssm_norm.weight",
    "linear_attn.out_proj.weight": "ssm_out.weight",
}


def qwen35_tensors(model, is_merged):
    """The weights of a GGUF file. The newer form has two matrices in one and blocks behind the layers."""
    import torch

    config = model.config
    tensors = {}
    for name, parameter in model.named_parameters():
        rows = parameter.detach()
        name = name.removeprefix("model.")
        block = ""
        if name.startswith("layers."):
            _, number, name = name.split(".", 2)
            block = f"blk.{number}."
        if name == "linear_attn.in_proj_qkv.weight":
            rows = gguf_value_rows(rows, config)
        elif name == "linear_attn.conv1d.weight":
            rows = gguf_value_rows(rows.squeeze(1), config)
        elif name == "linear_attn.out_proj.weight":
            rows = gguf_value_heads(rows.T, config).T
        elif name == "linear_attn.A_log":
            rows = -torch.exp(gguf_value_heads(rows, config))
        elif name.startswith("linear_attn.") and "norm" not in name:
            rows = gguf_value_heads(rows, config)
        elif name.endswith("norm.weight") and "linear_attn" not in name:
            rows = rows + 1
        tensors[block + QWEN35_NAMES[name]] = rows
    if not is_merged:
        return tensors
    for name in list(tensors):
        for first, second, both in (("attn_qkv", "attn_gate", "attn_qkv_gate"), ("ssm_beta", "ssm_alpha", "ssm_beta_alpha")):
            if name.endswith(f".{first}.weight"):
                block = name.split(f"{first}.")[0]
                tensors[f"{block}{both}.weight"] = torch.cat([tensors.pop(name), tensors.pop(f"{block}{second}.weight")])
    layers = config.num_hidden_layers
    for name in [name for name in tensors if name.startswith(f"blk.{layers - 1}.")]:
        tensors[name.replace(f"blk.{layers - 1}.", f"blk.{layers}.")] = tensors[name].flip(0)
    tensors[f"blk.{layers}.nextn.eh_proj.weight"] = tensors["token_embd.weight"][: config.hidden_size].repeat(1, 2)
    for name in ("enorm", "hnorm", "shared_head_norm"):
        tensors[f"blk.{layers}.nextn.{name}.weight"] = tensors["output_norm.weight"]
    return tensors


def add_qwen35_settings(writer, config, is_merged):
    extra = 1 if is_merged else 0
    writer.add_ssm_conv_kernel(config.linear_conv_kernel_dim)
    writer.add_ssm_state_size(config.linear_key_head_dim)
    writer.add_ssm_group_count(config.linear_num_key_heads)
    writer.add_ssm_time_step_rank(config.linear_num_value_heads)
    writer.add_ssm_inner_size(config.linear_value_head_dim * config.linear_num_value_heads)
    writer.add_full_attention_interval(4)
    writer.add_rope_dimension_count(int(config.head_dim * config.rope_parameters["partial_rotary_factor"]))
    if is_merged:
        writer.add_nextn_predict_layers(extra)
        kinds = [kind == "linear_attention" for kind in config.layer_types] + [False] * extra
        writer.add_array("qwen35.attention.recurrent_layers", kinds)


def write_decoder_gguf(path, model, kind, rotary, dtype, architecture=None, add_notes=None, is_merged=False):
    """The file that llama.cpp's convert_hf_to_gguf.py makes of a model, without a tokenizer but for what is added here."""
    import gguf
    import numpy as np
    import torch

    config = model.config
    architecture = architecture or {
        "Mistral": "llama",
        "HunYuanDenseV1": "hunyuan-dense",
        "Qwen3_5": "qwen35",
    }.get(kind, kind.lower())
    dim = head_width(config)
    writer = gguf.GGUFWriter(path, architecture)
    writer.add_block_count(config.num_hidden_layers + (1 if is_merged else 0))
    writer.add_context_length(config.max_position_embeddings)
    writer.add_embedding_length(config.hidden_size)
    writer.add_feed_forward_length(config.intermediate_size)
    writer.add_head_count(config.num_attention_heads)
    writer.add_head_count_kv(config.num_key_value_heads)
    writer.add_layer_norm_rms_eps(config.rms_norm_eps)
    if getattr(config, "head_dim", None) is not None:
        writer.add_key_length(dim)
        writer.add_value_length(dim)
    theta = rotary["rope_theta"]
    if rotary["rope_type"] == "dynamic":
        theta *= rotary["alpha"] ** (dim / (dim - 2))
        writer.add_rope_scaling_type(gguf.RopeScalingType.NONE)
        writer.add_rope_scaling_factor(1)
        writer.add_rope_scaling_orig_ctx_len(config.max_position_embeddings)
    if kind == "Gemma3":
        if "factor" in rotary:
            writer.add_rope_scaling_type(gguf.RopeScalingType.LINEAR)
            writer.add_rope_scaling_factor(rotary["factor"])
        # A model that sees both sides holds half of what its settings say.
        writer.add_sliding_window(config.to_dict()["sliding_window"])
    if kind == "Qwen3_5":
        add_qwen35_settings(writer, config, is_merged)
    writer.add_rope_freq_base(theta)
    if architecture == "llama":
        writer.add_vocab_size(config.vocab_size)
        writer.add_rope_dimension_count(dim)
    if rotary["rope_type"] == "llama3":
        plain = theta ** -(np.arange(0, dim, 2, dtype=np.float64) / dim)
        writer.add_tensor("rope_freqs.weight", (plain / model.model.rotary_emb.inv_freq.double().numpy()).astype(np.float32))

    half = {"float16": gguf.GGMLQuantizationType.F16, "bfloat16": gguf.GGMLQuantizationType.BF16}.get(dtype)
    tensors = qwen35_tensors(model, is_merged) if kind == "Qwen3_5" else gguf_tensors(model, kind, architecture)
    for stored, rows in tensors.items():
        if rows.ndim == 2 and dtype == "float16":
            writer.add_tensor(stored, rows.numpy().astype(np.float16))
        elif rows.ndim == 2 and dtype == "bfloat16":
            data = rows.contiguous().to(torch.bfloat16).view(torch.uint8).numpy()
            writer.add_tensor(stored, data, raw_dtype=half)
        else:
            writer.add_tensor(stored, rows.contiguous().numpy())
    if add_notes is not None:
        add_notes(writer)
    writer.write_header_to_file()
    writer.write_kv_data_to_file()
    writer.write_tensors_to_file()
    writer.close()


def gguf_tensors(model, kind, architecture):
    import gguf

    config = model.config
    names = gguf.get_tensor_name_map(gguf.MODEL_ARCH[architecture.upper().replace("-", "_")], config.num_hidden_layers)
    tensors = {}
    for name, parameter in model.named_parameters():
        rows = parameter.detach()
        stem, _, suffix = name.rpartition(".")
        if architecture == "llama" and stem.endswith(("q_proj", "k_proj")):
            rows = gguf_pairs(rows, config.num_attention_heads if stem.endswith("q_proj") else config.num_key_value_heads)
        if kind == "Gemma3" and stem.endswith("norm"):
            rows = rows + 1
        tensors[f"{names.get_name(stem)}.{suffix}"] = rows
    return tensors


def write_older_config(path, rotary, keeps_layers=False):
    """Moves the rotary positions to where transformers 4 had them."""
    with open(path, encoding="utf-8") as file:
        config = json.load(file)
    del config["rope_parameters"]
    if "full_attention" in rotary:
        config["rope_local_base_freq"] = rotary["sliding_attention"]["rope_theta"]
        if not keeps_layers:
            config["sliding_window_pattern"] = 6
            del config["layer_types"]
        rotary = rotary["full_attention"]
    config["rope_theta"] = rotary["rope_theta"]
    rest = {name: value for name, value in rotary.items() if name != "rope_theta"}
    if rotary["rope_type"] == "dynamic":
        rest["type"] = rest.pop("rope_type")
    config["rope_scaling"] = None if rotary["rope_type"] == "default" else rest
    config["torch_dtype"] = config.pop("dtype")
    write_json(path, config, indent=2)


def wrapped(model, kind):
    """The model with a part for images before it, whose weights nobody looks at here."""
    import transformers

    vision, token = (GEMMA3_VISION, "image_token_index") if kind == "Gemma3" else (QWEN35_VISION, "image_token_id")
    config = getattr(transformers, kind + "Config")(
        text_config=model.config.to_dict(),
        vision_config=vision,
        tie_word_embeddings=model.config.tie_word_embeddings,
        **{token: DECODER_SHAPE["vocab_size"] - 1},
    )
    other = getattr(transformers, kind + "ForConditionalGeneration")(config)
    other.model.language_model.load_state_dict(model.model.state_dict())
    other.lm_head.load_state_dict(model.lm_head.state_dict())
    return other


def write_decoder(folder, name, seed, floats):
    import copy

    import numpy as np
    import torch
    import transformers

    kind, settings, dtype, is_older = DECODER_MODELS[name]
    start_torch(seed)
    model = getattr(transformers, kind + "ForCausalLM")(decoder_config(kind, settings))
    model = scatter_decoder(model, kind, dtype)
    rotary = settings["rope_parameters"]
    target = os.path.join(folder, name)
    # The frequencies of the rotary positions are never rounded, so it is a copy that becomes smaller.
    whole = wrapped(model, kind) if name.endswith("-wrapped") else copy.deepcopy(model)
    whole.to(getattr(torch, dtype)).save_pretrained(target)
    os.remove(os.path.join(target, "generation_config.json"))
    if is_older:
        write_older_config(os.path.join(target, "config.json"), rotary)
    if name not in FOLDERS_ALONE:
        write_decoder_gguf(os.path.join(folder, name + ".gguf"), model, kind, rotary.get("full_attention", rotary), dtype)
    if kind == "Qwen3_5":
        write_decoder_gguf(os.path.join(folder, name + "-merged.gguf"), model, kind, rotary, dtype, is_merged=True)

    random = np.random.default_rng(seed)
    sequences = [random.integers(0, DECODER_SHAPE["vocab_size"], length).tolist() for length in (SHORTER_LENGTHS if kind == "Qwen3_5" else DECODER_LENGTHS)]
    stored = transformers.AutoModelForCausalLM.from_pretrained(target, dtype=torch.float32, attn_implementation="eager")
    cases = []
    for ids in sequences:
        hidden, logits = decoder_rows(model, ids)
        if not np.array_equal(decoder_rows(stored, ids)[1], logits):
            raise SystemExit("the files of a language model are not the model")
        cases.append({"tokens": ids, "hidden": [floats.add(rows) for rows in hidden], "logits": floats.add(logits)})
    controls = []
    expected = decoder_rows(model, sequences[0])[1]
    for term, other, context in decoder_controls(model, kind, settings):
        with context:
            logits = decoder_rows(other, sequences[0])[1]
        moved = distance(logits, expected)
        print(f"  {term} moves the logits by {moved:.4f}", flush=True)
        if moved < VISIBLE:
            raise SystemExit("the changed term is not visible")
        controls.append({"term": term, "logits": floats.add(logits)})
    return {"id": name, "cases": cases, "controls": controls}


def write_decoders(folder, neutral):
    floats = Floats()
    models = []
    for seed, name in enumerate(DECODER_MODELS, 60):
        print(name, flush=True)
        models.append(write_decoder(folder, name, seed, floats))
    write_json(os.path.join(folder, "expected.json"), {"models": models})
    write_bytes(os.path.join(folder, "expected.f32"), floats.data)


# ---- the corpus

FAMILIES = {
    "decoders": write_decoders,
    "embedders": write_embedders,
    "encoders": write_encoders,
    "marian": write_marian,
}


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
        "packages": PACKAGES[name],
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


def require_packages(families):
    for package, version in sorted({pin for name in families for pin in PACKAGES[name].items()}):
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
    families = args.families or list(FAMILIES)
    require_packages(families)
    # Nothing here may look for a model on the network.
    os.environ.update(HF_HUB_OFFLINE="1", HF_HUB_DISABLE_PROGRESS_BARS="1", TRANSFORMERS_VERBOSITY="error")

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
