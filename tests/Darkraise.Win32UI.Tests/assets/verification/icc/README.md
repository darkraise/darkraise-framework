# ICC fixtures

Generated once by LittleCMS 2.19.1 (`native/win-x64/lcms2.dll` as vendored on 2026-08-07) through
`tests/Darkfoto.Engine.Tests/Color/IccFixtureGenerator.cs`, run with `DARKFOTO_WRITE_ICC_FIXTURES=1`.
The generator and the LittleCMS bindings are removed once the managed reader is proven against
LittleCMS (spec D-IM5); the generator stays readable in git history at the commit that adds these
files. Do not regenerate them by hand: every test that reads a profile reads these bytes.

| File | What it covers |
|---|---|
| `srgb.icc` | `cmsCreate_sRGBProfile`, v4 |
| `gamma-1.8.icc`, `gamma-2.2.icc`, `gamma-2.6.icc` | sRGB primaries, D65 white, pure gamma (`IccTestProfiles.SRgbPrimariesWithGamma`) |
| `v2-srgb.icc`, `v2-gamma-2.2.icc` | the same written as v2.1 (`curveType`, `textDescriptionType`) |
| `table-256.icc` | a 256-entry tabulated curve, y = x² |
| `para-type1.icc` … `para-type4.icc` | ICC parametric functions 1 to 4 |
| `gray.icc` | a gray profile |
| `desc-*.icc` | non-ASCII, empty and multi-language descriptions |
| `bad-*.icc` | malformed profiles, each one fault |
