#!/usr/bin/env python3
"""Downloads the real models that the tests with the trait Category=ModelFiles read.

models.py list
models.py fetch <set> [--to <folder>]

Each file is pinned by repository, revision, size and SHA-256; a file that differs is refused. The folder is the one that
DARKRAISE_INFERENCE_MODELS names, unless --to gives another. It gets one folder for each model.
"""

import argparse
import hashlib
import os
import shutil
import subprocess
import sys
from typing import NamedTuple

HOST = "https://huggingface.co"
GITHUB = "https://raw.githubusercontent.com"
FREE_MARGIN = 1 << 30


class Model(NamedTuple):
    folder: str
    repository: str
    revision: str
    prefix: str
    licence: str
    files: dict[str, tuple[int, str]]
    host: str = HOST

    def url(self, name):
        folder = f"{self.repository}/resolve" if self.host == HOST else self.repository
        return f"{self.host}/{folder}/{self.revision}/{self.prefix}{name}"


SETS = {
    "marian": [
        Model(
            "srhd-translation",
            "darkraise/srhd-translation",
            "006d9e5836f6d4967fa8ff42b0a465741a77a75d",
            "ct2-int8/",
            "CC-BY-4.0",
            {
                "added_tokens.json": (5979, "2777fe83f2296aca9310b9391b0cd7d887b97122cd5829bd393e3e550d4963e8"),
                "config.json": (233, "72901fbd8abd89fb5cf4a388f26fc681f5c4c58a1e1a88b30b879f107270e7ee"),
                "model.bin": (78412715, "c7fe528af157262e8f1cbfd984d392eb48866d841f9c847ed2e45348d0136fc0"),
                "shared_vocabulary.json": (2368512, "19ab5eaaa27a90540b2de46019a842c4e4ecdc1a1797ad07f4561bc33d310326"),
                "source.spm": (1080169, "745998e51ba5b058e38b7ac7765c25c43ed5c1c39cc92b27163b9b2e323c9d7c"),
                "special_tokens_map.json": (439, "3e032339c3bd9cfc4ee5eeb9b9ec393077a18224cd2c85b852e15927cb9d99ee"),
                "target.spm": (802781, "16bebef1389a0b8ab452772c4e35b9e605e5713f8ac7baa71ca701394eaa086d"),
                "tokenizer_config.json": (48620, "c8771748edc6212e45613b68fb74e68842cfc8745a93a9c7f22a2f582553a86f"),
                "vocab.json": (2789315, "5cf82d518313b98ea802177d7ea73e6a7c9c0cc079c1f74fe910f8b1faa535bc"),
            },
        ),
        Model(
            "opus-mt-ru-en",
            "Helsinki-NLP/opus-mt-ru-en",
            "cb05b7a31ef3a716041e549371619e49c59de016",
            "",
            "Apache-2.0, CC-BY-4.0",
            {
                "config.json": (1381, "5ea76c78596bce8fe005ef89e00de0924bf83e5f532ce08784ff1fcefb699f5f"),
                "generation_config.json": (293, "31cff5e74efc263ff53efac09e3e350cd462d5c8198b1136b455d63a02d8cad5"),
                "pytorch_model.bin": (306991893, "535450eb5613f3cc912f9ca3e54cfef6c14d201b319c24a88faf776a65538b5d"),
                "source.spm": (1080169, "745998e51ba5b058e38b7ac7765c25c43ed5c1c39cc92b27163b9b2e323c9d7c"),
                "target.spm": (802781, "16bebef1389a0b8ab452772c4e35b9e605e5713f8ac7baa71ca701394eaa086d"),
                "tokenizer_config.json": (42, "8d826099b8c67179c83ab4ff94aff7ca7bf24ca14319cb0287b9a0b4c40b2a96"),
                "vocab.json": (2601758, "33e95da3be3fa3b50169c4c46693ba2f29fbf4cb29d99044bd07d72d181fa1e9"),
            },
        ),
    ],
    "encoders": [
        Model(
            "gector-bert-ru",
            "proofbird/gector-bert-ru",
            "f29585ab19b80f9072acd24d98f3879882acc72b",
            "",
            "Apache-2.0, CC-BY-SA-3.0",
            {
                "config.json": (31051, "87824097aa1f88a11e5ae01478644d282048aa79b56dba11b99c1008c67699a2"),
                "gector-meta.json": (1418, "558f220336a6c3dd18cf137b4c6b1977b66ae19583fdf63f3860d508ba9d8214"),
                "language-rules.json": (889, "23bf89d8f3eb128431d95245cadab037fa232378582fe62eb62b427b4c49abd5"),
                "model.onnx": (713540004, "47f169c95d90c7866d3f311ba10d8bd177d2f9f4c64605c1a077aecac99d5229"),
                "tokenizer.json": (3714604, "a04ff4ab9f216e558457245c0e16d360716d9fc763124405674ef2c51b4b0a50"),
                "verb-form-vocab.txt": (10352409, "42c8ff964e733250eb6732c84557587788075855a2989c42342a74fcc9b6d84d"),
            },
        ),
    ],
    "decoders": [
        Model(
            "SmolLM2-135M-Instruct",
            "HuggingFaceTB/SmolLM2-135M-Instruct",
            "12fd25f77366fa6b3b4b768ec3050bf629380bac",
            "",
            "Apache-2.0",
            {
                "config.json": (861, "8eb740e8bbe4cff95ea7b4588d17a2432deb16e8075bc5828ff7ba9be94d982a"),
                "model.safetensors": (269060552, "5af571cbf074e6d21a03528d2330792e532ca608f24ac70a143f6b369968ab8c"),
            },
        ),
        Model(
            "SmolLM2-135M-Instruct-GGUF",
            "bartowski/SmolLM2-135M-Instruct-GGUF",
            "09816acd5d99df7be770d85ea30822623dab342c",
            "",
            "Apache-2.0",
            {
                "SmolLM2-135M-Instruct-Q4_K_M.gguf": (105454432, "2e8040ceae7815abe0dcb3540b9995eaa1fa0d2ca9e797d0a635ae4433c68c2d"),
                "SmolLM2-135M-Instruct-Q5_K_M.gguf": (112103776, "731d0c9cf598dada9712242ceddcca88aa0502fc8f9b8f773917df9f9113463a"),
                "SmolLM2-135M-Instruct-Q8_0.gguf": (144811360, "5a1395716f7913741cc51d98581b9b1228d80987a9f7d3664106742eb06bba83"),
            },
        ),
        Model(
            "Qwen2.5-0.5B-Instruct-GGUF",
            "Qwen/Qwen2.5-0.5B-Instruct-GGUF",
            "9217f5db79a29953eb74d5343926648285ec7e67",
            "",
            "Apache-2.0",
            {
                "qwen2.5-0.5b-instruct-q4_0.gguf": (428730208, "7671c0c304e6ce5a7fc577bcb12aba01e2c155cc2efd29b2213c95b18edaf6ed"),
            },
        ),
        Model(
            "Qwen3-0.6B-GGUF",
            "Qwen/Qwen3-0.6B-GGUF",
            "23749fefcc72300e3a2ad315e1317431b06b590a",
            "",
            "Apache-2.0",
            {
                "Qwen3-0.6B-Q8_0.gguf": (639446688, "9465e63a22add5354d9bb4b99e90117043c7124007664907259bd16d043bb031"),
            },
        ),
        Model(
            "Hy-MT3-1.8B-GGUF",
            "tencent/Hy-MT3-1.8B-GGUF",
            "02969629feae5b30a9c084179517a5de188f8862",
            "",
            "Apache-2.0",
            {
                "Hy-MT3-1.8B-Q8_0.gguf": (1908528448, "03e246991a57d31fe01ac203331e032eabd327ffd0098e570411b811f6119af8"),
            },
        ),
    ],
    "templates": [
        Model(
            "Qwen2.5-0.5B-Instruct",
            "Qwen/Qwen2.5-0.5B-Instruct",
            "7ae557604adf67be50417f59c2c2f167def9a775",
            "",
            "Apache-2.0",
            {
                "tokenizer_config.json": (7305, "5b5d4f65d0acd3b2d56a35b56d374a36cbc1c8fa5cf3b3febbbfabf22f359583"),
            },
        ),
        Model(
            "Qwen3-0.6B",
            "Qwen/Qwen3-0.6B",
            "c1899de289a04d12100db370d81485cdf75e47ca",
            "",
            "Apache-2.0",
            {
                "tokenizer_config.json": (9732, "d5d09f07b48c3086c508b30d1c9114bd1189145b74e982a265350c923acd8101"),
            },
        ),
        Model(
            "SmolLM2-135M-Instruct",
            "HuggingFaceTB/SmolLM2-135M-Instruct",
            "12fd25f77366fa6b3b4b768ec3050bf629380bac",
            "",
            "Apache-2.0",
            {
                "tokenizer_config.json": (3764, "4ec77d44f62efeb38d7e044a1db318f6a939438425312dfa333b8382dbad98df"),
            },
        ),
        Model(
            "Hy-MT3-1.8B",
            "tencent/Hy-MT3-1.8B",
            "3e6f986e50bc409f31168973183bf653b236174d",
            "",
            "Apache-2.0",
            {
                "chat_template.jinja": (654, "b7491ec0e9c869dfce20f2176758099bf248d979dd05530ede99deb21698acee"),
                "tokenizer_config.json": (165815, "53bd8581b601a8ee9caefeb988207de50b3fc0b733295bdf5ad68dec4cc0b07c"),
            },
        ),
        # A copy, because the publisher's own repository asks for a login.
        Model(
            "Llama-3.2-1B-Instruct",
            "unsloth/Llama-3.2-1B-Instruct",
            "5a8abab4a5d6f164389b1079fb721cfab8d7126c",
            "",
            "Llama 3.2",
            {
                "chat_template.jinja": (3827, "5816fce10444e03c2e9ee1ef8a4a1ea61ae7e69e438613f3b17b69d0426223a4"),
                "tokenizer_config.json": (54669, "9ddd255c19fe319c8d4e891163540382e9fbda99f394674f2a929efc47d57458"),
            },
        ),
    ],
    "ngrams": [
        Model(
            "kenlm",
            "kpu/kenlm",
            "38cf695980384b4981b6db552cbd616d79a75855",
            "lm/",
            "LGPL-2.1-or-later",
            {
                "test.arpa": (2780, "fa7d176e45ce43669a4e057c73c112ffe5be047c33a63bb1be0406252976f75c"),
            },
            GITHUB,
        ),
    ],
    "tokenizers": [
        Model(
            "Qwen3-0.6B",
            "Qwen/Qwen3-0.6B",
            "c1899de289a04d12100db370d81485cdf75e47ca",
            "",
            "Apache-2.0",
            {
                "merges.txt": (1671853, "8831e4f1a044471340f7c0a83d7bd71306a5b867e95fd870f74d0c5308a904d5"),
                "tokenizer.json": (11422654, "aeb13307a71acd8fe81861d94ad54ab689df773318809eed3cbe794b4492dae4"),
                "tokenizer_config.json": (9732, "d5d09f07b48c3086c508b30d1c9114bd1189145b74e982a265350c923acd8101"),
                "vocab.json": (2776833, "ca10d7e9fb3ed18575dd1e277a2579c16d108e32f27439684afa0e10b1440910"),
            },
        ),
        Model(
            "Hy-MT3-1.8B",
            "tencent/Hy-MT3-1.8B",
            "3e6f986e50bc409f31168973183bf653b236174d",
            "",
            "Apache-2.0",
            {
                "tokenizer.json": (9527287, "b475bbef1b0b2fd57dcb865332b546475bd1ede2deb3bb91bafd0c047a8a530a"),
            },
        ),
        # A copy, for the same reason as above.
        Model(
            "Llama-3.2-1B-Instruct",
            "unsloth/Llama-3.2-1B-Instruct",
            "5a8abab4a5d6f164389b1079fb721cfab8d7126c",
            "",
            "Llama 3.2",
            {
                "tokenizer.json": (17209920, "6b9e4e7fb171f92fd137b777cc2714bf87d11576700a1dcd7a399e7bbe39537b"),
            },
        ),
        Model(
            "SmolLM2-135M-Instruct",
            "HuggingFaceTB/SmolLM2-135M-Instruct",
            "12fd25f77366fa6b3b4b768ec3050bf629380bac",
            "",
            "Apache-2.0",
            {
                "tokenizer.json": (2104556, "9ca9acddb6525a194ec8ac7a87f24fbba7232a9a15ffa1af0c1224fcd888e47c"),
            },
        ),
        Model(
            "xlm-roberta-base",
            "FacebookAI/xlm-roberta-base",
            "e73636d4f797dec63c3081bb6ed5c7b0bb3f2089",
            "",
            "MIT",
            {
                "tokenizer.json": (9096718, "a898ea75433890f6610f4e470b8ebeb0c21dce5c8dd61f892eb09eb5919d2e2c"),
            },
        ),
        Model(
            "bert-base-multilingual-cased",
            "google-bert/bert-base-multilingual-cased",
            "3f076fdb1ab68d5b2880cb87a0886f315b8146f8",
            "",
            "Apache-2.0",
            {
                "tokenizer.json": (1961828, "f4a4d5bf7301717e261fafbe26e1eb967f6ba4cb3ae0ab7a29f4642ec229f386"),
                "tokenizer_config.json": (49, "0f6d13e6f4da6f9e24f22ada6bc3be571123d858d7c0c05a8a7cd55a9c23c2e8"),
                "vocab.txt": (995526, "fe0fda7c425b48c516fc8f160d594c8022a0808447475c1a7c6d6479763f310c"),
            },
        ),
        Model(
            "bert_uncased_L-2_H-128_A-2",
            "google/bert_uncased_L-2_H-128_A-2",
            "30b0a37ccaaa32f332884b96992754e246e48c5f",
            "",
            "Apache-2.0",
            {
                "vocab.txt": (231508, "07eced375cec144d27c900241f3e339478dec958f92fddbc551f295c992038a3"),
            },
        ),
        Model(
            "Mistral-7B-Instruct-v0.3",
            "mistralai/Mistral-7B-Instruct-v0.3",
            "c170c708c41dac9275d15a8fff4eca08d52bab71",
            "",
            "Apache-2.0",
            {
                "tokenizer.json": (1961548, "e553af6fff7d7ad76e830608b218c5c0b0822998d5a1a96099a74cd3c1cb1a49"),
            },
        ),
    ],
}


class FetchError(Exception):
    pass


def check(path, size, sha256):
    """Raises unless the file at the path has the size and the hash."""
    actual = os.path.getsize(path)
    if actual != size:
        raise FetchError(f"{path} has {actual} bytes, the pin says {size}")
    with open(path, "rb") as file:
        digest = hashlib.file_digest(file, "sha256").hexdigest()
    if digest != sha256:
        raise FetchError(f"{path} has sha256 {digest}, the pin says {sha256}")


def download(url, path, size):
    command = ["curl", "--fail", "--location", "--silent", "--show-error", "--proto", "=https", "--connect-timeout", "30"]
    command += ["--speed-limit", "1024", "--speed-time", "60", "--retry", "3", "--max-filesize", str(size), "--output", path, url]
    if subprocess.run(command, check=False).returncode != 0:
        raise FetchError(f"{url} could not be downloaded")


def fetch(models, root):
    """Brings every file of the models below the root. A file is given its name only after its hash was checked."""
    missing = []
    for model in models:
        for name, (size, sha256) in model.files.items():
            path = os.path.join(root, model.folder, name)
            if os.path.exists(path):
                check(path, size, sha256)
            else:
                missing.append((model.url(name), path, size, sha256))

    os.makedirs(root, exist_ok=True)
    needed = sum(size for _, _, size, _ in missing)
    free = shutil.disk_usage(root).free
    if missing and free < needed + FREE_MARGIN:
        raise FetchError(f"{root} has {free >> 20} MiB free; the files need {needed >> 20} MiB and {FREE_MARGIN >> 20} MiB must stay free")

    for url, path, size, sha256 in missing:
        print(f"{path} ({size} bytes)", flush=True)
        os.makedirs(os.path.dirname(path), exist_ok=True)
        part = path + ".part"
        try:
            download(url, part, size)
            check(part, size, sha256)
            os.replace(part, path)
        finally:
            if os.path.exists(part):
                os.remove(part)


def main(argv):
    parser = argparse.ArgumentParser(prog="models.py")
    commands = parser.add_subparsers(dest="command", required=True)
    commands.add_parser("list")
    command = commands.add_parser("fetch")
    command.add_argument("set", choices=sorted(SETS))
    command.add_argument("--to", default=os.environ.get("DARKRAISE_INFERENCE_MODELS"))
    args = parser.parse_args(argv)

    if args.command == "list":
        for name, models in SETS.items():
            for model in models:
                size = sum(size for size, _ in model.files.values())
                print(f"{name}: {model.folder}, {size >> 20} MiB, {model.licence}, {model.host}/{model.repository}")
        return 0

    if not args.to:
        parser.error("name a folder with --to or DARKRAISE_INFERENCE_MODELS")
    try:
        fetch(SETS[args.set], args.to)
    except FetchError as error:
        print(f"models.py: {error}", file=sys.stderr)
        return 1
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
