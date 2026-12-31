# AAC decoding

**Asked:** the second part of R62 of the media programme: AAC, low complexity and high efficiency.

**Branch:** `feat/imaging-aac`, on `feat/imaging-audio-decode`. Nothing is pushed (owner, 2026-12-26).

## Decisions

- D1: written from ISO/IEC 14496-3. Only tables are taken: the code trees and the noise of the added frequencies from PacketVideo's decoder, the window of their filters from libxaac (both Apache-2.0). Nothing is from FAAD2 (GPL).
- D2: decision 28 of the programme holds: no default registry decodes AAC. `AudioDecoderRegistry.WithAac()` turns it on, and the README says who has to see to the licences.
- D3: a file often does not say that high frequencies or a second channel are added. The first packets are then decoded to find out: 9 when nothing is added, up to 64 for one channel.
- D4: `.aac` files are a container of `Darkraise.Media`, which is only read.
- D5: after a seek the decoder starts 24 packets before the place when high frequencies are added, because encoders say them anew only every ten to twenty packets.
- D6: the phase of added tones follows the step within the frame and not a count from the start, so that it is the same after a seek. FFmpeg counts; where the first frame begins partway in, the tones have the other sign there.
- D7: replaced noise is made from the bytes of its packet, so that it is the same after a seek. The noise of the added frequencies runs on as in the standard and is another one after a seek.
- D8: kernels add in four lanes everywhere, so that all machines give the same samples.

## Not done

Main profile, scalable, error-resilient, low-delay and extended AAC; packets of 960 samples; the phases of parametric stereo and its 34 bands (the baseline profile allows it: 34 bands are played as 20); iTunes' own tag for the delay of the encoder.

## Checks

| Check | Result (2026-12-28, Linux x64) |
|---|---|
| low complexity against FFmpeg: 8 to 96 kHz, one to 7.1 channels, four containers | within 2.1e-7 |
| high efficiency, both versions, files of fdkaac and ISO against FFmpeg | within 6e-5 |
| 25 files of the corpus, decoded and sought | none failed |
| speed | 154 times real time for stereo with added frequencies, 62 times for 5.1 |
| antivirus scan of the corpus and the seeds | clean |
| unit tests with analysers, audio and media | 305, none failed |
| fuzz `sound-decode`, 20 minutes | 437,936 runs, no finding |
| native checks under the JIT, guards, conformance | 474, none failed |
| Windows, macOS, Arm, the NativeAOT app | not run |

Two of the ISO files that use the full parametric stereo differ from FFmpeg: one has phases, the other 34 bands.

## Review

One independent review: 10 findings, 9 fixed and one documented (several packets behind one ADTS header in a transport stream). The worst: sound that begins after the pictures lost the silence before it, and a part that only fills a packet was taken for high frequencies, which doubled the sample rate of plain files. The corpus got files of four seconds, because seeks in the short ones always began at the start and proved nothing.
