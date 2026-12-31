#!/usr/bin/env python3
"""Writes the OCR corpus: tests/assets/verification/conformance/ocr (cases/ocr.zip, source.json).

Lines of text that this tool draws, with what Tesseract 5.5.0 reads in them with its own models: the words, where they come
from, how sure they are, and where each character is. Then whole pages that Chrome draws, some of them turned, blurred or dark,
with the text they were made from. The models are those of tessdata_fast, that for Vietnamese whole and the others without their
lists of words, which are most of their size.

Usage: python3 tools/conformance/ocr_generate.py FOLDER
       (needs g++, libtesseract.so.5 5.5.0 and liblept.so.6 with their headers' sources, google-chrome, Pillow with Raqm, numpy
       and the Liberation fonts; FOLDER has tesseract/ and leptonica/, the sources whose addresses are in source.json;
       inc/, their headers as an installation has them; tessdata/ with the models; and fonts/jp.ttf and fonts/ar.ttf, Noto Sans
       JP and Noto Naskh Arabic)
"""

import hashlib
import html
import json
import random
import struct
import subprocess
import sys
import tempfile
import zipfile
from pathlib import Path

import numpy as np
from PIL import Image, ImageDraw, ImageFilter, ImageFont

ROOT = Path(__file__).resolve().parents[2] / "tests" / "assets" / "verification" / "conformance" / "ocr"
LIBRARIES = Path("/usr/lib/x86_64-linux-gnu")
LIBERATION = "/usr/share/fonts/truetype/liberation/Liberation"
WORD_LISTS = (18, 19, 20)
WHOLE = "vie"
SEPARATOR = "\x1f"

ORACLE = r"""
#include <algorithm>
#include <cstdio>
#include <cstring>
#include <leptonica/allheaders.h>
#include "lstmrecognizer.h"
#include "recodebeam.h"
#include "pageres.h"
#include "imagedata.h"
using namespace tesseract;
int main(int argc, char **argv) {
  TessdataManager model;
  // Without the name of a language, it leaves the lists of words out.
  LSTMRecognizer recognizer("");
  if (!model.Init(argv[1]) || !recognizer.Load(recognizer.ccutil_.params(), "eng", &model)) return 1;
  for (int i = 2; i < argc; ++i) {
    ImageData line(false, pixRead(argv[i]));
    PointerVector<tesseract::WERD_RES> words;
    tesseract::TBOX box(0, 0, 32000, 100);
    recognizer.RecognizeLine(line, 0.7f, false, -25.0f / 7.0f, box, &words, 0, 0);
    for (int w = 0; w < words.size(); ++w) {
      auto *word = words[w];
      printf("%s%d %d %.6g %s", w ? "\x1f" : "", word->word->space() > 0, word->best_choice->permuter(),
             std::min(word->space_certainty, word->best_choice->certainty()), word->best_choice->unichar_string().c_str());
      C_BLOB_IT it(word->word->cblob_list());
      for (it.mark_cycle_pt(); !it.cycled_list(); it.forward())
        printf(" %d-%d", it.data()->bounding_box().left(), it.data()->bounding_box().right());
    }
    printf("\n");
  }
}
"""

LINES = {
    "eng": [
        "The quick brown fox jumps over 13 lazy dogs.",
        "“Well,” she said, “that’s $1,234.56 (net) — e.g. 7%.”",
        "http://example.org/a_b?c=1&d=2 [see p. 45]",
        "iiillll1111 |||| O0O0 rn m cl d",
        "difference between office and affluent",
    ],
    "vie": [
        "Tiếng Việt có sáu thanh điệu và nhiều dấu phụ.",
        "Hà Nội, ngày 28 tháng 12 năm 2026: trời mưa rất to.",
        "(Công thức) cần 250 g bột mì, bơ và “hai quả trứng”.",
    ],
    "jpn": ["吾輩は猫である。名前はまだ無い。", "東京都の人口は約1400万人です。", "カタカナとひらがなと漢字を混ぜる"],
    "ara": ["السلام عليكم ورحمة الله وبركاته", "كتاب جديد عن تاريخ العلوم"],
}

SENTENCES = {
    "eng": [
        "The harbour was quiet when the first boats came home.",
        "Nobody had expected 42 letters to arrive on a single morning.",
        "She counted the coins twice, wrote the sum down, and closed the ledger.",
        "A narrow road leads from the mill to the old stone bridge.",
        "In 1987 the library moved to a larger building near the station.",
        "Most of the maps were drawn by hand; only three were printed.",
        "The recipe needs flour, butter, two eggs and a little patience.",
        "Every window on the north side had been painted green.",
    ],
    "vie": [
        "Bến cảng yên tĩnh khi những chiếc thuyền đầu tiên trở về.",
        "Không ai nghĩ rằng 42 lá thư sẽ đến trong một buổi sáng.",
        "Cô đếm số tiền hai lần, ghi lại tổng số rồi đóng quyển sổ.",
        "Một con đường nhỏ dẫn từ cối xay đến cây cầu đá cũ.",
        "Năm 1987 thư viện chuyển đến một tòa nhà lớn hơn gần nhà ga.",
        "Ngày mai có thể mưa, nhưng buổi chiều trời sẽ khô ráo.",
    ],
    "jpn": [
        "最初の船が戻ってきたとき、港は静かだった。",
        "一朝に42通の手紙が届くとは誰も思わなかった。",
        "彼女は硬貨を二度数え、合計を書いて帳簿を閉じた。",
        "細い道が水車小屋から古い石橋まで続いている。",
        "1987年に図書館は駅の近くの大きな建物に移った。",
    ],
    "ara": [
        "كان الميناء هادئا عندما عادت القوارب الأولى.",
        "لم يتوقع أحد أن تصل رسائل كثيرة في صباح واحد.",
        "عدت النقود مرتين ثم كتبت المجموع وأغلقت الدفتر.",
        "طريق ضيق يؤدي من الطاحونة إلى الجسر الحجري القديم.",
        "انتقلت المكتبة إلى مبنى أكبر بالقرب من المحطة.",
    ],
}

PAGES = [
    ("eng", "columns", ""),
    ("eng", "columns", "skew"),
    ("eng", "plain", "noise"),
    ("eng", "table", ""),
    ("eng", "listing", "down"),
    ("eng", "dark", ""),
    ("vie", "plain", "side"),
    ("vie", "columns", "shade"),
    ("vie", "dark", ""),
    ("jpn", "plain", ""),
    ("jpn", "columns", ""),
    ("ara", "columns", ""),
    ("ara", "table", ""),
]


def without_word_lists(model: bytes) -> bytes:
    count = struct.unpack_from("<i", model)[0]
    starts = struct.unpack_from(f"<{count}q", model, 4)
    parts, end = {}, len(model)
    for i in reversed(range(count)):
        if starts[i] >= 0:
            parts[i] = model[starts[i] : end]
            end = starts[i]
    out, places, at = b"", [], 4 + 8 * count
    for i in range(count):
        part = parts.get(i) if i not in WORD_LISTS else None
        places.append(-1 if part is None else at + len(out))
        out += part or b""
    return struct.pack(f"<i{count}q", count, *places) + out


def draw_lines(folder: Path, fonts: Path) -> dict[str, list[Path]]:
    noise = random.Random(5)
    files, n = {}, 0
    for language, texts in LINES.items():
        names = {"jpn": [str(fonts / "jp.ttf")], "ara": [str(fonts / "ar.ttf")]}.get(
            language, [f"{LIBERATION}{name}.ttf" for name in ("Serif-Regular", "Sans-Bold", "Mono-Regular", "Serif-Italic")]
        )
        for text in texts:
            for name in names:
                for size in (9, 14, 22, 33, 60):
                    font = ImageFont.truetype(name, size)
                    left, top, right, bottom = font.getbbox(text)
                    kind = n % 6
                    ink, paper = {3: (70, 190), 4: (250, 20)}.get(kind, (0, 255))
                    line = Image.new("L", (int(right - left + size), int(bottom - top + size // 2)), paper)
                    ImageDraw.Draw(line).text((size // 2 - left, size // 4 - top), text, font=font, fill=ink)
                    if kind == 1:
                        line = line.filter(ImageFilter.GaussianBlur(size / 30))
                    if kind in (2, 3) and size < 60:
                        line = Image.frombytes("L", line.size, bytes(max(0, min(255, int(p + noise.gauss(0, 18)))) for p in line.tobytes()))
                    if kind == 5:
                        line = line.rotate(1.2, fillcolor=paper)
                    files.setdefault(language, []).append(folder / f"{language}-{n:03}.pgm")
                    line.save(files[language][-1])
                    n += 1
    for name, size, grey in (("blank", (300, 40), 255), ("narrow", (2, 40), 255), ("flat", (200, 1), 200)):
        files["eng"].append(folder / f"eng-{name}.pgm")
        Image.new("L", size, grey).save(files["eng"][-1])
    return files


def write_page(language: str, kind: str, rnd: random.Random) -> tuple[str, list[str]]:
    space = "" if language == "jpn" else " "

    def text(count: int) -> str:
        return space.join(rnd.choice(SENTENCES[language]) for _ in range(count))

    title = rnd.choice(SENTENCES[language]).strip(".。")
    if kind == "plain":
        parts = [text(4) for _ in range(4)]
        return f"<h1>{title}</h1>" + "".join(f"<p>{p}</p>" for p in parts), [title, *parts]
    if kind == "columns":
        parts, foot = [text(3) for _ in range(6)], text(2)
        columns = "".join(f"<p>{p}</p>" for p in parts)
        style = "column-count:2;column-gap:36px"
        return f"<h1>{title}</h1><div style='{style}'>{columns}</div><p>{foot}</p>", [title, *parts, foot]
    if kind == "table":
        words = [word for s in SENTENCES[language] for word in s.strip(".").replace(",", "").split(" ") if len(word) > 3]
        rows = [[rnd.choice(words), rnd.choice(words), str(rnd.randint(100, 9999))] for _ in range(8)]
        before, after = text(2), text(2)
        table = "".join("<tr>" + "".join(f"<td>{cell}</td>" for cell in row) + "</tr>" for row in rows)
        return (
            f"<p>{before}</p><table style='width:90%' cellpadding=5>{table}</table><p>{after}</p>",
            [before, *(cell for row in rows for cell in row), after],
        )
    if kind == "listing":
        first, items = text(1), [text(1) for _ in range(9)]
        listed = "".join(f"<li style='margin:6px'>{item}</li>" for item in items)
        return f"<p>{first}</p><ol style='padding-left:50px'>{listed}</ol>", [
            first,
            *(f"{i + 1}. {item}" for i, item in enumerate(items)),
        ]
    head, body, foot = text(3), text(4), text(2)
    return (
        f"<div style='background:#1b2a4a;color:#f4f4f4;padding:22px'><h2>{title}</h2><p>{head}</p></div><p>{body}</p>"
        f"<p style='background:#ffe9a8;padding:10px;color:#663300'>{foot}</p>",
        [title, head, body, foot],
    )


def spoil(page: Image.Image, how: str) -> Image.Image:
    if how == "skew":
        return page.rotate(-3.3, resample=Image.BICUBIC, expand=True, fillcolor=255)
    if how == "side":
        return page.rotate(90, expand=True)
    if how == "down":
        return page.rotate(180)
    grey = np.asarray(page).astype(float)
    if how == "noise":
        page = page.resize((page.width * 5 // 8, page.height * 5 // 8), Image.BICUBIC)
        grey = np.asarray(page).astype(float)
        noise = np.random.default_rng(7).normal(0, 14, grey.shape)
        # In steps of eight, because noise does not pack.
        grey = (np.clip(grey * 0.75 + 30 + noise, 0, 255) // 8) * 8
    if how == "shade":
        grey = grey * np.linspace(0.35, 1, page.width)[None, :] * np.linspace(1, 0.7, page.height)[:, None]
    return Image.fromarray(grey.astype("uint8"))


def draw_page(folder: Path, fonts: Path, language: str, kind: str, how: str) -> tuple[bytes, list[str]]:
    body, text = write_page(language, kind, random.Random(f"{language} {kind}"))
    family = {"jpn": "jp", "ara": "ar"}.get(language, "Liberation Serif")
    faces = "".join(f"@font-face{{font-family:{name};src:url(file://{fonts / name}.ttf)}}" for name in ("jp", "ar"))
    source, picture = folder / "page.html", folder / "page.png"
    source.write_text(
        f"<!DOCTYPE html><meta charset=utf-8><style>{faces}*{{font-family:{family}!important}}body{{width:740px;margin:40px;"
        f"font-size:17px;line-height:1.4}}</style><body dir={'rtl' if language == 'ara' else 'ltr'}>{body}",
        encoding="utf-8",
    )
    picture.unlink(missing_ok=True)
    subprocess.run(
        ["google-chrome", "--headless=new", "--no-sandbox", "--disable-gpu", "--hide-scrollbars", "--force-device-scale-factor=2"]
        + [f"--user-data-dir={folder}/chrome", "--window-size=820,1160", f"--screenshot={picture}", f"file://{source}"],
        check=True,
        capture_output=True,
        timeout=60,
    )
    spoil(Image.open(picture).convert("L"), how).save(folder / "out.png", optimize=True)
    return (folder / "out.png").read_bytes(), [html.unescape(part) for part in text]


def main() -> int:
    if len(sys.argv) != 2:
        print(__doc__)
        return 2
    base = Path(sys.argv[1]).resolve()
    files: dict[str, bytes] = {}
    cases: dict[str, object] = {"lines": {}, "pages": {}}
    with tempfile.TemporaryDirectory(dir=base) as name:
        folder = Path(name)
        (folder / "oracle.cpp").write_text(ORACLE)
        sources = base / "tesseract"
        places = [base / "inc", sources / "include", *(p for p in (sources / "src").iterdir() if p.is_dir())]
        subprocess.run(
            ["g++", "-std=c++20", "-O1", "-DFAST_FLOAT", "-fno-access-control", "-w", *(f"-I{p}" for p in places)]
            + [str(folder / "oracle.cpp"), str(LIBRARIES / "libtesseract.so.5"), str(LIBRARIES / "libleptonica.so.6")]
            + ["-o", str(folder / "oracle")],
            check=True,
        )
        for language, lines in draw_lines(folder, base / "fonts").items():
            model = (base / "tessdata" / f"{language}.traineddata").read_bytes()
            model = model if language == WHOLE else without_word_lists(model)
            files[f"models/{language}.traineddata"] = model
            (folder / "model").write_bytes(model)
            run = subprocess.run([str(folder / "oracle"), str(folder / "model"), *map(str, lines)], check=True, capture_output=True)
            read = run.stdout.decode().split("\n")[:-1]
            assert len(read) == len(lines), language
            for line, words in zip(lines, read):
                files[f"lines/{line.name}"] = line.read_bytes()
                cases["lines"][line.name] = words.split(SEPARATOR) if words else []
        for language, kind, how in PAGES:
            page = "-".join(filter(None, (language, kind, how))) + ".png"
            files[f"pages/{page}"], cases["pages"][page] = draw_page(folder, base / "fonts", language, kind, how)
    files["cases.json"] = json.dumps(cases, ensure_ascii=False, indent=0).encode()
    (ROOT / "cases").mkdir(parents=True, exist_ok=True)
    archive = ROOT / "cases" / "ocr.zip"
    with zipfile.ZipFile(archive, "w", zipfile.ZIP_DEFLATED, compresslevel=9) as out:
        for path, data in sorted(files.items()):
            entry = zipfile.ZipInfo(path, (1980, 1, 1, 0, 0, 0))
            entry.compress_type = zipfile.ZIP_DEFLATED
            out.writestr(entry, data)
    source = {
        "generator": "tools/conformance/ocr_generate.py",
        "tesseract": "https://github.com/tesseract-ocr/tesseract/archive/refs/tags/5.5.0.tar.gz",
        "leptonica": "https://github.com/DanBloomberg/leptonica",
        "models": "https://github.com/tesseract-ocr/tessdata_fast",
        "licence": "The models are Apache-2.0; the lines and pages were drawn by the generator",
        "models_sha256": {
            language: hashlib.sha256((base / "tessdata" / f"{language}.traineddata").read_bytes()).hexdigest() for language in LINES
        },
        "sha256": {"cases/ocr.zip": hashlib.sha256(archive.read_bytes()).hexdigest()},
    }
    (ROOT / "source.json").write_text(json.dumps(source, indent=2) + "\n")
    print(f"{len(cases['lines'])} lines, {len(cases['pages'])} pages, {archive.stat().st_size} bytes")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
