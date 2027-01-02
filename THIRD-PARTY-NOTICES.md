# Third-Party Notices

This repository embeds assets derived from the following third-party projects.
Their license texts are reproduced below as required by their terms.

## Lucide Icons

The icon geometry embedded in `Darkraise.WpfEx` (`Controls/IconData.cs`, ~1900 icons)
and the inline icon paths used by `Darkraise.Win32UI` (icon painters, `FileIconMap`)
are derived from the [Lucide](https://lucide.dev) icon set.

ISC License

Copyright (c) for portions of Lucide are held by Cole Bemis 2013-2022 as part of Feather (MIT).
All other copyright (c) for Lucide are held by Lucide Contributors 2022.

Permission to use, copy, modify, and/or distribute this software for any
purpose with or without fee is hereby granted, provided that the above
copyright notice and this permission notice appear in all copies.

THE SOFTWARE IS PROVIDED "AS IS" AND THE AUTHOR DISCLAIMS ALL WARRANTIES WITH
REGARD TO THIS SOFTWARE INCLUDING ALL IMPLIED WARRANTIES OF MERCHANTABILITY
AND FITNESS. IN NO EVENT SHALL THE AUTHOR BE LIABLE FOR ANY SPECIAL, DIRECT,
INDIRECT, OR CONSEQUENTIAL DAMAGES OR ANY DAMAGES WHATSOEVER RESULTING FROM
LOSS OF USE, DATA OR PROFITS, WHETHER IN AN ACTION OF CONTRACT, NEGLIGENCE OR
OTHER TORTIOUS ACTION, ARISING OUT OF OR IN CONNECTION WITH THE USE OR
PERFORMANCE OF THIS SOFTWARE.

### Feather Icons (portions, via Lucide)

MIT License

Copyright (c) 2013-2022 Cole Bemis

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.

## space-rangers-quest

The text quest reader, formula language and random generator under
`src/Darkraise/Games/SpaceRanger/Quests/` are ported from, and the test quests in
`tests/Darkraise.Core.Tests/Games/SpaceRanger/Quests/Fixtures/` are copied from,
[space-rangers-quest](https://github.com/roginvs/space-rangers-quest) at commit
`8d9a321365b3a462965dd089283cb18b2089253c`.

MIT License

Copyright (c) 2023 Vasilii Rogin

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.

## PngSuite

The PNG conformance corpus in `tests/assets/verification/conformance/png/cases/`
is PngSuite version 2017-07-19 by Willem van Schaik, taken unchanged from
`http://www.schaik.com/pngsuite/PngSuite-2017jul19.tgz`
(SHA-256 `0294b244c95a8342c01b00010cf34abdcabc7c6a34fd0fe1bd963917537bfdc8`).

Permission to use, copy, modify and distribute these images for any purpose and without fee is hereby granted. (c) Willem van Schaik, 1996, 2011.

## Kodak Lossless True Color Image Suite

The PNG benchmark corpus in `tests/assets/verification/benchmark/png/images/`
is the Kodak Lossless True Color Image Suite (`kodim01.png` to `kodim24.png`),
taken unchanged from `https://r0k.us/graphics/kodak/`; each file's URL, size and
SHA-256 are pinned in `tests/assets/verification/benchmark/png/source.json`.
The JPEG benchmark corpus in `tests/assets/verification/benchmark/jpeg/images/` is
made from those files (quality 90 JPEGs, baseline and progressive); its
`source.json` names the file each one is derived from.

The suite was released by the Eastman Kodak Company for unrestricted usage. This
wording comes from secondary citation: the source page refused scripted reads
when the files were fetched on 2026-11-27.

## SharpFuzz

The fuzz harness executable `tests/Darkraise.Fuzzing` references
[SharpFuzz](https://github.com/Metalnem/sharpfuzz) 2.3.0 as a NuGet package, and its campaigns
instrument a copy of `Darkraise.dll` with the `SharpFuzz.CommandLine` 2.3.0 tool. No other project
references it, and nothing in this repository ships it.

MIT License

Copyright (c) 2018 Nemanja Mijailovic

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.

### dnlib (via SharpFuzz)

SharpFuzz depends on [dnlib](https://github.com/0xd4d/dnlib), which it uses to rewrite the
instrumented assembly.

Copyright (C) 2012-2026 de4dot@gmail.com

Permission is hereby granted, free of charge, to any person obtaining
a copy of this software and associated documentation files (the
"Software"), to deal in the Software without restriction, including
without limitation the rights to use, copy, modify, merge, publish,
distribute, sublicense, and/or sell copies of the Software, and to
permit persons to whom the Software is furnished to do so, subject to
the following conditions:

The above copyright notice and this permission notice shall be
included in all copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND,
EXPRESS OR IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF
MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT.
IN NO EVENT SHALL THE AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY
CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION OF CONTRACT,
TORT OR OTHERWISE, ARISING FROM, OUT OF OR IN CONNECTION WITH THE
SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.

## libfuzzer-dotnet

The libFuzzer driver `tools/fuzz/libfuzzer-dotnet.cc` is vendored unpatched from
[libfuzzer-dotnet](https://github.com/Metalnem/libfuzzer-dotnet) at commit
`bd39d4e88d715ab460a929943645be2a186cde52`, below its origin header.

MIT License

Copyright (c) 2019 Nemanja Mijailovic

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.

## libjpeg-turbo

The JPEG code that carries an origin header naming [libjpeg-turbo](https://github.com/libjpeg-turbo/libjpeg-turbo)
is ported to C# from release `3.1.4.1` (commit `9217719d3a58633923b096af4c1d50d304768a64`):

- the entropy coding, DCT, colour conversion and resampling code under `src/Darkraise/IO/Compression`,
  `src/Darkraise/Imaging/Codecs/Dct` and `src/Darkraise/Imaging/Pixels`;
- the decoder under `src/Darkraise/Imaging/Codecs/Jpeg`: `JpegMarkerReader.cs` and `JpegMetadataCollector.cs`
  (from `jdmarker.c`), `JpegFrame.cs` (the frame, component and scan structures of `jpeglib.h`),
  `JpegColorSpaceRules.cs` (`jdapimin.c`), `HuffmanScanDecoder.cs` and
  `JpegHuffmanDerivedTable.cs` (`jdhuff.c`), `HuffmanScanDecoder.Progressive.cs` (`jdphuff.c`),
  `ArithmeticScanDecoder.cs` (`jdarith.c`), `LosslessScanDecoder.cs` (`jdlossls.c`, `jddiffct.c`, `jdlhuff.c`),
  `JpegCoefficientStore.cs` (`jdcoefct.c`), `JpegOutputStage.cs` (`jdmainct.c`, `jdsample.c`), `JpegScalePlan.cs`
  (`jdmaster.c`) and `JpegStandardHuffmanTables.cs` (`jstdhuff.c`);
- the encoder in the same folder: `JpegEncoder.cs` (`jcparam.c`, `jcmaster.c`, `jcprepct.c`, `jcsample.c`,
  `jccoefct.c`, `jcdctmgr.c`), `HuffmanScanEncoder.cs` and `JpegGenOptimalTable.cs` (`jchuff.c`),
  `HuffmanScanEncoder.Progressive.cs` (`jcphuff.c`) and `JpegMarkerWriter.cs` (`jcmarker.c`, `jcicc.c`).

This software is based in part on the work of the Independent JPEG Group.

### IJG License

The authors make NO WARRANTY or representation, either express or implied,
with respect to this software, its quality, accuracy, merchantability, or
fitness for a particular purpose.  This software is provided "AS IS", and you,
its user, assume the entire risk as to its quality and accuracy.

This software is copyright (C) 1991-2020, Thomas G. Lane, Guido Vollbeding.
All Rights Reserved except as specified below.

Permission is hereby granted to use, copy, modify, and distribute this
software (or portions thereof) for any purpose, without fee, subject to these
conditions:
(1) If any part of the source code for this software is distributed, then this
README file must be included, with this copyright and no-warranty notice
unaltered; and any additions, deletions, or changes to the original files
must be clearly indicated in accompanying documentation.
(2) If only executable code is distributed, then the accompanying
documentation must state that "this software is based in part on the work of
the Independent JPEG Group".
(3) Permission for use of this software is granted only if the user accepts
full responsibility for any undesirable consequences; the authors accept
NO LIABILITY for damages of any kind.

These conditions apply to any software derived from or based on the IJG code,
not just to the unmodified library.  If you use our work, you ought to
acknowledge us.

Permission is NOT granted for the use of any IJG author's name or company name
in advertising or publicity relating to this software or products derived from
it.  This software may be referred to only as "the Independent JPEG Group's
software".

We specifically permit and encourage the use of this software as the basis of
commercial products, provided that all warranty or liability claims are
assumed by the product vendor.

### Modified (3-clause) BSD License

Copyright (C) 2009-2026 D. R. Commander.  All Rights Reserved.
Copyright (C) 2015 Viktor Szathmáry.  All Rights Reserved.

Redistribution and use in source and binary forms, with or without
modification, are permitted provided that the following conditions are met:

- Redistributions of source code must retain the above copyright notice,
  this list of conditions and the following disclaimer.
- Redistributions in binary form must reproduce the above copyright notice,
  this list of conditions and the following disclaimer in the documentation
  and/or other materials provided with the distribution.
- Neither the name of the libjpeg-turbo Project nor the names of its
  contributors may be used to endorse or promote products derived from this
  software without specific prior written permission.

THIS SOFTWARE IS PROVIDED BY THE COPYRIGHT HOLDERS AND CONTRIBUTORS "AS IS",
AND ANY EXPRESS OR IMPLIED WARRANTIES, INCLUDING, BUT NOT LIMITED TO, THE
IMPLIED WARRANTIES OF MERCHANTABILITY AND FITNESS FOR A PARTICULAR PURPOSE
ARE DISCLAIMED.  IN NO EVENT SHALL THE COPYRIGHT HOLDERS OR CONTRIBUTORS BE
LIABLE FOR ANY DIRECT, INDIRECT, INCIDENTAL, SPECIAL, EXEMPLARY, OR
CONSEQUENTIAL DAMAGES (INCLUDING, BUT NOT LIMITED TO, PROCUREMENT OF
SUBSTITUTE GOODS OR SERVICES; LOSS OF USE, DATA, OR PROFITS; OR BUSINESS
INTERRUPTION) HOWEVER CAUSED AND ON ANY THEORY OF LIABILITY, WHETHER IN
CONTRACT, STRICT LIABILITY, OR TORT (INCLUDING NEGLIGENCE OR OTHERWISE)
ARISING IN ANY WAY OUT OF THE USE OF THIS SOFTWARE, EVEN IF ADVISED OF THE
POSSIBILITY OF SUCH DAMAGE.

### zlib License

Copyright 2009 Pierre Ossman <ossman@cendio.se> for Cendio AB
Copyright (C) 2010, 2016, 2018-2019, 2024, D. R. Commander.
Copyright (C) 2018, Matthieu Darbois.
Copyright (C) 2018, Matthias Räncker.
Copyright (C) 2023, Aliaksiej Kandracienka.

Based on the x86 SIMD extension for IJG JPEG library - version 1.02

Copyright (C) 1999-2006, MIYASAKA Masaru.

This software is provided 'as-is', without any express or implied
warranty.  In no event will the authors be held liable for any damages
arising from the use of this software.

Permission is granted to anyone to use this software for any purpose,
including commercial applications, and to alter it and redistribute it
freely, subject to the following restrictions:

1. The origin of this software must not be misrepresented; you must not
   claim that you wrote the original software. If you use this software
   in a product, an acknowledgment in the product documentation would be
   appreciated but is not required.
2. Altered source versions must be plainly marked as such, and must not be
   misrepresented as being the original software.
3. This notice may not be removed or altered from any source distribution.

## libjpeg-turbo testimages

The JPEG conformance corpus `tests/assets/verification/conformance/jpeg-full` takes the `testimages/*.jpg` files
unchanged from the libjpeg-turbo 3.1.4.1 release source archive
`https://github.com/libjpeg-turbo/libjpeg-turbo/releases/download/3.1.4.1/libjpeg-turbo-3.1.4.1.tar.gz`
(SHA-256 `ecae8008e2cc9ade2f2c1bb9d5e6d4fb73e7c433866a056bd82980741571a022`), under the IJG License above and
libjpeg-turbo's Modified (3-clause) BSD License. The cases are regenerated in CI from the pinned archive
(`source.json`) and are not committed.

## image-rs jpeg-decoder reftests

The same corpus takes the `tests/reftest/images/**/*.jpg` files unchanged from the image-rs
[jpeg-decoder](https://github.com/image-rs/jpeg-decoder) repository at commit
`eb2d7c0f6a2d0298aba7a7f8b9ca1440353e8f8c`, licensed MIT OR Apache-2.0 (the MIT terms are reproduced here). The
files under `lossless/1/` come from JPEGLosslessDecoderJS under their own MIT licence (Copyright (c) 2015
RII-UTHSCSA, Copyright (c) 2021 Victor Saase, same terms). Files whose licence the repository does not state
(`ycck.jpg` and its derivative `rgb.jpg`, `mjpeg.jpg`, `lossless/2/`) are excluded in `source.json`.

MIT License

Copyright (c) 2016 The jpeg-decoder Developers

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.

## libjxl

The JPEG XL readers under `src/Darkraise/Imaging/Codecs/JpegXl/` that open with an origin header are ported to C# from
[libjxl](https://github.com/libjxl/libjxl) 0.11.2, the JPEG XL reference implementation: `Bitstream/JxlEntropyDecoder.cs`
(`lib/jxl/dec_ans.cc`, `ans_common.cc`, `dec_huffman.cc`, `dec_context_map.cc`), `Bitstream/JxlHeader.cs`
(`lib/jxl/headers.cc`, `image_metadata.cc`, `color_encoding_internal.cc`, `fields.cc`, `icc_codec.cc`, `decode.cc`) and
`Bitstream/JxlIccPredictor.cs` (`lib/jxl/icc_codec.cc`, `enc_icc_codec.cc`, `icc_codec_common.cc`).

The JPEG XL encoder under `src/Darkraise/Imaging/Codecs/JpegXl/Encoding/` is ported from the same release; the origins
are relative to `lib/jxl/`: `JxlEncoderParameters.cs` (`enc_frame.cc`, `enc_cache.cc`); `JxlFileWriter.cs`
(`encode.cc`); `JxlFrameEncoder.cs` (`enc_frame.cc`, `enc_modular.cc`); `JxlLossyPipeline.cs` (`enc_heuristics.cc`,
`enc_frame.cc`); in `Bitstream/`: `JxlAnsEncoder.cs` (`enc_ans.cc`, `enc_ans.h`, `ans_common.cc`, `ans_common.h`);
`JxlBitWriter.cs` (`enc_bit_writer.cc`, `enc_fields.cc`, `fields.cc`); `JxlContextMapEncoder.cs` (`enc_context_map.cc`);
`JxlEntropyEncoder.cs` (`enc_ans.cc`, `enc_ans.h`, `dec_ans.h`, `dec_ans.cc`); `JxlFieldWriter.cs` (`enc_fields.cc`,
`fields.cc`); `JxlHeaderFields.cs` (`enc_fields.cc`, `enc_toc.cc`, `headers.cc`, `image_metadata.cc`,
`color_encoding_internal.cc`, `frame_header.cc`, `loop_filter.cc`); `JxlHistogramClustering.cs` (`enc_cluster.cc`,
`enc_cluster.h`); `JxlHistogramParameters.cs` (`enc_ans_params.h`, `enc_ans.cc`); `JxlIccWriter.cs`
(`enc_icc_codec.cc`); `JxlLz77.cs` (`enc_ans.cc`, `dec_ans.h`); `JxlPrefixEncoder.cs` (`enc_huffman.cc`,
`enc_huffman_tree.cc`); in `Jpeg/`: `JxlJpegDataFields.cs` (`jpeg/jpeg_data.cc`, `jpeg/enc_jpeg_data.cc`);
`JxlJpegFrame.cs` (`enc_frame.cc`); `JxlJpegParser.cs` (`jpeg/enc_jpeg_data_reader.cc`); `JxlJpegRecompressor.cs`
(`jpeg/enc_jpeg_data.cc`); `JxlJpegScanReader.cs` (`jpeg/enc_jpeg_data_reader.cc`, `jpeg/enc_jpeg_huffman_decode.cc`);
`JxlJpegSegments.cs` (`jpeg/enc_jpeg_data.cc`); in `Modular/`: `JxlEncodeImage.cs` (`modular/modular_image.h`);
`JxlFixedTrees.cs` (`modular/encoding/enc_encoding.cc`); `JxlForwardPalette.cs` (`modular/transform/enc_palette.cc`);
`JxlForwardRct.cs` (`modular/transform/enc_rct.cc`); `JxlModularCost.cs` (`enc_modular.cc`, `enc_cluster.cc`);
`JxlModularTransforms.cs` (`enc_modular.cc`); `JxlModularWriter.cs` (`enc_modular.cc`,
`modular/encoding/enc_encoding.cc`); `JxlNeighbours.cs` (`modular/encoding/context_predict.h`); `JxlSampleTokenizer.cs`
(`modular/encoding/enc_encoding.cc`, `modular/encoding/encoding.cc`); `JxlTreeBuilder.cs` (`enc_modular.cc`,
`modular/encoding/enc_encoding.cc`, `modular/encoding/enc_ma.cc`); `JxlTreeLearner.cs` (`modular/encoding/enc_ma.cc`);
`JxlTreeSamples.cs` (`modular/encoding/enc_ma.cc`, `modular/encoding/enc_encoding.cc`); in `VarDct/`:
`JxlAcQuantizer.cs` (`enc_group.cc`, `quantizer.h`, `quantizer-inl.h`); `JxlAdaptiveQuantization.cs`
(`enc_adaptive_quantization.cc`, `enc_heuristics.cc`, `quantizer.cc`); `JxlBlockContextSearch.cs` (`enc_heuristics.cc`);
`JxlCoefficientOrders.cs` (`enc_coeff_order.cc`); `JxlCoefficientTokens.cs` (`enc_entropy_coder.cc`);
`JxlCorrelationSearch.cs` (`enc_chroma_from_luma.cc`); `JxlDcQuantizer.cs` (`enc_modular.cc`, `quantizer.h`,
`compressed_dc.cc`); `JxlDcStreams.cs` (`enc_modular.cc`); `JxlForwardDct.cs` (`dct-inl.h`); `JxlForwardTransforms.cs`
(`enc_transforms-inl.h`); `JxlFrameQuantizer.cs` (`enc_frame.cc`, `enc_cache.cc`); `JxlInputProfile.cs`
(`cms/jxl_cms.cc`, `cms/color_encoding_cms.h`, `cms/transfer_functions-inl.h`); `JxlInverseGaborish.cs`
(`enc_gaborish.cc`); `JxlInverseTransforms.cs` (`dec_transforms-inl.h`); `JxlQuantMasking.cs`
(`enc_adaptive_quantization.cc`); `JxlQuantTableStreams.cs` (`enc_quant_weights.cc`, `enc_modular.cc`);
`JxlSharpnessSearch.cs` (`enc_heuristics.cc`, `dec_group.cc`, `epf.cc`); `JxlStrategySearch.cs` (`enc_ac_strategy.cc`);
`JxlSymmetricFilter.cs` (`convolve_symmetric5.cc`); `JxlTileSearch.cs` (`enc_ac_strategy.cc`,
`enc_chroma_from_luma.cc`); `JxlVarDctState.cs` (`ac_context.h`, `compressed_dc.cc`, `frame_dimensions.h`);
`JxlVarDctWriter.cs` (`enc_frame.cc`, `enc_group.cc`, `enc_chroma_from_luma.cc`, `quantizer.cc`); `JxlXybConverter.cs`
(`enc_xyb.cc`, `base/fast_math-inl.h`, `image_ops.cc`). The test support's SSIMULACRA 2 metric is ported too:
`tests/Darkraise.Imaging.Testing/Quality/Ssimulacra2.cs` (`tools/ssimulacra2.cc`, `lib/jxl/enc_xyb.cc`,
`lib/jxl/base/fast_math-inl.h`, `lib/jxl/cms/transfer_functions-inl.h`) and `RecursiveGaussian.cs`
(`tools/gauss_blur.cc`, `lib/jxl/base/matrix_ops.h`). `tools/conformance/jxl_encode_patches/` holds a patch to libjxl
and one to the copy of [Highway](https://github.com/google/highway) that libjxl builds with, which carry their lines as
context and change some of them, and `tests/assets/verification/conformance/jpeg-xl-encode/` the files and traces that the
patched and the released programs wrote. Highway's patched files are Copyright 2019 Google LLC, licensed under the Apache
License, Version 2.0 (`tests/assets/verification/conformance/shaping/cases/licences/apache-2.0.txt`).

libjxl is distributed under this licence (its `LICENSE` file):

Copyright (c) the JPEG XL Project Authors.
All rights reserved.

Redistribution and use in source and binary forms, with or without
modification, are permitted provided that the following conditions are met:

1. Redistributions of source code must retain the above copyright notice, this
   list of conditions and the following disclaimer.

2. Redistributions in binary form must reproduce the above copyright notice,
   this list of conditions and the following disclaimer in the documentation
   and/or other materials provided with the distribution.

3. Neither the name of the copyright holder nor the names of its
   contributors may be used to endorse or promote products derived from
   this software without specific prior written permission.

THIS SOFTWARE IS PROVIDED BY THE COPYRIGHT HOLDERS AND CONTRIBUTORS "AS IS"
AND ANY EXPRESS OR IMPLIED WARRANTIES, INCLUDING, BUT NOT LIMITED TO, THE
IMPLIED WARRANTIES OF MERCHANTABILITY AND FITNESS FOR A PARTICULAR PURPOSE ARE
DISCLAIMED. IN NO EVENT SHALL THE COPYRIGHT HOLDER OR CONTRIBUTORS BE LIABLE
FOR ANY DIRECT, INDIRECT, INCIDENTAL, SPECIAL, EXEMPLARY, OR CONSEQUENTIAL
DAMAGES (INCLUDING, BUT NOT LIMITED TO, PROCUREMENT OF SUBSTITUTE GOODS OR
SERVICES; LOSS OF USE, DATA, OR PROFITS; OR BUSINESS INTERRUPTION) HOWEVER
CAUSED AND ON ANY THEORY OF LIABILITY, WHETHER IN CONTRACT, STRICT LIABILITY,
OR TORT (INCLUDING NEGLIGENCE OR OTHERWISE) ARISING IN ANY WAY OUT OF THE USE
OF THIS SOFTWARE, EVEN IF ADVISED OF THE POSSIBILITY OF SUCH DAMAGE.

and with this patent grant (its `PATENTS` file):

Additional IP Rights Grant (Patents)

"This implementation" means the copyrightable works distributed by
Google as part of the JPEG XL project.

Google hereby grants to You a perpetual, worldwide, non-exclusive,
no-charge, royalty-free, irrevocable (except as stated in this section)
patent license to make, have made, use, offer to sell, sell, import,
transfer and otherwise run, modify and propagate the contents of this
implementation of JPEG XL, where such license applies only to those patent
claims, both currently owned or controlled by Google and acquired in
the future, licensable by Google that are necessarily infringed by this
implementation of JPEG XL.  This grant does not include claims that would be
infringed only as a consequence of further modification of this
implementation.  If you or your agent or exclusive licensee institute or
order or agree to the institution of patent litigation against any
entity (including a cross-claim or counterclaim in a lawsuit) alleging
that this implementation of JPEG XL or any code incorporated within this
implementation of JPEG XL constitutes direct or contributory patent
infringement, or inducement of patent infringement, then any patent
rights granted to you under this License for this implementation of JPEG XL
shall terminate as of the date such litigation is filed.

The nightly JPEG XL conformance corpus `tests/assets/verification/conformance/jpeg-xl-full` takes the cases of the
[JPEG XL conformance suite](https://github.com/libjxl/conformance) at commit `b1d0f990b03e57bf6d137c365cd5dc8b470b9191`
unchanged, under its BSD 3-Clause licence; a case whose image carries a licence of its own names it in its `cases.json`
row. The cases are fetched in CI from the pinned objects (`source.json`) and are not committed.

## RFC 6386 reference code

`src/Darkraise/IO/Compression/BoolDecoder.cs` and `BoolEncoder.cs` are ported to C# from the boolean entropy coder
listings in section 7.3 of [RFC 6386](https://www.rfc-editor.org/rfc/rfc6386), "VP8 Data Format and Decoding Guide".

Copyright (c) 2011 IETF Trust and the persons identified as the document authors. All rights reserved. The document
is subject to BCP 78 and the IETF Trust's Legal Provisions Relating to IETF Documents
(http://trustee.ietf.org/license-info) in effect on the date of its publication.

The RFC's reference source (section 20) carries this licence:


Copyright (c) 2010, 2011, Google Inc.  All rights reserved.

Redistribution and use in source and binary forms, with or without
modification, are permitted provided that the following conditions
are met:

o  Redistributions of source code must retain the above copyright
   notice, this list of conditions and the following disclaimer.

o  Redistributions in binary form must reproduce the above copyright
   notice, this list of conditions and the following disclaimer in
   the documentation and/or other materials provided with the
   distribution.

o  Neither the name of Google nor the names of its contributors may
   be used to endorse or promote products derived from this software
   without specific prior written permission.

THIS SOFTWARE IS PROVIDED BY THE COPYRIGHT HOLDERS AND CONTRIBUTORS
"AS IS" AND ANY EXPRESS OR IMPLIED WARRANTIES, INCLUDING, BUT NOT
LIMITED TO, THE IMPLIED WARRANTIES OF MERCHANTABILITY AND FITNESS FOR
A PARTICULAR PURPOSE ARE DISCLAIMED.  IN NO EVENT SHALL THE COPYRIGHT
HOLDER OR CONTRIBUTORS BE LIABLE FOR ANY DIRECT, INDIRECT,
INCIDENTAL, SPECIAL, EXEMPLARY, OR CONSEQUENTIAL DAMAGES (INCLUDING,
BUT NOT LIMITED TO, PROCUREMENT OF SUBSTITUTE GOODS OR SERVICES; LOSS
OF USE, DATA, OR PROFITS; OR BUSINESS INTERRUPTION) HOWEVER CAUSED
AND ON ANY THEORY OF LIABILITY, WHETHER IN CONTRACT, STRICT
LIABILITY, OR TORT (INCLUDING NEGLIGENCE OR OTHERWISE) ARISING IN ANY
WAY OUT OF THE USE OF THIS SOFTWARE, EVEN IF ADVISED OF THE
POSSIBILITY OF SUCH DAMAGE.

## libwebp

The WebP codec's files under `src/Darkraise/Imaging/Codecs/WebP/` that open with an origin header, and the encoder
partials `src/Darkraise/IO/Compression/BoolEncoder.LibWebP.cs` and `HuffmanCodeBuilder.LibWebP.cs`, are ported to C#
from [libwebp](https://github.com/webmproject/libwebp) 1.6.0, the WebM Project's WebP library. libwebp is
distributed under this licence (its `COPYING` file):

Copyright (c) 2010, Google Inc. All rights reserved.

Redistribution and use in source and binary forms, with or without
modification, are permitted provided that the following conditions are
met:

  * Redistributions of source code must retain the above copyright
    notice, this list of conditions and the following disclaimer.

  * Redistributions in binary form must reproduce the above copyright
    notice, this list of conditions and the following disclaimer in
    the documentation and/or other materials provided with the
    distribution.

  * Neither the name of Google nor the names of its contributors may
    be used to endorse or promote products derived from this software
    without specific prior written permission.

THIS SOFTWARE IS PROVIDED BY THE COPYRIGHT HOLDERS AND CONTRIBUTORS
"AS IS" AND ANY EXPRESS OR IMPLIED WARRANTIES, INCLUDING, BUT NOT
LIMITED TO, THE IMPLIED WARRANTIES OF MERCHANTABILITY AND FITNESS FOR
A PARTICULAR PURPOSE ARE DISCLAIMED. IN NO EVENT SHALL THE COPYRIGHT
HOLDER OR CONTRIBUTORS BE LIABLE FOR ANY DIRECT, INDIRECT, INCIDENTAL,
SPECIAL, EXEMPLARY, OR CONSEQUENTIAL DAMAGES (INCLUDING, BUT NOT
LIMITED TO, PROCUREMENT OF SUBSTITUTE GOODS OR SERVICES; LOSS OF USE,
DATA, OR PROFITS; OR BUSINESS INTERRUPTION) HOWEVER CAUSED AND ON ANY
THEORY OF LIABILITY, WHETHER IN CONTRACT, STRICT LIABILITY, OR TORT
(INCLUDING NEGLIGENCE OR OTHERWISE) ARISING IN ANY WAY OUT OF THE USE
OF THIS SOFTWARE, EVEN IF ADVISED OF THE POSSIBILITY OF SUCH DAMAGE.

and with this additional intellectual property rights grant (its `PATENTS` file):

Additional IP Rights Grant (Patents)
------------------------------------

"These implementations" means the copyrightable works that implement the WebM
codecs distributed by Google as part of the WebM Project.

Google hereby grants to you a perpetual, worldwide, non-exclusive, no-charge,
royalty-free, irrevocable (except as stated in this section) patent license to
make, have made, use, offer to sell, sell, import, transfer, and otherwise
run, modify and propagate the contents of these implementations of WebM, where
such license applies only to those patent claims, both currently owned by
Google and acquired in the future, licensable by Google that are necessarily
infringed by these implementations of WebM. This grant does not include claims
that would be infringed only as a consequence of further modification of these
implementations. If you or your agent or exclusive licensee institute or order
or agree to the institution of patent litigation or any other patent
enforcement activity against any entity (including a cross-claim or
counterclaim in a lawsuit) alleging that any of these implementations of WebM
or any code incorporated within any of these implementations of WebM
constitute direct or contributory patent infringement, or inducement of
patent infringement, then any patent rights granted to you under this License
for these implementations of WebM shall terminate as of the date such
litigation is filed.

## libaom

The AV1 encoder's and decoder's files under `src/Darkraise/Imaging/Codecs/Avif/` that open with an origin header are ported to C#
from [libaom](https://aomedia.googlesource.com/aom/+/refs/tags/v3.14.1) 3.14.1, the Alliance for Open Media's AV1
library. libaom is distributed under this licence (its `LICENSE` file):

Copyright (c) 2016, Alliance for Open Media. All rights reserved.

Redistribution and use in source and binary forms, with or without
modification, are permitted provided that the following conditions
are met:

1. Redistributions of source code must retain the above copyright
   notice, this list of conditions and the following disclaimer.

2. Redistributions in binary form must reproduce the above copyright
   notice, this list of conditions and the following disclaimer in
   the documentation and/or other materials provided with the
   distribution.

THIS SOFTWARE IS PROVIDED BY THE COPYRIGHT HOLDERS AND CONTRIBUTORS
"AS IS" AND ANY EXPRESS OR IMPLIED WARRANTIES, INCLUDING, BUT NOT
LIMITED TO, THE IMPLIED WARRANTIES OF MERCHANTABILITY AND FITNESS
FOR A PARTICULAR PURPOSE ARE DISCLAIMED. IN NO EVENT SHALL THE
COPYRIGHT HOLDER OR CONTRIBUTORS BE LIABLE FOR ANY DIRECT, INDIRECT,
INCIDENTAL, SPECIAL, EXEMPLARY, OR CONSEQUENTIAL DAMAGES (INCLUDING,
BUT NOT LIMITED TO, PROCUREMENT OF SUBSTITUTE GOODS OR SERVICES;
LOSS OF USE, DATA, OR PROFITS; OR BUSINESS INTERRUPTION) HOWEVER
CAUSED AND ON ANY THEORY OF LIABILITY, WHETHER IN CONTRACT, STRICT
LIABILITY, OR TORT (INCLUDING NEGLIGENCE OR OTHERWISE) ARISING IN
ANY WAY OUT OF THE USE OF THIS SOFTWARE, EVEN IF ADVISED OF THE
POSSIBILITY OF SUCH DAMAGE.

and with this patent licence (its `PATENTS` file):

Alliance for Open Media Patent License 1.0

1. License Terms.

1.1. Patent License. Subject to the terms and conditions of this License, each
     Licensor, on behalf of itself and successors in interest and assigns,
     grants Licensee a non-sublicensable, perpetual, worldwide, non-exclusive,
     no-charge, royalty-free, irrevocable (except as expressly stated in this
     License) patent license to its Necessary Claims to make, use, sell, offer
     for sale, import or distribute any Implementation.

1.2. Conditions.

1.2.1. Availability. As a condition to the grant of rights to Licensee to make,
       sell, offer for sale, import or distribute an Implementation under
       Section 1.1, Licensee must make its Necessary Claims available under
       this License, and must reproduce this License with any Implementation
       as follows:

       a. For distribution in source code, by including this License in the
          root directory of the source code with its Implementation.

       b. For distribution in any other form (including binary, object form,
          and/or hardware description code (e.g., HDL, RTL, Gate Level Netlist,
          GDSII, etc.)), by including this License in the documentation, legal
          notices, and/or other written materials provided with the
          Implementation.

1.2.2. Additional Conditions. This license is directly from Licensor to
       Licensee.  Licensee acknowledges as a condition of benefiting from it
       that no rights from Licensor are received from suppliers, distributors,
       or otherwise in connection with this License.

1.3. Defensive Termination. If any Licensee, its Affiliates, or its agents
     initiates patent litigation or files, maintains, or voluntarily
     participates in a lawsuit against another entity or any person asserting
     that any Implementation infringes Necessary Claims, any patent licenses
     granted under this License directly to the Licensee are immediately
     terminated as of the date of the initiation of action unless 1) that suit
     was in response to a corresponding suit regarding an Implementation first
     brought against an initiating entity, or 2) that suit was brought to
     enforce the terms of this License (including intervention in a third-party
     action by a Licensee).

1.4. Disclaimers. The Reference Implementation and Specification are provided
     "AS IS" and without warranty. The entire risk as to implementing or
     otherwise using the Reference Implementation or Specification is assumed
     by the implementer and user. Licensor expressly disclaims any warranties
     (express, implied, or otherwise), including implied warranties of
     merchantability, non-infringement, fitness for a particular purpose, or
     title, related to the material. IN NO EVENT WILL LICENSOR BE LIABLE TO
     ANY OTHER PARTY FOR LOST PROFITS OR ANY FORM OF INDIRECT, SPECIAL,
     INCIDENTAL, OR CONSEQUENTIAL DAMAGES OF ANY CHARACTER FROM ANY CAUSES OF
     ACTION OF ANY KIND WITH RESPECT TO THIS LICENSE, WHETHER BASED ON BREACH
     OF CONTRACT, TORT (INCLUDING NEGLIGENCE), OR OTHERWISE, AND WHETHER OR
     NOT THE OTHER PARTY HAS BEEN ADVISED OF THE POSSIBILITY OF SUCH DAMAGE.

2. Definitions.

2.1. Affiliate.  "Affiliate" means an entity that directly or indirectly
     Controls, is Controlled by, or is under common Control of that party.

2.2. Control. "Control" means direct or indirect control of more than 50% of
     the voting power to elect directors of that corporation, or for any other
     entity, the power to direct management of such entity.

2.3. Decoder.  "Decoder" means any decoder that conforms fully with all
     non-optional portions of the Specification.

2.4. Encoder.  "Encoder" means any encoder that produces a bitstream that can
     be decoded by a Decoder only to the extent it produces such a bitstream.

2.5. Final Deliverable.  "Final Deliverable" means the final version of a
     deliverable approved by the Alliance for Open Media as a Final
     Deliverable.

2.6. Implementation.  "Implementation" means any implementation, including the
     Reference Implementation, that is an Encoder and/or a Decoder. An
     Implementation also includes components of an Implementation only to the
     extent they are used as part of an Implementation.

2.7. License. "License" means this license.

2.8. Licensee. "Licensee" means any person or entity who exercises patent
     rights granted under this License.

2.9. Licensor.  "Licensor" means (i) any Licensee that makes, sells, offers
     for sale, imports or distributes any Implementation, or (ii) a person
     or entity that has a licensing obligation to the Implementation as a
     result of its membership and/or participation in the Alliance for Open
     Media working group that developed the Specification.

2.10. Necessary Claims.  "Necessary Claims" means all claims of patents or
      patent applications, (a) that currently or at any time in the future,
      are owned or controlled by the Licensor, and (b) (i) would be an
      Essential Claim as defined by the W3C Policy as of February 5, 2004
      (https://www.w3.org/Consortium/Patent-Policy-20040205/#def-essential)
      as if the Specification was a W3C Recommendation; or (ii) are infringed
      by the Reference Implementation.

2.11. Reference Implementation. "Reference Implementation" means an Encoder
      and/or Decoder released by the Alliance for Open Media as a Final
      Deliverable.

2.12. Specification. "Specification" means the specification designated by
      the Alliance for Open Media as a Final Deliverable for which this
      License was issued.

## libavif

The AVIF container writer under `src/Darkraise/Imaging/Codecs/Avif/Container/` is ported to C# from
[libavif](https://github.com/AOMediaCodec/libavif) 1.4.2 (`src/write.c`), as are the HEIF still writer under
`src/Darkraise/Imaging/Codecs/Heif/Writing/` (`HeifStill.cs` and `HeifStillWriter.cs`: `src/write.c`; `HeifBoxWriter.cs`:
`src/stream.c`; `RgbToYuv.cs`: `src/reformat.c`, `src/alpha.c`, `src/colr.c`),
`src/Darkraise/Imaging/Codecs/Avif/AvifColourInput.cs` (`src/reformat.c`, `src/alpha.c`) and
`src/Darkraise/Imaging/Codecs/Avif/AvifQuality.cs` (`src/codec_aom.c`), and the HEIF layer's colour conversion
`src/Darkraise/Imaging/Codecs/Heif/YuvToRgb.cs` and `YuvToRgb.Vector.cs` (`src/reformat.c`, `src/alpha.c`, `src/colr.c`,
`src/read.c`), and the HEIF layer's `HeifImageReader.cs` and `HeifImageComposer.cs` (`src/read.c`) and
`HeifTransformReader.cs` (`src/avif.c`, `src/utils.c`, `src/exif.c`), and the AVIF decoder's container readers
`src/Darkraise/Imaging/Codecs/Avif/Container/AvifReader.cs` and `AvifTrackReader.cs` and its
`src/Darkraise/Imaging/Codecs/Avif/AvifImage.cs` (`src/read.c`) and
`src/Darkraise/Imaging/Codecs/Avif/Av1/Decoding/Av1ItemDecoder.cs` (`src/codec_aom.c`). Those files of libavif are distributed
under this licence (the first section of its `LICENSE` file):

Copyright 2019 Joe Drago. All rights reserved.

Redistribution and use in source and binary forms, with or without
modification, are permitted provided that the following conditions are met:

1. Redistributions of source code must retain the above copyright notice, this
list of conditions and the following disclaimer.

2. Redistributions in binary form must reproduce the above copyright notice,
this list of conditions and the following disclaimer in the documentation
and/or other materials provided with the distribution.

THIS SOFTWARE IS PROVIDED BY THE COPYRIGHT HOLDERS AND CONTRIBUTORS "AS IS"
AND ANY EXPRESS OR IMPLIED WARRANTIES, INCLUDING, BUT NOT LIMITED TO, THE
IMPLIED WARRANTIES OF MERCHANTABILITY AND FITNESS FOR A PARTICULAR PURPOSE ARE
DISCLAIMED. IN NO EVENT SHALL THE COPYRIGHT HOLDER OR CONTRIBUTORS BE LIABLE
FOR ANY DIRECT, INDIRECT, INCIDENTAL, SPECIAL, EXEMPLARY, OR CONSEQUENTIAL
DAMAGES (INCLUDING, BUT NOT LIMITED TO, PROCUREMENT OF SUBSTITUTE GOODS OR
SERVICES; LOSS OF USE, DATA, OR PROFITS; OR BUSINESS INTERRUPTION) HOWEVER
CAUSED AND ON ANY THEORY OF LIABILITY, WHETHER IN CONTRACT, STRICT LIABILITY,
OR TORT (INCLUDING NEGLIGENCE OR OTHERWISE) ARISING IN ANY WAY OUT OF THE USE
OF THIS SOFTWARE, EVEN IF ADVISED OF THE POSSIBILITY OF SUCH DAMAGE.

## Arm optimized-routines

`src/Darkraise/Imaging/Codecs/WebP/WebPMath.cs` and `WebPMathData.cs` port `math/exp.c`, `log.c`, `pow.c`, their data
files and `math_err.c` to C# from [optimized-routines](https://github.com/ARM-software/optimized-routines) v26.07, Arm's
library of optimized routines, so the WebP encoder's maths match its reference bit for bit. optimized-routines is
distributed under MIT OR Apache-2.0 WITH LLVM-exception; this port is used under the MIT licence (its `LICENSE` file):

MIT License

Copyright (c) 1999-2022, Arm Limited.

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.

## APNG Disassembler (apngdis)

`src/Darkraise/Imaging/Codecs/Png/ApngCompositor.cs` ports the frame blend (`compose_frame` in `apngdis.cpp`) of
[apngdis 2.9](https://downloads.sourceforge.net/project/apngdis/2.9/apngdis-2.9-src.zip) to C#, extended from 8-bit
RGBA to every APNG canvas depth and channel count. The conformance tools also build `apngdis.cpp` from that archive
as a reference; it is not shipped.

zlib License

Copyright (c) 2010-2017 Max Stepin
maxst at users.sourceforge.net

This software is provided 'as-is', without any express or implied
warranty.  In no event will the authors be held liable for any damages
arising from the use of this software.

Permission is granted to anyone to use this software for any purpose,
including commercial applications, and to alter it and redistribute it
freely, subject to the following restrictions:

1. The origin of this software must not be misrepresented; you must not
   claim that you wrote the original software. If you use this software
   in a product, an acknowledgment in the product documentation would be
   appreciated but is not required.
2. Altered source versions must be plainly marked as such, and must not be
   misrepresented as being the original software.
3. This notice may not be removed or altered from any source distribution.

## Graphics Gems: Wu's colour quantizer

`src/Darkraise/Imaging/Codecs/Gif/GifWuQuantizer.cs` ports Xiaolin Wu's "C Implementation of Wu's Color Quantizer
(v. 2)" (`gemsii/quantizer.c` in the [Graphics Gems](https://github.com/erich666/GraphicsGems) repository at commit
`aed3c42de96bb34c6ed5d517040a86c93ff9e5f1`) to C#. The code accompanies Wu's gem "Efficient Statistical Computations
for Optimal Color Quantization", Graphics Gems II (James Arvo, ed., Academic Press, 1991), pp. 126-133; the file's own
notice reads "Free to distribute, comments and suggestions are appreciated."

Graphics Gems licence (LICENSE.md of the repository)

EULA: The Graphics Gems code is copyright-protected. In other words, you cannot claim the text of the code as your own
and resell it. Using the code is permitted in any program, product, or library, non-commercial or commercial. Giving
credit is not required, though is a nice gesture. The code comes as-is, and if there are any flaws or problems with
any Gems code, nobody involved with Gems - authors, editors, publishers, or webmasters - are to be held responsible.
Basically, don't be a jerk, and remember that anything free comes with no guarantee.

## QOI: the reference implementation

`src/Darkraise/Imaging/Codecs/Qoi/QoiCodec.cs` ports the decoder and the encoder of `qoi.h`, the reference
implementation of the Quite OK Image format, from the [qoi](https://github.com/phoboslab/qoi) repository at commit
`ffb2d2cb74a1de60819b21b939f7209aa53e91c1`, to C#.

MIT License

Copyright (c) 2022 Dominic Szablewski

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.

## Little CMS

The files of `src/Darkraise/Imaging/Color/Icc` that open with an Origin header port numerics of
[Little CMS](https://github.com/mm2/Little-CMS) 2.19.1 to C#: lookup-table interpolation (`src/cmsintrp.c`), pipeline
stages and the connection-space conversions (`src/cmslut.c`, `src/cmspcs.c`), the linking of two profiles under a
rendering intent (`src/cmscnvrt.c`) and black point detection (`src/cmssamp.c`).

MIT License

Copyright (c) 2023 Marti Maria Saguer

Permission is hereby granted, free of charge, to any person obtaining
a copy of this software and associated documentation files (the
"Software"), to deal in the Software without restriction, including
without limitation the rights to use, copy, modify, merge, publish,
distribute, sublicense, and/or sell copies of the Software, and to
permit persons to whom the Software is furnished to do so, subject
to the following conditions:

The above copyright notice and this permission notice shall be
included in all copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND,
EXPRESS OR IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF
MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT.
IN NO EVENT SHALL THE AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY
CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION OF CONTRACT,
TORT OR OTHERWISE, ARISING FROM, OUT OF OR IN CONNECTION WITH THE
SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.

## ttf-parser

The sfnt table readers in `src/Darkraise/Text/Fonts/Sfnt/` whose first line names it (the table directory, `cmap`,
`head`, `maxp`, `hhea`, `hmtx`, `name`, `OS/2`, `post` with Apple's standard glyph names, `VORG` and the choice of line
metrics), the `loca` and `glyf` readers in `src/Darkraise/Text/Fonts/TrueType/` whose first line names it, the CFF
reader and its charstring interpreter in `src/Darkraise/Text/Fonts/Cff/` whose first line names it, and the variation
tables in `src/Darkraise/Text/Fonts/Variations/` whose first line names it (`fvar`, `avar`, `gvar`, `HVAR`, `VVAR`, `MVAR`
and the variation stores), are ported to C# from [ttf-parser](https://github.com/harfbuzz/ttf-parser) 0.25.1, which is
licensed under MIT or Apache-2.0 at the user's choice; it is used here under MIT.

MIT License

Copyright (c) 2018 Yevhenii Reizner

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in
all copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN
THE SOFTWARE.

## woff2

The WOFF2 reader in `src/Darkraise/Text/Fonts/Woff/` whose first line names it (the directories, the rebuilt `glyf`,
`loca` and `hmtx` tables and the font's checksum) is ported to C# from [woff2](https://github.com/google/woff2) 1.0.3.

MIT License

Copyright (c) 2013-2017 by the WOFF2 Authors.

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in
all copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN
THE SOFTWARE.

## fontTools

The Type1 reader in `src/Darkraise/Text/Fonts/Type1/` whose first line names it (the PFB segments and the decryption, the
PostScript scanner and the charstring interpreter) is ported to C# from
[fontTools](https://github.com/fonttools/fonttools) 4.69.1.

MIT License

Copyright (c) 2017 Just van Rossum

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.

## Adobe Glyph List

`src/Darkraise/Text/Fonts/GlyphList.cs` holds the entries of `glyphlist.txt` (table version 2.0) of the
[Adobe Glyph List](https://github.com/adobe-type-tools/agl-aglfn), without its comments.

BSD 3-Clause License

Copyright 2002-2019 Adobe (http://www.adobe.com/).

Redistribution and use in source and binary forms, with or without
modification, are permitted provided that the following conditions are
met:

Redistributions of source code must retain the above copyright notice,
this list of conditions and the following disclaimer.

Redistributions in binary form must reproduce the above copyright
notice, this list of conditions and the following disclaimer in the
documentation and/or other materials provided with the distribution.

Neither the name of Adobe nor the names of its contributors may be
used to endorse or promote products derived from this software without
specific prior written permission.

THIS SOFTWARE IS PROVIDED BY THE COPYRIGHT HOLDERS AND CONTRIBUTORS
"AS IS" AND ANY EXPRESS OR IMPLIED WARRANTIES, INCLUDING, BUT NOT
LIMITED TO, THE IMPLIED WARRANTIES OF MERCHANTABILITY AND FITNESS FOR
A PARTICULAR PURPOSE ARE DISCLAIMED. IN NO EVENT SHALL THE COPYRIGHT
HOLDER OR CONTRIBUTORS BE LIABLE FOR ANY DIRECT, INDIRECT, INCIDENTAL,
SPECIAL, EXEMPLARY, OR CONSEQUENTIAL DAMAGES (INCLUDING, BUT NOT
LIMITED TO, PROCUREMENT OF SUBSTITUTE GOODS OR SERVICES; LOSS OF USE,
DATA, OR PROFITS; OR BUSINESS INTERRUPTION) HOWEVER CAUSED AND ON ANY
THEORY OF LIABILITY, WHETHER IN CONTRACT, STRICT LIABILITY, OR TORT
(INCLUDING NEGLIGENCE OR OTHERWISE) ARISING IN ANY WAY OUT OF THE USE
OF THIS SOFTWARE, EVEN IF ADVISED OF THE POSSIBILITY OF SUCH DAMAGE.

## Adobe CMap resources

`GB1.bin`, `CNS1.bin`, `Japan1.bin` and `Korea1.bin` in `src/Darkraise/Pdf/Fonts/Data/` hold the maps from codes to glyph numbers
of [Adobe's CMap resources](https://github.com/adobe-type-tools/cmap-resources) that PDF names, and from glyph numbers to
Unicode, in another form, as PDFium has them.

Copyright 1990-2019 Adobe. All rights reserved.

They are under the terms and the disclaimer of the BSD 3-Clause License that stand in the section Adobe Glyph List.

## MySqlConnector

Source: https://github.com/mysql-net/MySqlConnector, release 3.0.0 (2026-11-12). Adapted into
`src/Darkraise/Data/Drivers/MySql`: the connection-string keyword and alias table (`ConnectionStrings/KeywordTable.cs`),
the authentication scrambles (`Authentication/CachingSha2.cs`, `Authentication/NativePassword.cs`), the RSA password
exchange (`Authentication/RsaPublicKey.cs`) and the error-number-to-symbol table (`ErrorCodes.cs`).
Each adapted file names its origin in a three-line header.

```
MIT License

Copyright (c) 2016-2026 Bradley Grainger

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

## Microsoft.Data.SqlClient

Source: https://github.com/dotnet/SqlClient, release v8.0.0 (2026-11-26). Adapted into
`src/Darkraise/Data/Drivers/SqlServer`: the connection-string keyword and synonym table
(`ConnectionStrings/KeywordTable.cs`) and the collation sort-id and LCID to code-page tables
(`Types/Collations.cs`). Each adapted file names its origin in a three-line header.

The packet, token and type layouts follow Microsoft's open specification [MS-TDS]: Tabular Data Stream
Protocol (https://learn.microsoft.com/en-us/openspecs/windows_protocols/ms-tds/b46a581a-39de-4745-b076-ec4dbb7d13ec),
used as a behavioural reference only: no text or code of it is copied.

```
MIT License

Copyright (c) .NET Foundation. All rights reserved.

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

## Npgsql

Files under `src/Darkraise/Data/Drivers/Postgres/` that open with an `// Origin:` header naming Npgsql are adapted
from [Npgsql](https://github.com/npgsql/npgsql) 10.0.4 (release tag `v10.0.4`). Nothing in this repository
references or ships Npgsql itself.

PostgreSQL License

Copyright (c) 2002-2025, Npgsql

Permission to use, copy, modify, and distribute this software and its
documentation for any purpose, without fee, and without a written agreement
is hereby granted, provided that the above copyright notice and this
paragraph and the following two paragraphs appear in all copies.

IN NO EVENT SHALL NPGSQL BE LIABLE TO ANY PARTY FOR DIRECT, INDIRECT,
SPECIAL, INCIDENTAL, OR CONSEQUENTIAL DAMAGES, INCLUDING LOST PROFITS,
ARISING OUT OF THE USE OF THIS SOFTWARE AND ITS DOCUMENTATION, EVEN IF
Npgsql HAS BEEN ADVISED OF THE POSSIBILITY OF SUCH DAMAGE.

NPGSQL SPECIFICALLY DISCLAIMS ANY WARRANTIES, INCLUDING, BUT NOT LIMITED
TO, THE IMPLIED WARRANTIES OF MERCHANTABILITY AND FITNESS FOR A PARTICULAR
PURPOSE. THE SOFTWARE PROVIDED HEREUNDER IS ON AN "AS IS" BASIS, AND Npgsql
HAS NO OBLIGATIONS TO PROVIDE MAINTENANCE, SUPPORT, UPDATES, ENHANCEMENTS,
OR MODIFICATIONS.

## SQLite

Files under `src/Darkraise/Data/Drivers/Sqlite/` that open with an `// Origin:` header naming SQLite are adapted
from [SQLite](https://sqlite.org/src/tree?ci=version-3.55.0) 3.55.0 (check-in tag `version-3.55.0`). Nothing in
this repository references or ships SQLite itself; the reference `sqlite3` tool the tests run is downloaded by
`tools/data/sqlite_reference.py` and is not distributed.

SQLite is in the public domain. Its source carries this notice in place of a licence:

```
The author disclaims copyright to this source code.  In place of
a legal notice, here is a blessing:

   May you do good and not evil.
   May you find forgiveness for yourself and forgive others.
   May you share freely, never taking more than you give.
```

## PostgreSQL

`src/Darkraise/Data/Drivers/Postgres/ErrorCodes.cs` takes the SQLSTATE codes Npgsql 10.0.4 lacks, and some condition
names, from [PostgreSQL](https://github.com/postgres/postgres)'s `src/backend/utils/errcodes.txt` (branch
`REL_18_STABLE`, read 2026-12-01).

PostgreSQL License

Portions Copyright (c) 1996-2025, PostgreSQL Global Development Group

Portions Copyright (c) 1994, The Regents of the University of California

Permission to use, copy, modify, and distribute this software and its
documentation for any purpose, without fee, and without a written agreement
is hereby granted, provided that the above copyright notice and this
paragraph and the following two paragraphs appear in all copies.

IN NO EVENT SHALL THE UNIVERSITY OF CALIFORNIA BE LIABLE TO ANY PARTY FOR
DIRECT, INDIRECT, SPECIAL, INCIDENTAL, OR CONSEQUENTIAL DAMAGES, INCLUDING
LOST PROFITS, ARISING OUT OF THE USE OF THIS SOFTWARE AND ITS
DOCUMENTATION, EVEN IF THE UNIVERSITY OF CALIFORNIA HAS BEEN ADVISED OF THE
POSSIBILITY OF SUCH DAMAGE.

THE UNIVERSITY OF CALIFORNIA SPECIFICALLY DISCLAIMS ANY WARRANTIES,
INCLUDING, BUT NOT LIMITED TO, THE IMPLIED WARRANTIES OF MERCHANTABILITY
AND FITNESS FOR A PARTICULAR PURPOSE.  THE SOFTWARE PROVIDED HEREUNDER IS
ON AN "AS IS" BASIS, AND THE UNIVERSITY OF CALIFORNIA HAS NO OBLIGATIONS TO
PROVIDE MAINTENANCE, SUPPORT, UPDATES, ENHANCEMENTS, OR MODIFICATIONS.

## dcraw

The lossless JPEG reader, the placing of DNG segments, the demosaicing, the camera's colour matrix, the readers of the
makers' raw files (their streams, directories and maker notes, the CR2, CRW, NEF, NRW, ARW, SR2, RAF, ORF, RW2, PEF,
SRW, IIQ, 3FR, FFF, MRW, KDC, DCR, MOS and ERF files, and the rules by camera) and the camera table of the camera raw
decoder in `Darkraise` (in `Imaging/Formats/Raw`: `CameraColorBuilder.cs`, `Cameras/CameraTable.Data.cs`,
`Cameras/CameraTable.Names.cs`, `Cameras/JpegFrame.cs`, `Cameras/MakerNote.cs`, `Cameras/MaskedBlack.cs`,
`Cameras/PackedSamples.cs`, `Cameras/RawBitReader.cs`, `Cameras/RawHuffmanTable.cs`, `Cameras/TwoRowDifferences.cs`,
`Cameras/VendorTiff.cs`, `Canon/CanonCamera.cs`, `Canon/CanonCr2Reader.cs`, `Canon/CanonCrwDecoder.cs`,
`Canon/CanonCrwReader.cs`, `Canon/CanonLosslessDecoder.cs`, `Canon/CanonMargins.cs`, `Canon/CanonModels.cs`,
`Canon/CanonSmallRawDecoder.cs`, `Canon/CiffFile.cs`, `Canon/Cr3File.cs`, `Compression/LosslessJpegReader.cs`,
`Compression/LosslessJpegTable.cs`, `Compression/RawSegmentPlacer.cs`, `Demosaic/AhdWorker.cs`,
`Demosaic/BilinearWorker.cs`, `Demosaic/BorderRule.cs`, `Demosaic/CameraLab.cs`, `Demosaic/PpgWorker.cs`,
`Demosaic/XTransLayout.cs`, `Demosaic/XTransWorker.cs`, `Fujifilm/RafDirectory.cs`, `Fujifilm/RafFile.cs`,
`Fujifilm/RafSensor.cs`, `Fujifilm/SuperCcdGrid.cs`, `Legacy/EpsonErfReader.cs`, `Legacy/Kodak65000Decoder.cs`,
`Legacy/KodakDc120Decoder.cs`, `Legacy/KodakDirectory.cs`, `Legacy/KodakFile.cs`, `Legacy/KodakReader.cs`,
`Legacy/LeafMosReader.cs`, `Legacy/LeafRecords.cs`, `Legacy/MinoltaMrwReader.cs`, `MediumFormat/CubicSpline.cs`,
`MediumFormat/HasselbladDecoder.cs`, `MediumFormat/HasselbladFile.cs`, `MediumFormat/PhaseOneBlackCorrection.cs`,
`MediumFormat/PhaseOneCorrections.cs`, `MediumFormat/PhaseOneDecoder.cs`, `MediumFormat/PhaseOneDefects.cs`,
`MediumFormat/PhaseOneDirectory.cs`, `MediumFormat/PhaseOneFlatField.cs`, `MediumFormat/PhaseOneLinearity.cs`,
`MediumFormat/PhaseOneMultipliers.cs`, `MediumFormat/PhaseOneReader.cs`, `Nikon/NikonArea.cs`, `Nikon/NikonCurve.cs`,
`Nikon/NikonDecoder.cs`, `Nikon/NikonGains.cs`, `Nikon/NikonLevels.cs`, `Nikon/NikonStructure.cs`,
`Olympus/OlympusDecoder.cs`, `Olympus/OlympusForm.cs`, `Olympus/OlympusNote.cs`, `Olympus/OlympusOrfReader.cs`,
`Panasonic/PanasonicPackets.cs`, `Panasonic/PanasonicRw2Reader.cs`, `Panasonic/PanasonicSensor.cs`,
`Pentax/PentaxDecoder.cs`, `Pentax/PentaxPefReader.cs`, `Pentax/PentaxSensor.cs`, `Samsung/SamsungGroupDecoder.cs`,
`Samsung/SamsungHuffmanDecoder.cs`, `Samsung/SamsungRowTableDecoder.cs`, `Samsung/SamsungSensor.cs`,
`Samsung/SamsungSrwReader.cs`, `Sony/SonyArea.cs`, `Sony/SonyDecoder.cs`, `Sony/SonyMinolta.cs`,
`Sony/SonyPrivate.cs`, `Sony/SonyReader.cs` and `Sony/SonyStructure.cs`) are ported from
[dcraw](https://dechifro.org/dcraw/) 9.28, `https://dechifro.org/dcraw/dcraw.c` (SHA-256
`d18d9e43a096eea04eee2148e53068f8fa45ce95395d97128b1aa37b477eab43`). None of them comes from a RESTRICTED function:
those process Foveon images, and no part of them is used here.

Copyright 1997-2018 by Dave Coffin, dcoffin a cybercom o net

No license is required to download and use dcraw.c.  However,
to lawfully redistribute dcraw, you must either (a) offer, at
no extra charge, full source code* for all executable files
containing RESTRICTED functions, (b) distribute this code under
the GPL Version 2 or later, (c) remove all RESTRICTED functions,
re-implement them, or copy them from an earlier, unrestricted
Revision of dcraw.c, or (d) purchase a license from the author.

The functions that process Foveon images have been RESTRICTED
since Revision 1.237.  All other code remains free for all uses.

*If you have not modified dcraw.c in any way, a link to my
homepage qualifies as "full source code".

## LibRaw

The files in `Imaging/Formats/Raw/LibRaw` of `Darkraise` are Covered Software: C# ports of parts of
[LibRaw](https://www.libraw.org/) 0.22.1, `https://www.libraw.org/data/LibRaw-0.22.1.tar.gz` (SHA-256
`a789dc4e2409e2901d93793a4e0b80c7b49d0d97cf6ad71c850eb7616acfd786`), under the Common Development and Distribution
License 1.0 (CDDL-1.0), one of LibRaw's two licences. They are `BufferedRows.cs`, `CameraTable.LibRaw.cs`,
`CrxDecoder.Bits.cs`, `CrxDecoder.Header.cs`, `CrxDecoder.Layout.cs`, `CrxDecoder.Lines.cs`, `CrxDecoder.Planes.cs`,
`CrxDecoder.Steps.cs`, `CrxDecoder.cs`, `FujifilmCompressed.cs`, `FujifilmCompressedLevels.cs`,
`FujifilmCompressedStripe.cs`, `LaterDecoders.Crx.cs`, `LaterDecoders.Fujifilm.cs`, `LaterDecoders.NikonSmall.cs`,
`LaterDecoders.Olympus14.cs`, `LaterDecoders.Panasonic.cs`, `LaterDecoders.PhaseOneSv2.cs`, `LaterFacts.LibRaw.cs`,
`NikonSmall.cs`, `Olympus14.cs`, `PanasonicBlocks.cs`, `PanasonicStrips.cs`, `PhaseOneSv2.cs` and `WindowBits.cs`,
from `src/decoders/crx.cpp`, `src/decoders/fuji_compressed.cpp`, `src/decoders/decoders_libraw.cpp`,
`src/decoders/decoders_dcraw.cpp` (`pana_data`, `panasonic_load_raw`), `src/decoders/pana8.cpp`,
`src/decoders/olympus14.cpp`, `src/utils/open.cpp`, `src/tables/colordata.cpp` and, for numbers of single cameras,
`src/metadata/identify.cpp`, `canon.cpp`, `fuji.cpp`, `kodak.cpp`, `olympus.cpp` and `tiff.cpp`. No other file of
`Darkraise` is under this licence, and nothing was taken from the parts of LibRaw that derive from DNGLab
(`src/decoders/sonycc.cpp`, `src/decompressors/losslessjpeg.cpp`).

Their source form is offered under the CDDL-1.0 at https://github.com/darkraise/darkraise-framework, folder
`src/Darkraise/Imaging/Formats/Raw/LibRaw`, at the commit that the package's repository metadata names. They were
changed from the original by being rewritten in C#.

- Copyright (C) 2008-2025 LibRaw LLC (info@libraw.org)
- Copyright (C) 2016-2019 Alexey Danilchenko (`fuji_compressed.cpp`)
- Copyright (C) 2018-2019 Alexey Danilchenko and 2019 Alex Tutubalin, LibRaw LLC (`crx.cpp`)

```text
COMMON DEVELOPMENT AND DISTRIBUTION LICENSE (CDDL) Version 1.0

1. Definitions.

1.1. Contributor means each individual or entity that creates or
contributes to the creation of Modifications.

1.2. Contributor Version means the combination of the Original
Software, prior Modifications used by a Contributor (if any),
and the Modifications made by that particular Contributor.

1.3. Covered Software means (a) the Original Software, or (b)
Modifications, or (c) the combination of files containing
Original Software with files containing Modifications, in each
case including portions thereof.

1.4. Executable means the Covered Software in any form other
than Source Code.

1.5. Initial Developer means the individual or entity that first
makes Original Software available under this License.

1.6. Larger Workmeans a work which combines Covered Software or
portions thereof with code not governed by the terms of this
License.

1.7. License means this document.

1.8. Licensable means having the right to grant, to the maximum
extent possible, whether at the time of the initial grant or
subsequently acquired, any and all of the rights conveyed herein.

1.9. Modifications means the Source Code and Executable form of
any of the following: A. Any file that results from an addition
to, deletion from or modification of the contents of a file
containing Original Software or previous Modifications; B. Any
new file that contains any part of the Original Software or
previous Modification; or C. Any new file that is contributed or
otherwise made available under the terms of this License.

1.10. Original Software means the Source Code and Executable
form of computer software code that is originally released under
this License.

1.11. Patent Claims means any patent claim(s), now owned or
hereafter acquired, including without limitation, method,
process, and apparatus claims, in any patent Licensable by
grantor.

1.12. Source Code means (a) the common form of computer software
code in which modifications are made and (b) associated
documentation included in or with such code.

1.13. You (or Your) means an individual or a legal entity
exercising rights under, and complying with all of the terms of,
this License. For legal entities, You includes any entity which
controls, is controlled by, or is under common control with You.
For purposes of this definition, control means (a) the power,
direct or indirect, to cause the direction or management of such
entity, whether by contract or otherwise, or (b) ownership of
more than fifty percent (50%) of the outstanding shares or
beneficial ownership of such entity.

2. License Grants.

2.1. The Initial Developer Grant. Conditioned upon Your
compliance with Section 3.1 below and subject to third party
intellectual property claims, the Initial Developer hereby
grants You a world-wide, royalty-free, non-exclusive license:

(a) under intellectual property rights (other than patent or
trademark) Licensable by Initial Developer, to use, reproduce,
modify, display, perform, sublicense and distribute the Original
Software (or portions thereof), with or without Modifications,
and/or as part of a Larger Work; and

(b) under Patent Claims infringed by the making, using or
selling of Original Software, to make, have made, use, practice,
sell, and offer for sale, and/or otherwise dispose of the
Original Software (or portions thereof);

(c) The licenses granted in Sections 2.1(a) and (b) are
effective on the date Initial Developer first distributes or
otherwise makes the Original Software available to a third party
under the terms of this License;

(d) Notwithstanding Section 2.1(b) above, no patent license is
granted: (1) for code that You delete from the Original
Software, or (2) for infringements caused by: (i) the
modification of the Original Software, or (ii) the combination
of the Original Software with other software or devices.

2.2. Contributor Grant. Conditioned upon Your compliance with
Section 3.1 below and subject to third party intellectual
property claims, each Contributor hereby grants You a
world-wide, royalty-free, non-exclusive license:

(a) under intellectual property rights (other than patent or
trademark) Licensable by Contributor to use, reproduce, modify,
display, perform, sublicense and distribute the Modifications
created by such Contributor (or portions thereof), either on an
unmodified basis, with other Modifications, as Covered Software
and/or as part of a Larger Work; and

(b) under Patent Claims infringed by the making, using, or
selling of Modifications made by that Contributor either alone
and/or in combination with its Contributor Version (or portions
of such combination), to make, use, sell, offer for sale, have
made, and/or otherwise dispose of: (1) Modifications made by
that Contributor (or portions thereof); and (2) the combination
of Modifications made by that Contributor with its Contributor
Version (or portions of such combination).

(c) The licenses granted in Sections 2.2(a) and 2.2(b)
areeffective on the date Contributor first distributes or
otherwise makes the Modifications available to a third party.

(d) Notwithstanding Section 2.2(b) above, no patent license is
granted: (1) for any code that Contributor has deleted from the
Contributor Version; (2) for infringements caused by: (i) third
party modifications of Contributor Version, or (ii) the
combination of Modifications made by that Contributor with other
software (except as part of the Contributor Version) or other
devices; or (3) under Patent Claims infringed by Covered
Software in the absence of Modifications made by that
Contributor.

3. Distribution Obligations.

3.1. Availability of Source Code. Any Covered Software that You
distribute or otherwise make available in Executable form must
also be made available in Source Code form and that Source Code
form must be distributed only under the terms of this License.
You must include a copy of this License with every copy of the
Source Code form of the Covered Software You distribute or
otherwise make available. You must inform recipients of any such
Covered Software in Executable form as to how they can obtain
such Covered Software in Source Code form in a reasonable manner
on or through a medium customarily used for software exchange.

3.2. Modifications. The Modifications that You create or to
which You contribute are governed by the terms of this License.
You represent that You believe Your Modifications are Your
original creation(s) and/or You have sufficient rights to grant
the rights conveyed by this License.

3.3. Required Notices. You must include a notice in each of Your
Modifications that identifies You as the Contributor of the
Modification. You may not remove or alter any copyright, patent
or trademark notices contained within the Covered Software, or
any notices of licensing or any descriptive text giving
attribution to any Contributor or the Initial Developer.

3.4. Application of Additional Terms. You may not offer or
impose any terms on any Covered Software in Source Code form
that alters or restricts the applicable version of this License
or the recipients rights hereunder. You may choose to offer, and
to charge a fee for, warranty, support, indemnity or liability
obligations to one or more recipients of Covered
Software. However, you may do so only on Your own behalf, and
not on behalf of the Initial Developer or any Contributor. You
must make it absolutely clear that any such warranty, support,
indemnity or liability obligation is offered by You alone, and
You hereby agree to indemnify the Initial Developer and every
Contributor for any liability incurred by the Initial Developer
or such Contributor as a result of warranty, support, indemnity
or liability terms You offer.

3.5. Distribution of Executable Versions. You may distribute the
Executable form of the Covered Software under the terms of this
License or under the terms of a license of Your choice, which
may contain terms different from this License, provided that You
are in compliance with the terms of this License and that the
license for the Executable form does not attempt to limit or
alter the recipients rights in the Source Code form from the
rights set forth in this License. If You distribute the Covered
Software in Executable form under a different license, You must
make it absolutely clear that any terms which differ from this
License are offered by You alone, not by the Initial Developer
or Contributor. You hereby agree to indemnify the Initial
Developer and every Contributor for any liability incurred by
the Initial Developer or such Contributor as a result of any
such terms You offer.

3.6. Larger Works. You may create a Larger Work by combining
Covered Software with other code not governed by the terms of
this License and distribute the Larger Work as a single product.
In such a case, You must make sure the requirements of this
License are fulfilled for the Covered Software.

4. Versions of the License.

4.1. New Versions. Sun Microsystems, Inc. is the initial license
steward and may publish revised and/or new versions of this
License from time to time. Each version will be given a
distinguishing version number. Except as provided in Section
4.3, no one other than the license steward has the right to
modify this License.

4.2. Effect of New Versions. You may always continue to use,
distribute or otherwise make the Covered Software available
under the terms of the version of the License under which You
originally received the Covered Software. If the Initial
Developer includes a notice in the Original Software prohibiting
it from being distributed or otherwise made available under any
subsequent version of the License, You must distribute and make
the Covered Software available under the terms of the version of
the License under which You originally received the Covered
Software.  Otherwise, You may also choose to use, distribute or
otherwise make the Covered Software available under the terms of
any subsequent version of the License published by the license
steward.

4.3. Modified Versions. When You are an Initial Developer and
You want to create a new license for Your Original Software, You
may create and use a modified version of this License if You:
(a) rename the license and remove any references to the name of
the license steward (except to note that the license differs
from this License); and (b) otherwise make it clear that the
license contains terms which differ from this License.

5. DISCLAIMER OF WARRANTY. COVERED SOFTWARE IS PROVIDED UNDER
THIS LICENSE ON AN AS IS BASIS, WITHOUT WARRANTY OF ANY KIND,
EITHER EXPRESSED OR IMPLIED, INCLUDING, WITHOUT LIMITATION,
WARRANTIES THAT THE COVERED SOFTWARE IS FREE OF DEFECTS,
MERCHANTABLE, FIT FOR A PARTICULAR PURPOSE OR NON-INFRINGING.
THE ENTIRE RISK AS TO THE QUALITY AND PERFORMANCE OF THE COVERED
SOFTWARE IS WITH YOU. SHOULD ANY COVERED SOFTWARE PROVE
DEFECTIVE IN ANY RESPECT, YOU (NOT THE INITIAL DEVELOPER OR ANY
OTHER CONTRIBUTOR) ASSUME THE COST OF ANY NECESSARY SERVICING,
REPAIR OR CORRECTION. THIS DISCLAIMER OF WARRANTY CONSTITUTES AN
ESSENTIAL PART OF THIS LICENSE. NO USE OF ANY COVERED SOFTWARE
IS AUTHORIZED HEREUNDER EXCEPT UNDER THIS DISCLAIMER.

6. TERMINATION.

6.1. This License and the rights granted hereunder will
terminate automatically if You fail to comply with terms herein
and fail to cure such breach within 30 days of becoming aware of
the breach. Provisions which, by their nature, must remain in
effect beyond the termination of this License shall survive.

6.2. If You assert a patent infringement claim (excluding
declaratory judgment actions) against Initial Developer or a
Contributor (the Initial Developer or Contributor against whom
You assert such claim is referred to as Participant) alleging
that the Participant Software (meaning the Contributor Version
where the Participant is a Contributor or the Original Software
where the Participant is the Initial Developer) directly or
indirectly infringes any patent, then any and all rights granted
directly or indirectly to You by such Participant, the Initial
Developer (if the Initial Developer is not the Participant) and
all Contributors under Sections 2.1 and/or 2.2 of this License
shall, upon 60 days notice from Participant terminate
prospectively and automatically at the expiration of such 60 day
notice period, unless if within such 60 day period You withdraw
Your claim with respect to the Participant Software against such
Participant either unilaterally or pursuant to a written
agreement with Participant.

6.3. In the event of termination under Sections 6.1 or 6.2
above, all end user licenses that have been validly granted by
You or any distributor hereunder prior to termination (excluding
licenses granted to You by any distributor) shall survive
termination.

7. LIMITATION OF LIABILITY. UNDER NO CIRCUMSTANCES AND UNDER NO
LEGAL THEORY, WHETHER TORT (INCLUDING NEGLIGENCE), CONTRACT, OR
OTHERWISE, SHALL YOU, THE INITIAL DEVELOPER, ANY OTHER
CONTRIBUTOR, OR ANY DISTRIBUTOR OF COVERED SOFTWARE, OR ANY
SUPPLIER OF ANY OF SUCH PARTIES, BE LIABLE TO ANY PERSON FOR ANY
INDIRECT, SPECIAL, INCIDENTAL, OR CONSEQUENTIAL DAMAGES OF ANY
CHARACTER INCLUDING, WITHOUT LIMITATION, DAMAGES FOR LOST
PROFITS, LOSS OF GOODWILL, WORK STOPPAGE, COMPUTER FAILURE OR
MALFUNCTION, OR ANY AND ALL OTHER COMMERCIAL DAMAGES OR LOSSES,
EVEN IF SUCH PARTY SHALL HAVE BEEN INFORMED OF THE POSSIBILITY
OF SUCH DAMAGES. THIS LIMITATION OF LIABILITY SHALL NOT APPLY TO
LIABILITY FOR DEATH OR PERSONAL INJURY RESULTING FROM SUCH
PARTYS NEGLIGENCE TO THE EXTENT APPLICABLE LAW PROHIBITS SUCH
LIMITATION. SOME JURISDICTIONS DO NOT ALLOW THE EXCLUSION OR
LIMITATION OF INCIDENTAL OR CONSEQUENTIAL DAMAGES, SO THIS
EXCLUSION AND LIMITATION MAY NOT APPLY TO YOU.

8. U.S. GOVERNMENT END USERS. The Covered Software is a
commercial item, as that term is defined in 48 C.F.R. 2.101
(Oct. 1995), consisting of commercial computer software (as that
term is defined at 48 C.F.R. 252.227-7014(a)(1)) and commercial
computer software documentation as such terms are used in 48
C.F.R. 12.212 (Sept. 1995). Consistent with 48 C.F.R. 12.212 and
48 C.F.R. 227.7202-1 through 227.7202-4 (June 1995), all
U.S. Government End Users acquire Covered Software with only
those rights set forth herein. This U.S. Government Rights
clause is in lieu of, and supersedes, any other FAR, DFAR, or
other clause or provision that addresses Government rights in
computer software under this License.

9. MISCELLANEOUS. This License represents the complete agreement
concerning subject matter hereof. If any provision of this
License is held to be unenforceable, such provision shall be
reformed only to the extent necessary to make it enforceable.
This License shall be governed by the law of the jurisdiction
specified in a notice contained within the Original Software
(except to the extent applicable law, if any, provides
otherwise), excluding such jurisdictions conflict-of-law
provisions. Any litigation relating to this License shall be
subject to the jurisdiction of the courts located in the
jurisdiction and venue specified in a notice contained within
the Original Software, with the losing party responsible for
costs, including, without limitation, court costs and reasonable
attorneys fees and expenses. The application of the United
Nations Convention on Contracts for the International Sale of
Goods is expressly excluded. Any law or regulation which
provides that the language of a contract shall be construed
against the drafter shall not apply to this License. You agree
that You alone are responsible for compliance with the United
States export administration regulations (and the export control
laws and regulation of any other countries) when You use,
distribute or otherwise make available any Covered Software.

10. RESPONSIBILITY FOR CLAIMS. As between Initial Developer and
the Contributors, each party is responsible for claims and
damages arising, directly or indirectly, out of its utilization
of rights under this License and You agree to work with Initial
Developer and Contributors to distribute such responsibility on
an equitable basis. Nothing herein is intended or shall be
deemed to constitute any admission of liability.

----------------------------------------------------------------

NOTICE PURSUANT TO SECTION 9 OF THE COMMON DEVELOPMENT AND
DISTRIBUTION LICENSE (CDDL): This code is released under the
CDDL and shall be governed by the laws of the State of
California (excluding conflict-of-law provisions). Any
litigation relating to this License shall be subject to the
jurisdiction of the Federal Courts of the Northern District of
California and the state courts of the State of California, with
venue lying in Santa Clara County, California.

----------------------------------------------------------------
```

## gpr

The VC-5 decoder of GoPro's raw files in `Darkraise` (in `Imaging/Formats/Raw`: `GoPro/Vc5Bands.cs`,
`GoPro/Vc5Codebook.cs`, `GoPro/Vc5Decoder.cs`, `GoPro/Vc5Filter.cs`, `GoPro/Vc5Samples.cs`, `GoPro/Vc5Stream.cs` and
`GoPro/Vc5Wavelet.cs`) is ported from [gopro/gpr](https://github.com/gopro/gpr) at commit
`446c736a38fb14f51343605c0780d347dc602f89`, under the MIT License, one of its two licences.

Copyright 2018 GoPro, Inc.

Permission is hereby granted, free of charge, to any person obtaining a
copy of this software and associated documentation files (the "Software"),
to deal in the Software without restriction, including without limitation
the rights to use, copy, modify, merge, publish, distribute, sublicense,
and/or sell copies of the Software, and to permit persons to whom the
Software is furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included
in all copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS
OR IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL
THE AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING
FROM, OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER
DEALINGS IN THE SOFTWARE.

## x3f

The reader of Sigma's X3F files in `Darkraise` (in `Imaging/Formats/Raw`: `Sigma/X3fBitReader.cs`, `Sigma/X3fCamf.cs`,
`Sigma/X3fCodes.cs`, `Sigma/X3fColor.cs`, `Sigma/X3fDirectory.cs`, `Sigma/X3fFile.cs`, `Sigma/X3fPlanes.cs`,
`Sigma/X3fRows.cs` and `Sigma/X3fSensor.cs`) is ported from [Kalpanika/x3f](https://github.com/Kalpanika/x3f) at
commit `e8b48cac0de92c1f0e694ac87a9e0fc31d65cbe3`. Its denoising, spatial gain and mending of defective places are
not.

```text
----------------------------------------------------------------
BSD-style License
----------------------------------------------------------------

* Copyright (c) 2015,
*   Roland Karlsson (roland@proxel.se)
*   Erik Karlsson (erik.r.karlsson@gmail.com)
*   Mark Roden (mmroden@gmail.com) - [anisotropic filtering parts]
* All rights reserved.
*
* Redistribution and use in source and binary forms, with or without
* modification, are permitted provided that the following conditions are met:
*     * Redistributions of source code must retain the above copyright
*       notice, this list of conditions and the following disclaimer.
*     * Redistributions in binary form must reproduce the above copyright
*       notice, this list of conditions and the following disclaimer in the
*       documentation and/or other materials provided with the distribution.
*     * Neither the name of the organization nor the
*       names of its contributors may be used to endorse or promote products
*       derived from this software without specific prior written permission.
*
* THIS SOFTWARE IS PROVIDED BY COPYRIGHT HOLDERS ''AS IS'' AND ANY
* EXPRESS OR IMPLIED WARRANTIES, INCLUDING, BUT NOT LIMITED TO, THE IMPLIED
* WARRANTIES OF MERCHANTABILITY AND FITNESS FOR A PARTICULAR PURPOSE ARE
* DISCLAIMED. IN NO EVENT SHALL COPYRIGHT HOLDERS BE LIABLE FOR ANY
* DIRECT, INDIRECT, INCIDENTAL, SPECIAL, EXEMPLARY, OR CONSEQUENTIAL DAMAGES
* (INCLUDING, BUT NOT LIMITED TO, PROCUREMENT OF SUBSTITUTE GOODS OR SERVICES;
* LOSS OF USE, DATA, OR PROFITS; OR BUSINESS INTERRUPTION) HOWEVER CAUSED AND
* ON ANY THEORY OF LIABILITY, WHETHER IN CONTRACT, STRICT LIABILITY, OR TORT
* (INCLUDING NEGLIGENCE OR OTHERWISE) ARISING IN ANY WAY OUT OF THE USE OF THIS
* SOFTWARE, EVEN IF ADVISED OF THE POSSIBILITY OF SUCH DAMAGE.
```

## bcdec

The BC6H and BC7 block decoders in `Darkraise` (`Imaging/Codecs/Dds/Bptc.cs`) are ported from
[bcdec](https://github.com/iOrange/bcdec), offered under the MIT License or the Unlicense; this port takes the MIT
License.

MIT License

Copyright (c) 2022 Sergii Kudlai

Permission is hereby granted, free of charge, to any person obtaining a copy of
this software and associated documentation files (the "Software"), to deal in
the Software without restriction, including without limitation the rights to
use, copy, modify, merge, publish, distribute, sublicense, and/or sell copies
of the Software, and to permit persons to whom the Software is furnished to do
so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.

## libtiff

The CCITT fax decoder and its tables in `Darkraise` (`IO/Compression/CcittFaxDecoder.cs` and
`IO/Compression/CcittFaxTables.cs`) and the TIFF codec's YCbCr to RGB conversion
(`Imaging/Codecs/Tiff/TiffYCbCr.cs`) are ported from [libtiff](https://gitlab.com/libtiff/libtiff) 4.7.1, taken from
its release archive `https://download.osgeo.org/libtiff/tiff-4.7.1.tar.gz`
(SHA-256 `f698d94f3103da8ca7438d84e0344e453fe0ba3b7486e04c5bf7a9a3fabe9b69`): its `libtiff/tif_fax3.c`,
`libtiff/tif_fax3.h`, `tools/mkg3states.c` and `libtiff/tif_color.c`, whose fax decoder support is derived, with permission, from the code
in Frank Cringle's viewfax program, Copyright (C) 1990, 1995 Frank D. Cringle. The TIFF conformance corpus in `tests/assets/verification/conformance/tiff/cases/` holds files
of that archive's `test/images`, unchanged and under the same licence, and the `depth/` pictures of libtiff's
`pics-3.8.0.tar.gz`, which are in the public domain; the corpus' `source.json` pins both archives.

Copyright © 1988-1997 Sam Leffler
Copyright © 1991-1997 Silicon Graphics, Inc.

Permission to use, copy, modify, distribute, and sell this software and
its documentation for any purpose is hereby granted without fee, provided
that (i) the above copyright notices and this permission notice appear in
all copies of the software and related documentation, and (ii) the names of
Sam Leffler and Silicon Graphics may not be used in any advertising or
publicity relating to the software without the specific, prior written
permission of Sam Leffler and Silicon Graphics.

THE SOFTWARE IS PROVIDED "AS-IS" AND WITHOUT WARRANTY OF ANY KIND,
EXPRESS, IMPLIED OR OTHERWISE, INCLUDING WITHOUT LIMITATION, ANY
WARRANTY OF MERCHANTABILITY OR FITNESS FOR A PARTICULAR PURPOSE.

IN NO EVENT SHALL SAM LEFFLER OR SILICON GRAPHICS BE LIABLE FOR
ANY SPECIAL, INCIDENTAL, INDIRECT OR CONSEQUENTIAL DAMAGES OF ANY KIND,
OR ANY DAMAGES WHATSOEVER RESULTING FROM LOSS OF USE, DATA OR PROFITS,
WHETHER OR NOT ADVISED OF THE POSSIBILITY OF DAMAGE, AND ON ANY THEORY OF
LIABILITY, ARISING OUT OF OR IN CONNECTION WITH THE USE OR PERFORMANCE
OF THIS SOFTWARE.

## PDFium

The decoding procedures of the JBIG2 codec in `Darkraise` are ported to C# from
[PDFium](https://pdfium.googlesource.com/pdfium/) at commit `5f9b5daac01fad24c0d6604d120922ce10a7b910`, from the files
of `core/fxcodec/jbig2` each one's Origin header names. They are, in `src/Darkraise/Imaging/Codecs/Jbig2/`:
`Jbig2Bitmap.cs`, `Jbig2BitReader.cs`, `Jbig2ArithmeticDecoder.cs`, `Jbig2IntegerDecoder.cs`, `Jbig2HuffmanTable.cs`,
`Jbig2HuffmanStandardTables.cs`, `Jbig2GenericDecoder.cs`, `Jbig2RefinementDecoder.cs`, `Jbig2SymbolCoder.cs`,
`Jbig2SymbolDecoder.cs`, `Jbig2TextDecoder.cs` and `Jbig2HalftoneDecoder.cs`. The reader of PDF files,
`PdfReader.cs` and `CrossReferenceReader.cs` in `src/Darkraise/Pdf/Objects/`, follows `cpdf_syntax_parser.cpp` and
`cpdf_parser.cpp` of `core/fpdfapi/parser` in what it takes of damaged files. The files of `src/Darkraise/Pdf/Color/`,
`Pdf/Content/`, `Pdf/Fonts/`, `Pdf/Rendering/` and `Pdf/Text/` whose first line names PDFium are ported from
`core/fpdfapi/page`, `core/fpdfapi/font`, `core/fpdfapi/render`, `core/fpdfdoc`, `core/fxge`, `core/fxcodec` and `core/fpdftext`,
`tools/pdf/color_generate.py` writes `Pdf/Color/Data/colors.bin` from its table of CMYK colours, and `tools/pdf/fonts_generate.py` writes from it the encodings, the presentation forms,
`Pdf/Fonts/Data/standard-fonts.bin` (its 14 stand-ins for the standard fonts, unchanged) and the four files of Chinese,
Japanese and Korean characters there, which hold Adobe's maps (section Adobe CMap resources). Those files of PDFium also say "Original
code copyright 2014 Foxit Software Inc. http://www.foxitsoftware.com". PDFium is offered under the licence below and
under the Apache License 2.0; the port is made under the first.

Copyright 2014 The PDFium Authors

Redistribution and use in source and binary forms, with or without
modification, are permitted provided that the following conditions are
met:

   * Redistributions of source code must retain the above copyright
notice, this list of conditions and the following disclaimer.
   * Redistributions in binary form must reproduce the above
copyright notice, this list of conditions and the following disclaimer
in the documentation and/or other materials provided with the
distribution.
   * Neither the name of Google Inc. nor the names of its
contributors may be used to endorse or promote products derived from
this software without specific prior written permission.

THIS SOFTWARE IS PROVIDED BY THE COPYRIGHT HOLDERS AND CONTRIBUTORS
"AS IS" AND ANY EXPRESS OR IMPLIED WARRANTIES, INCLUDING, BUT NOT
LIMITED TO, THE IMPLIED WARRANTIES OF MERCHANTABILITY AND FITNESS FOR
A PARTICULAR PURPOSE ARE DISCLAIMED. IN NO EVENT SHALL THE COPYRIGHT
OWNER OR CONTRIBUTORS BE LIABLE FOR ANY DIRECT, INDIRECT, INCIDENTAL,
SPECIAL, EXEMPLARY, OR CONSEQUENTIAL DAMAGES (INCLUDING, BUT NOT
LIMITED TO, PROCUREMENT OF SUBSTITUTE GOODS OR SERVICES; LOSS OF USE,
DATA, OR PROFITS; OR BUSINESS INTERRUPTION) HOWEVER CAUSED AND ON ANY
THEORY OF LIABILITY, WHETHER IN CONTRACT, STRICT LIABILITY, OR TORT
(INCLUDING NEGLIGENCE OR OTHERWISE) ARISING IN ANY WAY OUT OF THE USE
OF THIS SOFTWARE, EVEN IF ADVISED OF THE POSSIBILITY OF SUCH DAMAGE.

## OpenJPEG

The JPEG 2000 codec in `Darkraise` is a C# port of [OpenJPEG](https://github.com/uclouvain/openjpeg) 2.5.4, taken from
the archive of its `v2.5.4` tag (commit `6c4a29b00211eb0430fa0e5e890f1ce5c80f409f`, SHA-256
`a695fbe19c0165f295a8531b1e4e855cd94d0875d2f88ec4b61080677e27188a`): its `src/bin/common/color.c`,
`src/lib/openjp2/bio.c`, `src/lib/openjp2/dwt.c`, `src/lib/openjp2/ht_dec.c`, `src/lib/openjp2/j2k.c`,
`src/lib/openjp2/j2k.h`, `src/lib/openjp2/jp2.c`, `src/lib/openjp2/mct.c`, `src/lib/openjp2/mqc.c`,
`src/lib/openjp2/mqc_inl.h`, `src/lib/openjp2/pi.c`, `src/lib/openjp2/t1.c`, `src/lib/openjp2/t1.h`,
`src/lib/openjp2/t1_ht_luts.h`, `src/lib/openjp2/t1_luts.h`, `src/lib/openjp2/t2.c`, `src/lib/openjp2/tcd.c` and
`src/lib/openjp2/tgt.c`. The ported files are `Imaging/Codecs/Jpeg2000/BlockDecoder.cs`,
`Imaging/Codecs/Jpeg2000/BlockEncoder.cs`, `Imaging/Codecs/Jpeg2000/BlockTables.cs`,
`Imaging/Codecs/Jpeg2000/CodestreamCoding.cs`, `Imaging/Codecs/Jpeg2000/CodestreamMarkers.cs`,
`Imaging/Codecs/Jpeg2000/CodestreamPackedHeaders.cs`, `Imaging/Codecs/Jpeg2000/CodestreamReader.cs`,
`Imaging/Codecs/Jpeg2000/CodestreamSegments.cs`, `Imaging/Codecs/Jpeg2000/CodestreamWriter.cs`,
`Imaging/Codecs/Jpeg2000/ComponentTransform.cs`, `Imaging/Codecs/Jpeg2000/HighThroughputBits.cs`,
`Imaging/Codecs/Jpeg2000/HighThroughputBlockDecoder.cs`, `Imaging/Codecs/Jpeg2000/HighThroughputEventDecoder.cs`,
`Imaging/Codecs/Jpeg2000/HighThroughputRefinement.cs`, `Imaging/Codecs/Jpeg2000/HighThroughputTables.cs`,
`Imaging/Codecs/Jpeg2000/Jp2Boxes.cs`, `Imaging/Codecs/Jpeg2000/Jpeg2000Decoder.cs`,
`Imaging/Codecs/Jpeg2000/Jpeg2000Encoder.cs`, `Imaging/Codecs/Jpeg2000/MqDecoder.cs`,
`Imaging/Codecs/Jpeg2000/MqEncoder.cs`, `Imaging/Codecs/Jpeg2000/PacketReader.cs`,
`Imaging/Codecs/Jpeg2000/PacketSequence.cs`, `Imaging/Codecs/Jpeg2000/PacketWriter.cs`,
`Imaging/Codecs/Jpeg2000/PrecinctTrees.cs`, `Imaging/Codecs/Jpeg2000/RateAllocator.cs`,
`Imaging/Codecs/Jpeg2000/SampleChannels.cs`, `Imaging/Codecs/Jpeg2000/SampleMapping.cs`,
`Imaging/Codecs/Jpeg2000/TagTree.cs`, `Imaging/Codecs/Jpeg2000/TileDecoder.cs`,
`Imaging/Codecs/Jpeg2000/TileEncoder.cs`, `Imaging/Codecs/Jpeg2000/TileLayout.cs`,
`Imaging/Codecs/Jpeg2000/Wavelet.cs`, `Imaging/Codecs/Jpeg2000/WaveletFilters.cs` and
`Imaging/Codecs/Jpeg2000/WaveletKernels.cs`; the header of each names the sources it comes from.

The conformance corpora `jpeg2000` and `jpeg2000-encode` in `tests/assets/verification/conformance` hold pictures the
repository's own generator makes from seeds, as OpenJPEG's `opj_compress` and, for HTJ2K,
[OpenJPH](https://github.com/aous72/OpenJPH) 0.33.0's `ojph_compress` write them, and what OpenJPEG decodes them to;
OpenJPH is used only as a tool, under its BSD 2-Clause licence. The ITU-T T.803 codestreams of the nightly run may be
used for conformance testing of JPEG 2000 implementations only: they are fetched when the tests run and are neither
part of this repository nor of anything built from it.

The copyright in this software is being made available under the 2-clauses
BSD License, included below. This software may be subject to other third
party and contributor rights, including patent rights, and no such rights
are granted under this license.

Copyright (c) 2002-2014, Universite catholique de Louvain (UCL), Belgium
Copyright (c) 2002-2014, Professor Benoit Macq
Copyright (c) 2003-2014, Antonin Descampe
Copyright (c) 2003-2009, Francois-Olivier Devaux
Copyright (c) 2005, Herve Drolon, FreeImage Team
Copyright (c) 2002-2003, Yannick Verschueren
Copyright (c) 2001-2003, David Janssens
Copyright (c) 2011-2012, Centre National d'Etudes Spatiales (CNES), France
Copyright (c) 2012, CS Systemes d'Information, France

All rights reserved.

Redistribution and use in source and binary forms, with or without
modification, are permitted provided that the following conditions
are met:
1. Redistributions of source code must retain the above copyright
   notice, this list of conditions and the following disclaimer.
2. Redistributions in binary form must reproduce the above copyright
   notice, this list of conditions and the following disclaimer in the
   documentation and/or other materials provided with the distribution.

THIS SOFTWARE IS PROVIDED BY THE COPYRIGHT HOLDERS AND CONTRIBUTORS `AS IS'
AND ANY EXPRESS OR IMPLIED WARRANTIES, INCLUDING, BUT NOT LIMITED TO, THE
IMPLIED WARRANTIES OF MERCHANTABILITY AND FITNESS FOR A PARTICULAR PURPOSE
ARE DISCLAIMED.  IN NO EVENT SHALL THE COPYRIGHT OWNER OR CONTRIBUTORS BE
LIABLE FOR ANY DIRECT, INDIRECT, INCIDENTAL, SPECIAL, EXEMPLARY, OR
CONSEQUENTIAL DAMAGES (INCLUDING, BUT NOT LIMITED TO, PROCUREMENT OF
SUBSTITUTE GOODS OR SERVICES; LOSS OF USE, DATA, OR PROFITS; OR BUSINESS
INTERRUPTION) HOWEVER CAUSED AND ON ANY THEORY OF LIABILITY, WHETHER IN
CONTRACT, STRICT LIABILITY, OR TORT (INCLUDING NEGLIGENCE OR OTHERWISE)
ARISING IN ANY WAY OUT OF THE USE OF THIS SOFTWARE, EVEN IF ADVISED OF THE
POSSIBILITY OF SUCH DAMAGE.

The ported files name these authors besides:

- Copyright (c) 2003-2007, Francois-Olivier Devaux
- Copyright (c) 2006-2007, Parvatha Elangovan
- Copyright (c) 2007, Callum Lerwick <seg@haxxed.com>
- Copyright (c) 2007, Jonathan Ballard <dzonatas@dzonux.net>
- Copyright (c) 2008, 2011-2012, Centre National d'Etudes Spatiales (CNES), FR
- Copyright (c) 2008, Jerome Fimes, Communications & Systemes <jerome.fimes@c-s.fr>
- Copyright (c) 2010-2011, Kaori Hagihara
- Copyright (c) 2012, Carl Hetherington
- Copyright (c) 2017, IntoPIX SA <support@intopix.com>
- Copyright (c) 2021, Aous Naman
- Copyright (c) 2021, Kakadu Software Pty Ltd, Australia
- Copyright (c) 2021, The University of New South Wales, Australia

## FreeType

The coverage rasterizer of `Darkraise` (`Graphics/Rasterization/EdgeList.cs` and `CoverageRasterizer.cs`) is ported from
[FreeType](https://freetype.org) 2.15.0's
[`src/smooth/ftgrays.c`](https://gitlab.freedesktop.org/freetype/freetype/-/blob/VER-2-15-0/src/smooth/ftgrays.c), and
the hinting of TrueType glyphs (`Text/Fonts/TrueType/Hinting`) from its
[`src/truetype/ttinterp.c`](https://gitlab.freedesktop.org/freetype/freetype/-/blob/VER-2-15-0/src/truetype/ttinterp.c),
[`src/truetype/ttobjs.c`](https://gitlab.freedesktop.org/freetype/freetype/-/blob/VER-2-15-0/src/truetype/ttobjs.c),
[`src/truetype/ttgload.c`](https://gitlab.freedesktop.org/freetype/freetype/-/blob/VER-2-15-0/src/truetype/ttgload.c) and
[`src/base/ftcalc.c`](https://gitlab.freedesktop.org/freetype/freetype/-/blob/VER-2-15-0/src/base/ftcalc.c). They are taken from its
release archive
`https://download.savannah.gnu.org/releases/freetype/freetype-2.15.0.tar.gz`
(SHA-256 `9186627467a616d9a9e3e574748ac0c45fa77398e6364edef3041a8ba8d92f64`), and used under the FreeType Project License.
Portions of this software are copyright © 1996-2026 The FreeType Project (www.freetype.org). All rights reserved.

```
                    The FreeType Project LICENSE
                    ----------------------------

                            2006-Jan-27

                    Copyright 1996-2002, 2006 by
          David Turner, Robert Wilhelm, and Werner Lemberg



Introduction
============

  The FreeType  Project is distributed in  several archive packages;
  some of them may contain, in addition to the FreeType font engine,
  various tools and  contributions which rely on, or  relate to, the
  FreeType Project.

  This  license applies  to all  files found  in such  packages, and
  which do not  fall under their own explicit  license.  The license
  affects  thus  the  FreeType   font  engine,  the  test  programs,
  documentation and makefiles, at the very least.

  This  license   was  inspired  by  the  BSD,   Artistic,  and  IJG
  (Independent JPEG  Group) licenses, which  all encourage inclusion
  and  use of  free  software in  commercial  and freeware  products
  alike.  As a consequence, its main points are that:

    o We don't promise that this software works. However, we will be
      interested in any kind of bug reports. (`as is' distribution)

    o You can  use this software for whatever you  want, in parts or
      full form, without having to pay us. (`royalty-free' usage)

    o You may not pretend that  you wrote this software.  If you use
      it, or  only parts of it,  in a program,  you must acknowledge
      somewhere  in  your  documentation  that  you  have  used  the
      FreeType code. (`credits')

  We  specifically  permit  and  encourage  the  inclusion  of  this
  software, with  or without modifications,  in commercial products.
  We  disclaim  all warranties  covering  The  FreeType Project  and
  assume no liability related to The FreeType Project.


  Finally,  many  people  asked  us  for  a  preferred  form  for  a
  credit/disclaimer to use in compliance with this license.  We thus
  encourage you to use the following text:

   """
    Portions of this software are copyright Â© <year> The FreeType
    Project (https://freetype.org).  All rights reserved.
   """

  Please replace <year> with the value from the FreeType version you
  actually use.


Legal Terms
===========

0. Definitions
--------------

  Throughout this license,  the terms `package', `FreeType Project',
  and  `FreeType  archive' refer  to  the  set  of files  originally
  distributed  by the  authors  (David Turner,  Robert Wilhelm,  and
  Werner Lemberg) as the `FreeType Project', be they named as alpha,
  beta or final release.

  `You' refers to  the licensee, or person using  the project, where
  `using' is a generic term including compiling the project's source
  code as  well as linking it  to form a  `program' or `executable'.
  This  program is  referred to  as  `a program  using the  FreeType
  engine'.

  This  license applies  to all  files distributed  in  the original
  FreeType  Project,   including  all  source   code,  binaries  and
  documentation,  unless  otherwise  stated   in  the  file  in  its
  original, unmodified form as  distributed in the original archive.
  If you are  unsure whether or not a particular  file is covered by
  this license, you must contact us to verify this.

  The FreeType  Project is copyright (C) 1996-2000  by David Turner,
  Robert Wilhelm, and Werner Lemberg.  All rights reserved except as
  specified below.

1. No Warranty
--------------

  THE FREETYPE PROJECT  IS PROVIDED `AS IS' WITHOUT  WARRANTY OF ANY
  KIND, EITHER  EXPRESS OR IMPLIED,  INCLUDING, BUT NOT  LIMITED TO,
  WARRANTIES  OF  MERCHANTABILITY   AND  FITNESS  FOR  A  PARTICULAR
  PURPOSE.  IN NO EVENT WILL ANY OF THE AUTHORS OR COPYRIGHT HOLDERS
  BE LIABLE  FOR ANY DAMAGES CAUSED  BY THE USE OR  THE INABILITY TO
  USE, OF THE FREETYPE PROJECT.

2. Redistribution
-----------------

  This  license  grants  a  worldwide, royalty-free,  perpetual  and
  irrevocable right  and license to use,  execute, perform, compile,
  display,  copy,   create  derivative  works   of,  distribute  and
  sublicense the  FreeType Project (in  both source and  object code
  forms)  and  derivative works  thereof  for  any  purpose; and  to
  authorize others  to exercise  some or all  of the  rights granted
  herein, subject to the following conditions:

    o Redistribution of  source code  must retain this  license file
      (`FTL.TXT') unaltered; any  additions, deletions or changes to
      the original  files must be clearly  indicated in accompanying
      documentation.   The  copyright   notices  of  the  unaltered,
      original  files must  be  preserved in  all  copies of  source
      files.

    o Redistribution in binary form must provide a  disclaimer  that
      states  that  the software is based in part of the work of the
      FreeType Team,  in  the  distribution  documentation.  We also
      encourage you to put an URL to the FreeType web page  in  your
      documentation, though this isn't mandatory.

  These conditions  apply to any  software derived from or  based on
  the FreeType Project,  not just the unmodified files.   If you use
  our work, you  must acknowledge us.  However, no  fee need be paid
  to us.

3. Advertising
--------------

  Neither the  FreeType authors and  contributors nor you  shall use
  the name of the  other for commercial, advertising, or promotional
  purposes without specific prior written permission.

  We suggest,  but do not require, that  you use one or  more of the
  following phrases to refer  to this software in your documentation
  or advertising  materials: `FreeType Project',  `FreeType Engine',
  `FreeType library', or `FreeType Distribution'.

  As  you have  not signed  this license,  you are  not  required to
  accept  it.   However,  as  the FreeType  Project  is  copyrighted
  material, only  this license, or  another one contracted  with the
  authors, grants you  the right to use, distribute,  and modify it.
  Therefore,  by  using,  distributing,  or modifying  the  FreeType
  Project, you indicate that you understand and accept all the terms
  of this license.

4. Contacts
-----------

  There are two mailing lists related to FreeType:

    o freetype@nongnu.org

      Discusses general use and applications of FreeType, as well as
      future and  wanted additions to the  library and distribution.
      If  you are looking  for support,  start in  this list  if you
      haven't found anything to help you in the documentation.

    o freetype-devel@nongnu.org

      Discusses bugs,  as well  as engine internals,  design issues,
      specific licenses, porting, etc.

  Our home page can be found at

    https://freetype.org


--- end of FTL.TXT ---
```

## tiny-skia

The stroker, the dashes and the curve maths of `Darkraise` (`Graphics/Stroking`) are ported from
[tiny-skia](https://github.com/linebender/tiny-skia) 0.12.0's `tiny-skia-path` crate, itself a port of
[Skia](https://skia.org), taken from `https://static.crates.io/crates/tiny-skia-path/tiny-skia-path-0.12.0.crate`
(SHA-256 `edca365c3faccca67d06593c5980fa6c57687de727a03131735bb85f01fdeeb9`): its `src/stroker.rs`, `src/dash.rs` and
`src/path_geometry.rs`.

Copyright (c) 2011 Google Inc. All rights reserved.
Copyright (c) 2020 Yevhenii Reizner All rights reserved.

Redistribution and use in source and binary forms, with or without
modification, are permitted provided that the following conditions are
met:

  * Redistributions of source code must retain the above copyright
    notice, this list of conditions and the following disclaimer.

  * Redistributions in binary form must reproduce the above copyright
    notice, this list of conditions and the following disclaimer in
    the documentation and/or other materials provided with the
    distribution.

  * Neither the name of the copyright holder nor the names of its
    contributors may be used to endorse or promote products derived
    from this software without specific prior written permission.

THIS SOFTWARE IS PROVIDED BY THE COPYRIGHT HOLDERS AND CONTRIBUTORS
"AS IS" AND ANY EXPRESS OR IMPLIED WARRANTIES, INCLUDING, BUT NOT
LIMITED TO, THE IMPLIED WARRANTIES OF MERCHANTABILITY AND FITNESS FOR
A PARTICULAR PURPOSE ARE DISCLAIMED. IN NO EVENT SHALL THE COPYRIGHT
OWNER OR CONTRIBUTORS BE LIABLE FOR ANY DIRECT, INDIRECT, INCIDENTAL,
SPECIAL, EXEMPLARY, OR CONSEQUENTIAL DAMAGES (INCLUDING, BUT NOT
LIMITED TO, PROCUREMENT OF SUBSTITUTE GOODS OR SERVICES; LOSS OF USE,
DATA, OR PROFITS; OR BUSINESS INTERRUPTION) HOWEVER CAUSED AND ON ANY
THEORY OF LIABILITY, WHETHER IN CONTRACT, STRICT LIABILITY, OR TORT
(INCLUDING NEGLIGENCE OR OTHERWISE) ARISING IN ANY WAY OUT OF THE USE
OF THIS SOFTWARE, EVEN IF ADVISED OF THE POSSIBILITY OF SUCH DAMAGE.

## resvg

The SVG renderer of `Darkraise` (`Graphics/Svg`) is ported from [resvg](https://github.com/linebender/resvg) 0.45.1's crates
`resvg` and `usvg`, taken from `https://static.crates.io/crates/resvg/resvg-0.45.1.crate`
(SHA-256 `a8928798c0a55e03c9ca6c4c6846f76377427d2c1e1f7e6de3c06ae57942df43`) and
`https://static.crates.io/crates/usvg/usvg-0.45.1.crate`
(SHA-256 `80be9b06fbae3b8b303400ab20778c80bbaf338f563afe567cf3c9eea17b47ef`), and used under the MIT license:

```
Copyright 2017 the Resvg Authors

Permission is hereby granted, free of charge, to any
person obtaining a copy of this software and associated
documentation files (the "Software"), to deal in the
Software without restriction, including without
limitation the rights to use, copy, modify, merge,
publish, distribute, sublicense, and/or sell copies of
the Software, and to permit persons to whom the Software
is furnished to do so, subject to the following
conditions:

The above copyright notice and this permission notice
shall be included in all copies or substantial portions
of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF
ANY KIND, EXPRESS OR IMPLIED, INCLUDING BUT NOT LIMITED
TO THE WARRANTIES OF MERCHANTABILITY, FITNESS FOR A
PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT
SHALL THE AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY
CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION
OF CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT OF OR
IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER
DEALINGS IN THE SOFTWARE.
```

Its recursive blur (`Graphics/Svg/Filters/FilterBlur.cs`) is resvg's port of Pascal Getreuer's Gaussian blur
(http://www.getreuer.info/home/gaussianiir), which resvg names as licensed under the Simplified BSD License:

```
Copyright (c) Pascal Getreuer. All rights reserved.

Redistribution and use in source and binary forms, with or without modification, are permitted provided that the
following conditions are met:

1. Redistributions of source code must retain the above copyright notice, this list of conditions and the following
   disclaimer.
2. Redistributions in binary form must reproduce the above copyright notice, this list of conditions and the following
   disclaimer in the documentation and/or other materials provided with the distribution.

THIS SOFTWARE IS PROVIDED BY THE COPYRIGHT HOLDERS AND CONTRIBUTORS "AS IS" AND ANY EXPRESS OR IMPLIED WARRANTIES,
INCLUDING, BUT NOT LIMITED TO, THE IMPLIED WARRANTIES OF MERCHANTABILITY AND FITNESS FOR A PARTICULAR PURPOSE ARE
DISCLAIMED. IN NO EVENT SHALL THE COPYRIGHT HOLDER OR CONTRIBUTORS BE LIABLE FOR ANY DIRECT, INDIRECT, INCIDENTAL,
SPECIAL, EXEMPLARY, OR CONSEQUENTIAL DAMAGES (INCLUDING, BUT NOT LIMITED TO, PROCUREMENT OF SUBSTITUTE GOODS OR SERVICES;
LOSS OF USE, DATA, OR PROFITS; OR BUSINESS INTERRUPTION) HOWEVER CAUSED AND ON ANY THEORY OF LIABILITY, WHETHER IN
CONTRACT, STRICT LIABILITY, OR TORT (INCLUDING NEGLIGENCE OR OTHERWISE) ARISING IN ANY WAY OUT OF THE USE OF THIS
SOFTWARE, EVEN IF ADVISED OF THE POSSIBILITY OF SUCH DAMAGE.
```

## svgtypes

The readers of attribute values of the SVG renderer (`Graphics/Svg/Syntax` and `Graphics/Svg/Document/SvgFontShorthand.cs`) are
ported from [svgtypes](https://github.com/linebender/svgtypes) 0.15.3, taken from
`https://static.crates.io/crates/svgtypes/svgtypes-0.15.3.crate`
(SHA-256 `68c7541fff44b35860c1a7a47a7cadf3e4a304c457b58f9870d9706ece028afc`), and used under the MIT license:

```
Copyright (c) 2018 Yevhenii Reizner

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in
all copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN
THE SOFTWARE.
```

## simplecss

The style sheets of the SVG renderer (`Graphics/Svg/Document/SvgStyleSheet.cs`) are ported from
[simplecss](https://github.com/linebender/simplecss) 0.2.2, taken from
`https://static.crates.io/crates/simplecss/simplecss-0.2.2.crate`
(SHA-256 `7a9c6883ca9c3c7c90e888de77b7a5c849c779d25d74a1269b0218b14e8b136c`), and used under the MIT license:

```
The MIT License (MIT)

Copyright (c) 2018 Reizner Evgeniy

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

## Fontations

The readers of colour glyphs and bitmap strikes of `Darkraise` (`Text/Fonts/Color` and `Text/Fonts/Bitmaps`) are ported from
[Fontations](https://github.com/googlefonts/fontations)' `skrifa` 0.50.0 (its `src/color` and `src/bitmap.rs`) and `read-fonts` 0.47.0, taken from
`https://static.crates.io/crates/skrifa/skrifa-0.50.0.crate` and
`https://static.crates.io/crates/read-fonts/read-fonts-0.47.0.crate`, and used under the MIT license:

```
Copyright (c) 2019 Fontations Developers

Permission is hereby granted, free of charge, to any
person obtaining a copy of this software and associated
documentation files (the "Software"), to deal in the
Software without restriction, including without
limitation the rights to use, copy, modify, merge,
publish, distribute, sublicense, and/or sell copies of
the Software, and to permit persons to whom the Software
is furnished to do so, subject to the following
conditions:

The above copyright notice and this permission notice
shall be included in all copies or substantial portions
of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF
ANY KIND, EXPRESS OR IMPLIED, INCLUDING BUT NOT LIMITED
TO THE WARRANTIES OF MERCHANTABILITY, FITNESS FOR A
PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT
SHALL THE AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY
CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION
OF CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT OF OR
IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER
DEALINGS IN THE SOFTWARE.
```

## typst subsetter

The font subsetter of `Darkraise` (`Text/Fonts/Subsetting`) is ported from typst's
[subsetter](https://github.com/typst/subsetter) 0.2.6, taken from
`https://static.crates.io/crates/subsetter/subsetter-0.2.6.crate`, offered under the MIT License or the Apache License 2.0;
this port takes the MIT License:

```
MIT License

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

Its `NOTICE` file names what it took from others:

```
# Code

ttf-parser
Code from ttf-parser was used/adapted for the following parts:
- Reader, Writer, LazyArray16 and LazyArray16Iter
- `name` table parsing.
- `hmtx` table parsing.
- Most of the `cff` parsing logic as well auxiliary structs and functions
such as `calc_subroutine_bias`, `SIDMetadata`, `CIDMetadata` `RealNumber`,
`Index`, `IndexSize`, `OffsetSize`, `FDSelect`, `ArgumentStack`, `Top Dict` and `FONT Dict`,
`DictionaryParser`.

The MIT license applies:

Copyright (c) 2018 Yevhenii Reizner

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in
all copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN
THE SOFTWARE.

==============================================================================

fonttools
Code from fonttools was used/adapted for the following parts:
- The `Decompiler` for charstrings.

The MIT license applies:
MIT License

Copyright (c) 2017 Just van Rossum

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.

# Fonts

The SIL OPEN FONT LICENSE Version 1.1 applies to the following fonts:
- fonts/ClickerScript-Regular.ttf
- fonts/MPLUS1p-Regular.ttf
- fonts/Cantarell-VF.otf
- fonts/NotoSans-Regular.ttf
- fonts/NotoSans-Regular_var.ttf
- fonts/NotoSansCJKsc-Bold-subset1.otf
- fonts/NotoSansCJKsc-Regular.otf
- fonts/Syne-Regular_subset.oft (Copyright 2017 The Syne Project Authors (https://gitlab.com/bonjour-monde/fonderie/syne-typeface))

-----------------------------------------------------------
SIL OPEN FONT LICENSE Version 1.1 - 26 February 2007
-----------------------------------------------------------

PREAMBLE
The goals of the Open Font License (OFL) are to stimulate worldwide
development of collaborative font projects, to support the font creation
efforts of academic and linguistic communities, and to provide a free and
open framework in which fonts may be shared and improved in partnership
with others.

The OFL allows the licensed fonts to be used, studied, modified and
redistributed freely as long as they are not sold by themselves. The
fonts, including any derivative works, can be bundled, embedded,
redistributed and/or sold with any software provided that any reserved
names are not used by derivative works. The fonts and derivatives,
however, cannot be released under any other type of license. The
requirement for fonts to remain under this license does not apply
to any document created using the fonts or their derivatives.

DEFINITIONS
"Font Software" refers to the set of files released by the Copyright
Holder(s) under this license and clearly marked as such. This may
include source files, build scripts and documentation.

"Reserved Font Name" refers to any names specified as such after the
copyright statement(s).

"Original Version" refers to the collection of Font Software components as
distributed by the Copyright Holder(s).

"Modified Version" refers to any derivative made by adding to, deleting,
or substituting -- in part or in whole -- any of the components of the
Original Version, by changing formats or by porting the Font Software to a
new environment.

"Author" refers to any designer, engineer, programmer, technical
writer or other person who contributed to the Font Software.

PERMISSION & CONDITIONS
Permission is hereby granted, free of charge, to any person obtaining
a copy of the Font Software, to use, study, copy, merge, embed, modify,
redistribute, and sell modified and unmodified copies of the Font
Software, subject to the following conditions:

1) Neither the Font Software nor any of its individual components,
in Original or Modified Versions, may be sold by itself.

2) Original or Modified Versions of the Font Software may be bundled,
redistributed and/or sold with any software, provided that each copy
contains the above copyright notice and this license. These can be
included either as stand-alone text files, human-readable headers or
in the appropriate machine-readable metadata fields within text or
binary files as long as those fields can be easily viewed by the user.

3) No Modified Version of the Font Software may use the Reserved Font
Name(s) unless explicit written permission is granted by the corresponding
Copyright Holder. This restriction only applies to the primary font name as
presented to the users.

4) The name(s) of the Copyright Holder(s) or the Author(s) of the Font
Software shall not be used to promote, endorse or advertise any
Modified Version, except to acknowledge the contribution(s) of the
Copyright Holder(s) and the Author(s) or with their explicit written
permission.

5) The Font Software, modified or unmodified, in part or in whole,
must be distributed entirely under this license, and must not be
distributed under any other license. The requirement for fonts to
remain under this license does not apply to any document created
using the Font Software.

TERMINATION
This license becomes null and void if any of the above conditions are
not met.

DISCLAIMER
THE FONT SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND,
EXPRESS OR IMPLIED, INCLUDING BUT NOT LIMITED TO ANY WARRANTIES OF
MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT
OF COPYRIGHT, PATENT, TRADEMARK, OR OTHER RIGHT. IN NO EVENT SHALL THE
COPYRIGHT HOLDER BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY,
INCLUDING ANY GENERAL, SPECIAL, INDIRECT, INCIDENTAL, OR CONSEQUENTIAL
DAMAGES, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING
FROM, OUT OF THE USE OR INABILITY TO USE THE FONT SOFTWARE OR FROM
OTHER DEALINGS IN THE FONT SOFTWARE.

==============================================================================

The Bitstream Vera Fonts license applies to the following fonts:
- fonts/DejaVuSansMono.ttf

Bitstream Vera Fonts Copyright
———————————————

Copyright (c) 2003 by Bitstream, Inc. All Rights Reserved. Bitstream Vera is
a trademark of Bitstream, Inc.

Permission is hereby granted, free of charge, to any person obtaining a copy
of the fonts accompanying this license (“Fonts”) and associated
documentation files (the “Font Software”), to reproduce and distribute the
Font Software, including without limitation the rights to use, copy, merge,
publish, distribute, and/or sell copies of the Font Software, and to permit
persons to whom the Font Software is furnished to do so, subject to the
following conditions:

The above copyright and trademark notices and this permission notice shall
be included in all copies of one or more of the Font Software typefaces.

The Font Software may be modified, altered, or added to, and in particular
the designs of glyphs or characters in the Fonts may be modified and
additional glyphs or characters may be added to the Fonts, only if the fonts
are renamed to names not containing either the words “Bitstream” or the word
“Vera”.

This License becomes null and void to the extent applicable to Fonts or Font
Software that has been modified and is distributed under the “Bitstream
Vera” names.

The Font Software may be sold as part of a larger software package but no
copy of one or more of the Font Software typefaces may be sold by itself.

THE FONT SOFTWARE IS PROVIDED “AS IS”, WITHOUT WARRANTY OF ANY KIND, EXPRESS
OR IMPLIED, INCLUDING BUT NOT LIMITED TO ANY WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT OF COPYRIGHT, PATENT,
TRADEMARK, OR OTHER RIGHT. IN NO EVENT SHALL BITSTREAM OR THE GNOME
FOUNDATION BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY, INCLUDING
ANY GENERAL, SPECIAL, INDIRECT, INCIDENTAL, OR CONSEQUENTIAL DAMAGES,
WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT OF
THE USE OR INABILITY TO USE THE FONT SOFTWARE OR FROM OTHER DEALINGS IN THE
FONT SOFTWARE.

Except as contained in this notice, the names of Gnome, the Gnome
Foundation, and Bitstream Inc., shall not be used in advertising or
otherwise to promote the sale, use or other dealings in this Font Software
without prior written authorization from the Gnome Foundation or Bitstream
Inc., respectively. For further information, contact: fonts at gnome dot
org.

Arev Fonts Copyright
———————————————

Copyright (c) 2006 by Tavmjong Bah. All Rights Reserved.

Permission is hereby granted, free of charge, to any person obtaining
a copy of the fonts accompanying this license (“Fonts”) and
associated documentation files (the “Font Software”), to reproduce
and distribute the modifications to the Bitstream Vera Font Software,
including without limitation the rights to use, copy, merge, publish,
distribute, and/or sell copies of the Font Software, and to permit
persons to whom the Font Software is furnished to do so, subject to
the following conditions:

The above copyright and trademark notices and this permission notice
shall be included in all copies of one or more of the Font Software
typefaces.

The Font Software may be modified, altered, or added to, and in
particular the designs of glyphs or characters in the Fonts may be
modified and additional glyphs or characters may be added to the
Fonts, only if the fonts are renamed to names not containing either
the words “Tavmjong Bah” or the word “Arev”.

This License becomes null and void to the extent applicable to Fonts
or Font Software that has been modified and is distributed under the
“Tavmjong Bah Arev” names.

The Font Software may be sold as part of a larger software package but
no copy of one or more of the Font Software typefaces may be sold by
itself.

THE FONT SOFTWARE IS PROVIDED “AS IS”, WITHOUT WARRANTY OF ANY KIND,
EXPRESS OR IMPLIED, INCLUDING BUT NOT LIMITED TO ANY WARRANTIES OF
MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT
OF COPYRIGHT, PATENT, TRADEMARK, OR OTHER RIGHT. IN NO EVENT SHALL
TAVMJONG BAH BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY,
INCLUDING ANY GENERAL, SPECIAL, INDIRECT, INCIDENTAL, OR CONSEQUENTIAL
DAMAGES, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING
FROM, OUT OF THE USE OR INABILITY TO USE THE FONT SOFTWARE OR FROM
OTHER DEALINGS IN THE FONT SOFTWARE.

Except as contained in this notice, the name of Tavmjong Bah shall not
be used in advertising or otherwise to promote the sale, use or other
dealings in this Font Software without prior written authorization
from Tavmjong Bah. For further information, contact: tavmjong @ free
. fr.

==============================================================================

The GUST font license applies to the following fonts:
- fonts/LatinModernRoman-Regular.otf
- fonts/EndcharInSubroutine_1.otf (derived from LatinModernRoman-Regular.otf)
- fonts/NewCMMath-Regular.otf

% This is version 1.0, dated 22 June 2009, of the GUST Font License.
% (GUST is the Polish TeX Users Group, http://www.gust.org.pl)
%
% For the most recent version of this license see
% http://www.gust.org.pl/fonts/licenses/GUST-FONT-LICENSE.txt
% or
% http://tug.org/fonts/licenses/GUST-FONT-LICENSE.txt
%
% This work may be distributed and/or modified under the conditions
% of the LaTeX Project Public License, either version 1.3c of this
% license or (at your option) any later version.
%
% Please also observe the following clause:
% 1) it is requested, but not legally required, that derived works be
%    distributed only after changing the names of the fonts comprising this
%    work and given in an accompanying "manifest", and that the
%    files comprising the Work, as listed in the manifest, also be given
%    new names. Any exceptions to this request are also given in the
%    manifest.
%
%    We recommend the manifest be given in a separate file named
%    MANIFEST-<fontid>.txt, where <fontid> is some unique identification
%    of the font family. If a separate "readme" file accompanies the Work,
%    we recommend a name of the form README-<fontid>.txt.
%
% The latest version of the LaTeX Project Public License is in
% http://www.latex-project.org/lppl.txt and version 1.3c or later
% is part of all distributions of LaTeX version 2006/05/20 or later.

==============================================================================

The Apache 2.0 license applies to the following fonts:
- fonts/Roboto-Regular.ttf


                                 Apache License
                           Version 2.0, January 2004
                        http://www.apache.org/licenses/

   TERMS AND CONDITIONS FOR USE, REPRODUCTION, AND DISTRIBUTION

   1. Definitions.

      "License" shall mean the terms and conditions for use, reproduction,
      and distribution as defined by Sections 1 through 9 of this document.

      "Licensor" shall mean the copyright owner or entity authorized by
      the copyright owner that is granting the License.

      "Legal Entity" shall mean the union of the acting entity and all
      other entities that control, are controlled by, or are under common
      control with that entity. For the purposes of this definition,
      "control" means (i) the power, direct or indirect, to cause the
      direction or management of such entity, whether by contract or
      otherwise, or (ii) ownership of fifty percent (50%) or more of the
      outstanding shares, or (iii) beneficial ownership of such entity.

      "You" (or "Your") shall mean an individual or Legal Entity
      exercising permissions granted by this License.

      "Source" form shall mean the preferred form for making modifications,
      including but not limited to software source code, documentation
      source, and configuration files.

      "Object" form shall mean any form resulting from mechanical
      transformation or translation of a Source form, including but
      not limited to compiled object code, generated documentation,
      and conversions to other media types.

      "Work" shall mean the work of authorship, whether in Source or
      Object form, made available under the License, as indicated by a
      copyright notice that is included in or attached to the work
      (an example is provided in the Appendix below).

      "Derivative Works" shall mean any work, whether in Source or Object
      form, that is based on (or derived from) the Work and for which the
      editorial revisions, annotations, elaborations, or other modifications
      represent, as a whole, an original work of authorship. For the purposes
      of this License, Derivative Works shall not include works that remain
      separable from, or merely link (or bind by name) to the interfaces of,
      the Work and Derivative Works thereof.

      "Contribution" shall mean any work of authorship, including
      the original version of the Work and any modifications or additions
      to that Work or Derivative Works thereof, that is intentionally
      submitted to Licensor for inclusion in the Work by the copyright owner
      or by an individual or Legal Entity authorized to submit on behalf of
      the copyright owner. For the purposes of this definition, "submitted"
      means any form of electronic, verbal, or written communication sent
      to the Licensor or its representatives, including but not limited to
      communication on electronic mailing lists, source code control systems,
      and issue tracking systems that are managed by, or on behalf of, the
      Licensor for the purpose of discussing and improving the Work, but
      excluding communication that is conspicuously marked or otherwise
      designated in writing by the copyright owner as "Not a Contribution."

      "Contributor" shall mean Licensor and any individual or Legal Entity
      on behalf of whom a Contribution has been received by Licensor and
      subsequently incorporated within the Work.

   2. Grant of Copyright License. Subject to the terms and conditions of
      this License, each Contributor hereby grants to You a perpetual,
      worldwide, non-exclusive, no-charge, royalty-free, irrevocable
      copyright license to reproduce, prepare Derivative Works of,
      publicly display, publicly perform, sublicense, and distribute the
      Work and such Derivative Works in Source or Object form.

   3. Grant of Patent License. Subject to the terms and conditions of
      this License, each Contributor hereby grants to You a perpetual,
      worldwide, non-exclusive, no-charge, royalty-free, irrevocable
      (except as stated in this section) patent license to make, have made,
      use, offer to sell, sell, import, and otherwise transfer the Work,
      where such license applies only to those patent claims licensable
      by such Contributor that are necessarily infringed by their
      Contribution(s) alone or by combination of their Contribution(s)
      with the Work to which such Contribution(s) was submitted. If You
      institute patent litigation against any entity (including a
      cross-claim or counterclaim in a lawsuit) alleging that the Work
      or a Contribution incorporated within the Work constitutes direct
      or contributory patent infringement, then any patent licenses
      granted to You under this License for that Work shall terminate
      as of the date such litigation is filed.

   4. Redistribution. You may reproduce and distribute copies of the
      Work or Derivative Works thereof in any medium, with or without
      modifications, and in Source or Object form, provided that You
      meet the following conditions:

      (a) You must give any other recipients of the Work or
          Derivative Works a copy of this License; and

      (b) You must cause any modified files to carry prominent notices
          stating that You changed the files; and

      (c) You must retain, in the Source form of any Derivative Works
          that You distribute, all copyright, patent, trademark, and
          attribution notices from the Source form of the Work,
          excluding those notices that do not pertain to any part of
          the Derivative Works; and

      (d) If the Work includes a "NOTICE" text file as part of its
          distribution, then any Derivative Works that You distribute must
          include a readable copy of the attribution notices contained
          within such NOTICE file, excluding those notices that do not
          pertain to any part of the Derivative Works, in at least one
          of the following places: within a NOTICE text file distributed
          as part of the Derivative Works; within the Source form or
          documentation, if provided along with the Derivative Works; or,
          within a display generated by the Derivative Works, if and
          wherever such third-party notices normally appear. The contents
          of the NOTICE file are for informational purposes only and
          do not modify the License. You may add Your own attribution
          notices within Derivative Works that You distribute, alongside
          or as an addendum to the NOTICE text from the Work, provided
          that such additional attribution notices cannot be construed
          as modifying the License.

      You may add Your own copyright statement to Your modifications and
      may provide additional or different license terms and conditions
      for use, reproduction, or distribution of Your modifications, or
      for any such Derivative Works as a whole, provided Your use,
      reproduction, and distribution of the Work otherwise complies with
      the conditions stated in this License.

   5. Submission of Contributions. Unless You explicitly state otherwise,
      any Contribution intentionally submitted for inclusion in the Work
      by You to the Licensor shall be under the terms and conditions of
      this License, without any additional terms or conditions.
      Notwithstanding the above, nothing herein shall supersede or modify
      the terms of any separate license agreement you may have executed
      with Licensor regarding such Contributions.

   6. Trademarks. This License does not grant permission to use the trade
      names, trademarks, service marks, or product names of the Licensor,
      except as required for reasonable and customary use in describing the
      origin of the Work and reproducing the content of the NOTICE file.

   7. Disclaimer of Warranty. Unless required by applicable law or
      agreed to in writing, Licensor provides the Work (and each
      Contributor provides its Contributions) on an "AS IS" BASIS,
      WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or
      implied, including, without limitation, any warranties or conditions
      of TITLE, NON-INFRINGEMENT, MERCHANTABILITY, or FITNESS FOR A
      PARTICULAR PURPOSE. You are solely responsible for determining the
      appropriateness of using or redistributing the Work and assume any
      risks associated with Your exercise of permissions under this License.

   8. Limitation of Liability. In no event and under no legal theory,
      whether in tort (including negligence), contract, or otherwise,
      unless required by applicable law (such as deliberate and grossly
      negligent acts) or agreed to in writing, shall any Contributor be
      liable to You for damages, including any direct, indirect, special,
      incidental, or consequential damages of any character arising as a
      result of this License or out of the use or inability to use the
      Work (including but not limited to damages for loss of goodwill,
      work stoppage, computer failure or malfunction, or any and all
      other commercial damages or losses), even if such Contributor
      has been advised of the possibility of such damages.

   9. Accepting Warranty or Additional Liability. While redistributing
      the Work or Derivative Works thereof, You may choose to offer,
      and charge a fee for, acceptance of support, warranty, indemnity,
      or other liability obligations and/or rights consistent with this
      License. However, in accepting such obligations, You may act only
      on Your own behalf and on Your sole responsibility, not on behalf
      of any other Contributor, and only if You agree to indemnify,
      defend, and hold each Contributor harmless for any liability
      incurred by, or claims asserted against, such Contributor by reason
      of your accepting any such warranty or additional liability.

   END OF TERMS AND CONDITIONS

   APPENDIX: How to apply the Apache License to your work.

      To apply the Apache License to your work, attach the following
      boilerplate notice, with the fields enclosed by brackets "[]"
      replaced with your own identifying information. (Don't include
      the brackets!)  The text should be enclosed in the appropriate
      comment syntax for the file format. We also recommend that a
      file or class name and description of purpose be included on the
      same "printed page" as the copyright notice for easier
      identification within third-party archives.

   Copyright [yyyy] [name of copyright owner]

   Licensed under the Apache License, Version 2.0 (the "License");
   you may not use this file except in compliance with the License.
   You may obtain a copy of the License at

       http://www.apache.org/licenses/LICENSE-2.0

   Unless required by applicable law or agreed to in writing, software
   distributed under the License is distributed on an "AS IS" BASIS,
   WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
   See the License for the specific language governing permissions and
   limitations under the License.

==============================================================================

The MIT license applies to the following fonts:
- fonts/TestTTC.ttc

MIT License

Copyright (c) 2017 Just van Rossum

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

## SVG conformance corpus

`tests/assets/verification/conformance/svg/cases/resvg.zip` and `tests/assets/verification/fuzz/svg-draw/seeds` hold the
documents and pictures of resvg 0.45.1's tests, under resvg's MIT license above. The archive's fonts carry their licences beside
them: Amiri, M PLUS 1p, Noto Sans, Noto Serif, Noto Mono, Noto Sans Devanagari, Noto Znamenny Musical Notation, Sedgwick Ave
Display and Source Sans Pro the SIL Open Font License 1.1; Noto Color Emoji, CFF and SBIX and Yellowtail the Apache License 2.0;
Twitter Color Emoji the MIT license. `tests/Darkraise.Imaging.Testing/Fuzzing/svg-draw.ttf` is a subset of the archive's Noto
Sans, under the SIL Open Font License 1.1. None of them is in a package.

## Colour glyph test fonts

`tests/assets/verification/graphics/color-glyphs` holds two test fonts of
[color-fonts](https://github.com/googlefonts/color-fonts) at `e830e042b0e93fd5b0197a7fe9f0398f6d87f467`, under the Apache
License 2.0 beside them. They are not in any package.

## Unicode and shaping conformance corpora

The corpora `tests/assets/verification/conformance/unicode`, `shaping` and `shaping-nightly` (written by
`tools/conformance/shaping_generate.py`) hold the files below; each corpus's `source.json` pins every source by URL and
SHA-256, and the licence texts ship in each `cases/licences/`. `shaping-nightly` commits no font: its fonts are copied
from the HarfBuzz archive on the machine that runs the nightly tests.

The stores of the text fuzz targets start from copies of these files: `tests/assets/verification/fuzz/text-shaping/corpus`
holds sixteen of the `shaping` corpus's fonts (renamed `<suite>--<name>`), and `fuzz/text-paragraph/corpus` sixteen lines
of `BidiCharacterTest.txt` re-encoded as UTF-16; a campaign adds inputs it derives from these by damaging them. The
notices below cover those too. Their `seeds` are written by the tests (`ShapingPeakInputs`) and copy nothing.

### Unicode test files

`BidiTest.txt`, `BidiCharacterTest.txt`, `auxiliary/LineBreakTest.txt` and `auxiliary/GraphemeBreakTest.txt` of the
Unicode Character Database 16.0.0 (https://www.unicode.org/Public/16.0.0/ucd/), unchanged. Copyright © 1991-2024
Unicode, Inc. Licensed under the Unicode License v3 (`unicode/cases/licences/unicode-license-v3.txt`).

### HarfBuzz shaping tests

The expectations, options and texts of `cases.json` come from the `.tests` files of HarfBuzz 11.4.5
(https://github.com/harfbuzz/harfbuzz, release archive `harfbuzz-11.4.5.tar.xz`, commit
`22f77d48abc35c1e053d02f1ada0d8f1ce1b8423`), `test/shape/data/{in-house,aots,text-rendering-tests}`, with glyph names
turned into glyph ids. HarfBuzz's licence (`shaping/cases/licences/harfbuzz-copying.txt`):

```
HarfBuzz is licensed under the so-called "Old MIT" license.  Details follow.
For parts of HarfBuzz that are licensed under different licenses see individual
files names COPYING in subdirectories where applicable.

Copyright © 2010-2022  Google, Inc.
Copyright © 2015-2020  Ebrahim Byagowi
Copyright © 2019,2020  Facebook, Inc.
Copyright © 2012,2015  Mozilla Foundation
Copyright © 2011  Codethink Limited
Copyright © 2008,2010  Nokia Corporation and/or its subsidiary(-ies)
Copyright © 2009  Keith Stribley
Copyright © 2011  Martin Hosken and SIL International
Copyright © 2007  Chris Wilson
Copyright © 2005,2006,2020,2021,2022,2023  Behdad Esfahbod
Copyright © 2004,2007,2008,2009,2010,2013,2021,2022,2023  Red Hat, Inc.
Copyright © 1998-2005  David Turner and Werner Lemberg
Copyright © 2016  Igalia S.L.
Copyright © 2022  Matthias Clasen
Copyright © 2018,2021  Khaled Hosny
Copyright © 2018,2019,2020  Adobe, Inc
Copyright © 2013-2015  Alexei Podtelezhnikov

For full copyright notices consult the individual files in the package.


Permission is hereby granted, without written agreement and without
license or royalty fees, to use, copy, modify, and distribute this
software and its documentation for any purpose, provided that the
above copyright notice and the following two paragraphs appear in
all copies of this software.

IN NO EVENT SHALL THE COPYRIGHT HOLDER BE LIABLE TO ANY PARTY FOR
DIRECT, INDIRECT, SPECIAL, INCIDENTAL, OR CONSEQUENTIAL DAMAGES
ARISING OUT OF THE USE OF THIS SOFTWARE AND ITS DOCUMENTATION, EVEN
IF THE COPYRIGHT HOLDER HAS BEEN ADVISED OF THE POSSIBILITY OF SUCH
DAMAGE.

THE COPYRIGHT HOLDER SPECIFICALLY DISCLAIMS ANY WARRANTIES, INCLUDING,
BUT NOT LIMITED TO, THE IMPLIED WARRANTIES OF MERCHANTABILITY AND
FITNESS FOR A PARTICULAR PURPOSE.  THE SOFTWARE PROVIDED HEREUNDER IS
ON AN "AS IS" BASIS, AND THE COPYRIGHT HOLDER HAS NO OBLIGATION TO
PROVIDE MAINTENANCE, SUPPORT, UPDATES, ENHANCEMENTS, OR MODIFICATIONS.
```

- `cases/aots/`: the fonts of the Annotated OpenType Specification test suite, copied unchanged. Copyright 2000-2016
  Adobe Systems Incorporated. Licensed under the Apache License, Version 2.0 (`aots-copying.txt`, `apache-2.0.txt`).
- `cases/text-rendering-tests/`: the fonts of the Unicode text-rendering-tests suite, copied unchanged. Copyright 2016
  Unicode Inc. Licensed under the Apache License, Version 2.0 (`text-rendering-tests-copying.txt`, `apache-2.0.txt`).
- `cases/in-house/`: the thirteen in-house test fonts whose name records 13 and 14 grant a licence, copied unchanged;
  `cases.json` names each font's licence, and each font's copyright is in its own name record 0. Eight are licensed
  under the SIL Open Font License, Version 1.1 (`ofl-1.1.txt`), four are dedicated to the public domain under CC0 1.0
  (`cc0-1.0.txt`), and `TTC.ttc` is under fontTools' MIT licence (`fonttools-mit.txt`).

## Unicode character data

The tables of `src/Darkraise/Text/Unicode` (`UnicodeScript.g.cs` and `Data/*.g.cs`, written by
`tools/unicode/generate.py`) are derived from the files under `tools/unicode`, which `tools/unicode/inputs.json` pins
by URL and SHA-256.

### Unicode Character Database

Seventeen files of the Unicode Character Database 16.0.0 (https://www.unicode.org/Public/16.0.0/ucd/), committed
unchanged under `tools/unicode/ucd/`. Copyright © 1991-2024 Unicode, Inc. Licensed under the Unicode License v3
(`tools/unicode/ucd/license.txt`):

```
UNICODE LICENSE V3

COPYRIGHT AND PERMISSION NOTICE

Copyright © 1991-2026 Unicode, Inc.

NOTICE TO USER: Carefully read the following legal agreement. BY
DOWNLOADING, INSTALLING, COPYING OR OTHERWISE USING DATA FILES, AND/OR
SOFTWARE, YOU UNEQUIVOCALLY ACCEPT, AND AGREE TO BE BOUND BY, ALL OF THE
TERMS AND CONDITIONS OF THIS AGREEMENT. IF YOU DO NOT AGREE, DO NOT
DOWNLOAD, INSTALL, COPY, DISTRIBUTE OR USE THE DATA FILES OR SOFTWARE.

Permission is hereby granted, free of charge, to any person obtaining a
copy of data files and any associated documentation (the "Data Files") or
software and any associated documentation (the "Software") to deal in the
Data Files or Software without restriction, including without limitation
the rights to use, copy, modify, merge, publish, distribute, and/or sell
copies of the Data Files or Software, and to permit persons to whom the
Data Files or Software are furnished to do so, provided that either (a)
this copyright and permission notice appear with all copies of the Data
Files or Software, or (b) this copyright and permission notice appear in
associated Documentation.

THE DATA FILES AND SOFTWARE ARE PROVIDED "AS IS", WITHOUT WARRANTY OF ANY
KIND, EXPRESS OR IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF
MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT OF
THIRD PARTY RIGHTS.

IN NO EVENT SHALL THE COPYRIGHT HOLDER OR HOLDERS INCLUDED IN THIS NOTICE
BE LIABLE FOR ANY CLAIM, OR ANY SPECIAL INDIRECT OR CONSEQUENTIAL DAMAGES,
OR ANY DAMAGES WHATSOEVER RESULTING FROM LOSS OF USE, DATA OR PROFITS,
WHETHER IN AN ACTION OF CONTRACT, NEGLIGENCE OR OTHER TORTIOUS ACTION,
ARISING OUT OF OR IN CONNECTION WITH THE USE OR PERFORMANCE OF THE DATA
FILES OR SOFTWARE.

Except as contained in this notice, the name of a copyright holder shall
not be used in advertising or otherwise to promote the sale, use or other
dealings in these Data Files or Software without prior written
authorization of the copyright holder.
```

### Microsoft's Universal Shaping Engine data

`IndicSyllabicCategory-Additional.txt`, `IndicPositionalCategory-Additional.txt` and `IndicShapingInvalidCluster.txt`,
as HarfBuzz 11.4.5 carries them in `src/ms-use/` (https://github.com/harfbuzz/harfbuzz at commit
`22f77d48abc35c1e053d02f1ada0d8f1ce1b8423`), committed unchanged under `tools/unicode/ms-use/` with their licence
(`COPYING`):

```
MIT License

Copyright (c) Microsoft Corporation.

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE
```

### HarfBuzz table generators

The USE category, Indic category, vowel constraint and Arabic tables (`UseCategoryTable.g.cs`,
`IndicCategoryTable.g.cs`, `IndicCategories.g.cs`, `VowelConstraintTable.g.cs`, `ArabicJoiningTable.g.cs`,
`ArabicShapingData.g.cs`) are derived as HarfBuzz 11.4.5's `src/gen-use-table.py`, `src/gen-indic-table.py`,
`src/gen-vowel-constraints.py` and `src/gen-arabic-table.py` derive them (https://github.com/harfbuzz/harfbuzz, tag
`11.4.5`); those parts of `tools/unicode/generate.py` are ported from them. HarfBuzz is licensed under the "Old MIT"
license, whose text is given under "HarfBuzz shaping tests" above.

### HarfBuzz shaping engine

The text shaping module (`src/Darkraise/Text/Shaping`) is ported from HarfBuzz 11.4.5's C++ sources
(https://github.com/harfbuzz/harfbuzz, tag `11.4.5`): the buffer, the shaping pipeline, the normalizer, the feature
map, the script and language tag tables, the cmap selection, the layout tables and the shapers. Its tables
`OpenTypeLanguageTags.g.cs` and `ArabicPuaMap.g.cs` are written by `tools/shaping/port_harfbuzz_tables.py` from
HarfBuzz's generated `hb-ot-tag-table.hh` and `hb-ot-shaper-arabic-pua.hh`. Each ported file names its HarfBuzz
source in its header. HarfBuzz is licensed under the "Old MIT" license, whose text is given under "HarfBuzz shaping
tests" above.

## XHTML entity sets

The EPUB checker reads the character entity sets of XHTML 1.0, and the library carries them. `xhtml-lat1.ent`,
`xhtml-symbol.ent` and `xhtml-special.ent` of `src/Darkraise/Documents/Epub/Checking/Entities/` are copied unchanged from
[XHTML 1.0 The Extensible HyperText Markup Language (Second Edition)](https://www.w3.org/TR/xhtml1/), Copyright © 2002 World
Wide Web Consortium, https://www.w3.org/copyright/software-license-2023/. `xhtml-entities.dtd` of the same folder is derived
from the DTDs of that document: it only includes the three sets. Each set carries this notice:

Portions (C) International Organization for Standardization 1986
Permission to copy in any form is granted for use with
conforming SGML systems and applications as defined in
ISO 8879, provided this notice is included in all copies.

The W3C distributes the document under this licence:

This work is being provided by the copyright holders under the following license.

License

By obtaining and/or copying this work, you (the licensee) agree that you have read, understood, and will comply with the following terms and conditions.

Permission to copy, modify, and distribute this work, with or without modification, for any purpose and without fee or royalty is hereby granted, provided that you include the following on ALL copies of the work or portions thereof, including modifications:

- The full text of this NOTICE in a location viewable to users of the redistributed or derivative work.

- Any pre-existing intellectual property disclaimers, notices, or terms and conditions. If none exist, the W3C software and document short notice should be included.

- Notice of any changes or modifications, through a copyright statement on the new code or document such as "This software or document includes material copied from or derived from [title and URI of the W3C document]. Copyright © [$year-of-document] World Wide Web Consortium. https://www.w3.org/copyright/software-license-2023/"

Disclaimers

THIS WORK IS PROVIDED "AS IS," AND COPYRIGHT HOLDERS MAKE NO REPRESENTATIONS OR WARRANTIES, EXPRESS OR IMPLIED, INCLUDING BUT NOT LIMITED TO, WARRANTIES OF MERCHANTABILITY OR FITNESS FOR ANY PARTICULAR PURPOSE OR THAT THE USE OF THE SOFTWARE OR DOCUMENT WILL NOT INFRINGE ANY THIRD PARTY PATENTS, COPYRIGHTS, TRADEMARKS OR OTHER RIGHTS.

COPYRIGHT HOLDERS WILL NOT BE LIABLE FOR ANY DIRECT, INDIRECT, SPECIAL OR CONSEQUENTIAL DAMAGES ARISING OUT OF ANY USE OF THE SOFTWARE OR DOCUMENT.

The name and trademarks of copyright holders may NOT be used in advertising or publicity pertaining to the work without specific, written prior permission. Title to copyright in this work will at all times remain with copyright holders.

## Fonts conformance corpus

The fonts corpus `tests/assets/verification/conformance/fonts` (written by `tools/conformance/fonts_generate.py`)
holds the files below. `source.json` pins each source's URL and SHA-256 (the W3C files by their git blob hashes in
`tools/conformance/fonts_w3c.json`) and lists every renamed font; the licence texts ship in `cases/licences/`.

The stores of the font fuzz targets (`tests/assets/verification/fuzz/font-*`) start from copies of the corpus's smallest
files, a CFF table and a repacked form of two of them, and a campaign adds inputs it derives from these by damaging them.
The notices below cover those too.

### Noto Sans, Noto Serif

`NotoSans-Regular.ttf`, `NotoSans-Regular.otf` and `NotoSerif-Regular.ttf` from
[notofonts.github.io](https://github.com/notofonts/notofonts.github.io) at commit
`0e03236297f1d4827976821753e93efc2bce365a`, unchanged, with WOFF, WOFF2 and collection forms and small subsets made
from them. Copyright 2022 The Noto Project Authors (https://github.com/notofonts/latin-greek-cyrillic). Licensed
under the SIL Open Font License, Version 1.1 (`cases/licences/noto-ofl.txt`); no Reserved Font Name is declared.

### Noto Sans CJK JP

Subsets of `SubsetOTF/JP/NotoSansJP-Regular.otf` and `Variable/OTF/Subset/NotoSansJP-VF.otf` from
[noto-cjk](https://github.com/notofonts/noto-cjk) at commit `f8d157532fbfaeda587e826d4cd5b21a49186f7c`. © 2014-2021
Adobe (http://www.adobe.com/), with Reserved Font Name 'Source'. Licensed under the SIL Open Font License, Version 1.1
(`cases/licences/noto-cjk-ofl.txt`). The subsets are Modified Versions: they keep the copyright and licence records
and are renamed Darkraise Test JP.

### Roboto Flex

`RobotoFlex[GRAD,XOPQ,XTRA,YOPQ,YTAS,YTDE,YTFI,YTLC,YTUC,opsz,slnt,wdth,wght].ttf` from
[roboto-flex](https://github.com/googlefonts/roboto-flex) at commit `04263028f0fe6dbb0cac9df9fc69e3dd69668b26`,
unchanged, with WOFF, WOFF2 and a small subset made from it. Copyright 2017 The Roboto Flex Project Authors
(https://github.com/TypeNetwork/Roboto-Flex). Licensed under the SIL Open Font License, Version 1.1
(`cases/licences/roboto-flex-ofl.txt`); no Reserved Font Name is declared.

### TeX Gyre Heros

`qhvr.pfb` from TeX Gyre Heros 2.004 (`https://www.gust.org.pl/projects/e-foundry/tex-gyre/heros/qhv2.004bas.zip`,
SHA-256 `c4433fb32d0c9d88bdae92e9c6cd8ae9d8b4c70e2dac9cd68c2a1d4bca597c14`), unchanged. Copyright 2007--2009 for TeX
Gyre extensions by B. Jackowski and J.M. Nowacki (on behalf of TeX Users Groups); Vietnamese characters were added by
Han The Thanh. Distributed under the GUST Font License (`cases/licences/gust-font-license.txt`), an instance of the
LaTeX Project Public License 1.3c; the package README is `cases/licences/readme-tex-gyre-heros.txt`.

The corpus is a Derived Work of that package. It holds one of its fonts unchanged and these changed components, each
under a new font name and file name, as the GUST Font License asks: `darkraise-test-heros-regular.pfa` and
`darkraise-test-heros-regular.t1` re-encode the font as PFA and as a binary stream and rename it Darkraise Test
Heros; `type1-seac.pfa` adds two glyphs (a `seac` accented glyph and a flex glyph) and renames it Darkraise Test
Heros Seac; `darkraise-test-heros-small.pfa` keeps seven glyphs, uses StandardEncoding and renames it Darkraise Test
Heros Small; `malformed/type1-*` damage those files on purpose, and `malformed/type1-nested-seac.pfa` replaces two
glyphs with `seac` programs. The complete, unmodified package is available at the URL above.

### W3C WOFF 1.0 user agent tests

The `.woff` files of `woff1/tests/UserAgent/Tests/xhtml1` of [w3c/woff](https://github.com/w3c/woff) at commit
`c509acda9b5e4b976b1f07d268c47b67e1430047`, unchanged. This software or document includes material copied from or
derived from the WOFF File Format 1.0 test suite (https://github.com/w3c/woff). Copyright (c) World Wide Web
Consortium. Licensed under the W3C Software and Document License (https://www.w3.org/copyright/software-license-2023/):

> This work is being provided by the copyright holders under the following license.
>
> By obtaining and/or copying this work, you (the licensee) agree that you have read, understood, and will comply with
> the following terms and conditions.
>
> Permission to copy, modify, and distribute this work, with or without modification, for any purpose and without
> fee or royalty is hereby granted, provided that you include the following on ALL copies of the work or portions
> thereof, including modifications:
>
> - The full text of this NOTICE in a location viewable to users of the redistributed or derivative work.
> - Any pre-existing intellectual property disclaimers, notices, or terms and conditions. If none exist, the W3C
>   software and document short notice should be included.
> - Notice of any changes or modifications, through a copyright statement on the new code or document such as "This
>   software or document includes material copied from or derived from [title and URI of the W3C document].
>   Copyright (c) [$year-of-document] World Wide Web Consortium. https://www.w3.org/copyright/software-license-2023/"
>
> THIS WORK IS PROVIDED "AS IS," AND COPYRIGHT HOLDERS MAKE NO REPRESENTATIONS OR WARRANTIES, EXPRESS OR IMPLIED,
> INCLUDING BUT NOT LIMITED TO, WARRANTIES OF MERCHANTABILITY OR FITNESS FOR ANY PARTICULAR PURPOSE OR THAT THE USE OF
> THE SOFTWARE OR DOCUMENT WILL NOT INFRINGE ANY THIRD PARTY PATENTS, COPYRIGHTS, TRADEMARKS OR OTHER RIGHTS.
>
> COPYRIGHT HOLDERS WILL NOT BE LIABLE FOR ANY DIRECT, INDIRECT, SPECIAL OR CONSEQUENTIAL DAMAGES ARISING OUT OF ANY
> USE OF THE SOFTWARE OR DOCUMENT.
>
> The name and trademarks of copyright holders may NOT be used in advertising or publicity pertaining to the work
> without specific, written prior permission. Title to copyright in this work will at all times remain with copyright
> holders.

### web-platform-tests WOFF2 tests

The `.woff2` files of `css/WOFF2/support` of [web-platform-tests](https://github.com/web-platform-tests/wpt) at
commit `5d62e0c48b86c884f8c90cc75404a8cd50888d04`, unchanged.

The 3-Clause BSD License

Copyright © web-platform-tests contributors

Redistribution and use in source and binary forms, with or without modification, are permitted provided that the
following conditions are met:

1. Redistributions of source code must retain the above copyright notice, this list of conditions and the following
   disclaimer.
2. Redistributions in binary form must reproduce the above copyright notice, this list of conditions and the
   following disclaimer in the documentation and/or other materials provided with the distribution.
3. Neither the name of the copyright holder nor the names of its contributors may be used to endorse or promote
   products derived from this software without specific prior written permission.

THIS SOFTWARE IS PROVIDED BY THE COPYRIGHT HOLDERS AND CONTRIBUTORS "AS IS" AND ANY EXPRESS OR IMPLIED WARRANTIES,
INCLUDING, BUT NOT LIMITED TO, THE IMPLIED WARRANTIES OF MERCHANTABILITY AND FITNESS FOR A PARTICULAR PURPOSE ARE
DISCLAIMED. IN NO EVENT SHALL THE COPYRIGHT HOLDER OR CONTRIBUTORS BE LIABLE FOR ANY DIRECT, INDIRECT, INCIDENTAL,
SPECIAL, EXEMPLARY, OR CONSEQUENTIAL DAMAGES (INCLUDING, BUT NOT LIMITED TO, PROCUREMENT OF SUBSTITUTE GOODS OR
SERVICES; LOSS OF USE, DATA, OR PROFITS; OR BUSINESS INTERRUPTION) HOWEVER CAUSED AND ON ANY THEORY OF LIABILITY,
WHETHER IN CONTRACT, STRICT LIABILITY, OR TORT (INCLUDING NEGLIGENCE OR OTHERWISE) ARISING IN ANY WAY OUT OF THE USE
OF THIS SOFTWARE, EVEN IF ADVISED OF THE POSSIBILITY OF SUCH DAMAGE.

## AVIF conformance corpus

The AVIF decode corpora `tests/assets/verification/conformance/avif-decode` and `av1-streams` (written by
`tools/conformance/avif_decode_generate.py`) hold the files below. The AVIF files are unchanged; `av1-streams/cases/items/`
holds the AV1 data of each one's items and samples, extracted without change, under the same terms as its file.
`source.json` pins each source and gives each committed file one of the licence ids named in this section. The nightly
sets `avif-decode-full` and `av1-streams-full` commit no file: their cases are fetched from the pinned sources when the
nightly runs.

### Generated files (`generated`)

Files the generator writes. They encode fixed patterns and libjpeg-turbo's `testimages/testorig.ppm` photograph (as
`conformance/webp-encode/sources/photo.pam`), which is under the libjpeg-turbo licences above.

### libavif test data (`BSD-2-Clause`, `Kodak-unrestricted`, `CC-BY-3.0`, `Signature-Edits`)

Files of `tests/data` in the libavif 1.4.2 release archive
`https://github.com/AOMediaCodec/libavif/archive/refs/tags/v1.4.2.tar.gz` (SHA-256
`2b645287340ba5a631d268b551dc2d72bd73ac33335962dd36dcdb6d8366921d`), each under the licence `tests/data/README.md`
gives it:

- `BSD-2-Clause`: the files marked "same as libavif", under libavif's licence (the libavif section above).
- `Kodak-unrestricted`: `kodim03_yuv420_8bpc.avif` and `kodim23_yuv420_8bpc.avif`, from the Kodak Lossless True
  Color Image Suite, released by the Eastman Kodak Company for unrestricted usage.
- `CC-BY-3.0`: `cosmos1650_yuv444_10bpc_p3pq.avif`, a frame of "Cosmos Laundromat", (CC) Blender Foundation |
  gooseberry.blender.org, under the Creative Commons Attribution 3.0 licence
  (https://creativecommons.org/licenses/by/3.0/legalcode).
- `Signature-Edits`: `weld_sato_12B_8B_q0.avif`, from a raw photograph of Signature Edits
  (https://www.signatureedits.com/free-raw-photos/), under its "irrevocable, nonexclusive, worldwide copyright license
  to download, copy, modify, distribute, perform, and use raw files from Signature Edits for free, including for
  commercial purposes, without permission from or attributing the photographer or Signature Edits."

### AOMediaCodec av1-avif test files (`CC-BY-SA-4.0`, `CC-BY-SA-3.0`, `CC-BY-3.0`)

Files of `testFiles/` in https://github.com/AOMediaCodec/av1-avif at commit
`bf4c18d1f3971069b75e87d6ee469790589f4f09`, each checked against the commit's git blob hash:

- `CC-BY-SA-4.0`: the `Apple/` files, Copyright © 2021 Apple Inc., and the `Link-U/` files, by Kaede Fujisaki
  (https://github.com/ledyba), each under the Creative Commons Attribution-ShareAlike 4.0 International licence
  (https://creativecommons.org/licenses/by-sa/4.0/legalcode).
- `CC-BY-SA-3.0`: `Xiph/tiger_3layer_1res.avif` and `Xiph/tiger_3layer_3res.avif`, from "08-2011. Panthera tigris
  tigris - Texas Park - Lanzarote -TP04.jpg" by Luis Miguel Bugallo Sánchez (Lmbuga); `Xiph/quebec_3layer_op2.avif`,
  from "125 - Québec - Pont de Québec de nuit - Septembre 2009.jpg" by Martin St-Amant (S23678); and
  `Xiph/abandoned_filmgrain.avif`, from "Abandoned Packard Automobile Factory Detroit 200.jpg" by Albert duce; each
  photograph on Wikimedia Commons under the Creative Commons Attribution-ShareAlike 3.0 Unported licence
  (https://creativecommons.org/licenses/by-sa/3.0/legalcode), encoded by Xiph.Org as AV1 layers.
- `CC-BY-3.0`: `Xiph/fruits_2layer_thumbsize.avif`, from "Fruits oranges, jardin japonais 2.JPG" by Léna, on
  Wikimedia Commons under the Creative Commons Attribution 3.0 Unported licence
  (https://creativecommons.org/licenses/by/3.0/legalcode), encoded by Xiph.Org as AV1 layers.

## HM

`tools/conformance/hevc_hm_patches/` holds four patches to [HM](https://vcgit.hhi.fraunhofer.de/jvet/HM/-/tree/HM-18.0)
HM-18.0, the reference software of ITU-T H.265 | ISO/IEC 23008-2 (HEVC); the patches carry HM's lines as context and
change some of them. `tools/conformance/hevc_vectors.cpp` copies unchanged the lines of HM's
`source/Lib/TLibCommon/TComLoopFilter.cpp` that compute the deblocking decisions, and its `DEFAULT_INTRA_TC_OFFSET`
definition. `HevcInverseTransform.cs`, `HevcDequantizer.cs` and `HevcScalingFactors.cs` of
`src/Darkraise/Imaging/Codecs/Heic/Hevc/Transform/` are ported to C# from HM's `source/Lib/TLibCommon/TComTrQuant.cpp`
and `TComRom.cpp`, `HevcIntraReferences.cs` and `HevcIntraPredictor.cs` of
`src/Darkraise/Imaging/Codecs/Heic/Hevc/Intra/` from its `TComPattern.cpp` and `TComPrediction.cpp`, and
`HevcCabacDecoder.cs`, `HevcContexts.cs` and `HevcBinarization.cs` of `src/Darkraise/Imaging/Codecs/Heic/Hevc/Entropy/`
from its `source/Lib/TLibDecoder/TDecBinCoderCABAC.cpp` and `TDecSbac.cpp` and its `source/Lib/TLibCommon/`
`TComCABACTables.cpp`, `ContextModel.cpp`, `ContextTables.h`, `TComRom.cpp` and `TComChromaFormat.h`; `HevcPictureDecoder.cs`,
`HevcPictureMaps.cs`,
`HevcResidualCoding.cs` and `HevcSao.cs` of `src/Darkraise/Imaging/Codecs/Heic/Hevc/Syntax/` from its
`source/Lib/TLibDecoder/TDecCu.cpp`, `TDecEntropy.cpp`, `TDecSbac.cpp` and `TDecSlice.cpp` and its `source/Lib/TLibCommon/`
`TComDataCU.cpp`, `TComTrQuant.cpp` and `TComChromaFormat.cpp`; and `HevcDeblocking.cs` and `HevcSaoFilter.cs` of
`src/Darkraise/Imaging/Codecs/Heic/Hevc/Filters/` from its `source/Lib/TLibCommon/TComLoopFilter.cpp` and
`TComSampleAdaptiveOffset.cpp`. `HevcIntraSimd.cs`, `HevcSaoSimd.cs` and `HevcTransformSimd.cs` of
`src/Darkraise/Imaging/Codecs/Heic/Hevc/Simd/` are ported from its `source/Lib/TLibCommon/TComPrediction.cpp`,
`TComSampleAdaptiveOffset.cpp` and `TComTrQuant.cpp`. HM is distributed under this licence (its `COPYING` file):

The copyright in this software is being made available under the BSD
License, included below. This software may be subject to other third party
and contributor rights, including patent rights, and no such rights are
granted under this license.

Copyright (c) 2010-2022, ITU/ISO/IEC
All rights reserved.

Redistribution and use in source and binary forms, with or without
modification, are permitted provided that the following conditions are met:

 * Redistributions of source code must retain the above copyright notice,
   this list of conditions and the following disclaimer.
 * Redistributions in binary form must reproduce the above copyright notice,
   this list of conditions and the following disclaimer in the documentation
   and/or other materials provided with the distribution.
 * Neither the name of the ITU/ISO/IEC nor the names of its contributors may
   be used to endorse or promote products derived from this software without
   specific prior written permission.

THIS SOFTWARE IS PROVIDED BY THE COPYRIGHT HOLDERS AND CONTRIBUTORS "AS IS"
AND ANY EXPRESS OR IMPLIED WARRANTIES, INCLUDING, BUT NOT LIMITED TO, THE
IMPLIED WARRANTIES OF MERCHANTABILITY AND FITNESS FOR A PARTICULAR PURPOSE
ARE DISCLAIMED. IN NO EVENT SHALL THE COPYRIGHT HOLDER OR CONTRIBUTORS
BE LIABLE FOR ANY DIRECT, INDIRECT, INCIDENTAL, SPECIAL, EXEMPLARY, OR
CONSEQUENTIAL DAMAGES (INCLUDING, BUT NOT LIMITED TO, PROCUREMENT OF
SUBSTITUTE GOODS OR SERVICES; LOSS OF USE, DATA, OR PROFITS; OR BUSINESS
INTERRUPTION) HOWEVER CAUSED AND ON ANY THEORY OF LIABILITY, WHETHER IN
CONTRACT, STRICT LIABILITY, OR TORT (INCLUDING NEGLIGENCE OR OTHERWISE)
ARISING IN ANY WAY OUT OF THE USE OF THIS SOFTWARE, EVEN IF ADVISED OF
THE POSSIBILITY OF SUCH DAMAGE.

## DNG conformance corpora

The corpus `tests/assets/verification/conformance/raw-dng` holds files its generator
(`tools/conformance/raw_generate.py`) draws; four of their JPEG segments are streams of the JPEG and TIFF corpora above. The
nightly set `raw-dng-full` commits no file. `source.json` pins its files by URL and SHA-256: camera files from
[raw.pixls.us](https://raw.pixls.us/), which their photographers gave into the public domain (CC0 1.0), and the sample
files of Adobe's DNG SDK 1.7.1, whose licence agreement does not let them be redistributed. The references come from LibRaw
0.22.1 and the SDK's `dng_validate`, run as test tools; no code of the SDK is ported or shipped.

## Camera raw conformance corpora

The corpora `tests/assets/verification/conformance/raw-vendor-*` hold parts of camera files from
[raw.pixls.us](https://raw.pixls.us/), which their photographers gave into the public domain (CC0 1.0); the URL, SHA-256 and
origin of each file are in `raw-vendor-full/source.json` and in the recipes `tools/conformance/raw_vendor_cuts_*.py`. The
references come from LibRaw 0.22.1 and GoPro's gpr, built by `tools/conformance/raw_vendor_build.py` and run as test tools.

## Kvazaar

The HEVC intra encoder of `HeicCodec` is ported to C# from [Kvazaar](https://github.com/ultravideo/kvazaar) 2.3.1
(`kvazaar-2.3.1.tar.xz`, SHA-256 `ca30575026d2f1a1201af4b94697bb0fcd05913388008631dc3332bae94122bd`). Under
`src/Darkraise/Imaging/Codecs/Heic/Hevc/Encoding/`: `HevcBitCounter.cs` (`src/rdo.c`, `src/cabac.h`); `HevcBitWriter.cs`
(`src/bitstream.c`, `src/nal.c`); `HevcCabacWriter.cs` (`src/cabac.c`, `src/bitstream.c`); `HevcCtuSearch.Units.cs`
(`src/search_intra.c`, `src/search.c`, `src/transform.c`, `src/rdo.c`); `HevcCtuSearch.cs` (`src/search.c`,
`src/search_intra.c`, `src/intra.c`, `src/transform.c`); `HevcCtuSearchModes.cs` (`src/search_intra.c`, `src/search.c`,
`src/intra.c`); `HevcDistortion.cs` (`src/strategies/generic/picture-generic.c`); `HevcEncoderSyntax.Residual.cs`
(`src/strategies/generic/encode_coding_tree-generic.c`, `src/encode_coding_tree.c`, `src/context.c`, `src/cabac.c`);
`HevcEncoderSyntax.cs` (`src/encode_coding_tree.c`, `src/strategies/generic/encode_coding_tree-generic.c`,
`src/encoderstate.c`, `src/cabac.c`, `src/context.c`, `src/intra.c`); `HevcEntropyBits.cs` (`src/rdo.c`);
`HevcLambda.cs` (`src/rate_control.c`); `HevcParameterSets.cs` (`src/encoder_state-bitstream.c`);
`HevcPictureEncoder.cs` (`src/encoderstate.c`); `HevcResidualCoder.Rdoq.cs` (`src/rdo.c`, `src/context.c`,
`src/scalinglist.c`); `HevcResidualCoder.cs` (`src/strategies/generic/dct-generic.c`,
`src/strategies/generic/quant-generic.c`, `src/transform.c`); `HevcSaoSearch.Deblocking.cs` (`src/filter.c`);
`HevcSaoSearch.cs` (`src/sao.c`); `HevcSaoSearchPlane.cs` (`src/sao.c`, `src/strategies/generic/sao_shared_generics.h`).
Under `src/Darkraise/Imaging/Codecs/Heic/Hevc/Simd/`: `HevcEncoderSimd.Distortion.cs`
(`src/strategies/generic/picture-generic.c`); `HevcEncoderSimd.Forward.cs` (`src/strategies/generic/dct-generic.c`);
`HevcEncoderSimd.Quantization.cs` (`src/strategies/generic/quant-generic.c`, `src/rdo.c`); `HevcSaoSearchSimd.cs`
(`src/strategies/generic/sao-generic.c`, `src/sao.c`).

`tools/conformance/heic_kvazaar_patches/` holds three patches to Kvazaar, which carry its lines as context and change
some of them, and `tests/assets/verification/conformance/heic-encode/` the streams, traces and lambda values that the
patched and the unpatched program wrote. Kvazaar's context tables come from the HEVC reference software (section HM).
Kvazaar is distributed under this licence:

Copyright (c) 2021, Tampere University, ITU/ISO/IEC, project contributors
All rights reserved.

Redistribution and use in source and binary forms, with or without modification,
are permitted provided that the following conditions are met:

* Redistributions of source code must retain the above copyright notice, this
  list of conditions and the following disclaimer.

* Redistributions in binary form must reproduce the above copyright notice, this
  list of conditions and the following disclaimer in the documentation and/or
  other materials provided with the distribution.

* Neither the name of the Tampere University or ITU/ISO/IEC nor the names of its
  contributors may be used to endorse or promote products derived from
  this software without specific prior written permission.

THIS SOFTWARE IS PROVIDED BY THE COPYRIGHT HOLDERS AND CONTRIBUTORS "AS IS" AND
ANY EXPRESS OR IMPLIED WARRANTIES, INCLUDING, BUT NOT LIMITED TO, THE IMPLIED
WARRANTIES OF MERCHANTABILITY AND FITNESS FOR A PARTICULAR PURPOSE ARE
DISCLAIMED. IN NO EVENT SHALL THE COPYRIGHT HOLDER OR CONTRIBUTORS BE LIABLE FOR
ANY DIRECT, INDIRECT, INCIDENTAL, SPECIAL, EXEMPLARY, OR CONSEQUENTIAL DAMAGES
(INCLUDING, BUT NOT LIMITED TO, PROCUREMENT OF SUBSTITUTE GOODS OR SERVICES;
LOSS OF USE, DATA, OR PROFITS; OR BUSINESS INTERRUPTION) HOWEVER CAUSED AND ON
ANY THEORY OF LIABILITY, WHETHER IN CONTRACT, STRICT LIABILITY, OR TORT
(INCLUDING NEGLIGENCE OR OTHERWISE) ARISING IN ANY WAY OUT OF THE USE OF THIS
SOFTWARE, EVEN IF ADVISED OF THE POSSIBILITY OF SUCH DAMAGE.

## HEVC conformance corpora

The HEVC stream corpus `tests/assets/verification/conformance/hevc` (written by `tools/conformance/hevc_generate.py`)
holds streams HM-18.0 encodes; `source.json` gives each one of two licence ids:

- `Kodak-unrestricted`: streams encoded from crops of the Kodak Lossless True Color Image Suite files of
  `tests/assets/verification/benchmark/png/images/`, under the terms of the Kodak section above.
- `generated`: streams encoded from the generator's own seeded patterns.

The nightly set `hevc-jctvc` commits no stream. Its cases are the HEVC_v1 conformance bitstreams of Recommendation
ITU-T H.265.1, an electronic attachment of the Recommendation published under ITU's notice "All rights reserved. No
part of this publication may be reproduced, by any means whatsoever, without the prior written permission of ITU".
`cases.json` pins each zip by URL and SHA-256, and the nightly run fetches it from ITU and cuts it again.

## JBIG2 conformance corpora

`tests/assets/verification/conformance/jbig2` (written by `tools/conformance/jbig2_generate.py`) holds, as `suite-*`, the
JBIG2 test inputs of [SerenityOS](https://github.com/SerenityOS/serenity) at commit
`048fee6d8cb022b6c171d1feafb97b00d44e3d48`, unchanged, and one page of seven of them cut out as a PDF holds it
(`embedded-suite-*`); its `source.json` pins them. `tests/assets/verification/fuzz/jbig2-decode` starts from copies of
those files, and a campaign adds inputs it derives from them. Every other file of the corpus was written by the
generator, some of them with jbig2enc, whose code is not here.

The nightly set `jbig2-full` commits no file: its pages, the UBC JBIG2 suite's and those of Apache PDFBox's tests, state
no licence. `source.json` pins each archive by URL and SHA-256, and the nightly run fetches them.

BSD 2-Clause License

Copyright (c) 2018-2026, the SerenityOS developers.
All rights reserved.

Redistribution and use in source and binary forms, with or without
modification, are permitted provided that the following conditions are met:

1. Redistributions of source code must retain the above copyright notice, this
   list of conditions and the following disclaimer.

2. Redistributions in binary form must reproduce the above copyright notice,
   this list of conditions and the following disclaimer in the documentation
   and/or other materials provided with the distribution.

THIS SOFTWARE IS PROVIDED BY THE COPYRIGHT HOLDERS AND CONTRIBUTORS "AS IS"
AND ANY EXPRESS OR IMPLIED WARRANTIES, INCLUDING, BUT NOT LIMITED TO, THE
IMPLIED WARRANTIES OF MERCHANTABILITY AND FITNESS FOR A PARTICULAR PURPOSE ARE
DISCLAIMED. IN NO EVENT SHALL THE COPYRIGHT HOLDER OR CONTRIBUTORS BE LIABLE
FOR ANY DIRECT, INDIRECT, INCIDENTAL, SPECIAL, EXEMPLARY, OR CONSEQUENTIAL
DAMAGES (INCLUDING, BUT NOT LIMITED TO, PROCUREMENT OF SUBSTITUTE GOODS OR
SERVICES; LOSS OF USE, DATA, OR PROFITS; OR BUSINESS INTERRUPTION) HOWEVER
CAUSED AND ON ANY THEORY OF LIABILITY, WHETHER IN CONTRACT, STRICT LIABILITY,
OR TORT (INCLUDING NEGLIGENCE OR OTHERWISE) ARISING IN ANY WAY OUT OF THE USE
OF THIS SOFTWARE, EVEN IF ADVISED OF THE POSSIBILITY OF SUCH DAMAGE.

## libarchive

The RAR decoders in `src/Darkraise/Archives/Rar` are ported from `archive_read_support_format_rar.c` and
`archive_read_support_format_rar5.c` of [libarchive](https://www.libarchive.org) 3.8.12. Its test archives are part of the
archive conformance corpus (`tests/assets/verification/conformance/archives`) and of the seeds of the fuzz target `archive-read`.

Copyright (c) 2003-2018 Tim Kientzle and the authors of libarchive
Copyright (c) 2011 Andres Mejia
Copyright (c) 2018 Grzegorz Antoniak (http://antoniak.org)
All rights reserved.

Redistribution and use in source and binary forms, with or without
modification, are permitted provided that the following conditions
are met:
1. Redistributions of source code must retain the above copyright
   notice, this list of conditions and the following disclaimer.
2. Redistributions in binary form must reproduce the above copyright
   notice, this list of conditions and the following disclaimer in the
   documentation and/or other materials provided with the distribution.

THIS SOFTWARE IS PROVIDED BY THE AUTHOR(S) ``AS IS'' AND ANY EXPRESS OR
IMPLIED WARRANTIES, INCLUDING, BUT NOT LIMITED TO, THE IMPLIED WARRANTIES
OF MERCHANTABILITY AND FITNESS FOR A PARTICULAR PURPOSE ARE DISCLAIMED.
IN NO EVENT SHALL THE AUTHOR(S) BE LIABLE FOR ANY DIRECT, INDIRECT,
INCIDENTAL, SPECIAL, EXEMPLARY, OR CONSEQUENTIAL DAMAGES (INCLUDING, BUT
NOT LIMITED TO, PROCUREMENT OF SUBSTITUTE GOODS OR SERVICES; LOSS OF USE,
DATA, OR PROFITS; OR BUSINESS INTERRUPTION) HOWEVER CAUSED AND ON ANY
THEORY OF LIABILITY, WHETHER IN CONTRACT, STRICT LIABILITY, OR TORT
(INCLUDING NEGLIGENCE OR OTHERWISE) ARISING IN ANY WAY OUT OF THE USE OF
THIS SOFTWARE, EVEN IF ADVISED OF THE POSSIBILITY OF SUCH DAMAGE.

## LZMA SDK

The PPMd model and the BCJ2 and branch filters in `src/Darkraise/Archives/Compression` are ported from the
[LZMA SDK](https://www.7-zip.org/sdk.html) of Igor Pavlov, which is in the public domain. PPMd is by Dmitry Shkarin, whose code
is in the public domain too.

## SharpCompress test archives

Test archives of [SharpCompress](https://github.com/adamhathcock/sharpcompress) 0.50.12 are part of the archive conformance corpus
and of the seeds of `archive-read`. None of its code is used.

The MIT License (MIT)

Copyright (c) 2014  Adam Hathcock

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in
all copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN
THE SOFTWARE.

## djvu-rs

The DjVu reader in `src/Darkraise/Documents/Djvu` is ported from [djvu-rs](https://crates.io/crates/djvu-rs) 0.43.0 (the crates
`djvu-zp`, `djvu-bzz`, `djvu-jb2`, `djvu-iw44` and `djvu-rs`), its tables included.

MIT License

Copyright (c) 2026 Lev Matyushkin

## Blood Browser

Parts of the web renderer (`src/Darkraise/Css`, `src/Darkraise/Layout`, `src/Darkraise/Scripting`,
`src/Darkraise/Web`, `src/Darkraise.Win32UI/Controls/Web`) follow algorithms of
[Blood Browser](https://github.com/context-dot-dev/blood-browser), rewritten in C#.

MIT License

Copyright (c) 2026 Context.dev and Blood Browser contributors

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.

## cmark and cmark-gfm

The Markdown reader in `src/Darkraise/Documents/Markdown` is ported from [cmark](https://github.com/commonmark/cmark) 0.31.2 and
[cmark-gfm](https://github.com/github/cmark-gfm) 0.29.0.gfm.13. Copyright (c) 2014 John MacFarlane; Copyright (c) 2017 GitHub, Inc.

Copyright (c) 2014, John MacFarlane

All rights reserved.

Redistribution and use in source and binary forms, with or without
modification, are permitted provided that the following conditions are met:

    * Redistributions of source code must retain the above copyright
      notice, this list of conditions and the following disclaimer.

    * Redistributions in binary form must reproduce the above
      copyright notice, this list of conditions and the following
      disclaimer in the documentation and/or other materials provided
      with the distribution.

## Project Wycheproof

`x25519.json`, `ed25519.json`, `chacha20-poly1305.json` and `mlkem768-wycheproof.json` of
`tests/assets/verification/remote-vectors` (written by `tools/remote/vectors.py`) hold the cases of seven files of
`testvectors_v1` of [Project Wycheproof](https://github.com/C2SP/wycheproof) at commit
`cb2308fa39a7451e03405ef4796d62dc9924d82d`; each one's `origin` names its originals and their SHA-256. They were changed
on 2026-12-22: the fields that no test reads, such as comments, notes and further encodings of a key, are left out, and
some fields are renamed.

Copyright 2016-2026 The Wycheproof Authors. Licensed under the Apache License, Version 2.0
(`tests/assets/verification/remote-vectors/licences/apache-2.0.txt`).

## NIST ACVP server vectors

`mlkem768-acvp.json` of `tests/assets/verification/remote-vectors` (written by `tools/remote/vectors.py`) holds the
ML-KEM-768 cases of the FIPS 203 key generation, encapsulation and decapsulation vectors of the
[ACVP server](https://github.com/usnistgov/ACVP-Server) at commit `c719d09ba78c58c8a2083f0967c23fafb2e088bc`; its
`origin` names the originals and their SHA-256. The source is the National Institute of Standards and Technology. The
vectors were changed on 2026-12-22: the cases of the other parameter sets and the fields that no test reads are left
out, `testPassed` is renamed `passed`, and the hex is in lower case. NIST's notice:

> NIST-developed software is provided by NIST as a public service. You may use, copy, and distribute copies of the
> software in any medium, provided that you keep intact this entire notice. You may improve, modify, and create
> derivative works of the software or any portion of the software, and you may copy and distribute such modifications
> or works. Modified works should carry a notice stating that you changed the software and should note the date and
> nature of any such change. Please explicitly acknowledge the National Institute of Standards and Technology as the
> source of the software.
>
> NIST-developed software is expressly provided "AS IS." NIST MAKES NO WARRANTY OF ANY KIND, EXPRESS, IMPLIED, IN
> FACT, OR ARISING BY OPERATION OF LAW, INCLUDING, WITHOUT LIMITATION, THE IMPLIED WARRANTY OF MERCHANTABILITY,
> FITNESS FOR A PARTICULAR PURPOSE, NON-INFRINGEMENT, AND DATA ACCURACY. NIST NEITHER REPRESENTS NOR WARRANTS THAT THE
> OPERATION OF THE SOFTWARE WILL BE UNINTERRUPTED OR ERROR-FREE, OR THAT ANY DEFECTS WILL BE CORRECTED. NIST DOES NOT
> WARRANT OR MAKE ANY REPRESENTATIONS REGARDING THE USE OF THE SOFTWARE OR THE RESULTS THEREOF, INCLUDING BUT NOT
> LIMITED TO THE CORRECTNESS, ACCURACY, RELIABILITY, OR USEFULNESS OF THE SOFTWARE.
>
> You are solely responsible for determining the appropriateness of using and distributing the software and you assume
> all risks associated with its use, including but not limited to the risks and costs of program errors, compliance
> with applicable laws, damage to or loss of data, programs or equipment, and the unavailability or interruption of
> operation. This software is not intended to be used in any situation where a failure could cause risk of injury or
> damage to property. The software developed by NIST employees is not subject to copyright protection within the
> United States.

## SSH.NET

`ppk.json` of `tests/assets/verification/remote-vectors` (written by `tools/remote/vectors.py`) holds the thirteen
files `test/Data/Key.PuTTY*.ppk` of [SSH.NET](https://github.com/sshnet/SSH.NET) at commit
`395519167fa0f1a4cc17b0e9d35a92e50e07de24`, unchanged but for their base64: key files that PuTTYgen wrote for
SSH.NET's own tests. The extract's `origin` names each one and its SHA-256.

Copyright (c) Renci, Oleg Kapeljushnik, Gert Driesen and contributors. Licensed under the MIT License
(`tests/assets/verification/remote-vectors/licences/ssh-net.txt`).

## OpenSSH

`security-keys.json` of `tests/assets/verification/remote-vectors` (written by `tools/remote/vectors.py`) holds six
files of `regress/unittests/sshsig/testdata` of [OpenSSH](https://github.com/openssh/openssh-portable) at commit
`d449e662b6b8b8cb20e852d8084c269af1c5e8f1`, the tag `V_10_6_P2`, unchanged but for their base64: the public halves of
two test keys that live in security keys, a signature of each, and what the two signed. The extract's `origin` names
each one and its SHA-256.

The files have no notice of their own. What OpenSSH's `LICENCE` does not name one by one is under a BSD licence with
two conditions, whose copyright holders and text are in its section 6
(`tests/assets/verification/remote-vectors/licences/openssh.txt`).

## OpenImageIO

`SingleNormals.Angle` in `src/Darkraise/Models/Polygons/SingleNormals.cs` is `fast_acos` of
[OpenImageIO](https://github.com/AcademySoftwareFoundation/OpenImageIO) (`src/include/OpenImageIO/fmath.h`), with its four
numbers and its way to round the argument. The file is licensed BSD-3-Clause and Apache-2.0; it is used here under
BSD-3-Clause.

```text
Copyright Contributors to the OpenImageIO project.
Copyright (c) 2009-2014 Sony Pictures Imageworks Inc., et al.
All Rights Reserved.

Redistribution and use in source and binary forms, with or without
modification, are permitted provided that the following conditions are
met:
* Redistributions of source code must retain the above copyright
  notice, this list of conditions and the following disclaimer.
* Redistributions in binary form must reproduce the above copyright
  notice, this list of conditions and the following disclaimer in the
  documentation and/or other materials provided with the distribution.
* Neither the name of Sony Pictures Imageworks nor the names of its
  contributors may be used to endorse or promote products derived from
  this software without specific prior written permission.
THIS SOFTWARE IS PROVIDED BY THE COPYRIGHT HOLDERS AND CONTRIBUTORS
"AS IS" AND ANY EXPRESS OR IMPLIED WARRANTIES, INCLUDING, BUT NOT
LIMITED TO, THE IMPLIED WARRANTIES OF MERCHANTABILITY AND FITNESS FOR
A PARTICULAR PURPOSE ARE DISCLAIMED. IN NO EVENT SHALL THE COPYRIGHT
OWNER OR CONTRIBUTORS BE LIABLE FOR ANY DIRECT, INDIRECT, INCIDENTAL,
SPECIAL, EXEMPLARY, OR CONSEQUENTIAL DAMAGES (INCLUDING, BUT NOT
LIMITED TO, PROCUREMENT OF SUBSTITUTE GOODS OR SERVICES; LOSS OF USE,
DATA, OR PROFITS; OR BUSINESS INTERRUPTION) HOWEVER CAUSED AND ON ANY
THEORY OF LIABILITY, WHETHER IN CONTRACT, STRICT LIABILITY, OR TORT
(INCLUDING NEGLIGENCE OR OTHERWISE) ARISING IN ANY WAY OUT OF THE USE
OF THIS SOFTWARE, EVEN IF ADVISED OF THE POSSIBILITY OF SUCH DAMAGE.

The escaping of addresses in it follows houdini, which cmark contains:

Copyright (C) 2012 Vicent Martí

Permission is hereby granted, free of charge, to any person obtaining a copy of
this software and associated documentation files (the "Software"), to deal in
the Software without restriction, including without limitation the rights to
use, copy, modify, merge, publish, distribute, sublicense, and/or sell copies
of the Software, and to permit persons to whom the Software is furnished to do
so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.

## HtmlSanitizer and DOMPurify

The lists and rules of `src/Darkraise/Text/Html/Sanitizing` follow [HtmlSanitizer](https://github.com/mganss/HtmlSanitizer) 9
(MIT License, Copyright (c) 2013-2016 Michael Ganss; the terms are those of the MIT License above) and
[DOMPurify](https://github.com/cure53/DOMPurify) 3.2.4 (Copyright Cure53 and other contributors, Apache License 2.0, whose text is
above). No code of either is in it.

## HTML and Markdown conformance corpora

`tests/assets/verification/conformance/html` holds test files of
[web-platform-tests](https://github.com/web-platform-tests/wpt) (Copyright © web-platform-tests contributors, BSD-3-Clause) and of
[html5lib-tests](https://github.com/html5lib/html5lib-tests) (Copyright (c) 2006-2013 James Graham, Geoffrey Sneddon, and other
contributors, MIT), and `conformance/markdown` the specifications of
[CommonMark](https://github.com/commonmark/cmark) (© 2014-2024 John MacFarlane) and
[GitHub Flavored Markdown](https://github.com/github/cmark-gfm) (© 2014-2019 John MacFarlane, GitHub), both under
[CC-BY-SA-4.0](https://creativecommons.org/licenses/by-sa/4.0/), with tests of cmark and cmark-gfm (BSD-2-Clause), all
unchanged. The licences are in the archives, and each `source.json` pins the origin and the SHA-256 of every file.

## Office conformance corpus

`tests/assets/verification/conformance/office` holds test files of [calamine](https://github.com/tafia/calamine) (Copyright (c)
2016 Johann Tuffe, MIT), [python-docx](https://github.com/python-openxml/python-docx) and
[python-pptx](https://github.com/scanny/python-pptx) (Copyright (c) 2013 Steve Canny, MIT),
[python-mammoth](https://github.com/mwilliamson/python-mammoth) (Copyright (c) 2013, Michael Williamson, BSD-2-Clause) and
[SSF](https://github.com/SheetJS/ssf) (Copyright (C) 2013-present SheetJS, Apache License 2.0), unchanged; the numbers of SSF are
gathered in one file. The licences are in the archive, and `source.json` pins the commits. The classes of
`src/Darkraise/Documents/Office` divide the formats as these libraries do; no code of them is in it.

## foliate-js

The Kindle reader in `src/Darkraise/Documents/Kindle` follows `mobi.js` of [foliate-js](https://github.com/johnfactotum/foliate-js),
and its table of languages is taken from it.

MIT License

Copyright (c) 2022 John Factotum

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.

## kfx_converter

The KFX reader in `src/Darkraise/Documents/Kindle/Kfx` has its numbers of names from the table of
[kfx_converter](https://github.com/hwanjongyu/kfx_converter), and follows the notes on the format there.

MIT License

Copyright (c) 2026 Drew Developer

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.

## Tesseract and Leptonica

The reading of a line in `src/Darkraise/Ocr` (`Models`, `Network` and `Recognition`: the parts of a model, its networks, the search
for the words) follows [Tesseract](https://github.com/tesseract-ocr/tesseract) 5.5.0 (Copyright Google Inc. and the authors of
Tesseract, Apache License 2.0, whose text is above). Four models of
[tessdata_fast](https://github.com/tesseract-ocr/tessdata_fast), under the same licence, are in the test corpus
`conformance/ocr`, three of them without their lists of words; none is in a package.

The scaling of a line to the height that a network takes (`Network/LineScaler.cs`) follows
[Leptonica](http://www.leptonica.org) 1.84.1:

```text
Copyright (C) 2001-2020 Leptonica.  All rights reserved.

Redistribution and use in source and binary forms, with or without
modification, are permitted provided that the following conditions
are met:
1. Redistributions of source code must retain the above copyright
   notice, this list of conditions and the following disclaimer.
2. Redistributions in binary form must reproduce the above
   copyright notice, this list of conditions and the following
   disclaimer in the documentation and/or other materials
   provided with the distribution.

THIS SOFTWARE IS PROVIDED BY THE COPYRIGHT HOLDERS AND CONTRIBUTORS
``AS IS'' AND ANY EXPRESS OR IMPLIED WARRANTIES, INCLUDING, BUT NOT
LIMITED TO, THE IMPLIED WARRANTIES OF MERCHANTABILITY AND FITNESS FOR
A PARTICULAR PURPOSE ARE DISCLAIMED.  IN NO EVENT SHALL ANY
CONTRIBUTORS BE LIABLE FOR ANY DIRECT, INDIRECT, INCIDENTAL, SPECIAL,
EXEMPLARY, OR CONSEQUENTIAL DAMAGES (INCLUDING, BUT NOT LIMITED TO,
PROCUREMENT OF SUBSTITUTE GOODS OR SERVICES; LOSS OF USE, DATA, OR
PROFITS; OR BUSINESS INTERRUPTION) HOWEVER CAUSED AND ON ANY THEORY
OF LIABILITY, WHETHER IN CONTRACT, STRICT LIABILITY, OR TORT (INCLUDING
NEGLIGENCE OR OTHERWISE) ARISING IN ANY WAY OUT OF THE USE OF THIS
SOFTWARE, EVEN IF ADVISED OF THE POSSIBILITY OF SUCH DAMAGE.
```

## Opus

The decoder and the encoder of Opus in `src/Darkraise/Audio/Opus` follow [libopus](https://opus-codec.org) 1.5.2:

```text
Copyright 2001-2023 Xiph.Org, Skype Limited, Octasic,
                    Jean-Marc Valin, Timothy B. Terriberry,
                    CSIRO, Gregory Maxwell, Mark Borgerding,
                    Erik de Castro Lopo, Mozilla, Amazon

Redistribution and use in source and binary forms, with or without
modification, are permitted provided that the following conditions
are met:

- Redistributions of source code must retain the above copyright
notice, this list of conditions and the following disclaimer.

- Redistributions in binary form must reproduce the above copyright
notice, this list of conditions and the following disclaimer in the
documentation and/or other materials provided with the distribution.

- Neither the name of Internet Society, IETF or IETF Trust, nor the
names of specific contributors, may be used to endorse or promote
products derived from this software without specific prior written
permission.

THIS SOFTWARE IS PROVIDED BY THE COPYRIGHT HOLDERS AND CONTRIBUTORS
``AS IS'' AND ANY EXPRESS OR IMPLIED WARRANTIES, INCLUDING, BUT NOT
LIMITED TO, THE IMPLIED WARRANTIES OF MERCHANTABILITY AND FITNESS FOR
A PARTICULAR PURPOSE ARE DISCLAIMED. IN NO EVENT SHALL THE COPYRIGHT OWNER
OR CONTRIBUTORS BE LIABLE FOR ANY DIRECT, INDIRECT, INCIDENTAL, SPECIAL,
EXEMPLARY, OR CONSEQUENTIAL DAMAGES (INCLUDING, BUT NOT LIMITED TO,
PROCUREMENT OF SUBSTITUTE GOODS OR SERVICES; LOSS OF USE, DATA, OR
PROFITS; OR BUSINESS INTERRUPTION) HOWEVER CAUSED AND ON ANY THEORY OF
LIABILITY, WHETHER IN CONTRACT, STRICT LIABILITY, OR TORT (INCLUDING
NEGLIGENCE OR OTHERWISE) ARISING IN ANY WAY OUT OF THE USE OF THIS
SOFTWARE, EVEN IF ADVISED OF THE POSSIBILITY OF SUCH DAMAGE.
```

## Sources of the inference engine

`src/Darkraise/Inference` holds no code of the projects named here, except for what is generated from the Vulkan registry. Where the
terms are those of the MIT License or the Apache License 2.0, their texts are above.

- [CTranslate2](https://github.com/OpenNMT/CTranslate2) 4.9.5 (MIT License, Copyright (c) 2018- SYSTRAN, Copyright (c) 2019- The OpenNMT
  Authors): its file format, the rounding of 8-bit weights and the rules of its beam search.
- [ggml and llama.cpp](https://github.com/ggml-org/llama.cpp) (MIT License, Copyright (c) 2023-2026 The ggml authors): the format GGUF and
  its blocks, the names and the order of the weights of Gemma 3 and Qwen3.5 in it, the attention scale of Gemma 3 27B
  (`src/models/gemma3.cpp` at 1eaa3059), and how calls with an argument between tags are read (`common/parsers` of b13865).
- [SentencePiece](https://github.com/google/sentencepiece) 0.2.3 (Apache License 2.0): the normalization, its character map and the unigram
  search follow it.
- [transformers](https://github.com/huggingface/transformers) 5.27.1 and [tokenizers](https://github.com/huggingface/tokenizers) 0.23.3
  (Apache License 2.0): the networks, the defaults of their settings, the files of tokenizers and what templates may use, to which the
  tests compare.
- [sentence-transformers](https://github.com/huggingface/sentence-transformers) 6.3.0 (Apache License 2.0): the files of embedding models and the
  vectors, to which the tests compare.
- [vLLM](https://github.com/vllm-project/vllm) at 492aa8a8 (Apache License 2.0): what a presence penalty counts.
- [Jinja](https://github.com/pallets/jinja) 3.1.6 (BSD 3-Clause License, Copyright 2007 Pallets): the behaviour of its templates.
- [gector-bert-ru](https://huggingface.co/proofbird/gector-bert-ru) (Apache License 2.0): `GrammarTagger` follows the rules of its
  `quickstart.py`. The model is not in this repository. Its list of verb forms is from OpenCorpora, under CC BY-SA 3.0, and is not either.
- [sacreBLEU](https://github.com/mjpost/sacrebleu) 2.6.0 (Apache License 2.0): the definition of chrF.
- [Vulkan registry](https://github.com/KhronosGroup/Vulkan-Docs) 1.4.309 (Copyright 2015-2025 The Khronos Group Inc., Apache License 2.0 or
  MIT License): `Inference/Vulkan/Native/VulkanApi.g.cs` is generated from `vk.xml`.

## minimp3

The decoder of MPEG audio in `src/Darkraise/Audio/Mpeg` follows [minimp3](https://github.com/lieff/minimp3), which its author has put
into the public domain (CC0 1.0).

## PacketVideo's AAC decoder and libxaac

Tables of the AAC decoder in `src/Darkraise/Audio/Aac/SbrTables.cs` (code trees, noise and the window of the filters) are taken from
the AAC decoder of PacketVideo in the Android Open Source Project (Copyright (C) 1998-2009 PacketVideo) and from
[libxaac](https://github.com/ittiam-systems/libxaac) (Copyright (C) 2018 The Android Open Source Project, originally developed and
contributed by Ittiam Systems Pvt. Ltd, Bangalore), both under the Apache License 2.0, whose text is above. The tables were brought
into another form.

## libvpx

The decoders of VP8 and VP9 in `src/Darkraise/Video`, and what writes VP9 there, follow [libvpx](https://chromium.googlesource.com/webm/libvpx/+/refs/tags/v1.15.0) 1.15.0 and hold
its tables:

```text
Copyright (c) 2010, The WebM Project authors. All rights reserved.

Redistribution and use in source and binary forms, with or without
modification, are permitted provided that the following conditions are
met:

  * Redistributions of source code must retain the above copyright
    notice, this list of conditions and the following disclaimer.

  * Redistributions in binary form must reproduce the above copyright
    notice, this list of conditions and the following disclaimer in
    the documentation and/or other materials provided with the
    distribution.

  * Neither the name of Google, nor the WebM Project, nor the names
    of its contributors may be used to endorse or promote products
    derived from this software without specific prior written
    permission.

THIS SOFTWARE IS PROVIDED BY THE COPYRIGHT HOLDERS AND CONTRIBUTORS
"AS IS" AND ANY EXPRESS OR IMPLIED WARRANTIES, INCLUDING, BUT NOT
LIMITED TO, THE IMPLIED WARRANTIES OF MERCHANTABILITY AND FITNESS FOR
A PARTICULAR PURPOSE ARE DISCLAIMED. IN NO EVENT SHALL THE COPYRIGHT
HOLDER OR CONTRIBUTORS BE LIABLE FOR ANY DIRECT, INDIRECT, INCIDENTAL,
SPECIAL, EXEMPLARY, OR CONSEQUENTIAL DAMAGES (INCLUDING, BUT NOT
LIMITED TO, PROCUREMENT OF SUBSTITUTE GOODS OR SERVICES; LOSS OF USE,
DATA, OR PROFITS; OR BUSINESS INTERRUPTION) HOWEVER CAUSED AND ON ANY
THEORY OF LIABILITY, WHETHER IN CONTRACT, STRICT LIABILITY, OR TORT
(INCLUDING NEGLIGENCE OR OTHERWISE) ARISING IN ANY WAY OUT OF THE USE
OF THIS SOFTWARE, EVEN IF ADVISED OF THE POSSIBILITY OF SUCH DAMAGE.
```

```text
Additional IP Rights Grant (Patents)
------------------------------------

"These implementations" means the copyrightable works that implement the WebM
codecs distributed by Google as part of the WebM Project.

Google hereby grants to you a perpetual, worldwide, non-exclusive, no-charge,
royalty-free, irrevocable (except as stated in this section) patent license to
make, have made, use, offer to sell, sell, import, transfer, and otherwise
run, modify and propagate the contents of these implementations of WebM, where
such license applies only to those patent claims, both currently owned by
Google and acquired in the future, licensable by Google that are necessarily
infringed by these implementations of WebM. This grant does not include claims
that would be infringed only as a consequence of further modification of these
implementations. If you or your agent or exclusive licensee institute or order
or agree to the institution of patent litigation or any other patent
enforcement activity against any entity (including a cross-claim or
counterclaim in a lawsuit) alleging that any of these implementations of WebM
or any code incorporated within any of these implementations of WebM
constitute direct or contributory patent infringement, or inducement of
patent infringement, then any patent rights granted to you under this License
for these implementations of WebM shall terminate as of the date such
litigation is filed.
```

## dav1d

The motion of the AV1 decoder in `src/Darkraise/Imaging/Codecs/Avif/` follows
[dav1d](https://code.videolan.org/videolan/dav1d/-/tree/1.5.1) 1.5.1:

```text
Copyright © 2018-2019, VideoLAN and dav1d authors
All rights reserved.

Redistribution and use in source and binary forms, with or without
modification, are permitted provided that the following conditions are met:

1. Redistributions of source code must retain the above copyright notice, this
   list of conditions and the following disclaimer.

2. Redistributions in binary form must reproduce the above copyright notice,
   this list of conditions and the following disclaimer in the documentation
   and/or other materials provided with the distribution.

THIS SOFTWARE IS PROVIDED BY THE COPYRIGHT HOLDERS AND CONTRIBUTORS "AS IS" AND
ANY EXPRESS OR IMPLIED WARRANTIES, INCLUDING, BUT NOT LIMITED TO, THE IMPLIED
WARRANTIES OF MERCHANTABILITY AND FITNESS FOR A PARTICULAR PURPOSE ARE
DISCLAIMED. IN NO EVENT SHALL THE COPYRIGHT OWNER OR CONTRIBUTORS BE LIABLE FOR
ANY DIRECT, INDIRECT, INCIDENTAL, SPECIAL, EXEMPLARY, OR CONSEQUENTIAL DAMAGES
(INCLUDING, BUT NOT LIMITED TO, PROCUREMENT OF SUBSTITUTE GOODS OR SERVICES;
LOSS OF USE, DATA, OR PROFITS; OR BUSINESS INTERRUPTION) HOWEVER CAUSED AND
ON ANY THEORY OF LIABILITY, WHETHER IN CONTRACT, STRICT LIABILITY, OR TORT
(INCLUDING NEGLIGENCE OR OTHERWISE) ARISING IN ANY WAY OUT OF THE USE OF THIS
SOFTWARE, EVEN IF ADVISED OF THE POSSIBILITY OF SUCH DAMAGE.

```

## OpenSubdiv

`src/Darkraise/Models/Polygons/PatchLevel.cs` and `PatchSurface.cs` reckon Catmull-Clark surfaces in the order of
[OpenSubdiv](https://github.com/PixarAnimationStudios/OpenSubdiv) 3.8.0, so that points agree with it to the last bit: which
faces are refined further, the masks and the order of their sums, and the patch weights. They are written anew in C#. What
points on lines of several faces become (`FaceGraph.Kinds`) follows it too.

```text
   OpenSubdiv
   Copyright 2013 Pixar
   All rights reserved.

   This product includes software developed at:
       Pixar (http://www.pixar.com/).
       Dreamworks Animation (http://www.dreamworksanimation.com/)
       Autodesk, Inc. (http://www.autodesk.com/).
       Google, Inc. (http://www.google.com/).
       DigitalFish (http://digitalfish.com/).
```

```text
Note: The Tomorrow Open Source Technology License 1.0 differs from the
original Apache License 2.0 in the following manner. Section 6 ("Trademarks")
is different.

TOMORROW OPEN SOURCE TECHNOLOGY LICENSE 1.0

   TERMS AND CONDITIONS FOR USE, REPRODUCTION, AND DISTRIBUTION

   1. Definitions.

      "License" shall mean the terms and conditions for use, reproduction,
      and distribution as defined by Sections 1 through 9 of this document.

      "Licensor" shall mean the copyright owner or entity authorized by
      the copyright owner that is granting the License.

      "Legal Entity" shall mean the union of the acting entity and all
      other entities that control, are controlled by, or are under common
      control with that entity. For the purposes of this definition,
      "control" means (i) the power, direct or indirect, to cause the
      direction or management of such entity, whether by contract or
      otherwise, or (ii) ownership of fifty percent (50%) or more of the
      outstanding shares, or (iii) beneficial ownership of such entity.

      "You" (or "Your") shall mean an individual or Legal Entity
      exercising permissions granted by this License.

      "Source" form shall mean the preferred form for making modifications,
      including but not limited to software source code, documentation
      source, and configuration files.

      "Object" form shall mean any form resulting from mechanical
      transformation or translation of a Source form, including but
      not limited to compiled object code, generated documentation,
      and conversions to other media types.

      "Work" shall mean the work of authorship, whether in Source or
      Object form, made available under the License, as indicated by a
      copyright notice that is included in or attached to the work
      (an example is provided in the Appendix below).

      "Derivative Works" shall mean any work, whether in Source or Object
      form, that is based on (or derived from) the Work and for which the
      editorial revisions, annotations, elaborations, or other modifications
      represent, as a whole, an original work of authorship. For the purposes
      of this License, Derivative Works shall not include works that remain
      separable from, or merely link (or bind by name) to the interfaces of,
      the Work and Derivative Works thereof.

      "Contribution" shall mean any work of authorship, including
      the original version of the Work and any modifications or additions
      to that Work or Derivative Works thereof, that is intentionally
      submitted to Licensor for inclusion in the Work by the copyright owner
      or by an individual or Legal Entity authorized to submit on behalf of
      the copyright owner. For the purposes of this definition, "submitted"
      means any form of electronic, verbal, or written communication sent
      to the Licensor or its representatives, including but not limited to
      communication on electronic mailing lists, source code control systems,
      and issue tracking systems that are managed by, or on behalf of, the
      Licensor for the purpose of discussing and improving the Work, but
      excluding communication that is conspicuously marked or otherwise
      designated in writing by the copyright owner as "Not a Contribution."

      "Contributor" shall mean Licensor and any individual or Legal Entity
      on behalf of whom a Contribution has been received by Licensor and
      subsequently incorporated within the Work.

   2. Grant of Copyright License. Subject to the terms and conditions of
      this License, each Contributor hereby grants to You a perpetual,
      worldwide, non-exclusive, no-charge, royalty-free, irrevocable
      copyright license to reproduce, prepare Derivative Works of,
      publicly display, publicly perform, sublicense, and distribute the
      Work and such Derivative Works in Source or Object form.

   3. Grant of Patent License. Subject to the terms and conditions of
      this License, each Contributor hereby grants to You a perpetual,
      worldwide, non-exclusive, no-charge, royalty-free, irrevocable
      (except as stated in this section) patent license to make, have made,
      use, offer to sell, sell, import, and otherwise transfer the Work,
      where such license applies only to those patent claims licensable
      by such Contributor that are necessarily infringed by their
      Contribution(s) alone or by combination of their Contribution(s)
      with the Work to which such Contribution(s) was submitted. If You
      institute patent litigation against any entity (including a
      cross-claim or counterclaim in a lawsuit) alleging that the Work
      or a Contribution incorporated within the Work constitutes direct
      or contributory patent infringement, then any patent licenses
      granted to You under this License for that Work shall terminate
      as of the date such litigation is filed.

   4. Redistribution. You may reproduce and distribute copies of the
      Work or Derivative Works thereof in any medium, with or without
      modifications, and in Source or Object form, provided that You
      meet the following conditions:

      (a) You must give any other recipients of the Work or
          Derivative Works a copy of this License; and

      (b) You must cause any modified files to carry prominent notices
          stating that You changed the files; and

      (c) You must retain, in the Source form of any Derivative Works
          that You distribute, all copyright, patent, trademark, and
          attribution notices from the Source form of the Work,
          excluding those notices that do not pertain to any part of
          the Derivative Works; and

      (d) If the Work includes a "NOTICE" text file as part of its
          distribution, then any Derivative Works that You distribute must
          include a readable copy of the attribution notices contained
          within such NOTICE file, excluding those notices that do not
          pertain to any part of the Derivative Works, in at least one
          of the following places: within a NOTICE text file distributed
          as part of the Derivative Works; within the Source form or
          documentation, if provided along with the Derivative Works; or,
          within a display generated by the Derivative Works, if and
          wherever such third-party notices normally appear. The contents
          of the NOTICE file are for informational purposes only and
          do not modify the License. You may add Your own attribution
          notices within Derivative Works that You distribute, alongside
          or as an addendum to the NOTICE text from the Work, provided
          that such additional attribution notices cannot be construed
          as modifying the License.

      You may add Your own copyright statement to Your modifications and
      may provide additional or different license terms and conditions
      for use, reproduction, or distribution of Your modifications, or
      for any such Derivative Works as a whole, provided Your use,
      reproduction, and distribution of the Work otherwise complies with
      the conditions stated in this License.

   5. Submission of Contributions. Unless You explicitly state otherwise,
      any Contribution intentionally submitted for inclusion in the Work
      by You to the Licensor shall be under the terms and conditions of
      this License, without any additional terms or conditions.
      Notwithstanding the above, nothing herein shall supersede or modify
      the terms of any separate license agreement you may have executed
      with Licensor regarding such Contributions.

   6. Trademarks. This License does not grant permission to use the trade
      names, trademarks, service marks, or product names of the Licensor
      and its affiliates, except as required to comply with Section 4(c) of
      the License and to reproduce the content of the NOTICE file.

   7. Disclaimer of Warranty. Unless required by applicable law or
      agreed to in writing, Licensor provides the Work (and each
      Contributor provides its Contributions) on an "AS IS" BASIS,
      WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or
      implied, including, without limitation, any warranties or conditions
      of TITLE, NON-INFRINGEMENT, MERCHANTABILITY, or FITNESS FOR A
      PARTICULAR PURPOSE. You are solely responsible for determining the
      appropriateness of using or redistributing the Work and assume any
      risks associated with Your exercise of permissions under this License.

   8. Limitation of Liability. In no event and under no legal theory,
      whether in tort (including negligence), contract, or otherwise,
      unless required by applicable law (such as deliberate and grossly
      negligent acts) or agreed to in writing, shall any Contributor be
      liable to You for damages, including any direct, indirect, special,
      incidental, or consequential damages of any character arising as a
      result of this License or out of the use or inability to use the
      Work (including but not limited to damages for loss of goodwill,
      work stoppage, computer failure or malfunction, or any and all
      other commercial damages or losses), even if such Contributor
      has been advised of the possibility of such damages.

   9. Accepting Warranty or Additional Liability. While redistributing
      the Work or Derivative Works thereof, You may choose to offer,
      and charge a fee for, acceptance of support, warranty, indemnity,
      or other liability obligations and/or rights consistent with this
      License. However, in accepting such obligations, You may act only
      on Your own behalf and on Your sole responsibility, not on behalf
      of any other Contributor, and only if You agree to indemnify,
      defend, and hold each Contributor harmless for any liability
      incurred by, or claims asserted against, such Contributor by reason
      of your accepting any such warranty or additional liability.
```

## MikkTSpace

`src/Darkraise/Models/Editing/MikkTangents.cs` is [MikkTSpace](https://github.com/mmikk/MikkTSpace) by Morten S. Mikkelsen
(`mikktspace.c` at commit `3e895b49d05ea07e4c2133156cfa94369e19e409`), written anew in C#. It is an altered version: it takes
triangles alone, and joins neighbours by a table in place of the original's sorted list.

```text
Copyright (C) 2011 by Morten S. Mikkelsen

This software is provided 'as-is', without any express or implied
warranty.  In no event will the authors be held liable for any damages
arising from the use of this software.

Permission is granted to anyone to use this software for any purpose,
including commercial applications, and to alter it and redistribute it
freely, subject to the following restrictions:

1. The origin of this software must not be misrepresented; you must not
   claim that you wrote the original software. If you use this software
   in a product, an acknowledgment in the product documentation would be
   appreciated but is not required.
2. Altered source versions must be plainly marked as such, and must not be
   misrepresented as being the original software.
3. This notice may not be removed or altered from any source distribution.
```

## TeX hyphenation patterns

The files of `src/Darkraise/Text/Hyphenation/Patterns` are patterns of the [hyph-utf8 package](https://github.com/hyphenation/tex-hyphen),
packed by `tools/hyphenation/generate.py` without their comments. Where a file offers more than one licence, the MIT licence is taken.

American English and Norwegian:

```text
Copyright (C) 1990, 2004, 2005 Gerard D.C. Kuiken
Copyright (C) 2004, 2005 Rune Kleveland, Ole Michael Selberg

Copying and distribution of this file, with or without modification,
are permitted in any medium without royalty provided the copyright
notice and this notice are preserved.
```

Portuguese:

```text
Copyright (C) 1987, 1994, 1996, 2015 Pedro J. de Rezende, 1996, 2015 J. Joao Dias Almeida, 2024 Leonardo Araujo and Aline Benevides

Redistribution and use in source and binary forms, with or without
modification, are permitted provided that the following conditions
are met:
* Redistributions of source code must retain the above copyright
  notice, this list of conditions and the following disclaimer.
* Redistributions in binary form must reproduce the above copyright
  notice, this list of conditions and the following disclaimer in the
  documentation and/or other materials provided with the
  distribution.
* Neither the name of the University of Campinas, of the University
  of Minho nor the names of its contributors may be used to endorse
  or promote products derived from this software without specific
  prior written permission.

THIS SOFTWARE IS PROVIDED BY THE COPYRIGHT HOLDERS AND CONTRIBUTORS
"AS IS" AND ANY EXPRESS OR IMPLIED WARRANTIES, INCLUDING, BUT NOT
LIMITED TO, THE IMPLIED WARRANTIES OF MERCHANTABILITY AND FITNESS FOR
A PARTICULAR PURPOSE ARE DISCLAIMED. IN NO EVENT SHALL PEDRO J. DE
REZENDE OR J.JOAO DIAS ALMEIDA BE LIABLE FOR ANY DIRECT, INDIRECT,
INCIDENTAL, SPECIAL, EXEMPLARY, OR CONSEQUENTIAL DAMAGES (INCLUDING,
BUT NOT LIMITED TO, PROCUREMENT OF SUBSTITUTE GOODS OR SERVICES; LOSS
OF USE, DATA, OR PROFITS; OR BUSINESS INTERRUPTION) HOWEVER CAUSED
AND ON ANY THEORY OF LIABILITY, WHETHER IN CONTRACT, STRICT
LIABILITY, OR TORT (INCLUDING NEGLIGENCE OR OTHERWISE) ARISING IN ANY
WAY OUT OF THE USE OF THIS SOFTWARE, EVEN IF ADVISED OF THE
POSSIBILITY OF SUCH DAMAGE.
```

The others, under the MIT licence:

```text
Danish: Copyright (C) 1994 Frank Jensen
Dutch: Copyright (C) 1996 Piet Tutelaers
English, British: Copyright (C) 1992, 1996, 2005, 2016 Dominik Wujastyk, Graham Toal
Estonian: Copyright (C) 2004-2015 Enn Saar
French: Copyright (C) 1994-2002 Daniel Flipo, Bernard Gaulle, 2016 Arthur Reutenauer
German: Copyright (c) 2013-2024 Deutschsprachige Trennmustermannschaft
Greek: Copyright (C) 2008-2011 Dimitrios Filippou
Italian: Copyright (C) 2008-2011 Claudio Beccari
Latin: Copyright (C) 1999-2016 Claudio Beccari
Lithuanian: Copyright (C) 1992 Sigitas Tolušis, Yannis Haralambous
Polish: Copyright (C) 1987-1995 Hanna Kołodziejska, Bogusław Jackowski, Marek Ryćko
Slovak: Copyright (C) 1992 Jana Chlebíková
Slovenian: Copyright (C) 1990 Matjaž Vrečko
Spanish: Copyright (C) 1993, 1997 Javier Bezos, 2001-2019 Javier Bezos, CervanTeX
Ukrainian: Copyright (C) 1998-2001 Maksym Polyakov

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in
all copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN
THE SOFTWARE.
```
