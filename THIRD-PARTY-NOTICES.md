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
`Bitstream/JxlIccPredictor.cs` (`lib/jxl/icc_codec.cc`, `enc_icc_codec.cc`, `icc_codec_common.cc`). libjxl is distributed
under this licence (its `LICENSE` file):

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
[libavif](https://github.com/AOMediaCodec/libavif) 1.4.2 (`src/write.c`, and `src/stream.c` for `AvifBoxWriter.cs`), as are
`src/Darkraise/Imaging/Codecs/Avif/AvifColourInput.cs` (`src/reformat.c`, `src/alpha.c`, `src/colr.c`) and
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
`HevcResidualCoding.cs` and `HevcSao.cs` of `src/Darkraise/Imaging/Codecs/Heic/Hevc/Syntax/` from its
`source/Lib/TLibDecoder/TDecCu.cpp`, `TDecEntropy.cpp`, `TDecSbac.cpp` and `TDecSlice.cpp` and its `source/Lib/TLibCommon/`
`TComDataCU.cpp`, `TComTrQuant.cpp` and `TComChromaFormat.cpp`; and `HevcDeblocking.cs` and `HevcSaoFilter.cs` of
`src/Darkraise/Imaging/Codecs/Heic/Hevc/Filters/` from its `source/Lib/TLibCommon/TComLoopFilter.cpp` and
`TComSampleAdaptiveOffset.cpp`. HM is distributed under this licence (its `COPYING` file):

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
