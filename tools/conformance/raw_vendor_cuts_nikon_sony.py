"""The recipes of conformance/raw-vendor-nikon-sony (raw_vendor_cut.py)."""

from raw_vendor_cut import packed_rows, tiff_rows, tile_rows

RECIPES = {
    "nikon-d3-lossy-type-2-split-curve": tiff_rows(48),
    "nikon-d780-12-bits": tiff_rows(32, slack=1.5),
    "sony-dslr-a700": packed_rows(48),
    "sony-ilce-1m2-lossless": tile_rows(512, 512),
}
