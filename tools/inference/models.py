#!/usr/bin/env python3
"""Downloads the real models that the tests with the trait Category=ModelFiles read.

models.py list
models.py fetch <set> [--only <model>] [--to <folder>]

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
    "embedders": [
        Model(
            "multilingual-e5-small",
            "intfloat/multilingual-e5-small",
            "614241f622f53c4eeff9890bdc4f31cfecc418b3",
            "",
            "MIT",
            {
                "1_Pooling/config.json": (200, "987f7a67a38fa564c849bb5d277c52ab9088a84368fc0be31a354125aebb12a0"),
                "config.json": (655, "69137736cab8b8903a07fe8afaafdda25aac55415a12a55d1bffa9f581abf959"),
                "model.safetensors": (470641600, "1a55775f53449dac10a2bcbc312469fac40b96d53198c407081a831f81c98477"),
                "modules.json": (387, "c6e29747481e8b5dd2b58401966aeac910de39092f90cda9a704b1545f902b04"),
                "sentence_bert_config.json": (57, "948201d8329907aae938fa62f9ceeed53f5694dacc2b87b9f3b78b37ee986529"),
                "tokenizer.json": (17082730, "0b44a9d7b51c3c62626640cda0e2c2f70fdacdc25bbbd68038369d14ebdf4c39"),
                "tokenizer_config.json": (443, "a1d6bc8734a6f635dc158508bef000f8e2e5a759c7d92f984b2c86e5ff53425b"),
            },
        ),
        Model(
            "bge-m3",
            "BAAI/bge-m3",
            "5617a9f61b028005a4858fdac845db406aefb181",
            "",
            "MIT",
            {
                "1_Pooling/config.json": (191, "e54c164a07274f2eb45bb724f54a79d1efcc90c41573887cd9a29aeee0597352"),
                "config.json": (687, "26159e7ad065073448460117eb24b7a4572f6f4e78eadff65dc0a11c052449fa"),
                "config_sentence_transformers.json": (123, "1eef72430e7194a1e59680e635aed81ffa083f05668dbc5bb1c56c04c0999c38"),
                "modules.json": (349, "84e40c8e006c9b1d6c122e02cba9b02458120b5fb0c87b746c41e0207cf642cf"),
                "pytorch_model.bin": (2271145830, "b5e0ce3470abf5ef3831aa1bd5553b486803e83251590ab7ff35a117cf6aad38"),
                "sentence_bert_config.json": (54, "eb9b44b13c0f52a3b3685c3b1cbdea1ba8b04bea123b98f61610048940776eb1"),
                "tokenizer.json": (17098108, "21106b6d7dab2952c1d496fb21d5dc9db75c28ed361a05f5020bbba27810dd08"),
                "tokenizer_config.json": (444, "a62b2b6784f990259fddef5f16388693a8043be4f69179e6a5257eeb3f9abac4"),
            },
        ),
        Model(
            "Qwen3-Embedding-0.6B-GGUF",
            "Qwen/Qwen3-Embedding-0.6B-GGUF",
            "370f27d7550e0def9b39c1f16d3fbaa13aa67728",
            "",
            "Apache-2.0",
            {
                "Qwen3-Embedding-0.6B-Q8_0.gguf": (639150592, "06507c7b42688469c4e7298b0a1e16deff06caf291cf0a5b278c308249c3e439"),
            },
        ),
        # A copy, because the publisher's own repository asks for a login.
        Model(
            "embeddinggemma-300m",
            "unsloth/embeddinggemma-300m",
            "bfa3c846ac738e62aa61806ef9112d34acb1dc5a",
            "",
            "Gemma",
            {
                "1_Pooling/config.json": (312, "35bbd47d7fdf1e378db6130bcc668b09d1aa67a7bbf7c8f89a9c71f4cc8ebcc6"),
                "2_Dense/config.json": (134, "0661e5e0b67b8f8408ab31ab5d073a78972fc1dc24a49992a64796557e4f9e53"),
                "2_Dense/model.safetensors": (9437272, "c327f2acb00149676ade24a75e11eb6ebbd367f9ee050267ba56829d2979f702"),
                "3_Dense/config.json": (134, "8c4575c49353d63fb907878856ba94384635c3b2711fd5b7439e7f71888c66fc"),
                "3_Dense/model.safetensors": (9437272, "ffb6cc5162e11e2ce6bc2367e121ee3bbbc4e82e1ee26826bd7573d4948d81b8"),
                "config.json": (1488, "8f863f76e2d9c710cc833dc92efa898c9adfd41031c786507cc6b0e49c2e3e68"),
                "config_sentence_transformers.json": (997, "8eadac15526f83d8950aa8d962a7f4f6e3d678bea71689960194561f33a5f64f"),
                "model.safetensors": (1211486072, "cbf5a78393b6a033e0b8a63a57549964f7ed5c6fbeb4ba0694214f36123f2fd2"),
                "modules.json": (573, "5b5649645fb756dad1a8e2efe7872d3bb32bc00b93c95f276dd17f474eedccdc"),
                "sentence_bert_config.json": (58, "5ea26221ce733ace29a3897360e7c6ac8816b2ca0f7306657d69e594fece7325"),
                "tokenizer.json": (33385008, "6852f8d561078cc0cebe70ca03c5bfdd0d60a45f9d2e0e1e4cc05b68e9ec329e"),
                "tokenizer_config.json": (1155346, "9076840490613047bc9115963ee96b7702018b0d26ba644240bf856efda93118"),
            },
        ),
        Model(
            "embeddinggemma-300M-GGUF",
            "ggml-org/embeddinggemma-300M-GGUF",
            "0f741b5a6585bd53aeb15cd1372c56f2a0f65e12",
            "",
            "Gemma",
            {
                "embeddinggemma-300M-Q8_0.gguf": (333590944, "b5ce9d77a3fc4b3b39ccb5643c36777911cc4eb46a66962eadfa3f5f60490d63"),
            },
        ),
        Model(
            "harrier-oss-v1-270m",
            "microsoft/harrier-oss-v1-270m",
            "31de22b673913c7d658c0f03f792d77c2dcf8ebd",
            "",
            "MIT",
            {
                "1_Pooling/config.json": (296, "8a7a9b2999b00da31538ae2c357182df15e23f8d77412bb97e727edf0ce495cc"),
                "config.json": (1326, "f77ed9972d4c5d69e58c4e1ee831d8e38bdbacfa358dfe0ce9a9d1885528976c"),
                "config_sentence_transformers.json": (351, "ad2096929147368b5d0ba5322ea394d50911be4d348091c9f3b0ad06c3763d91"),
                "model.safetensors": (536221640, "90933b6826b61afd9331e0ebe3c0598b421a32eda5fb301a114fe36f306cb51a"),
                "modules.json": (349, "84e40c8e006c9b1d6c122e02cba9b02458120b5fb0c87b746c41e0207cf642cf"),
                "tokenizer.json": (33385008, "6852f8d561078cc0cebe70ca03c5bfdd0d60a45f9d2e0e1e4cc05b68e9ec329e"),
                "tokenizer_config.json": (1155377, "0227c7691ee78ae2e96b0cb7088a29caa74edb7be592d36d9479086b0bac403d"),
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
        Model(
            "gemma-3-270m-it-GGUF",
            "ggml-org/gemma-3-270m-it-GGUF",
            "e7647be17ae1108f2f605ed061ca0608b171afff",
            "",
            "Gemma",
            {
                "gemma-3-270m-it-Q8_0.gguf": (291545600, "0ef57d2c838458a1952664260dcba38e5bdda37494f3af732f06e4add24068e3"),
            },
        ),
        Model(
            "gemma-3-1b-it-GGUF",
            "ggml-org/gemma-3-1b-it-GGUF",
            "f9c28bcd85737ffc5aef028638d3341d49869c27",
            "",
            "Gemma",
            {
                "gemma-3-1b-it-Q4_K_M.gguf": (806058240, "8ccc5cd1f1b3602548715ae25a66ed73fd5dc68a210412eea643eb20eb75a135"),
            },
        ),
        Model(
            "gemma-3-1b-it-qat-GGUF",
            "ggml-org/gemma-3-1b-it-qat-GGUF",
            "c2531de7eec944fecd05bb2c23804c50d5a915c4",
            "",
            "Gemma",
            {
                "gemma-3-1b-it-qat-Q4_0.gguf": (720425600, "ef60e4e91a738c99ae9976b050657dfe68a4007a0ccca121b55ec0c413dccd58"),
            },
        ),
        Model(
            "gemma-3-270m-it",
            "unsloth/gemma-3-270m-it",
            "23cf460f6bb16954176b3ddcc8d4f250501458a9",
            "",
            "Gemma",
            {
                "chat_template.jinja": (1654, "af95fbef33b76a50e5f463ff9766f85ce84f5849d915c4bd6c1619d852ac3231"),
                "config.json": (1374, "2706d3533059c6e1086badab27cc234e8ca2228975c3f73eeaef7f57cb5ec1db"),
                "generation_config.json": (233, "be9e552870ff18a6c6beb0f6811030509c040d641e6972ce53c2fb540bbb4ba0"),
                "model.safetensors": (536223056, "700b710a9a99c295ed546647aa81cacf9f81f4c573ea2be613a0e2517a44afab"),
                "tokenizer.json": (33384568, "4667f2089529e8e7657cfb6d1c19910ae71ff5f28aa7ab2ff2763330affad795"),
                "tokenizer_config.json": (1157090, "be2182df1ad0ea735d336418896eb06e5cc2f59136e7aaeac5de2ec2197742ac"),
            },
        ),
        Model(
            "Qwen3.5-0.8B",
            "Qwen/Qwen3.5-0.8B",
            "2fc06364715b967f1860aea9cf38778875588b17",
            "",
            "Apache-2.0",
            {
                "chat_template.jinja": (7755, "273d8e0e683b885071fb17e08d71e5f2a5ddfb5309756181681de4f5a1822d80"),
                "config.json": (2907, "b90b86f35c8e6925ef74ee04d0e758f0a845c83a42089ad82bbaa948de9b4204"),
                "model.safetensors-00001-of-00001.safetensors": (1746942600, "04b1c301231dd422b8860db31311ab2721511346a32cb1e079c4c4e5f1fe4696"),
                "model.safetensors.index.json": (50900, "d8a08838a613b025eb7952ed9db11696213e57e76a375661ef5c12f9dd5dcf4e"),
                "tokenizer.json": (12807982, "5f9e4d4901a92b997e463c1f46055088b6cca5ca61a6522d1b9f64c4bb81cb42"),
                "tokenizer_config.json": (16709, "49e2b6e395f959f077f1e992b338919c0d4a9732fc6e613995e06557f843500c"),
            },
        ),
        Model(
            "Qwen3.5-0.8B-GGUF",
            "unsloth/Qwen3.5-0.8B-GGUF",
            "6ab461498e2023f6e3c1baea90a8f0fe38ab64d0",
            "",
            "Apache-2.0",
            {
                "Qwen3.5-0.8B-Q4_K_M.gguf": (532517120, "bd258782e35f7f458f8aced1adc053e6e92e89bc735ba3be89d38a06121dc517"),
            },
        ),
        Model(
            "Qwen3.5-0.8B-merged-GGUF",
            "ggml-org/Qwen3.5-0.8B-GGUF",
            "1c0b5292de5ccd62235595d1557c0d70d46c3d9d",
            "",
            "Apache-2.0",
            {
                "Qwen3.5-0.8B-Q8_0.gguf": (833590240, "49738991d8d1441056f9048043a518bf61ff8c83bb51eed9b621358f7797da30"),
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
        Model(
            "Qwen3.5-0.8B",
            "Qwen/Qwen3.5-0.8B",
            "2fc06364715b967f1860aea9cf38778875588b17",
            "",
            "Apache-2.0",
            {
                "chat_template.jinja": (7755, "273d8e0e683b885071fb17e08d71e5f2a5ddfb5309756181681de4f5a1822d80"),
                "tokenizer_config.json": (16709, "49e2b6e395f959f077f1e992b338919c0d4a9732fc6e613995e06557f843500c"),
            },
        ),
        Model(
            "Qwen3.5-4B",
            "Qwen/Qwen3.5-4B",
            "851bf6e806efd8d0a36b00ddf55e13ccb7b8cd0a",
            "",
            "Apache-2.0",
            {
                "chat_template.jinja": (7756, "a4aee8afcf2e0711942cf848899be66016f8d14a889ff9ede07bca099c28f715"),
                "tokenizer_config.json": (16710, "316230d6a809701f4db5ea8f8fc862bc3a6f3229c937c174e674ff3ca0a64ac8"),
            },
        ),
        Model(
            "gemma-3-1b-it",
            "unsloth/gemma-3-1b-it",
            "5b11413a10db4e486ef16a20101fd028f8f2499c",
            "",
            "Gemma",
            {
                "chat_template.jinja": (1532, "7de1c58e208eda46e9c7f86397df37ec49883aeece39fb961e0a6b24088dd3c4"),
                "tokenizer_config.json": (1158491, "a622f3103725cffe1f19deed01e8675cea4443bc3eff27680f9484e5dc4acf7b"),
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
        Model(
            "Qwen3.5-0.8B",
            "Qwen/Qwen3.5-0.8B",
            "2fc06364715b967f1860aea9cf38778875588b17",
            "",
            "Apache-2.0",
            {
                "tokenizer.json": (12807982, "5f9e4d4901a92b997e463c1f46055088b6cca5ca61a6522d1b9f64c4bb81cb42"),
                "tokenizer_config.json": (16709, "49e2b6e395f959f077f1e992b338919c0d4a9732fc6e613995e06557f843500c"),
            },
        ),
        Model(
            "Qwen3.5-4B",
            "Qwen/Qwen3.5-4B",
            "851bf6e806efd8d0a36b00ddf55e13ccb7b8cd0a",
            "",
            "Apache-2.0",
            {
                "tokenizer.json": (12807982, "5f9e4d4901a92b997e463c1f46055088b6cca5ca61a6522d1b9f64c4bb81cb42"),
                "tokenizer_config.json": (16710, "316230d6a809701f4db5ea8f8fc862bc3a6f3229c937c174e674ff3ca0a64ac8"),
            },
        ),
        Model(
            "gemma-3-1b-it",
            "unsloth/gemma-3-1b-it",
            "5b11413a10db4e486ef16a20101fd028f8f2499c",
            "",
            "Gemma",
            {
                "tokenizer.json": (33384568, "4667f2089529e8e7657cfb6d1c19910ae71ff5f28aa7ab2ff2763330affad795"),
                "tokenizer_config.json": (1158491, "a622f3103725cffe1f19deed01e8675cea4443bc3eff27680f9484e5dc4acf7b"),
            },
        ),
    ],
    # Only for speed: one file at a time, since together they are larger than 12 GB.
    "measuring": [
        Model(
            "gemma-3-4b-it-GGUF",
            "ggml-org/gemma-3-4b-it-GGUF",
            "d0976223747697cb51e056d85c532013931fe52e",
            "",
            "Gemma",
            {
                "gemma-3-4b-it-Q4_K_M.gguf": (2489757856, "882e8d2db44dc554fb0ea5077cb7e4bc49e7342a1f0da57901c0802ea21a0863"),
            },
        ),
        Model(
            "Qwen3.5-2B-GGUF",
            "unsloth/Qwen3.5-2B-GGUF",
            "f6d5376be1edb4d416d56da11e5397a961aca8ae",
            "",
            "Apache-2.0",
            {
                "Qwen3.5-2B-Q4_K_M.gguf": (1280835840, "aaf42c8b7c3cab2bf3d69c355048d4a0ee9973d48f16c731c0520ee914699223"),
            },
        ),
        Model(
            "Qwen3.5-4B-GGUF",
            "unsloth/Qwen3.5-4B-GGUF",
            "e87f176479d0855a907a41277aca2f8ee7a09523",
            "",
            "Apache-2.0",
            {
                "Qwen3.5-4B-Q4_K_M.gguf": (2740937888, "00fe7986ff5f6b463e62455821146049db6f9313603938a70800d1fb69ef11a4"),
            },
        ),
        Model(
            "Qwen3.5-9B-GGUF",
            "unsloth/Qwen3.5-9B-GGUF",
            "3885219b6810b007914f3a7950a8d1b469d598a5",
            "",
            "Apache-2.0",
            {
                "Qwen3.5-9B-Q4_K_M.gguf": (5680522464, "03b74727a860a56338e042c4420bb3f04b2fec5734175f4cb9fa853daf52b7e8"),
            },
        ),
        Model(
            "bge-m3-Q8_0-GGUF",
            "ggml-org/bge-m3-Q8_0-GGUF",
            "9eba04c5d75ba5a1595e45de734d36bef4e5cb98",
            "",
            "MIT",
            {
                "bge-m3-q8_0.gguf": (634553760, "aa473d51f451a22f0fcf39ba3330c14bed38a385712b1113440f69df4047a173"),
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
    command.add_argument("--only", metavar="model", help="one folder of the set, as list names it")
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
    models = [model for model in SETS[args.set] if args.only in (None, model.folder)]
    if not models:
        parser.error(f"the set {args.set} has no {args.only}")
    try:
        fetch(models, args.to)
    except FetchError as error:
        print(f"models.py: {error}", file=sys.stderr)
        return 1
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
