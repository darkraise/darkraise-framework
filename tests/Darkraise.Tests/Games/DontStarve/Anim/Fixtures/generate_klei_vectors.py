# Generates the Klei/PIL oracle vectors for the C# tests. Run with the scml compiler's bundled
# interpreter (Python 2.7 + PIL 1.1.7):
#   "D:\Games Modding\DST\Tools\scml compiler\buildtools\windows\Python27\python.exe" -E -s -B generate_klei_vectors.py
# (-B: never write .pyc files beside Klei's modules.)
import sys, os, json, base64, random
TOOLS = r"D:\Games Modding\DST\Tools\scml compiler"
sys.path.insert(0, os.path.join(TOOLS, r"buildtools\windows\Python27\Lib\site-packages"))
sys.path.insert(0, os.path.join(TOOLS, r"tools\scripts"))
import Image
import optimizeimage
from klei import atlas
OUT = os.path.dirname(os.path.abspath(__file__))
rnd = random.Random(20261027)

def img(w, h, kind):
    im = Image.new("RGBA", (w, h))
    px = im.load()
    for y in range(h):
        for x in range(w):
            if kind == "noise":
                px[x, y] = (rnd.randrange(256), rnd.randrange(256), rnd.randrange(256), rnd.randrange(256))
            elif kind == "blob":
                d = ((x - w / 2.0) ** 2 + (y - h / 2.0) ** 2) ** 0.5
                a = 255 if d < min(w, h) * 0.3 else (128 if d < min(w, h) * 0.45 else 0)
                px[x, y] = ((x * 7) % 256, (y * 5) % 256, 90, a)
            elif kind == "opaque":
                px[x, y] = (200, 100, 50, 255)
    return im

def b64(im):
    return base64.b64encode(im.tostring())

def pil_vectors():
    cases = []
    for (w, h, tw, th) in [(7, 5, 3, 2), (16, 16, 8, 8), (16, 16, 16, 16), (33, 17, 16, 8), (64, 40, 5, 3),
                           (3, 9, 1, 4), (10, 10, 20, 5), (5, 3, 2, 1)]:
        src = img(w, h, "noise")
        dst = src.resize((tw, th), Image.ANTIALIAS)
        cases.append({"w": w, "h": h, "tw": tw, "th": th, "src": b64(src), "dst": b64(dst)})
    return cases

def region_vectors():
    cases = []
    for (w, h, kind) in [(64, 64, "blob"), (100, 37, "blob"), (130, 130, "blob"), (40, 40, "opaque"), (31, 70, "noise")]:
        src = img(w, h, kind)
        r = optimizeimage.GetImageRegions(src, 32)
        cases.append({"w": w, "h": h, "src": b64(src),
                      "alpha": [[b.x, b.y, b.w, b.h] for b in r.alpha],
                      "opaque": [[b.x, b.y, b.w, b.h] for b in r.opaque]})
    return cases

class Named(object):
    pass

def atlas_case(sizes, max_size, square, with_pixels):
    ims = []
    for (name, w, h) in sizes:
        im = img(w, h, "blob") if with_pixels else Image.new("RGBA", (w, h))
        im.name = name
        ims.append(im)
    result = atlas.Atlas(ims, "atlas", max_size=max_size, ignore_exceptions=True, force_square=square)
    pages, bboxes, deviates, mips = [], {}, False, None
    for idx in sorted(result.keys()):
        page = result[idx]
        pw, ph = page.mips[0].im.size
        pages.append([pw, ph])
        for name, bb in page.bboxes.items():
            bboxes[name] = [idx, bb.x, bb.y, bb.w, bb.h]
            if bb.x + bb.w > pw or bb.y + bb.h > ph:
                deviates = True
        if with_pixels and idx == 0:
            mips = [[m.im.size[0], m.im.size[1], b64(m.im)] for m in page.mips]
    case = {"maxSize": max_size, "square": square, "sizes": sizes, "pages": pages, "bboxes": bboxes,
            "deviates": deviates, "mips": mips}
    if with_pixels:
        case["srcs"] = dict((im.name, b64(im)) for im in ims)
    return case

def atlas_vectors():
    cases = [atlas_case([["a", 13, 9], ["b", 8, 8], ["c", 30, 5]], 2048, False, True)]
    for n, max_size in [(12, 2048), (40, 2048), (30, 128), (60, 256)]:
        sizes = [["i%d" % i, rnd.randrange(1, 90), rnd.randrange(1, 90)] for i in range(n)]
        cases.append(atlas_case(sizes, max_size, False, False))
        cases.append(atlas_case(sizes, max_size, True, False))
    return cases

for name, data in [("pil-antialias.json", pil_vectors()), ("klei-regions.json", region_vectors()),
                   ("klei-atlas.json", atlas_vectors())]:
    with open(os.path.join(OUT, name), "w") as f:
        json.dump(data, f, indent=0, sort_keys=True)
print("ok")
