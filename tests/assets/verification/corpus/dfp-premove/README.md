# Pre-move .dfp fixtures

Written on darkfoto `build/imaging-1b` before the engine moved into darkraise-framework, by the
`PreMoveDfpGenerator` test (the commit that adds these files also adds it; the next commit deletes it).

- `raster`: `TestDocs.TwoLayerRgb8(px: 512)`.
- `kitchen-sink-8`, `kitchen-sink-16`: `TestDocs.KitchenSink` at each depth (every layer kind).
- `psd-layered`: `corpus/psd/groups-adjustments-text-rgb8.psd` through the layered PSD import.
- `raw-linked`: the Sony stand-in opened through `FixtureRawDecoder` (D-IM13) into Develop.

Each `<name>.rewrite.dfp` is what the same build wrote after opening `<name>.dfp`; the generator wrote
it twice and checked the two matched. `PreMoveDfpTests` requires every later build to write it again.
Generated with .NET 10.0.12 on x64. Tile bytes come from the runtime's zlib, and the manifest records a
CRC over each compressed chunk, so a runtime that compresses differently changes `manifest.json` and
`tiles/...` together while `mimetype`, `profiles/...` and `metadata/...` still match. `PreMoveDfpTests`
lists every differing entry: that pattern is a runtime change, and any other difference is an engine one.
The one difference the test allows is that the tile map of a later build leaves out the tiles of zeros.
Never regenerate these after the move: they are the record
of the pre-move engine.
