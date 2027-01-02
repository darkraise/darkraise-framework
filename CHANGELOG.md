# Changelog

All notable changes to the Darkraise Framework are documented in this file.
The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/).

## [Unreleased]

### Added

- `Darkraise.Llm`: clients for the language models of Anthropic, OpenAI (Responses) and Google (Interactions), for Ollama, and for
  servers that copy Chat Completions, with profiles of OpenRouter, DeepSeek, Groq, Mistral, vLLM, LM Studio and llama.cpp. One
  `IChatClient` with streaming, answers as .NET types, tools, conversations, pictures and documents; also vectors, counting of
  tokens and lists of models. OpenAI and Anthropic were called for real, the others are tested against their documentation. README
  `src/Darkraise/Llm/README.md`.
- `Darkraise.Translation`: `ChatTranslator` translates with any `IChatClient`, keeps tags and placeholders and uses a glossary;
  `TranslationChecks` finds signs of a bad translation, and `IsoLanguageCodeMapper` has the codes of the languages.
  `SpaceRangerText` finds what the texts of Space Rangers have to keep.
- `Darkraise.Inference`: models run inside the program, on the processor or through Vulkan, without Python or a native library.
  `MarianTranslator` is an `ITranslator` that keeps tags and values, `LanguageModel` runs Llama, Mistral, Qwen and HunYuan models and is
  an `IChatClient`, and `OutputConstraint` holds an answer to a JSON Schema. `TextClassifier`, `TokenTagger` and `GrammarTagger` give
  labels and corrections, `NgramModel` counts words or characters as KenLM does, and `TranslationScores` and `TaggingScores` measure
  results. Reads GGUF, safetensors, CTranslate2, PyTorch and ONNX files. Tried on one graphics card, an NVIDIA RTX 2060, and on Linux
  alone. README `src/Darkraise/Inference/README.md`.
- `Darkraise.Proofreading`: `Proofreader` and `EpubProofreader` find errors with a grammar model, a chat model or a model of characters,
  and write a corrected copy of a book. No check finds everything; the README has the numbers.
- `QuestTranslator` translates a text quest of Space Rangers, and `TranslationPrompts.HunYuan` is the prompt of the translation models
  of HunYuan for `ChatTranslator`.
- `EpubTextMap` gives the text of an EPUB document as passages and changes characters without touching the markup;
  `EpubPackageEditor.ReplaceDocumentsAsync` writes a copy of a book with other documents.
- Models on this machine call tools, with `ChatTool` and `ChatSession` as the hosted ones: Qwen2.5, Qwen3, Qwen3.5 and Llama 3.2 in their own
  forms, and by a written prompt Gemma 3 and other models whose template knows no tools. Arguments of strict tools are held to the schema.
- `LanguageModel` reads Gemma 3 (text, 270M to 12B, also the QAT files; 12B was not tried) and dense Qwen3.5 (text) from folders and GGUF
  files. `GenerationOptions.PresencePenalty` is new, and both families follow the sampling that their publishers advise.
- `EmbeddingModel` turns texts into vectors with multilingual-e5, bge-m3, arctic-embed-l, Qwen3-Embedding, EmbeddingGemma and Harrier, as an
  `IEmbeddingClient`; DI `AddEmbeddingModel()`. `EmbeddingOptions.Input` says whether a text is a query or a document.
- `darklm`, the sample `samples/Darkraise.Inference.Cli`, does this from the command line, `darklm embed` included.
- `Darkraise.Text.Fonts`: `FontInstance.Hint` fits the glyphs of a TrueType font to the pixels of one size with the font's own
  programs, as FreeType does, to within a 64th of a pixel; `GlyphStyle.Hint` draws text so. It is off by default.
- `Darkraise.Transcoding`: `MediaTranscoder.Convert` makes a media file with other codecs, sizes or another container, `WriteLadder` an HLS
  and DASH stream of several sizes whose segments begin at the same pictures, and `ReadPoster` one picture of a video. README
  `src/Darkraise/Transcoding/README.md`.
- `MediaTrack.Color` has what MP4, Matroska and WebM files say of the colours of a video, and the files that are written say it too. Frames
  have it where the packets do not say it, so that HDR in VP9 is known as such; HLS playlists tell players of HDR.
- `Darkraise.Audio` decodes FLAC, MP3 (and layers I and II) and Opus on any system, and the sound of Ogg, MP4, Matroska, WebM and
  MPEG transport streams. `AudioPacketDecoder` decodes the packets of a `MediaTrack`. Fuzz target `sound-decode`.
- `Darkraise.Audio.Aac`: `WithAac()` on an `AudioDecoderRegistry` also decodes AAC (low complexity, and high efficiency in both
  versions). It is off by default, because AAC needs patent licences in some countries. `MediaReader` reads `.aac` files.
- `Darkraise.Video`: `VideoReader` decodes the VP8, VP9 and AV1 of WebM, Matroska, MP4 and IVF files, bit for bit as libvpx and
  libaom do, in every depth and layout of colours, and seeks to any picture. `VideoPacketDecoder` decodes the packets of a
  `MediaTrack`. Fuzz target `video-decode`; README `src/Darkraise/Video/README.md`.
- `Darkraise.Video.H264`: `WithH264()` on `VideoDecodeOptions` also decodes H.264, up to 4:4:4 and 14 bits, fields included. It is off
  by default, because H.264 needs patent licences in some countries. `VideoPacketDecoder.Finish` gives the frames that still wait.
- `Darkraise.Video.Hevc`: `WithHevc()` on `VideoDecodeOptions` also decodes HEVC (H.265) in 4:2:0 and gray with 8 to 10 bits. It is off
  by default for the same reason.
- `Darkraise.Video.Encoders`: `VideoPacketEncoder` encodes VP9 and AV1 with 8 or 10 bits, by quality or bit rate, from pictures or
  from the frames of a decoder, for the files `MediaWriter` writes. `H264EncoderOptions` in `Darkraise.Video.H264` encodes H.264
  and `HevcEncoderOptions` in `Darkraise.Video.Hevc` HEVC, which need patent licences in some countries.
- `Darkraise.Audio.Encoders`: `AudioFileWriter` and `AudioPacketEncoder` encode FLAC, Opus, AAC and Vorbis, up to eight channels, into
  Ogg, Matroska, WebM, MP4 and FLAC files. AAC is chosen by its own options in `Darkraise.Audio.Aac`, because it needs patent
  licences in some countries. `AudioResampler` converts between sample rates.
- `VorbisEncoder` is new inside: files are far smaller at the same `Quality`, and sudden sounds stay sharp.
- AVIF: animations whose frames depend on each other play, where only the first picture was shown before (the warning
  `avif.inter-sequence` is gone), and layered pictures decode to their last layer. Large pictures decode and encode faster: a
  transform of 64 x 64 samples takes a sixth of the time or less.
- `Darkraise.Media.Streaming`: `StreamPackager` packages files for HLS and DASH, as segments of MP4 or of transport streams, with
  several videos to choose from, sound and subtitles; `CodecStrings` names codecs as browsers do. README `src/Darkraise/Media/README.md`,
  section "Streaming".
- `Darkraise.Media`: reads and writes MP4 (also in fragments), Matroska and WebM, MPEG transport streams, Ogg sound and IVF
  without decoding. `MediaReader` gives the tracks and packets, in one form whatever the container, and seeks; `MediaWriter`
  writes packets or copies a file into another container. Fuzz target `media-read`; README `src/Darkraise/Media/README.md`.
- `Darkraise.Ocr`: `TextRecognizer` reads the text of pictures with the models of Tesseract 4 and 5, which are not in the package.
  `Darkraise.Pdf.Ocr` makes searchable PDF files of scans. README `src/Darkraise/Ocr/README.md`.
- `AudioClip` and `AudioEdits` (`Darkraise.Audio`) hold a sound in memory and trim, fade, amplify, limit and normalize it. `Loudness`
  measures it by ITU-R BS.1770-4, and `WaveformPeaks`, `Spectrogram` and `SoundAnalysis` say how it looks and how it sounds.
- `Darkraise.Audio.Metadata`: `AudioTagFile` reads and writes the tags, chapters and pictures of MP3, MP4, FLAC, Ogg Vorbis and
  Opus files without touching the sound.
- `Darkraise.Archives`: `ArchiveFile` reads ZIP, 7z, RAR 2.9 to 5 and tar, volumes and self-extracting programs included.
- `Darkraise.Documents`: books and documents beside EPUB. `.Kindle` reads MOBI, KF8, KFX and PalmDOC, `.Comics` archives of pictures,
  `.Djvu` DjVu with text and drawing, `.Markdown` CommonMark with GitHub's additions, and `.Office` reads and writes Word, Excel
  and PowerPoint files (`OfficeFile`) as a model; `EpubWriter` and `FictionBookFile` convert any book. README
  `src/Darkraise/Documents/README.md`.
- `Darkraise.Documents.Rendering`: `BookRenderer` lays any book out on pages, with its style sheets, pictures and fonts, and draws
  them; `BookPdf` (`Darkraise.Documents.Conversion`) makes a PDF file of a book. `Darkraise.Text.Hyphenation`: `Hyphenator` divides
  words in 18 languages.
- `EpubValidator` (`Darkraise.Documents.Epub`) checks an EPUB 2 or 3 file, in the words and numbers of epubcheck 5.4.0.
- `HtmlSanitizer` (`Darkraise.Text.Html`) makes HTML from strangers harmless: it keeps only the elements, attributes and addresses
  that are known to run nothing.
- `Darkraise.Text.Shaping` and `Darkraise.Text.Unicode`: `TextShaper` turns text into positioned glyphs as HarfBuzz 11.4.5 does, and
  `TextBlock` lays paragraphs out in lines; scripts, text from right to left, grapheme clusters and line breaks follow Unicode 16.0.
- `Darkraise.Css`, `Darkraise.Layout` and `Darkraise.Scripting`: the parts of the web renderer that stand alone, namely style
  sheets with selectors and the cascade, the layout of styled documents, and a JavaScript engine with limits.
- Pages and books from right to left. `Darkraise.Layout` follows `dir`, `direction` and `unicode-bidi` as Chrome does, for lines of
  mixed text (UAX #9), blocks, floats, lists, tables, flex, grid, positioned boxes and form fields, and `Darkraise.Css` knows the
  logical properties by direction. Arabic letters join across elements, and selection, search and the pointer follow what is shown.
  - The Win32UI `WebView` and `BookRenderer` draw such text, each through its own text engine.
  - `IBook.IsRightToLeft` turns the order of a book's pages, with `recto`, `verso` and `@page :left`. FictionBook, KFX and Word
    files hand on their directions; `WordTable.IsRightToLeft` is new.
  - `PdfWriter.IsRightToLeft` says so in a PDF file. Text from right to left that `PdfWriter` and `BookPdf` write can be found and
    copied, letters with marks and ligatures included, and `PdfPage.GetText` reads the files Chrome writes in the order of the text.
  - For hosts with a text engine of their own: `TextRunContext`, with overloads of `ITextMeasurer` that take it and by default leave
    it out, `RunPlaces`, `ImageItem.GetAltRuns`, and `ComposedGlyph` for `FontSubsetter.Create`.
  - Not there yet: scrolling to the left, and arrow keys that go the way they point. The READMEs of `Layout` and `Web` list the rest.
- Vertical text, as in Japanese and Chinese books. `Darkraise.Layout` follows `writing-mode` (`vertical-rl` and `vertical-lr`, with
  their older names) and `text-orientation` as Chrome does, for lines, blocks, floats, lists, pictures, positioned boxes, and
  vertical cells and items in horizontal tables, flex boxes and grids. Selection, search and the pointer follow the lines.
  - `BookRenderer` parts a vertical book into pages from right to left or from left to right, with the vertical forms and metrics
    of the fonts. `BookPdf` writes such lines so that they can be found and copied as they are read.
  - Flex boxes, grids, tables and form fields inside vertical text stay horizontal, and so does the whole page in the Win32UI
    `WebView` and wherever else a host measures text with an engine of its own; the report of the page names each.
  - Not there yet: emphasis marks, `text-combine-upright`, `sideways-rl` and `sideways-lr`, and scrolling to the left.
- Ruby (`ruby`, `rt`, `ruby-align`, `ruby-position`): readings stand beside their bases in horizontal and vertical lines, as in
  Chrome. `text-align: justify` spreads Chinese and Japanese text between its letters, and in books and pages that use
  `UnicodeLineBreaker` a line may start with a small kana or a prolonged sound mark.
- `Darkraise.Models`: glTF 2.0, GLB, OBJ and binary FBX files read as plain data, and a software renderer that draws them. README
  `src/Darkraise/Models/README.md`.
- `Darkraise.Assets`: `AssetCatalog` lists a folder of game assets and finds files in it; thumbnails, the export of images, sprites and
  models, and the `.meta` files of Unity projects. README `src/Darkraise/Assets/README.md`.
- `Darkraise.Graphics`: a portable vector canvas on `PixelBuffer`. `Canvas` fills and strokes paths and draws pictures with
  exact area coverage (FreeType 2.15.0's, bit for bit), clips, the 16 blend modes of PDF, masks, and isolated and knockout
  groups; `Stroke` has caps, joins, dashes and hairlines; paints are solid, linear, radial, conic, pictures with four tile
  modes, and triangle, Coons and tensor-product meshes. `GraphicsPath.Combine` gives the union, intersection, difference
  or exclusion of two shapes. Bands of a picture equal the whole, and `GraphicsLimits` bounds what a drawing costs. Fuzz
  target `graphics-canvas`; README `src/Darkraise/Graphics/README.md`.
- `Darkraise.Graphics.Text`: `GlyphPainter` draws a font's glyphs or a shaped `GlyphRun` on a `Canvas`, unhinted, at any size
  and any place between pixels, with colour glyphs (`COLR` versions 0 and 1) and bitmap strikes (`sbix`, `CBDT`, and `EBDT`
  in a font without outlines); `GlyphStyle` makes them bold or slanted and picks a palette. Fuzz target `graphics-glyphs`.
- `Darkraise.Graphics.Svg`: `SvgRasterizer` draws SVG on any system, with text, filters, masks, patterns and markers, from
  resvg 0.45.1. It reads nothing outside the document, and `SvgLimits` bounds what one costs. Asset previews, the PNG export
  and web pages use it when the host names no rasterizer; the Win32UI `WebView` keeps Direct2D and falls back to it.
  `SvgDocument` reads documents that declare entities of their own. Fuzz target `svg-draw`.
- `Darkraise.Pdf`: `PdfDocument` opens PDF files on any system, damaged and encrypted ones too (RC4 and AES, revisions 2 to
  6), and gives their pages with their boxes and rotation. It opens what PDFium opens; `PdfLimits` bounds what a file costs.
  `PdfPage.GetText` gives a page's text as PDFium does, each character with its place, and the words, lines and blocks in the
  order they are read; `GetOutline` and `GetAttachments` give the bookmarks and the files a document carries. `PdfPage.Render` draws
  a page as a picture or on a `Canvas`, as PDFium does. Fuzz targets `pdf-read` and `pdf-draw`; README
  `src/Darkraise/Pdf/README.md`.
- `Darkraise.Pdf.Writing`: `PdfWriter` writes PDF files to any stream: drawings, text with embedded fonts, pictures, links, bookmarks,
  attachments and encryption. `PdfWriter.Append` adds to a file and keeps its signatures valid; pages can be moved, turned, taken out
  and copied from other documents.
- `Darkraise.Pdf.Forms`, `.Annotations` and `.Signatures`: `PdfDocument.GetForm` lists the fields of a form, and `PdfWriter` fills
  them in or makes them a part of the pages. `PdfPage.GetAnnotations` lists the notes, marks and links of a page, and
  `PdfPageWriter.AddAnnotation` adds them. `PdfSignature.Check` tells what a signature covers, what was changed after it and
  whether its certificate is trusted; `PdfWriterOptions.Signing` signs a file.
- `Darkraise.Imaging.Text.Portable`: text layers without an operating system. `EngineOptions.UsePortableText()` sets a text
  backend and a font list that lay out and draw paragraphs, runs, right-to-left text, colour emoji and fallback fonts with
  the framework's own shaper and canvas, by the rules of the DirectWrite backend. A run's own colour is honoured; tracking
  and baseline shifts are not.
- `Darkraise.Text.Fonts.Subsetting`: `FontSubsetter.Create` makes a font of a document's glyphs for embedding in PDF, from
  every outline format the font reader takes and at any place on a variable font's axes. Fuzz target `font-subset`.
- `Darkraise.Text.FontCollections`: `FontCollection` finds fonts by family and style, and for the characters of a text, in
  files, folders, bytes or the system's font folders. README `src/Darkraise/Text/FontCollections/README.md`.
- `HeicCodec.Encode` and `HeicEncoderOptions` (`Darkraise.Imaging.Codecs.Heic`): HEIC stills through an HEVC intra
  encoder ported from Kvazaar 2.3.1, whose slices it writes byte for byte on `conformance/heic-encode`. It takes 8- and
  16-bit gray, RGB and RGBA and codes 4:2:0 or, for gray, 4:0:0 at 8 or 10 bits, with alpha as an auxiliary image,
  ICC, EXIF, XMP and the orientation; a picture no HEVC level holds becomes a grid of tiles and an odd side is cut by a
  clean aperture. `HeicCodec.Capabilities` now holds `Encode`, so the default registry encodes `heic`, and `heic` is a
  serving output. Fuzz target `heic-encode`.
- `Jpeg2000Codec` (`Darkraise.Imaging.Codecs.Jpeg2000`, in the default registry): a portable JPEG 2000 codec, a port of
  OpenJPEG 2.5.4. It decodes JP2 files and bare codestreams, HTJ2K included, with OpenJPEG's samples on
  `conformance/jpeg2000`; `TargetSize` decodes a stored smaller resolution and `Region` only the tiles and code-blocks
  it needs. It encodes 8- and 16-bit gray and RGB, with or without alpha, losslessly or to compression ratios or
  decibels per quality layer (`Jpeg2000EncoderOptions`), and carries ICC, EXIF and XMP in a JP2 file. Fuzz target
  `jpeg2000-decode`.
- `JpegXlCodec` encodes: stills and animations, lossy at a visual distance (the default, distance 1) or lossless, at
  efforts 3 to 7 with cjxl 0.11.2's choices, from 8- and 16-bit gray and RGB, with or without alpha, carrying ICC, EXIF
  and XMP (`JpegXlEncoderOptions`). `JpegXlCodec.TryRecompressJpeg` stores a JPEG in a smaller JPEG XL file from which
  `TryReconstructJpeg` gives it back byte for byte. `Encode` no longer throws `NotSupportedException`. A host's own
  JPEG XL encoder must now be added above `CodecPriority.Default`, because at the default priority `JpegXlCodec` comes
  first. Serving refuses a `jxl` output of `JpegXlCodec`, whose memory is not measured, and takes such a host encoder.
  Fuzz target `jxl-encode`.
- `Darkraise.Remote`, a client for remote hosts over SSH 2, with no package and no native import: shells, commands,
  subsystems, tunnels, SFTP with resumed transfers and whole trees, port forwards, jump hosts, forwarded agents and a
  connection that comes back after a loss; `known_hosts`, `ssh_config`, certificates, security keys, OpenSSH's and
  PuTTY's key files; and terminals over Telnet and raw TCP. `SshAlgorithms.Legacy` reaches old servers, by the
  application's own choice alone. `samples/Darkraise.Remote.Sample` is a program over it
  ([README](src/Darkraise/Remote/README.md)).
- `Darkraise.Win32UI.Remote`, the Windows half of the Remote module: `SerialTerminal`
  opens a serial port as an `ITerminalChannel`, with breaks, the lines DTR and RTS, and a loss that shows when the
  adapter is pulled out; `PageantConnector` lets an SSH login use the keys of PuTTY's agent, by its named pipe or its
  window; and `WindowsSecretStore` keeps passwords and passphrases in the user's Credential Manager, behind the new
  `Darkraise.Remote.IRemoteSecretStore` (`src/Darkraise.Win32UI/README.md`, "Serial ports", "Pageant" and "Secret
  storage").
- `CrashLog` (`Darkraise.Logging`): an exception that nobody catches, on any thread, is written to a file and the process ends with exit
  code -1 on Windows, without the error window of Windows. `CrashLog.Install` is the first line of a console program's `Main`.
- `WebView` (`Darkraise.Win32UI.Controls.Web`) and `WebPage` (`Darkraise.Web`): local HTML pages with CSS and JavaScript,
  rendered and scripted by the framework itself, without the network (`src/Darkraise/Web/README.md`). Pages have blobs and
  files, `FormData`, `confirm`, `prompt`, `print`, `open`, text selection for scripts, floats, small capitals and container
  queries. `IWebHost.SaveFile` asks the user where to save a file a page offers, `ShowConfirm` and `ShowPrompt` ask a
  page's questions, and the default bodies refuse.
- `TiffCodec` (`Darkraise.Imaging.Codecs.Tiff`, in the default registry): a portable TIFF and BigTIFF codec. It decodes
  strips and tiles, chunky and planar pages and every page of the main chain (`DecodeFrames`); the compressions None,
  PackBits, LZW, Deflate, CCITT Modified Huffman, Group 3 and Group 4 (ported from libtiff 4.7.1) and JPEG; predictors
  2 and 3; gray, palette, RGB, CMYK, YCbCr, CIELab and ICCLab samples of 1 to 32 bits, unsigned, signed or float, with
  libtiff's pixels on `conformance/tiff`. It encodes one page in None, PackBits, LZW or Deflate from 8- and 16-bit gray
  and RGB, with or without alpha, carrying ICC, XMP, IPTC and EXIF. `TiffCompression.PackBits` is new. Fuzz targets
  `tiff-decode` and `ccitt-fax`.
- `Jbig2Codec` (`Darkraise.Imaging.Codecs.Jbig2`, in the default registry): a portable JBIG2 decoder, every page of a
  sequential or random-access file as `Gray8`. It covers every bitmap coding of ITU-T T.88 but those its
  amendments add: generic, refinement, symbol, text, pattern and halftone regions, arithmetic, Huffman and MMR, stripes,
  unknown lengths and every combination operator. The procedures are ported from PDFium, whose pixels it gives on
  `conformance/jbig2` and the nightly `conformance/jbig2-full`, but for refined symbol instances in Huffman-coded text
  regions, where it follows T.88, poppler and the source bitmaps. Fuzzed as `jbig2-decode`, benchmarked by the `jbig2.*`
  rows and checked under NativeAOT (`src/Darkraise/Imaging/README.md` § JBIG2). `ImageServer` measures its memory and
  serves scans of 1,200 dpi within the default budget.
- `RawDecoder` reads the camera makers' own raw formats besides DNG: Canon CR2, CR3 and CRW, Nikon NEF and NRW, Sony ARW and
  SR2, Fujifilm RAF, Olympus and OM System ORF, Panasonic and Leica RW2 and RWL, Pentax PEF, Samsung SRW, GoPro GPR, Phase
  One IIQ, Hasselblad 3FR and FFF, Kodak KDC and DCR, Leaf MOS, Minolta MRW, Epson ERF and Sigma X3F, known by their content
  and with LibRaw 0.22.1's samples bit for bit (`src/Darkraise/Imaging/README.md` § The makers' formats, with what is
  refused). An engine without `EngineOptions.RawDecoder` now opens them, and `AssetCatalog` gives their size and preview.
  The files in `Formats/Raw/LibRaw` (CR3, compressed RAF, Panasonic since 2017 and three more) are ported from LibRaw under
  CDDL-1.0, the others from dcraw 9.28, GoPro's gpr (MIT) and x3f (BSD 3-clause); `THIRD-PARTY-NOTICES.md` holds the
  licences. Nine fuzz targets, `raw-canon` to `raw-x3f`.
- `RawDecoder` (`Darkraise.Imaging.Formats.Raw`): camera raw decoding without a native library, for DNG 1.7.1.0 and
  earlier. It reads every compression of the format (none, lossless JPEG, Deflate, lossy JPEG, JPEG XL), integers of 8 to 32
  bits and floats of 16, 24 and 32, applies the level tags and all three opcode lists, demosaics Bayer sensors by AHD
  and X-Trans sensors in three passes (ported from dcraw 9.28), and gives linear camera-space rows with the camera's
  colour facts; `DecodePreview` draws the preview a camera stored. Without `EngineOptions.RawDecoder` an engine now opens a
  DNG with it, and refuses a camera raw without a reader by name from its header, still with `CodecUnavailableException`.
  `AssetCatalog` lists camera raws as images, with the size and the preview of one it reads; thumbnails cached before are drawn
  once more. Fuzz targets `raw-dng` and `raw-lossless-jpeg`.
- `Control.BindTokens(apply)`: runs `apply` with the active tokens now and again after each theme change, once the control
  and everything in it have taken the change up, so a padding, margin, gap, width or height a view reads from the tokens
  follows a live density change. The window still lays out once. A window, a popover and a `NotificationBanner` are
  refused: bind a control inside them.
- `CommitGraph.Focus()`: gives the graph the keyboard, as `ListBox.Focus()` does.
- `Resizable.SeedLeftPreferredWidth` (protected): a subclass resolves its preferred width from its own extent inside
  `PerformLayout`, without asking the host for another layout.
- `CommitGraph`: in a list too narrow for the author column the subject takes the width the column leaves.
- `Badge`: a pill arranged narrower than its content ends its text with an ellipsis instead of painting past itself.
- `CommitGraphRow.IsStash`: a stash row, drawn with a hollow square node and a muted subject.
- `CommitGraph.RevealMargin`: the rows kept visible beyond a row revealed by code or a navigation key; a row selected with
  the pointer is revealed without them. Default 0.
- `Resizable.SetMinPixels`: changes one pane's pixel floor after `AddPanel`, keeping the declared or dragged split.
- `StashInfo.Commit` (`Darkraise.Git.Listing`): the stash's own commit as the history reads it, its parents included.
- `WindowHandle`: `Activate`, `Minimize`, `MinimizeNoActivate`, `Maximize`, `Restore`, `RestoreNoActivate` and
  `MoveResize` have overloads that take a `CancellationToken`. They post the request instead of waiting on the
  window's thread, so a window that hangs cannot hold the caller, and return a `WindowActionResult`: `Done`,
  `NotReached` (the window answers but stays otherwise, such as one that keeps its own size, or Windows keeps another
  one in the foreground), `NotResponding` or `Refused` (the window is gone, or elevated where this process is not). The
  existing members keep waiting as before.
- `ConsoleProgram.RunAsync` (`Darkraise.Win32UI.Automation.Process`): runs a console program without a window and
  outside the caller's job, and returns a `ConsoleOutput` with its exit code and what it wrote to both outputs, as
  bytes. The program inherits no handle but its standard ones. A time limit or a cancellation ends that program and
  nothing it started, and a program left running with the output open delays the result by half a second at most.
  An overload takes `ConsoleLimits` instead of the time limit: `Timeout`, `MaxOutputBytes`, which ends a program that
  writes more to both outputs together with an `IOException`, and `EndStarted`, which ends what the program started
  with it on each of these ways out and when the calling process dies; what a program that ends by itself has started
  runs on.
- `Clipboard.TryGetText(out text)`: reads the clipboard text and says whether it could be read. Null is a clipboard
  without text; false is one that another process kept locked, or text its owner did not deliver, which
  `Clipboard.Text` answers with the same empty string. `Clipboard.SequenceNumber`: Windows' count of clipboard
  changes, which tells whether another program wrote since.
- `ProcessOutput.StartError`: why `ProcessLauncher.RunCapture` could not start the process, as the `Win32Exception` with
  Windows' error code, and null for a process that ran, so a failed start no longer looks like the exit code -1. A start
  that failed before Windows was asked, as with an empty file name, has the code 87 (invalid parameter).
- `WindowInput.HoldsFocus(window)`: whether the window itself has its thread's keyboard focus, and not a control inside
  it. `SendText` and `SendKeys` return the window when no control inside it has the focus, which can mean that nothing
  takes the keys. In a Chromium, Electron or Qt app, which draws its own controls, it is the normal case after a click;
  a program that would treat that answer as a miss asks `HoldsFocus` first: true means the keys reach the app.
- `Button.ShowsChevron`: draws a small ▾ in the icon's colour, right of the icon when it sits above the label or the
  button is icon-only, otherwise after the label, for a button that opens a menu. It has no hit area of its own and
  widens the measured button by its width, so an icon-only button with it is no longer square. Default false.
- `Button.LabelFontWeight`: the label's weight; null (the default) keeps the bold label, 400 gives a regular one, and
  paint and measure both use it.
- `SelectionTint` (`Accent`, `Neutral`), with `ThemeManager.SelectionTint`, `ThemeManager.SetSelectionTint`,
  `ThemeState.SelectionTint`, `ApplicationConfiguration.SelectionTint` and an optional `selectionTint` argument of
  `ThemeManager.Initialize`: `Neutral` makes `SelectionFill` the surface foreground at alpha 48 (a step above the hover
  fill) instead of the accent at alpha 36. No other token changes, `SelectionFillFor` included. Accent is the default and
  older saved themes load as Accent.
- `DisabledPrimaryLook` (`Dimmed`, `Neutral`), with `ThemeManager.DisabledPrimaryLook`,
  `ThemeManager.SetDisabledPrimaryLook`, `ThemeState.DisabledPrimaryLook`, `ApplicationConfiguration.DisabledPrimaryLook`,
  `ThemeTokens.DisabledPrimaryLook` and an optional `disabledPrimaryLook` argument of `ThemeManager.Initialize`: `Neutral`
  paints a disabled Primary button as `Surface2` with a `BorderHover` outline and a `ForegroundMuted` label and icon at
  full opacity, instead of the accent at 45%, with the arrow cursor. No other variant or control changes. Dimmed is the
  default and older saved themes load as Dimmed.
- `ControlBorderContrast` (`Standard`, `High`), with `ThemeManager.ControlBorderContrast`,
  `ThemeManager.SetControlBorderContrast`, `ThemeState.ControlBorderContrast`,
  `ApplicationConfiguration.ControlBorderContrast` and an optional `controlBorderContrast` argument of
  `ThemeManager.Initialize`, and the tokens `ThemeTokens.ControlBorder` and `ControlBorderHover` (nullable in
  `SurfaceTokens`, for a surface that authors them). Under `High` the outline of an input control is at least 3:1, and
  at least 4:1 under the pointer, against the page, card, well and overlay surfaces: `TextBox` (`Textarea` with it),
  `AdornedInput`, `InputGroup`, `PasswordInput`, `NumberInput`, `ScrubField`, `HotkeyInput`, `TagsInput`, `DateInput`,
  `DatePicker`, `DateRangePicker`, `TimePicker`, `ComboBox`, `MultiSelect`, `CascadeSelect`, and an unchecked `CheckBox` or
  `RadioButton`. Under `Standard`, the default, the tokens equal `Border` and `BorderHover` and nothing looks different;
  older saved themes load as Standard.
- `Tooltip.ShowWhenDisabled` (default false): the tooltip also shows while its target is disabled, to say why. The target
  still gets no hover, press or click, and the tip goes when the target is enabled, hidden or removed. Such a target also
  starts and ends its hover at once when it is enabled or disabled under a resting pointer.
- `Banner.Arrangement` (`Centered`, `Spread`): `Spread` puts the icon and the message at the left edge and the action, at
  its measured width, at the right one. A message too long for the rest ends with an ellipsis and shows whole in a
  tooltip. Centered is the default.
- `ScrollViewer.WheelScrollsSideways` (default false): the plain wheel scrolls a viewer that only scrolls horizontally, as
  Shift and the wheel already did; at either end it goes on to the page around it.
- `ListBox.RowTooltipFor` (null by default): called with the hovered row and the pointer's x, in the coordinates of the
  row's `Bounds`, it returns the text of that row's tooltip, or null for none.
- `Avatar.IdentityColorFor(tokens, key)`: the colour an `Avatar` with `UseIdentityColor` and that `IdentityKey` paints its
  initials in, for a caller that paints the same person itself.
- `CommitGraph.AvatarLookFor` and `AvatarLook` (null by default): the author tile in the identity style of `Avatar`, one
  or two letters in the colour of the look's identity key over its tint. A picture from `AvatarSource` still wins.
- `CommitGraph.DateFormatter` (null by default): the text of the date column, for an age or another format. With
  `MeasureColumns` the column fits the wider of it and the default format; `InvalidateDecorations` asks for it again.
- `CommitGraph.DateTooltipFor` (null by default): the text of a tooltip over a row's date, opened after the ordinary dwell.
- `CommitGraph.BadgeIconFor` (null by default): the icon of a ref badge by its kind; a null result draws none, and the
  badge's width follows.
- `Icon.PathDataOf(kind)`: the path data an icon is drawn from, for a caller that checks whether two icons look the same.
- `MergePanes.PreviousConflictIcon` and `NextConflictIcon` (`ChevronUp` and `ChevronDown` by default): the icons of the
  two conflict navigation buttons.
- `WindowDialog.ShowTitleBar` (default true): false removes the caption strip with its close button, for a palette. The
  body starts at the top edge, the dialog measures shorter by the strip and nothing at its top drags the window; the
  title still names the window. After a change on an open dialog, `ResizeToContent` fits the window.
  - A `Window` whose `TitleBar` has `Visible` false keeps no strip and no caption area for it either.
- `WindowDialog.ScrollsContent` (default true): false arranges the content to a body capped by `MaxHeightFraction` instead
  of scrolling it as a whole, for content that keeps a tab strip in place and scrolls the rest.
- `Popover.FocusContent(control, focusVisible)`: moves the keyboard focus into an open popover, to one of its controls or to
  the popover itself, and keeps Tab inside until it closes, as a click in it does.
- `Popover.SyncContentSize()` is public: fits an open popover to content that changed its own size. One that would grow
  past the work area is placed against its trigger again, on the other side when only that one has room.
- `TypedCharResolver.AltGrTypes(virtualKey, shift)`: asks for the calling thread's keyboard layout.
- `TextBox.PlaceholderWhileFocused` (default false) is public: the placeholder stays while an empty field has the focus.
- `MenuImage.FromIconHandle(hIcon)`: a `CustomIconPainter` that draws a copy of a native icon in its own colours, for
  `MenuItem.CustomIcon`; null for a handle that is not a live icon. The icon may be destroyed right after the call, and
  the painter works in any number of windows and needs no disposal.
- `Resizable.LeftPreferredWidth` (DIP, null by default): a two-pane split gives its left pane this width at every
  layout, capped by `LeftPreferredMaxFraction` of the extent after the handle and by the pane's own bounds, and keeps
  it across resizes, a collapse of the pane and a reset, until a drag step, a nudge, a snap or a reset moves the pane;
  then it clears and the share holds as before. Setting it never raises `LeftFractionCommitted`; splits of three or more
  panes ignore it.
  - The width also keeps the right pane within its own `minPixels` floor and `maxPixels` ceiling, as a drag does.
- `Resizable.LeftPreferredMaxFraction` (0..1, default 1): the largest share of the extent after the handle that
  `LeftPreferredWidth` may take.
- `Resizable.LeftRequestedFraction` (read-only, 0..1): the first pane's share as declared, set or moved by the user,
  without what the panes' pixel bounds or a collapse make of it. It is the one to store: `LeftFraction` reads the live
  split, which a narrow window's `minPixels` raises, so a host that stored it opened with a wider pane. A drag or key that
  a bound keeps from moving the pane leaves it. In a split of more than two panes moving another handle can change it
  too. While `LeftPreferredWidth` applies, it is the share that width gives.
- `Control.TakesTextInput` (virtual, default `CapturesNativeInput`): whether the user types into the control. A press on
  one that returns true activates a window styled `WS_EX_NOACTIVATE`, which a press on any other control leaves inactive.
  A read-only `TextBox` or `CodeDisplay` still returns true, for copying; a read-only `ComboBox` does not.
  A control of your own that keeps the characters `OnChar` brings should return true.
- `LogView`: PageUp and PageDown move the selection by the rows in view, as in `TreeView` and `DataGrid`.
- `TreeView.ShowsTrimmedTooltips` (default false): the pointer resting on a node whose label is trimmed shows one shared
  tooltip with the node's `Tooltip`, or else its `Text`; it hides when the pointer leaves the node or the tree scrolls.
- `TreeNode.Tooltip`: the tip `ShowsTrimmedTooltips` shows for the node; null shows its `Text`.
- `TreeNode.IsTextTrimmed`: whether the last paint trimmed the node's label. The tree's own paint sets it each paint; a
  `PaintContent` hook that trims its own text sets it itself.

- Font files (`Darkraise.Text.Fonts`): `FontFile.Read` and `ReadAsync` read TrueType, OpenType (CFF and CFF2), Type1
  (PFA, PFB and as PDF embeds it), bare CFF, WOFF and WOFF2 fonts and their collections into `FontFace`s with names,
  style, metrics, character maps, glyph names, tables and outlines sent to an `IGlyphOutlineSink`;
  `FontFace.CreateInstance` gives a variable font at a location, and `FontFile.ReadInfoAsync` describes a font without
  loading it, all under `FontLimits`. Checked against fontTools and FreeType by the `conformance/fonts` corpus, fuzzed as
  `font-sfnt`, `font-woff2` and `font-charstrings`, and checked under NativeAOT (`src/Darkraise/Text/Fonts/README.md`).
- Image metadata (`Darkraise.Imaging.Metadata`): `MetadataReader.Read` reads EXIF, XMP, IPTC-IIM and ICC from
  JPEG, PNG, WebP, GIF, TIFF and the TIFF-based raws, HEIF, AVIF, JPEG XL, CR3 and RAF into a `MetadataSet` with
  MWG-reconciled `MetadataProperties`, leniently under `MetadataLimits`; `MetadataWriter.Rewrite` applies a
  `MetadataEdit` (raw and typed edits) in place without decoding pixels; `MetadataFilter.Apply` keeps a
  `MetadataScope`. `MetadataPolicy` gains `StripLocation` and `CopyrightOnly`, offered by the editor's Export As
  dialog, and opening a file whose metadata does not parse reports `ImportWarningKind.MetadataUnreadable`. Checked
  against ExifTool, libheif, libavif and libjxl by the `conformance/metadata` and `conformance/metadata-rewrite`
  corpora, fuzzed as `metadata-read`, `metadata-rewrite`, `xmp` and `jxl-header`, and checked under NativeAOT
  (`src/Darkraise/Imaging/README.md` § Metadata).
- Resampling (`Darkraise.Imaging.Resampling`): `Resampler` resizes a `PixelBuffer` and `ResamplingSink` the rows a
  decode streams, with the same bytes, under `ResampleOptions` (`Filter`, default `Lanczos3`; `LinearLight`;
  `SourceRegion`): `Nearest`, `Box`, `Bilinear`, `Bicubic`, `Mitchell` and `Lanczos3` over every interleaved gray, RGB,
  CMYK and Lab format, premultiplied, with scalar, 128-bit and 256-bit passes. Checked against `stb_image_resize2.h`
  by the `conformance/resample` corpus, benchmarked by the `resample.*` rows and checked under NativeAOT
  (`src/Darkraise/Imaging/README.md` § Resampling).
- Colour management (`Darkraise.Imaging.Color`): `ColorProfile.Read` reads ICC v2 and v4 gray, RGB, CMYK, Lab and
  XYZ profiles, matrix and lookup-table alike, under `ColorProfileLimits`; `ColorTransform.Create` converts between
  any two at four rendering intents with black point compensation, as Little CMS 2.19.1 does;
  `ColorConvertingSink`, `DecodeToProfile` (`CodecRegistryColorExtensions`) and `ColorConverter.Convert` apply it only
  when asked and report a `ColorConversionOutcome`; `ColorProfile.ToIcc()` writes the built-ins and the new built-in
  `ColorProfile.LabD50`. Checked against Little CMS by the `conformance/icc` corpus, fuzzed as `icc-profile`,
  benchmarked by the `colour.*` rows and checked under NativeAOT (`src/Darkraise/Imaging/README.md` § Colour
  management). The editor's `ColorEngine` now parses through `ColorProfile.Read`, opening a file whose profile
  cannot be a working profile converts it to sRGB with a warning, and an export embeds the document's profile.

- `ImageInspector` (`Darkraise.Win32UI.Controls`, `View.ImageInspector()`): a canvas that shows one image for
  inspection. The wheel zooms about the pointer and a drag pans; `+` and `-` step from 6.25% to 6400%, `0` fits and
  `1` shows actual size. It draws over a checkerboard or a solid backdrop, shows all channels or one of red, green,
  blue and alpha as grey, draws a pixel grid from 800%, and names the pixel under the pointer with its colour in a
  readout strip. `SetFrames` plays an animation by each frame's delay; Space pauses and `.` and `,` step a frame. The
  host supplies the toolbar.

- DDS decode in the portable `DdsCodec` (`CodecRegistry.CreateDefault()`): BC1 to BC7, the common uncompressed DXGI
  formats and legacy bit-mask layouts, with every mip level, cube face, array item and volume slice a frame at its own
  size; `DdsCodec.Describe` lists them as `DdsSubImage`s, and `DecodeRequest.TargetSize` picks the smallest covering
  mip. Checked against Pillow by the `conformance/dds` and `dds-rounding` corpora and fuzzed as `dds-decode`
  (`src/Darkraise/Imaging/README.md` § DDS).
- `DdsCodec` encodes too (`DdsEncoderOptions`): BC1, BC3, BC4, BC5, BC7 and 8-bit colour, with mip levels, texture arrays and cube
  maps. `DdsEncoder` does so without a registry and gives the blocks of one surface without a header.
- Win32UI frame timings: `FrameTimings` and `Window.FrameTimed` report layout, record, paint and present time per
  painted frame while the event has a subscriber; `MotionSettings.Override` replaces the system's animation setting
  for the process.
- REST client: `RestRequest.SafeToRetry` and `RestRequestBuilder.WithSafeToRetry` mark a request a retry policy may
  replay whatever its method; `RestClientOptions.MaxResponseBytes` (default 64 MiB) caps the body `ExecuteAsync`
  buffers; `RestClientOptions.PooledConnectionLifetime` (default two minutes) bounds how long a pooled connection
  is reused; `RestClientOptions.UseCookies` (default true) set to false keeps no cookie, for a client whose calls are
  made for several users. `RestClient.OpenResponseAsync` opens a response whose body is read as it arrives.
- Server-sent events (`Darkraise.Net.Sse`): `SseReader.ReadAsync` reads a byte stream as `ServerSentEvent`s by the
  WHATWG rules, with a bound on each line (1 MiB) and on the data of an event (eight times that), and
  `ReadServerSentEventsAsync` does so for a response opened with `RestClient.OpenResponseAsync`.
- `JsonRpcConnection` (`Darkraise.Net.JsonRpc`): a JSON-RPC 2.0 peer over two streams, for requests and notifications
  both ways, with a message on each line or behind a `Content-Length` header (`JsonRpcFraming`), a bound on the size of a
  message (64 MiB) and `CancelIncomingRequest`. A handler refuses a request with a `JsonRpcException`. Batches are not
  supported.
- `McpServer` (`Darkraise.Net.Mcp`): a Model Context Protocol server that offers tools (`McpTool`) to one client, over a
  pair of streams with `RunAsync` or as a program with `RunStdioAsync`, with progress and cancellation of a call. It
  serves the revisions 2024-11-05 to 2025-11-25 by their handshake, and 2026-07-28 without one.
  These three are new since v1.0.1; what has changed in them since they were first in the tree stands under "Changed".
- Text and documents: `TextEncryptor.DecryptUnauthenticated` and `TextEncryptor.MigrateUnauthenticated` (both
  obsolete) read and re-encrypt a value in the old AES-CBC format; `HtmlNodeType.Attribute`; the `options` parameter
  of the three `EpubReader.Read` overloads; `ZipArchiveExt.CreateEntry(archive, file, data, level)`.
- `PauseToken.WaitForResumeAsync(CancellationToken)`: waits for the resume and is cancelled, with that token, when the
  token is cancelled first; a cancelled token returns a cancelled task at once.
- Job storage in PostgreSQL (`Darkraise.Jobs.Storage.Database`, experimental `DRDATA001`): `DatabaseJobStorage`, an
  `IJobStorage` on the data module's public API, registered with `JobsBuilder.UseDatabaseStorage(configureDatabase,
  configureStorage)`, with `DatabaseJobStorageOptions` (`TablePrefix`, `Schema`, `AutoCreateTables`),
  `JobStorageContext` and `DatabaseJobStorage.EnsureCreatedAsync`. Several servers share one database: a job is
  claimed, renewed, requeued and a recurring job advanced by one conditional statement each, under the JIT and
  NativeAOT. Retries are on by default and the database's default isolation level must be READ COMMITTED. The three
  tables' shape is frozen until the data module has migrations, and the store refuses the tables of
  `Darkraise.Jobs.EFCore`, which share its default names (`src/Darkraise/Jobs/Storage/Database/README.md`).
- Jobs reliability (`Darkraise.Jobs`): `IJobStorage.RenewClaimAsync`, `RequeueAbandonedJobsAsync` and
  `TryAdvanceRecurringJobAsync`, and `IJobCancellationSignal.Unregister(string, CancellationTokenSource)`, all default
  interface methods, so an existing store or signal keeps compiling and behaves as before; a store decorator forwards
  them. `JobsOptions.ShutdownTimeout` (default 30 seconds; `Timeout.InfiniteTimeSpan` waits without a bound).
  `JobStorageCorruptedException` (`FilePath`, `PreservedCopyPath`), thrown when a store file and its backup are both
  unreadable. `FileJobStorage(FileStorageOptions?, ISimpleLogger?)`, whose logger receives a warning for each restored
  or unreadable file; the file storage `AddJobs()` registers gets the logger `Jobs.Storage` when an
  `ISimpleLoggerFactory` is registered.

- GIF decode in the portable `GifCodec` (`CodecRegistry.CreateDefault()`): every frame composited with its disposal
  and transparency as `Rgba8` at the canvas size, the loop count and frame delays, the first XMP and ICC blocks, and
  the warnings `gif.truncated`, `gif.unknown-block` and `gif.corrupt-frame-data`, checked against libnsgif by the
  `conformance/gif` corpus and fuzzed as `gif-decode`. Encoding gains `GifEncoderOptions.Quantizer` (`MedianCut` or
  `Wu`), `MaxColors`, `LoopCount`, `Palette` (`Local` or `Global`), `Rgba8` frames, XMP and ICC metadata, and frames
  after the first cropped to the region that changed (`src/Darkraise/Imaging/README.md` § GIF).
- `WebPCodec` (`Darkraise.Imaging.Codecs.WebP`), a portable WebP codec in `CodecRegistry.CreateDefault()`, ported
  from libwebp 1.6.0 with no native code: decode of lossy (VP8, with ALPH alpha), lossless (VP8L) and animated files,
  every frame composited as `Rgba8` at the canvas size and equal to libwebp's RGBA on the `conformance/webp` and
  `webp-suite` corpora, with the loop count and delays as stored, ICC, EXIF and XMP, and the warnings `webp.truncated`
  and `webp.corrupt-frame-data`; encode of lossy, lossy-with-alpha and lossless stills and of animations, byte-identical
  to libwebp 1.6.0 on the `conformance/webp-encode` corpus, through `WebPEncoderOptions` (`Lossless`, `Quality`,
  `Effort`, `Exact`, `LoopCount`, `MaxKeyframeDistance`) with ICC, EXIF and XMP. Fuzzed as `webp-decode`, benchmarked by
  the `webp.*` rows and checked under NativeAOT (`src/Darkraise/Imaging/README.md` § WebP).
- Five portable codecs in `CodecRegistry.CreateDefault()`: `IcoCodec` and `CurCodec` (bitmap and PNG entries, every
  image a frame, best first; `IconDirectory` lists the entries with their sizes, hotspots and frames), `TgaCodec`
  (types 1, 2, 3, 9, 10 and 11, detected by extension), `PnmCodec` (PBM, PGM, PPM, PAM and PFM) and `QoiCodec` (a
  port of `qoi.h`), each decoding damaged files with a warning and encoding through its options record
  (`IcoEncoderOptions`, `CurEncoderOptions`, `TgaEncoderOptions`, `PnmEncoderOptions`, `QoiEncoderOptions`). Checked
  against libnsbmp, stb_image, Netpbm and `qoi.h` by the conformance corpora, fuzzed as `ico-decode`, `tga-decode`,
  `pnm-decode` and `qoi-decode`, benchmarked by the `tga.*`, `pnm.*` and `qoi.*` rows and checked under NativeAOT
  (`src/Darkraise/Imaging/README.md` § ICO and CUR, TGA, PNM, QOI).
- BMP encoding: `BmpCodec` writes one `Bgra8` or `Rgba8` frame at the depth `BmpEncoderOptions.Depth` names
  (`Indexed1` to `Argb32`), with `Rle` for the 4 and 8-bit depths and the frame's ICC profile.
- BMP decoding of OS/2 2.x headers (16 to 64 bytes) and 52 and 56-byte headers, 2-bit images, OS/2 RLE24,
  `BI_ALPHABITFIELDS`, any contiguous masks, and `BI_PNG` and `BI_JPEG` payloads; `ImageInfo.IccProfile` reports the
  profile a 124-byte header embeds. Fuzzed as `bmp-decode` and benchmarked by the `bmp.*` rows.
- `PaletteQuantizer` and `PaletteDither` (`Darkraise.Imaging.Codecs`): the quantizer and dither choices every
  palette-writing encoder shares (GIF, BMP, ICO, CUR and TGA).
- `GitDiff.ReadCommitPageAsync` and `ReadRangePageAsync` (`Darkraise.Git.Diff`): read the diffs of a list of changes, or
  of the whole commit or range, until a `DiffPageBudget` (lines and bytes over all files) is reached, and stop git
  there. `DiffPage` holds whole files in the order read, always at least one when there is one, and says whether the list
  is `Complete`; the host passes the changes left over for the next page.
- `GitDiff.WriteCommitFilePatchAsync` and `WriteWorkTreePatchAsync`: copy the patch git prints for one file to a stream,
  unparsed and uncapped.
- `GitRunCompleted.StopReason` (`GitRunStopReason`): tells a run its consumer stopped (`Budget`) from a cancelled one.
- `GitBlame.StreamAsync`: yields each `BlameBlock` as `git blame --incremental` finds it, the blocks of one commit
  sharing one `BlameCommit`. The run takes a scheduler slot at the caller's priority and never waits for the reader:
  blocks the reader has not taken yet wait in memory.
- `DiffView.TooLargeAction`, `TooLargeText`, `OpenExternallyText`, `BusyText` and `OpenExternally`: a too-large diff can
  offer a host action, busy until its task ends, in place of "Show anyway". `LayoutFailedText` shows when a diff cannot
  be laid out, and `LayoutChanged` reports each finished or failed layout.
- `CodeDisplay.EditApplied`: raised once per undo unit (an edit, a multi-caret edit, a batch, an undo, a redo) with all of
  its changes. `CodeDisplay.ReplaceLinesBatch` replaces several line ranges (`LineReplacement`) as one undo step.
- `ContainerControl.ReplaceChildren`: makes the children exactly the given sequence with one layout, keeping the controls
  that stay.
- `Control.BatchHostLayouts` is public: the host layouts requested while its body runs are held back, and each distinct
  host is laid out once, in request order, when the outermost batch ends, also when the body throws.

- `GitIgnoreCheck.Create` (`Darkraise.Git.Watching`): answers, per work-tree-relative path, whether events under it may
  be dropped, through one `git check-ignore` run per batch that takes no scheduler slot.
  `RepositoryWatcherOptions.IgnoreCheck` takes it: the watcher then drops events under ignored paths through a verdict
  cache, cleared by `.gitignore`, `info/exclude`, config and index changes, overflows, restarts and
  `RepositoryWatcher.ClearIgnoreCache()`. Null by default, which keeps today's filter.
- `WriteSuppression`, returned by `RepositoryWatcher.SuppressDuringWrite()`: `Observed` holds every change kind the
  watcher heard while it was held, an overflow included, and `IsWorkTreeObserved` says whether the work tree had a live
  watcher throughout. With `RepositoryWatcherOptions.ReportFullAfterWrite = false` the write's end reports nothing and
  the host refreshes what `Observed` names; the default `true` keeps the one `Full` change.
- `RepositoryWatcher.SuppressDuringWrite(bool touchesWorkTree)`: with `false` (a fetch, say) a work-tree change heard
  while the write is held is still in `Observed` but is not taken for the write's late echo, so an outside work-tree
  edit inside the grace window after it is reported. `SuppressDuringWrite()` is `SuppressDuringWrite(true)`.
- `RepositoryWatcher.PollingPaused`: a polling watcher captures nothing while it is true; setting it false re-arms the
  poll timer so the next poll runs at once on the timer thread.
- `GitWriteQueue.IsIdle`: false while an operation runs or waits for its turn.
- `StatusOptions.UntrackedLimit` and `StatusSnapshot.IsUntrackedTruncated`: `GitStatus.ReadAsync` streams git's output
  and stops git after the limit-th untracked entry; tracked, renamed and unmerged entries are never capped.
  `GitStatus.HasChangesAsync` stops git at its first entry.
- `PathspecArguments.BuildAllExcept` and `GitStaging.StageAllExceptAsync`: `git add --all` from the top of the work
  tree, except literal paths such as conflicted ones, through stdin.
- `BranchListingOptions` with `IncludeTracking = false` for `GitListing.BranchesAsync` (no ahead and behind counts;
  `UpstreamGone` from the listing), `GitListing.TrackingAsync` for the named branches and
  `GitListing.HeadTrackingAsync` for the checked-out branch, returning `BranchTracking`.

- `ViewBase.Cleanup()`: releases a view, running `OnCleanup` the first time only, so a host that composes views by
  hand and a `NavigationHost` can both call it. `ViewBase.OnCleanup` is now `protected internal`, so a view in
  another assembly overrides it (`protected override`) to unsubscribe from its view model.
- `IGitProcessLauncher` and `GitLaunchedProcess` (`Darkraise.Git.Execution`): a containment that can start git
  already inside it hands the runner the process and its three redirected streams, and the runner then never calls
  `Contain`. `WindowsJobContainment` implements it: git starts suspended inside its Job Object
  (`PROC_THREAD_ATTRIBUTE_JOB_LIST`) and inherits only its own pipe ends, so nothing git starts can run outside the
  job. Without .NET's process-start lock it falls back to starting and then assigning.
- `Darkraise.Git` engine (namespaces `Darkraise.Git.Execution`, `.Layout`, `.Refs`, `.Log`, `.Graph`): `GitRunner`
  runs git with an argument list, a fixed environment, raw stdout and a process-tree kill on cancel; a host adds
  containment through `GitRunnerOptions.Containment`, and `Darkraise.Win32UI.Git.WindowsJobContainment` supplies a
  kill-on-close Job Object. `RepositoryLocator` resolves a `RepositoryLayout` (work tree, git dir, common dir),
  `RefStore` reads refs from disk, `GitLog` streams `--topo-order` commits and `LaneLayoutBuilder` lays out the commit
  graph. Portable: the engine's tests run on Windows, Linux and macOS.
- `ThemeManager.RefreshSystemTheme()`: re-reads the system theme when the mode is `ThemeMode.System`; `Window` calls it
  on the `ImmersiveColorSet` `WM_SETTINGCHANGE` broadcast, so a window following the system theme switches when Windows
  switches between light and dark.
- `NodeGraph.BeginLabelEdit(GraphAnnotation)`: a single-line inline edit of an annotation's caption over its top-left
  corner; committing writes `GraphAnnotation.Text`. `GraphLabelEditedEventArgs.Annotation` carries the edited
  annotation through a new optional trailing constructor argument; `Node` and `Edge` are null for an annotation edit.
- `Clipboard.SetTextAndData(text, format, data)` writes Unicode text and one registered private format in a single
  clipboard update, returning false and leaving the clipboard as it was when the payload cannot be prepared;
  `Clipboard.GetData(format)` reads that format's bytes, or null when the format is absent.
- `CodeDisplay.Select(anchorLine, anchorColumn, caretLine, caretColumn)`: selects a range given as 0-based lines and
  columns, clamped to the text; it drops secondary carets and scrolls the caret into view.
- `KeyboardHookData.IsInjected`: whether the keyboard hook reported the event as injected (`LLKHF_INJECTED`), such as
  the keys an expansion sends itself.
- `KeyboardHookData.IsExtended`: whether the keyboard hook reported an extended key (`LLKHF_EXTENDED`), which tells the
  numeric keypad's Enter from the other one. With `IsInjected`, code that takes the record apart into variables needs
  two more.
- `TriggerManager.AddAutotext(AutotextTrigger)`: adds an autotext whose `Scope` or `Postfix` is set before it is live.
- `TreeNode.Description`: muted text painted after the label, such as a file's folder. The label keeps its natural
  width and the description takes what is left, ending in an ellipsis; a label too wide on its own trims and no
  description shows.
- `TriggerManager.AddHotkey(key, modifiers, action, scope)`: a hotkey that fires only while a window in the scope is
  in the foreground. `ScreenEdge` gains `TopLeft`, `TopRight`, `BottomLeft` and `BottomRight`, and
  `MouseTrigger.Dwell` makes an edge or corner trigger wait until the cursor has stayed there that long.
- `FileWatcher.Watch(path, filter, includeSubdirectories, onChange, onError)`: watches subdirectories when asked, and
  reports the watcher's failures (a deleted watched folder raises a `Win32Exception`) through `onError`; the two
  existing overloads keep watching the folder alone and report no errors.
- `KeyCombination` (`Darkraise.Win32UI.Automation.Input`): `TryParse` reads `Ctrl+Alt+S` into `ModifierKeys` and a
  `KeyCode` (each modifier at most once, exactly one key that is not itself a modifier), and `ToString` writes the
  modifiers in the order Ctrl, Shift, Alt, Win, then the key (`Ctrl+Alt+S`, `Win+F13`, `Shift+NumPad1`, `Ctrl+7`).
- `AutomationSettings.ThrowOnBlockedInput` (default false, process-wide): a call of `Mouse`, `Keyboard`,
  `Clipboard.Copy` or `Clipboard.Paste` whose input Windows does not take, as on a locked desktop, throws the new
  `InputBlockedException` instead of losing it silently. `EventCount` and `EventsTaken` say how many events Windows took,
  `NativeErrorCode` its error. The keys and buttons the call pressed are still released, and `Copy` and `Paste` still put
  the clipboard back. Autotext triggers do not throw: what they lose goes to `AutomationFaults`.
- `DataGrid.VerticalOffset`: the vertical scroll offset in pixels. Setting it jumps there without animation, clamped
  to the scroll range, so a host can keep a grid's place across a reload; set before the grid has a layout, it applies
  on the first paint that has one.
- `Darkraise.Win32UI` automation capture pickers (`Darkraise.Win32UI.Automation.Capture`): `WindowPicker`,
  `ElementPicker`, `RegionPicker` and `PointPicker` show a full-screen, per-monitor-v2 overlay that paints a snapshot
  of the virtual screen, and return a `PickedWindow`, a `PickedElement` (with a path `UIElementFinder.WithPath`
  resolves), a `PickedRegion` (the pixels cropped from the snapshot, and in `Window` the top-level window under the
  region's middle, or a null handle over the bare desktop; `RegionPickerOptions.MatchMinScore` shows a live match
  count) or a `PickedPoint`, or null when the user cancels (Esc, a right-click) or the token is cancelled. A pick
  completes on the button's release, so no click reaches the window beneath. Elements are read on abandonable worker
  threads; a pick whose element cannot be read within 2 s faults with `TimeoutException`.
- `Darkraise.Win32UI` automation, for NativeAOT element and image automation: `ElementRoleNames` maps every
  `ElementRole` to and from its canonical English MSAA role name (`push button`, `editable text`, …) whatever the
  display language. `UIElement.Path` names an element from its window's client root (`window "Save"/push button
  "Save"`); `UIElementFinder` sets it on every element it returns, starts at one with `WithPath`, and skips invisible
  and offscreen subtrees unless `VisibleOnly(false)`. `ImageMatch.Score` (0 to 1) rates a match by colour difference
  over the template's opaque pixels; `ImageFinder.Match` and `MatchAll` search an image by `minScore`, and
  `Find`, `FindAll`, `Wait` and `WaitDisappear` gain `minScore` overloads.
  `TemplateCache` keeps up to 64 decoded templates by the file a path names (short names expanded, links followed)
  and its last-write time. `ScreenCapture.CaptureVirtualScreen` and `ScreenCapture.VirtualScreenRect` cover every
  monitor, and `CaptureVirtualScreen` throws
  `InvalidOperationException` when the copy fails instead of returning an empty image; `ImageData.SaveAsPng` writes an
  image as PNG.
- `CaptureOptions.GraphicsCapture`: `ScreenCapture.CaptureWindow`, and so the window overloads of `ImageFinder` and
  `OcrFinder`, read the window as the desktop draws it, through Windows Graphics Capture (Windows 10 version 1903 and
  later), for windows whose own print is black, as a game's can be, also while they are covered. The first picture of a
  window starts a capture that later pictures use, at 2 to 15 ms each for 1280x720 to 3840x2160; it closes with the
  window, when that is minimized or hidden, gets another style or other borders, as when it is maximized or restored, or
  grows by more than 256 pixels, after 60 s without a picture, and when a fifth window is captured. A minimized, hidden
  or closed window, a hidden child window, a window Windows does not capture, and one that shows nothing within two
  seconds give an empty image, and a window Windows scales throws, as `PrintWindow` does. A top-level window that is
  being resized is given in the size it had in the desktop's last picture of it, a child window in its present size. The
  mouse pointer is left out, and the yellow border too on Windows 11.
- `NodeGraph.BeginSelectionBatch` and `EndSelectionBatch` are public: a host that selects many nodes or edges in one go
  holds `SelectionChanged` until the outermost batch ends, then raises it once. Batches nest.
- `Window.AppActivationChanged`: raised from `WM_ACTIVATEAPP` with true when the application gains the foreground and
  false when it loses it, after open popups have been dismissed on a loss.
- Portable codec module (in `Darkraise`, BCL only, NativeAOT compatible): `Darkraise.IO` (`IByteSource`,
  `ByteSource.FromMemory`, `FromFile`, `FromStream`: thread-safe reads at any offset), `Darkraise.Imaging.Pixels`
  (`PixelFormat`, an open descriptor covering gray, RGB, CMYK, YCbCr and Lab, 8/16-bit, half and float samples,
  interleaved or planar; `PixelBuffer`; `PixelConverter`) and `Darkraise.Imaging.Codecs` (`IImageCodec` with identify,
  sink decode, region decode and encode; `BufferSink`, `RegionSink`, `ConvertingSink`; `DecodeLimits`; `CodecRegistry`
  and `CodecRegistryBuilder`, which detect by content, take an extension only as a hint, decode with the codec whose content check matched,
  enforce the limits and wrap a codec's unexpected failure as `CodecFaultException`). Codecs: `PngCodec` (decode and encode, 8 and 16 bits),
  `BmpCodec` (decode) and `GifCodec` (multi-frame encode), all in `CodecRegistry.CreateDefault()`.
  `Darkraise.Win32UI.Imaging` adds `WicJpegCodec`, `WicTiffCodec` (decode and encode, EXIF, XMP and IPTC) and
  `WicGifCodec` (decode) through `CodecRegistryBuilder.AddWindowsCodecs()`, and `WindowsCodecStore.Query()` reports
  the Store codecs for HEIF, AVIF and JPEG XL. `LimitExceededException` and `CodecFaultException` join the
  `FileFormatException` family; `DocumentFormats.All` lists the layered formats (`.dfp`, PSD) that stay with the
  document model.
- `SettingsOptions.UserFolderName` and `ApplicationConfiguration.SettingsUserFolderName`: opt in to a per-user
  settings file, `ApplicationData/<name>/settings.json`, which starts from an existing `settings.json` beside the
  executable and leaves that file unchanged. The default stays beside the executable.
- Ubuntu and macOS CI for the core: `Darkraise.Tests` runs on both on every branch build, and publishing waits
  for it.
- `Darkraise.Imaging.*` (in `Darkraise`): a tiled, layered image engine (documents, layers and history, compositing and
  blend modes, colour management with a managed ICC reader, raw develop, `.dfp`, PSD, managed PNG and BMP,
  text and shapes), moved from darkfoto. Cross-platform, NativeAOT compatible, references only .NET; a raw
  decoder plugs in through `IRawDecoder`, and every flat image format is a codec in the registry a host sets as
  `EngineOptions.Codecs` (WebP is the portable `WebPCodec`). Text comes from an `ITextBackend` and `IFontCatalog` on
  `EngineOptions`; `Darkraise.Win32UI` supplies the Windows ones (the WIC codecs, DirectWrite) through
  `EngineOptions.UseWindowsImaging()`. An engine without a text backend loads and saves documents
  with text layers unchanged and draws the text transparent.
- `Darkraise.Imaging.Testing`: image comparison, tolerance tables, asset registers and a deterministic fake text
  backend for imaging tests, portable (`net11.0`) (not packed).
- `Darkraise.Imaging.Editor`: an embeddable image editor over `Darkraise.Imaging` (canvas, rulers, tool rail
  and tools, options bar, the Layers, History, Properties, Color, Adjustments and Develop panels, free
  transform, content-aware fill, and the New, Image Size, Canvas Size, Fill, Rotate, Gradient Editor and
  Export As dialogs), moved from darkfoto. A host creates an `ImageEditorSession` from an `EditorHost` and
  shows an `ImageEditorWorkspace`. Windows only, NativeAOT compatible.
- `Darkraise.Imaging.Editor.Testing`: drivers over the editor's internal seams, shared fakes and a test theme,
  for a host's own tests (not packed).
- `tools/test.sh --project editor` runs the editor's suite shard by shard.
- `ExportService.FlattenToRgba8` and `IExportPort.FlattenToRgba8Async`: a document's flattened picture as
  8-bit straight RGBA in sRGB (`FlattenedImage`), through the same composite, colour and depth steps an
  export runs.
- `DfpSaveOptions.WriteFlattened`: a save writes a host's flattened copy on the engine worker before the
  `.dfp`, and the manifest's new optional `sourceFingerprint` field records what the callback returns;
  `SaveRefusedException` refuses the save with a message; `IDocumentSavePort.SaveAsync(path, options,
  progress, ct)` carries the options and maps the refusal to `SaveOutcome.Refused`. The fingerprint reads
  back as `Document.SourceFingerprint`, `IDocumentSurface.SourceFingerprint` and
  `EditorDocument.SourceFingerprint`; a save with no callback writes none.
- `RecoveryOptions.Enabled` (default true): off, an engine creates no recovery store, locks no session
  directory, takes no snapshot and runs no autosave timer.
- `AppZoom` (`Darkraise.Win32UI.Core`): app-wide zoom on a −8..+8 level ladder (factor 1.2 per step)
  with the Ctrl+= / Ctrl+- / Ctrl+0 chords, checked in every window ahead of `Window.AppPreviewKeyDown`.
- `ApplicationConfiguration.EnableZoom`, `PersistZoom` (a `"zoom"` settings section) and
  `StartupZoomLevel` (a level for one run, never saved).
- `ZoomBootstrap` and `SettingsBootstrap.EnsureStore`: the zoom startup rule and the shared settings store
  setup, callable without a message loop.
- `CodeDisplay.ZoomRequested` and `CodeZoomRequest`: with a subscriber, the editor's ZoomIn / ZoomOut /
  ResetZoom raise a request instead of resizing the editor, so a host can keep one font size for every
  editor. `CodeDisplay.WheelZoom` (default off) makes Ctrl+wheel call them once per full notch.
- The `VisualStudio2022` keymap preset binds ZoomIn to Ctrl+Shift+. and ZoomOut to Ctrl+Shift+,.
- `IJobClient.CancelAsync(string jobId)` cancels a job. A job that has not started becomes
  `Cancelled` immediately; a running job is signalled and reaches `Cancelled` when it stops.
- `JobState.Cancelled`, `JobRecord.CancellationRequestedAt`, and `JobStatistics.Cancelled`.
- `IJobCancellationSignal`, the process-local registry that lets a cancellation request reach
  a running job.
- `JobRecord.RetryBaseDelaySeconds`, carrying a per-job retry delay.
- `JobsOptions.AbandonedJobSweepInterval` (default one minute).
- `Darkraise.Imaging.Editor`: several workspaces per session, each over its own `IEditorDocuments`
  (`ImageEditorWorkspace(session, documents)`) with its own `Commands`, `Status` and `ShowExportDialogAsync`;
  `ImageEditorSession.ToolSelection` shares the selected tool and its options across them.
- `Darkraise.Imaging.Editor`: `EditorFeatures`, one flag per tool, panel and capability with group unions, set
  through `EditorSessionOptions.Features` (default `None`) and read back from `ImageEditorSession.Features` and
  `ImageEditorWorkspace.Features`. A session with no flag has the canvas, the Move, Crop, Hand and Zoom tools, undo,
  the clipboard, the Image menu's size, rotate and flip commands, zoom and export. What a disabled flag owns is not
  built, and the tool rail, panel column, rulers, menus and shortcuts follow. `DevelopPresets` is required only
  with `EditorFeatures.Develop`.
- `Darkraise.Imaging.Editor`: `EditorHost.ForWindow`, `ClipboardService.Create` and `InMemoryEditorSettingsStore`,
  which together make a minimal host a dozen lines.
- Win32UI Demo: three `Image Editor` pages (baseline, a subset, everything) with a checkbox per flag, and
  `tools/capture.sh --settle <ms>` for a page that needs longer than 240 ms before it is captured.
- `Darkraise.Imaging.Editor`: `EditorMenus`, `EditorMenuItem` and `EditorMenuSource`, the editor's own menus
  with a Panels group.
- `Darkraise.Imaging.Editor`: `DocumentRegistry`, a ready `IEditorDocuments` with ordered documents, an
  always-registered active document, untitled numbering and one close path, and `DocumentAdoptionGuard`,
  which closes an adopted document back out of the engine when registering it throws. Moved from darkfoto.
- `Darkraise.Win32UI.Diagnostics.CrashDump` (in `Darkraise.Win32UI`): local minidumps of this process through a
  helper copy of the executable (`TryWriteSelf`, `TryRunHelper` for the helper's own `Main`) or of another process
  (`TryWriteFor`), retrying `ERROR_PARTIAL_COPY`. Moved from darkfoto.
- `Darkraise.Win32UI`: `ApplicationConfiguration.ForwardArguments`. With `SingleInstance`, a second launch
  sends its arguments to the running copy over a current-user named pipe and exits; the running copy brings
  its window forward and receives them in `OnArgumentsForwarded`, never before `OnStarted` has returned.
  `Run(string[])`, `RunAot(string[])` and `Arguments` carry the command line.
- `Darkraise.Imaging.Benchmarks` (not packed): the engine's benchmark harness and its nineteen rows with
  their targets, moved from darkfoto, and `tools/bench-imaging.sh` to run them. `BenchmarkTargets.Load`
  reads several targets files, so a host measures the engine's rows beside its own.
- Benchmark rows `export.estimate.ms` (the size estimate's latency), `open.png24` and `export.png24` (a 24 MP PNG
  through the engine's own codec), gated on the reference machine.
- `PkgPackOptions.Include`: an optional filter `PkgBuilder.BuildAsync` asks with each file's full path; a
  file it rejects is left out of the archive and of the progress total.
- `DataTemplateBinder.RegisterAppShellAot<TShell>()` binds an `AppShellViewModel` subclass to the framework's
  `AppShellView` in a NativeAOT application. `RunAot` does this for a root shell by itself and registers
  `ShellContentPage`, and `DataTemplateBinder.CreateViewWithInstance` uses a view's `RegisterAot` factory when it has
  one, so the pages and dialogs of an AOT application are created without reflection.
- `ImageFinder.WaitDisappear(timeoutSeconds, WindowHandle, ImageData, ...)`: waits for an image to leave a
  window's client area, matching the window overload of `Wait`. The Automation Helper's generated
  WaitDisappear snippet for a target window now compiles.
- `Darkraise.Win32UI`: `ListBox.TypeAhead` (off by default; `ListBoxBuilder.TypeAhead()`, markup `TypeAhead`):
  typing jumps to the next row whose text starts with what was typed. A multi-select `ListBox` selects every
  row on Ctrl+A.
- `Darkraise.Win32UI` file dialogs: keyboard shortcuts for the row menu's verbs with the list focused (F2
  rename, Delete, Ctrl+X, Ctrl+C, Ctrl+V), Backspace for up one level, Ctrl+F for search, Ctrl+A in a
  multi-select picker and prefix jump by typing.
- `WindowDialog.CancelButton`: the safe-exit button of a custom footer, clicked by an Escape nothing else claims.
  `TextBox.SubmitConsumesEnter` (default true) and `NumberInput.SubmitConsumesEnter` (default false): whether a
  wired `Submitted` keeps Enter or commits and lets it reach the enclosing dialog's default action.
- `Darkraise.Imaging.Editor`: `ValueField` takes a `fill` option that leaves its width to the layout, and
  `FormLayout.PairName` names a paired row. The Shapes tool has an options strip (kind, fill, stroke, stroke width,
  corner radius), and the Gradient strip shows the gradient itself as the button that opens the stop editor.
- `Darkraise.Win32UI`: `ScrubField` and `View.ScrubField(label)`: a `NumberInput` that shows its value as a fill and
  changes it by dragging, with `Label`, `Unit`, `FillOrigin`, `ScrubPixelsPerStep`, `Size` (`ScrubFieldSize.Sm` 22,
  `Md` 26), `ScrubStarted` and `ScrubCompleted`. `Slider.TrackStops` paints the track as a gradient and
  `Slider.ShowOriginNotch` marks `FillOrigin`. `Collapsible.HeaderSummary`, `HeaderSummaryContent` and
  `CollapsibleHeaderStyle.Caps` (`HeaderStyle`). `RichTooltip.Attach`: a plain `Tooltip` with a title, a shortcut
  chip, a line of description and an optional illustration. `Control.WantsShiftTabKey` (default `WantsTabKey`).
  Each except `WantsShiftTabKey` has a Win32UI Demo entry.
- `Darkraise.Win32UI`: `ScrubField.IsPlain` (`ScrubFieldBuilder.Plain()`): the field reads as plain text at rest, with
  a border on hover and its box while scrubbing, editing or showing an error. `TreeView` drag hooks for a subclass:
  the protected `IsDraggingNodes`, `DraggedNodes`, `PendingDrop`, `PointerPosition`, `RowBounds` and `RowContentBounds`,
  and the virtual `PaintDropIndicator`.
- `Darkraise.Imaging`: `CompositeThumbnail.RenderCompositeThumbnailAsync(this Document, maxSize, ct)`: the flattened
  document fitted inside a size, box-averaged as it goes. `DevelopThumbnailRenderer`: develop thumbnails of a document
  from one cached, downsampled copy of its source.
- `Darkraise.Imaging`: `DevelopParameters.DisabledSections` (`DevelopSections`): a develop section switched off is
  skipped and keeps its values; omitted from `.dfp` while nothing is off. `ClippingLimits`, `ClippingStats.From` and
  `ClippingMask.Compute`: clipped fractions and a per-pixel clipping mask over 8-bit frames.
- `Darkraise.Imaging.Editor` redesign (spec 2026-10-14): `ImageEditorWorkspace.CanvasHost`, an overlay above the canvas
  with the zoom capsule, the context bar (`EditorSettings.ShowContextBar`, `CommandId.ContentAwareFill`), the
  long-operation line and capsule (`EditorSessionOptions.DrawOperationProgress`) and the command search
  (`CommandId.CommandSearch` on Ctrl+F, `EditorSessionOptions.CommandTitles`, `EditorSettings.RecentCommands`,
  `ImageEditorWorkspace.CommandSearch`); screen modes (`CommandId.CycleScreenMode` on F, `TogglePanels` on Tab in
  the canvas, `EditorScreenMode`, `ImageEditorWorkspace.ScreenMode`, `ImageEditorWorkspace.IconStrip`); saved
  layouts (`SavedLayout`, `EditorSettings.Layouts` and `ActiveLayout`, `ApplyLayout1` to `ApplyLayout4` on Alt+1 to
  Alt+4, the layout button); the Histogram, Navigator and Info panel (`PanelRegionView.HistogramPanelId`,
  `CommandId.TogglePanelHistogram`, `IDocumentSurface.RenderCompositeThumbnailAsync`); layer thumbnail sizes
  (`LayerThumbnailSize`, `EditorSettings.LayerThumbnailSize`); adjustment presets (`AdjustmentPreset`,
  `AdjustmentDefaults.PresetsFor`); Develop preset thumbnails (`IDocumentDevelopPort.RenderThumbnailAsync`), section
  switches, split and side-by-side compare (`DevelopCompareView`, `EditorDocument.CompareView`) and the clipping
  display (`CommandId.ToggleClippingOverlay` on O, the Alt clipping map); canvas readouts (`CanvasReadout`,
  `IToolController.Readout`), the brush heads-up and the brush picker; status hints (`EditorStatus.Hint`,
  `EditorStatus.Modifiers`, `IToolController.HintFor`); the canvas surround, checker size and pixel grid
  (`ViewSettings.Surround`, `CustomSurroundR`/`G`/`B`, `CheckerSize`, `PixelGrid`); `PanelLayoutSettings.ActiveTabs`;
  `EditorMetrics` and `EditorGlyphs`. The Win32UI Demo's "Image Editor: Surfaces" page shows each as a capture state.
- `Darkraise.Win32UI`: `AnimationClock.Pin()` and `AnimationClock.Advance(window, duration)`, for a capture harness.
  Once pinned, a frame-timer tick advances no animation, and time moves only through `Advance`, in whole frames of
  `FrameScheduler.FrameIntervalMs`, so two captures of the same state are identical.
- `Darkraise.Win32UI`: `IDrawingContext.SetClip(x, y, w, h, aliased)`, `IDrawingContext.Clear(color)` (clears inside
  the current clip) and `IDrawingContext.BackdropBlurCount`, each with a default implementation; and
  `Control.LastInvalidationForHostTest`, the rectangle a control's last invalidation dirtied in window client
  coordinates, for a host's own tests.
- `Darkraise.Win32UI`: `DarkraiseApplication.SuspendThemePersistence()`, a scope during which theme changes are not
  saved. The Win32UI Demo's capture harness holds it for its whole run, so a run killed at its timeout no longer
  leaves the demo on the capture's mode or palette.
- `Darkraise.Imaging.Editor`: `ImageEditorWorkspace.KeepPresentedFrameCopy` and `HasPresentedFrameCopy`. The canvas
  keeps a CPU copy of the shown frame and draws it in an offscreen capture (`Window.CaptureClient`), which cannot
  draw its GPU bitmap, so captures show the picture. Off by default.
- `tools/capture.sh --showcase` captures every Win32UI Showcase window in dark and light. The demo and showcase
  capture harnesses pin the animation clock, park the pointer outside the window and put it back at the end, so two
  runs of the same page write identical PNGs.

- `Darkraise.Imaging.Text.TextBackendUnavailableException`: what `Document.BeginTextEdit` throws when
  `EngineOptions.Text` is null. It derives from `NotSupportedException`, so a host that catches that keeps working;
  the editor now recognises the refusal by this type instead of by its message, and
  `IDocumentTextPort.BeginPointText` and `BeginParagraphText` are documented to throw it.
- `NumberInput.IsBlank` (and so `ScrubField`): a field that shows no value while `Value` keeps its number. Setting
  `Value` ends the state, and leaving a blank field untouched is not an error; `ScrubField` paints neither value,
  unit nor fill while blank.
- `Darkraise.Imaging.Editor`: `TextPromptDialogViewModel.ShownError`, the validation message a prompt shows, which
  waits until the text has been edited (a pre-filled invalid name still reports at once).
- Game formats: five decoders take a `DecodeLimits` and a `CancellationToken`. `KtexDecoder.TryDecode(bytes, out
  image, limits, cancellationToken)` and `KtexFile.Decode(level, alpha, limits, cancellationToken)` read `MaxWidth`,
  `MaxHeight` and `MaxPixels`; `Zlib.UnpackZL(src, limits, cancellationToken)`, `Zl01Stream.Decompress(input, limits,
  cancellationToken)` and `ZlibChunkStream.Decompress(input, expectedSize, chunkHeaderSize, limits,
  cancellationToken)` read `MaxDecompressedBytes`. Each checks the size its input declares against the limit before
  it allocates for it (`LimitExceededException`, or false from `TryDecode`), checks the token on entry and in
  each row, block, read or chunk, and ends a cancelled call with `OperationCanceledException`. The existing
  signatures call them with `DecodeLimits.Default` and no token.
- Don't Starve: DXT3 textures. `KtexDecoder.TryDecode` and `KtexFile.Decode` read them, `KtexEncoder.Encode`,
  `KtexFile.FromLevels` and `KleiAtlasPacker.ToKtex` write them, and `KtexBlockPatch` and `KtexBlockDelta` patch them
  by block.
- Captures from Linux: the `ci.yml` dispatch input `captures` (with `captures_args`) renders named demo pages, or the
  showcase with `--showcase`, in dark and light on `windows-latest` and uploads artifact `captures`;
  `tools/ci-capture.sh` dispatches it on the pushed branch, downloads the PNGs and prints their local paths.
  `tools/capture.sh` now refuses off Windows and names `tools/ci-capture.sh`.
- Text recognition (`Darkraise.Win32UI.Automation.Ocr`), with no package and nothing bundled:
  - `WindowsOcrEngine` reads with the recognition that is part of Windows, in the language given by its tag or the
    user's own; `InstalledLanguages` lists what Windows can read. It works under NativeAOT. Small pictures get a margin,
    large ones are read in overlapping tiles.
  - `TesseractOcrEngine` reads with an installed Tesseract 5.2 or later, found in the folder given, through the registry
    or in its usual folder; `GetInstalledLanguages` lists the languages it has data for.
  - Either throws an `AutomationException` that says why when it cannot read, where an empty answer means no text.
  - `OcrText` gains `Mode` (`Contains`, `WholeWords`, `Regex` with a limit of one second) and `Exact`.
  - `OcrFinder.Find` and `FindAll` also take a picture (`ImageData`) and its place on the screen.
- `ArchiveFile.Open`, `OpenEntry` and `ReadEntry`, `KindleBook.Open`, `ComicBook.Open` and `ReadPage`, `DjvuDocument.Open`,
  `GetOutline` and `GetMetadata`, `DjvuPage.GetText` and `GetLinks`, `DjvuBook`, `OfficeFile`, and `Open` and `Save` of
  `Workbook`, `WordDocument` and `SlideShow` take a `CancellationToken` as their last parameter. The token of `OpenEntry` also
  ends the reading of the stream it gives.
- `GraphicsLimits.MaxMeshPixels` bounds what the triangles of a `MeshPaint` may cover in one drawing: 2^32 pixels unless set.
- `LayerEffect.MaxLengthPx` (1,000): the largest size, distance or stroke width of a layer effect. `FormatCaps.AlphaChannels` (1,000): the most alpha channels a document file may declare.
- `EpubPackage.OpenItem`, `ReadItem` and `ReadText` take an `EpubPackageItem`. Give them the item and not its
  `AbsolutePath`: that is the name in the archive, while the methods that take a path want it as it is written in a URL, so
  in a book with both `a%20b.css` and `a b.css` the path of the first gave the text of the second.
- `DocumentLimits.MaxGroupDepth` (30): how many groups of a document may lie in one another.

### Renamed

The names that changed in the core library, for a search and replace in an application:

| Before | Now |
|---|---|
| `Darkraise.Imaging.ImageLimitExceededException` | `Darkraise.IO.LimitExceededException` |
| `Darkraise.Imaging.Documents.GradientSpec` | `Darkraise.Imaging.Documents.FillGradientSpec` |
| `Darkraise.Imaging.Documents.GradientPlacement` | `Darkraise.Imaging.Documents.FillGradientPlacement` |
| `FontFile.Load` | `FontFile.Read` |
| `FontLoadOptions` | `FontReadOptions` |
| `ColorProfile.Parse`, `ColorEngine.LoadProfile` | `ColorProfile.Read` |
| `MediaReader.OpenFile` | `MediaReader.Open` |
| `VideoReader.OpenFile` | `VideoReader.Open` |
| `AudioClip.ReadFile` | `AudioClip.Read` |
| `PdfRenderOptions.Graphics` | `PdfRenderOptions.Limits` |

- **Breaking:** `ImageLimitExceededException` is `LimitExceededException`, because archives, PDF files, fonts, sound and video throw it too.
  It moved to `Darkraise.IO`, so a file that catches it needs `using Darkraise.IO;`. It is still a `FileFormatException`, and
  `MetadataWarning.ExceptionType`, `CommandFailure.Code` and the `exception` of an EPUB check's message have the new name.
- **Breaking:** the two records of `FillContent.GradientFill` are `FillGradientSpec` and `FillGradientPlacement`. `GradientSpec` and
  `GradientPlacement` are only those of `Darkraise.Imaging.Ops.Paint` now, which the gradient tool, shapes and the renderer take, so an
  alias that told them apart can go. `.dfp` files are read and written as before.
- **Breaking:** the openers have one rule. `Open` gives an object that reads on while it is used, `Read` reads the whole, `Parse` takes
  text, and a path, a source or bytes are overloads of the one name. `...File` stays where a text would be taken for a path
  (`HtmlDocument.ParseFile`) and on the registries of decoders and model readers. `ColorEngine.LoadProfile` did what
  `ColorProfile.Parse` did and is gone. Limits stand in the property `Limits` of the options.
- **Breaking:** the constructor of `AudioClip` is `AudioClip(int sampleRate, int channels, float[] samples)`, with the rate before the
  channels as everywhere else in the audio module. It was `(samples, channels, sampleRate)`; the samples moved to the end too, so a
  call in the old order does not compile, where two swapped numbers would have been a wrong sound.

### Changed

- Pictures decode and encode faster, with the same results: JPEG, WebP, PNG, GIF, BMP, TGA, QOI, TIFF, JPEG XL, AVIF and HEIF. The
  first JPEG or WebP picture of a process takes a quarter to a half of the time. PDF pages with much small text or many pictures are
  drawn faster.
- Video is encoded faster: HEVC, H.264 and AV1 with `Effort.Good` take about half the processor time, for files 1 to 3 percent larger, and
  several pictures are encoded at once. An encoder holds about twice as much memory as before, 500 MB for 1920 x 1080 pixels.
- **Breaking:** opening or recovering a `.dfp` document no longer contacts a network path that the document names for its
  camera raw file: on Windows that signed in, with the user's credentials, to a server chosen by whoever made the document.
  The document opens with its develop settings, path and hash, and the new warning `ImportWarningKind.DevelopSourceNotChecked`.
  `EngineOptions.CheckNetworkDevelopSources = true` checks such files as before, for an application whose users keep their raw
  files on a share. Documents saved by darkfoto 0.20 to 0.22 have no camera colour of their own; one that names a network path
  opens from its developed picture and keeps its settings in the file.
- **Breaking:** `FigureFile.Read(path)`, `ReferenceSet.Read(path)` and `dlender` refuse a picture or a file of views that the file
  names by a path of the network or of a device, as a mesh file already did. Pictures beside a file that lies on a share are found
  as before. The overloads with `open` leave the choice to the caller; `ReferenceSet.Beside(path)` is the `open` that refuses.
- **Breaking:** the overload of `DocumentManager.CreateFromSurfaceAsync` that takes slices has them before the `CancellationToken`,
  which is last as everywhere else. Calls without slices compile as before.
- **Breaking:** the framework targets .NET 11: `net11.0`, and `net11.0-windows` for `Darkraise.Win32UI`,
  `Darkraise.WpfEx` and `Darkraise.Imaging.Editor`. A `net10.0` project can no longer reference it and moves to
  `net11.0` with SDK 11.0.101 or newer, which `global.json` asks for. An x64 app needs a processor with SSE4.2 and
  POPCNT (x86-64-v2), and a NativeAOT build for macOS needs macOS 14 or later. What the runtime changes in results:
  - `Math.Round` to a number of digits rounds the stored binary value, so 2.675 shows as 2.67 and no longer as 2.68
    where the framework rounds a number for display (`NumberInput`, `ScrubField`, the editor's readouts, `Reporter`).
  - A `double` or `float` converted to `decimal` keeps its exact value and is no longer rounded to 15 or 7 digits: a
    `double` of 19.99 becomes 19.989999999999998436805981328. `IDbExecutor` still reads such a column into a `decimal`
    property as 19.99; a cast or `Convert` in your own code changes.
  - A ZIP entry with a wrong CRC-32 is refused, so an EPUB or a Don't Starve archive that opened in spite of one may
    not open any more. A `.dfp` with a damaged EXIF, XMP, IPTC or colour profile entry opens without that entry, where
    .NET 10 kept its bytes, and `OpenResult.Warnings` names it (`MetadataUnreadable`, `ProfileDiscarded`): saving over
    the file removes a damaged metadata block for good. A `.dfp` whose manifest entry has a wrong CRC-32 is refused as
    malformed, where .NET 10 opened it when the damaged text still parsed.
  - `Environment.TickCount64` no longer counts the time Windows sleeps; `Computer.TickCount`, the system's uptime,
    still does.
  - A JSON file that lacks an `init` member now reads it as the member's own default and no longer as `null` or 0
    through a source-generated context: a `.dfp` node without `opacity` is opaque and not invisible, and develop
    parameters without a section have that section's defaults. The same holds for a consumer's own contexts.
  - `Assert.Equal(expected, actual, precision)` of `Darkraise.Testing` takes any precision from zero up.
- The Entity Framework providers stay on EF Core 10 (10.0.16, Npgsql 10.0.4, MySQL 10.0.12) and run on .NET 11, because
  MySQL has no stable provider for EF Core 11. `Darkraise.Api` uses `JwtBearer` 11.0.1, and the logging packages
  Microsoft's and Serilog's version 11 extensions.
- Sound with more than two channels comes in the order of WAVE files, also from Vorbis, and `VorbisEncoder` takes it so. Vorbis
  files put behind each other play whole when their channels and sample rates are the same. The portable decoder of MP3 comes before
  the one that `WithWindowsAudio()` adds.
- TIFF pages of 1, 2 or 4 bits a sample decode many times as fast (a 35-megapixel one-bit page in 12 ms instead of
  165 on the development host), and LZW data, in TIFF and GIF, about twice as fast.
- Resizing is three to four times as fast at 8 and 16 bits. The horizontal filter now adds its taps in four partial
  sums, so a sample can differ by one level where the exact value lies halfway between two.
- Colour conversion: 8-bit matrix conversions are about four times as fast, 8-bit CMYK about seven times and 16-bit
  conversions from an RGB table profile about eight times. A table's interpolation now sums in another order, so an
  8-bit sample can move by one level.
- `ColorProfile.AdobeRgbCompatible` uses the primaries its written profile stores, rounded as ICC rounds them, so a
  conversion through the built-in and one through its bytes agree; 16-bit conversions move slightly.
- JPEG XL: `DecodeLimits.MaxDecompressedBytes` now bounds what decoding costs, not only the size of the frames: at the
  default 2 GiB, 358 megapixels of RGB in all frames together (715 before) and 268 of RGBA. Patches, splines, deep trees
  and repeated transforms are charged too, so a file of a few kilobytes that would take a minute is refused. The loop
  filters hold one set of copies instead of one for each pass.
- TIFF decodes and encodes through the portable `TiffCodec` on Windows too: `AddWindowsCodecs()` skips `WicTiffCodec`
  as it skips WIC JPEG and WIC GIF, and a host that wants WIC adds `WicTiffCodec` above `CodecPriority.Default`.
  Exported TIFF bytes differ from WIC's, ICC profiles are exported, BigTIFF and later pages open, and a file that only
  WIC read (old-style JPEG, 64-bit samples) is refused by the default registry. `WicTiffCodec` refuses
  `TiffCompression.PackBits` with `ArgumentException`.
- `CommitGraph` reveals the selected row again when its viewport shrinks (a pane docked below it, for instance), while the
  row was revealed by code or a key and neither a scroll nor another selection came since.
- `StashInfo` takes a fifth positional argument, `Commit`.
- **Breaking:** `IOcrEngine.Recognize` takes an `ImageData` and a `CancellationToken` in place of PNG bytes, and scale 0
  leaves the scale to the engine, which names the ones worth trying in `AutomaticScales` (one, unless it says otherwise).
  An engine of your own reads `ImageData.Pixels` (0xAARRGGBB) and gives the words' places in pixels of that picture,
  whatever the scale; one that needs a PNG file writes it with `ImageData.SaveAsPng`. It throws an `AutomationException`
  when it cannot read, and returns no words only where there is no text.
- **Breaking:** `OcrFinder` compares letter by letter with spaces ignored: letters are equal ignoring case, and `I l 1 |`
  and `O o 0` count as equal, because recognition mixes them up ("OK" is read as "0K"). A text without a space is put
  together only from whole words: "View" is found in "Vi ew", but "OK" is not found in "Go Kart". In Chinese and
  Japanese, which have no spaces, it is found anywhere in a line.
  `new OcrText(text) { Exact = true }` compares as before. A text that is empty throws an `ArgumentException`.
- `OcrFinder.Recognize` takes a `CancellationToken`, and its scale is 0 by default (was 2). `Wait` does not read a picture
  again that did not change.
- `AutomationDialog.ShowInput` throws a `Win32Exception` with Windows' reason when the dialog, or a control in it, could
  not be created. It used to return null, which reads as Cancel, or to show a dialog without its text box. A dialog that
  cannot be made cancellable throws the same exception instead of an `InvalidOperationException`. Catch it where the
  program is to go on without an answer.
- `DetachedProcess.Start` and `StartTracked`: the message of a failed start ends with Windows' reason, such as
  `Access is denied.`, so a missing program, a missing working directory and a program that needs elevation read
  differently.
- **Breaking:** `ResampleFilter` moved from `Darkraise.Imaging.Transforms` to `Darkraise.Imaging.Resampling` and
  gained `Box` and `Mitchell`; the existing members keep their values. Replace the `using` of
  `Darkraise.Imaging.Transforms` with `Darkraise.Imaging.Resampling` where only the filter is used.
- **Breaking:** `ColorTransformKey` (`Darkraise.Imaging.Color`) is now `(ColorProfileId From, ColorProfileId To,
  PixelFormat Format)`: its pixel format is a `Darkraise.Imaging.Pixels.PixelFormat` (`PixelFormat.Bgra8` or
  `Bgra16` where `PixelLayout.Bgra8Straight` or `Bgra16Straight` was written).
- **Breaking:** `ColorEngine.RegisterProfile` registers only matrix RGB profiles, the kind a document works in, and
  throws `UnsupportedFormatException` for a gray, CMYK, Lab, XYZ or table-based RGB profile, where it used to register
  any profile it parsed; `AssignProfileCommand` and `ConvertToProfileCommand` refuse a table-based RGB profile as they
  refuse gray and CMYK. A `.dfp` whose stored profile is refused opens on sRGB with a `ProfileDiscarded` warning.
- `ColorSpaceClass` (`Darkraise.Imaging.Color`) gained `Lab` and `Xyz`: a `switch` over it that names every member
  needs the two new cases.
- An export keeps the document's ICC profile under `MetadataPolicy.StripAll` as under `Preserve`. For a profile read
  from a file these are its original bytes, so its description, copyright, device and private tags reach the exported
  file; `StripAll` removes EXIF, XMP and IPTC only.

- **Breaking:** `GifQuantizerKind` and `GifDither` (`Darkraise.Imaging.Codecs.Gif`) are replaced by `PaletteQuantizer`
  and `PaletteDither` in `Darkraise.Imaging.Codecs`, with the member names unchanged (`MedianCut`, `Wu`; `None`,
  `FloydSteinberg`, `Ordered`); `GifEncoderOptions.Quantizer` and `Dither` take the new types and GIF output is
  byte-identical.
- `CodecRegistry.CreateDefault()` holds ten codecs (ICO, CUR, TGA, PNM and QOI after WebP), so the registry's sniff
  read is 22 bytes.
- BMP decoding follows libnsbmp where it differed (owner ruling of 2026-12-07 on
  `tools/conformance/bmp_outcome_changes.json`):
  - A BMP that ends inside its pixel data decodes with the warning `bmp.truncated`, its missing pixels transparent
    black, instead of failing with `MalformedFileException`.
  - A pixel no RLE4 or RLE8 command paints is transparent (0, 0, 0, 0), not opaque black.
  - Alpha is honoured for more mask layouts: `BI_BITFIELDS` with an alpha mask in a 56, 108 or 124-byte header,
    whatever the order or width of the masks (swapped colours, 4, 7 or 10-bit channels, 16-bit 4-4-4-4 and 1-5-5-5).
  - A 16-byte header, a 2-bit image, a 16-bit image under a 12-byte header and compression 4 at 24 bits (OS/2 RLE24)
    decode instead of failing; compression 6 at 32 bits is read as `BI_ALPHABITFIELDS`, so such a file is refused only
    when one of its masks is not one run of bits.
- **Breaking:** `CodecRegistry.CreateDefault()` holds `WebPCodec`, so the default registry decodes and encodes WebP. A
  host WebP codec added after `CreateDefault()` at `CodecPriority.Default` now loses to `WebPCodec`, because codecs of
  equal priority resolve in the order they were added; one added above `CodecPriority.Default` still takes WebP.
  `EngineOptions.WebPUnavailableNote` and `ExportService.NoWebPEncoderNote` remain for a registry with no WebP
  encoder. Consumers: darkfoto and darkraise-modder add their WebP codec above `CodecPriority.Default` or drop it.
- **Breaking:** With a retry policy, POST, PATCH and any other non-idempotent request are no longer replayed on 5xx,
  408, a timeout or a transport error after the request may have been sent. Mark a request with `WithSafeToRetry()`
  to get the old behaviour for it.
- **Breaking:** `RetryPolicy.ExecuteAsync` takes the request as its first argument.
- **Breaking:** A transport failure or timeout from `RestClient.ExecuteAsync` has status 0, not 500.
- **Breaking:** `ExecuteAsync` refuses a response body over 64 MiB after decompression: the response keeps its status
  and headers, has no content, and carries an `HttpRequestException` with
  `HttpRequestError.ConfigurationLimitExceeded`. Raise `MaxResponseBytes` or read the body with `OpenResponseAsync`.
- **Breaking:** `RestClient` follows redirects itself, and a redirect to another origin no longer takes along the
  authenticator's headers, `Cookie` and `Host`. An origin is scheme, host and port; an upgrade from `http` to `https` on
  the same host and the default ports keeps them. A key given with `DefaultHeaders`, `AddHeader` or a middleware still
  goes along. Where the second host needs the key, call it with a request of its own. A redirect that leads to no usable
  `http` or `https` URL is the response, where .NET threw or connected to the port of another scheme, and .NET's telemetry
  no longer has an event for a redirect.
- **Breaking:** In the REST client, a resource that begins with `http://` or `https://` is a URL of its own, and
  every other one goes behind `BaseUrl`, `documents:commit` too; a space in such a URL is escaped. In v1.0.1 `BaseUrl`
  stood before every resource. `RestClientOptions.Authenticator` is used for the origin of `BaseUrl` alone, with the
  same upgrade to `https`: a call of another host brings its own with `WithAuthenticator`. Without a `BaseUrl` it is
  used everywhere.
- **Breaking:** In the REST client, a request's `Timeout` replaces the client's also when it is longer; the client's cut
  it short before. `Timeout.InfiniteTimeSpan` on a request means no limit, not on a read of a stream either, and
  a request timeout that is zero, negative or too long for a timer is refused with `ArgumentOutOfRangeException` when
  the call begins.
- **Breaking:** The timeout of a REST call bounds its authenticator too: an authenticator that does not end no longer
  hangs the call. It is left behind and runs on by itself.
- In the REST client, the message of a timeout says how long it was: `ErrorException` is a `TaskCanceledException` as
  before, with a `TimeoutException` inside.
- **Breaking:** `RetryOptions` refuses negative values with `ArgumentOutOfRangeException`; `MaxRetries = -1` sent nothing
  at all. `MaxDelay = Timeout.InfiniteTimeSpan` is taken and cuts no wait, where the first retry waited for ever, and a
  response is disposed when `ShouldRetry` throws. An exception of `ShouldRetry` ends the call, also an
  `HttpRequestException`, which counted as a failed attempt. A `Retry-After` of more than 2,147,483,647 seconds waits
  `MaxDelay`; it was ignored.
- **Breaking:** With a retry policy, a POST that a server has acted on is not sent again, and neither is a PATCH or a
  request marked with `WithSafeToRetry(false)`. A server that takes an order
  and answers with 300, 301, 302 or 303 got it twice when the page behind it said 429 or could not be reached, and so did
  one whose answer a response middleware failed on. Behind a 307 or 308, which asks for the same POST elsewhere, it is
  still sent again. Mark a request with `WithSafeToRetry()` to repeat it all the same.
- **Breaking:** `RestClient` throws `ArgumentException` for a header with a line break or a NUL character in its name or
  value, from the request, an authenticator, a middleware or a body's type, and its constructor does so for one in
  `DefaultHeaders`. Such a value was sent as it stood and made a second header of its rest. Trim a key that is read from
  a file.
- **Breaking:** In the REST client, a content header given with `AddHeader` reaches the body and replaces the body's
  own; `Content-Type`, `Content-Language` and the others were dropped. The type of `WithMultipartBody`, which holds the
  boundary, is never replaced, `Content-Length` is left out, and those in `DefaultHeaders` are still ignored.
- **Breaking:** In the REST client, a body without a content type is sent: `RestRequest.BodyBytes` was lost when
  `BodyContentType` was null.
- **Breaking:** In the REST client, a `User-Agent` in `DefaultHeaders` replaces the client's own, to which it was
  appended before.
- In the REST client, the header names of a request compare without case, so `AddHeader("accept", …)` and `AcceptJson()`
  give one header, the later; and the header names of a response compare without case.
- **Breaking:** In `ExecuteAsync<T>`, a 204 or 205 answer and one to HEAD is a success without `Data`; it was a failed
  deserialization. An empty 200 or 201 still fails. `RawBytes` is kept when the JSON is malformed.
- **Breaking:** In the REST client, a body that does not decompress is a failed response with status 0 and an
  `HttpRequestException` with `HttpRequestError.InvalidResponse`, and a retry policy sends the request again when that
  is safe; it was an exception out of `ExecuteAsync`.
- In the REST client, a charset in quotes is read, a charset that .NET refuses falls back to UTF-8 where `utf-7` threw,
  and a byte order mark is not part of `Content`, so JSON behind one is read; `RawBytes` has it.
- In the REST client, the exception of `DownloadStreamAsync` carries the status in its `StatusCode`.
- A `RestClient` closes a pooled connection two minutes after it was opened, when the request on it ends.
- The `LoggingMiddleware` of the REST client masks more names of credentials: a parameter whose name contains `token`,
  `secret`, `password`, `signature`, `credential` or `apikey`, or is `auth`, `key`, `sig` or `pwd`, whatever its case,
  its escapes and its `-` and `_`, in the fragment as in the query. It masks the parameter that an
  `ApiKeyAuthenticator` adds, whatever its name, it masks user information, and it masks every bot token in a path
  where it masked the first; a host or a query that contains `/bot` is no longer cut. It writes URLs in their escaped
  form, `my%20file` for `my file`.
- No await of the REST client resumes on the caller's context, so a window that blocks on a call no longer waits for
  itself: middleware may run off the caller's context, and so may `RetryOptions.ShouldRetry` and the authenticator of a
  second attempt. One that touches a window has to go to its thread itself.
- **Breaking:** `JsonRpcConnection.RunAsync` ends when the other side goes away while a handler waits for an answer; it
  hung before. The requests whose answer has not been read fail first, with `EndOfStreamException`, and so does a later
  one. A run that is cancelled after the input has ended throws `OperationCanceledException`, where it returned.
- **Breaking:** In `JsonRpcConnection`, the handler of a notification may wait for the answer to a request it sent itself;
  the connection hung before. Reading no longer stops while such a handler runs: the messages behind it wait in memory
  without a bound, so the other side is not held back any more. When `SendRequestAsync` returns, the notifications that
  came before the answer have been handled, as before, except inside such a handler, and except when the other side has
  gone: then the answer waits for them five seconds at the most. Such a handler must still not wait for the answer to a
  request of other code, nor for one that the other side gives only after it has asked something back. The error replies
  to messages that are none wait in memory too when the other side does not read them.
- **Breaking:** In `JsonRpcConnection` a cancelled message never leaves half a frame: the token withdraws a message whose
  turn to be written has not come, and after that it ends the caller's wait only, while the message goes out whole. A send
  whose write fails throws an `IOException` around the failure, which came out as it was before; every later send does the
  same, and `RunAsync` when the input has ended. A send after a cancelled or failed run throws an `IOException` too, and
  one after `Dispose` an `ObjectDisposedException`. `Dispose` cuts a message that is being written.
- In `JsonRpcConnection`, `Dispose` fails the requests that wait for an answer with `ObjectDisposedException`; they waited
  for ever when nobody ran the connection.
- `JsonRpcConnection`: `CancelIncomingRequest` returns before the handler has seen the cancel, so a handler that cleans up
  slowly no longer stops the connection. What a callback on its token throws no longer comes out of the call.
- In `JsonRpcConnection`, an `error` that is no object fails the request, with that value as `ErrorData`; it passed for a
  success with a null result.
- In `JsonRpcConnection`, a reply that cannot be written as JSON is answered with an error, `-32603` and the reason; the
  request got no answer.
- In `JsonRpcConnection`, text that is no text no longer ends the connection: a lone surrogate or broken UTF-8 in the
  parts that every message has is answered with `-32700`, and in the message of an error it counts as absent.
- In `JsonRpcConnection`, a byte order mark before the first message is skipped, with both framings.
- **Breaking:** `ReadServerSentEventsAsync` throws for a status that is no success: an `HttpRequestException` with the
  `StatusCode`, when it is called, and the body can still be read. An error page read as a stream without events. A type
  other than `text/event-stream` is read as before, but when such a stream ends without one event, the read throws and
  names the type, also one that .NET cannot read, as `text/html;`; `SseReader.ReadAsync` reads whatever there is.
- In a server-sent event stream, a `retry` without data is given with the next event; it was lost.
- **Breaking:** In `RouteTracer`, a trace with `ContinuousMode = false` ends by itself once the destination has answered
  and each hop has had one probe answered or lost, and the names of the hops are there. It ran until `StopAsync` and probed the destination without a pause.
- **Breaking:** `RouteTracer` takes the lowest hop that the destination answered as the destination, where it took the
  first one to answer, and `HopInfo.IsDestination` is true for that hop alone.
- **Breaking:** In `RouteTracer`, the hops before the destination have a round-trip time, measured by the tracer; .NET
  gives none, and they showed 0 ms.
- In `RouteTracer` and `PingWatcher`, a probe that cannot be sent counts as lost; it ended the hop, and on some systems
  the watcher. They work where the system sends no payload of ours, as for a process without rights on Linux: their
  probes go without it there.
- `HopInfo.LastStatus` is set without a history, and it is the status of the last probe. A `HopInfo` that is made by hand
  has `IPStatus.Unknown`, whatever is added to its `Stats`.
- In `RouteTracer`, the name of a hop follows its address: it is looked up at each change, and the old one goes at once.
- In `HopInfo`, `LastUpdatedAt` moves with every probe; it stayed at the start of the hop.
- In `RouteTracer`, a tracer that starts again forgets the run before; a second start is refused also while the first
  one resolves the destination, and a tracer that is disposed meanwhile starts nothing.
- In `RouteTracer`, `IPStatus.TimeExceeded` is a router's answer, like `TtlExpired`.
- In the ping and proxy services, a call that waits when `Pinger` or `ProxyService` is disposed ends, with
  `ObjectDisposedException`; it waited for ever.
- In `DnsHelper`, the token ends a reverse lookup, which then gives the address without a name; it waited for the system.
- **Breaking:** `ProxyService.GetNewProxyAsync` ends when no provider has a proxy it has not tried, with the documented
  `InvalidOperationException`; where pings are blocked it never ended. One call pings a proxy once, asks a provider no
  more once its answer held nothing new, and asks each one ten times at most.
- **Breaking:** In `ProxyService`, a proxy provider that throws no longer keeps the others from being asked: it is passed
  over for that call and asked again by the next one. Its exception comes out only when no provider gave a list.
- In `ProxyService`, a proxy with an impossible port is dropped; it threw out of the call.
- In `ProxyModel`, a proxy with an IPv6 host can be used: `ToWebProxy` threw for it, and `ToString` writes it in brackets.
- In `ProxyModel`, names below `localhost` are private addresses, and so are `localhost.` and an address like `10.0.0.1.`,
  so `TryParse` refuses them, and a private IPv6 address stays one with a zone behind it, as in `[::1%1]`.
- `ProxyScrapeProvider` asks for HTTP proxies alone; SOCKS proxies came back as HTTP ones.
- In `Pinger`, `DnsHelper`, `ProxyService` and its providers no await resumes on the caller's context: a blocking `Ping`
  beside a `PingAsync` no longer hangs on a window's thread, and neither does a `Reset` during a fetch. An `IPinger` or
  `IProxyProvider` of the caller's may therefore be called off the caller's context. The two
  `PollResultsAsync` still report where they were called.
- **Breaking:** Swagger and its UI are mapped only in Development unless `WithSwagger()` is called; `EnableSwagger` is
  `bool?`.
- **Breaking:** `RateLimiter.UseAsync` throws `ArgumentOutOfRangeException` for a negative count and "Rate limit
  exceeded" for a sum that would overflow.
- **Breaking:** A cancelled `GetProxiesAsync` throws `OperationCanceledException` instead of returning a failed
  result. The protected `HttpProxyProviderBase.FetchStringAsync` throws on cancellation and no longer swallows
  exceptions other than `HttpRequestException` and a timeout.
- The SMTP client fails the send when the server answers `STARTTLS` with a code other than 220 or sends data after
  that reply, when `Host` holds a control character, white space, `<` or `>`, and when a reply line is longer than
  4,096 bytes. A send the server accepted is reported as successful whatever happens to `QUIT`.
- `PingWatcher.Dispose` returns after the watch loop has ended, or after the ping timeout plus one second, and never
  throws.
- `UpdatePoller` skips an update whose handler or error handler threw `OperationCanceledException`, as it skips any
  failed update, and `StartPollingAsync` returns on cancellation during the error delay. Once the poller's token is
  cancelled, a handler's exception is no longer reported, the update is not skipped and the rest of the batch is
  not passed to the handler.
- `HtmlAttribute` derives from `HtmlNode` (node type `HtmlNodeType.Attribute`) and stays sealed; `HtmlNode.OwnerDocument`
  is virtual.
- **Breaking:** `TextEncryptor.Decrypt` refuses a value in the old AES-CBC format; such values are read with
  `DecryptUnauthenticated`.
- `OuterHtml`, `InnerHtml`, `ToHtml`, `Save`, `ToString` of an element or a document and `HtmlAttribute.ToString`
  escape text and attribute values. Code that put markup into a text node to have it written as markup now gets it
  escaped.
- `InnerText` no longer decodes a second time.
- Text in `title` and `textarea` is decoded when parsed.
- A `script` element ends at its end tag, so documents with scripts now have the content after them; a `<` in raw text
  is kept as written.
- `//a/@href` and every other attribute step of a location path return attribute nodes; `Evaluate("@name", node)`
  returns a node list; a comparison with a missing attribute is false; `[@x]` and `not(@x)` see an attribute with an
  empty value; `set != value` is true when any node of the set differs (before: when none was equal), except that
  a boolean is compared with whether the set is empty, so `[@x = false()]` selects an element without `x`.
- XPath node-sets are in document order, and `preceding::*[n]` counts from the nearest node. Code that relied on
  `ancestor::*` results coming nearest first reads them in the other order.
- `EpubReader.Read` refuses a package over the default limits (10,000 entries, 64 MiB an entry, 512 MiB expanded in
  total, a compression ratio of 200); a caller passes `EpubPackageOptions` for a larger one.
- `EpubWriter.MakeCopy` reads back the book it has written without package limits, so a book read with raised
  `EpubPackageOptions` is copied.
- `EpubWriter.AddFile(string, byte[], string)` adds a file under any media type, filed by its known type when the
  media type names one in any ASCII case and written to the manifest as given. `AddFile` with `EpubContentType.Other`
  or `EpubContentType.DtbookNcx`, or with the NCX media type, throws `ArgumentException` (`Other` used to throw
  `KeyNotFoundException`), and an undefined `EpubContentType` value throws `ArgumentOutOfRangeException` (it also
  threw `KeyNotFoundException`); `Dtbook`, `Oeb1Document` and `Oeb1Css` are accepted and filed among the other
  resources.
- An EPUB 3 `<meta name="…" content="…"/>` (such as the legacy `cover` and `fixed-layout` metas) is read from its
  `content` attribute, so it names the cover and the layout, and is written back with that attribute; a `property`
  meta keeps its value in the element body.
- The cover of an EPUB 3 package is the `cover-image` property item first, then the item a `cover` meta names (EPUB 2
  keeps the meta first), and `RemoveCover` removes the manifest item of the cover it found.
- `EpubReader.Read`, `EpubPackage.Open`, `ZipArchiveExt.LoadXml` and `ZipArchiveExt.LoadHtml` throw
  `EpubParseException` for a container, OPF, nav or NCX document whose elements nest deeper than 256 levels (the root
  element is level 1), where a deep table of contents ended the process with a stack overflow.
- `EpubReader.Read` and `EpubPackage.Open` throw `EpubParseException`, with the original exception as
  `InnerException`, for a file that is not a zip archive, a corrupt entry, malformed XML and malformed values, where
  `InvalidDataException`, `XmlException`, `FormatException`, `OverflowException`, `ArgumentException` or
  `InvalidOperationException` escaped. `EpubReader.Read` refuses two manifest items with one path only where a reading
  order item or the cover image resolves to it. Invalid `EpubPackageOptions` still throw `ArgumentOutOfRangeException`
  and a disposed package `ObjectDisposedException`.
- `JobsOptions.AbandonedJobTimeout` refuses zero and negative values other than `Timeout.InfiniteTimeSpan` with
  `ArgumentOutOfRangeException`, where zero turned claim renewal off and a negative value re-enqueued every running
  job. Infinite now re-enqueues nothing and renews no claim, which every server sharing a store must then set; it gives
  up stopping a body deleted or cancelled on another server and detecting a lost claim. A timeout too long to subtract
  from the current time sweeps nothing instead of throwing, and claims renew at least 1 ms apart.
- `JobsOptions.MaintenanceInterval` and `AbandonedJobSweepInterval` accept 1 to 4,294,967,294 milliseconds or
  `Timeout.InfiniteTimeSpan` (that maintenance loop never runs) and refuse any other value with
  `ArgumentOutOfRangeException`, where zero or a sub-millisecond value spun the loop and a negative or longer one
  spun it logging an error on every pass.
- `IJobClient.DeleteAsync` on a job running in the same process cancels its body's token at once, where the body ran
  until its next claim renewal; the body's end is logged at Information as `Job {id} stopped after being deleted`
  instead of a warning that the store refused its transition. A body on another server or one that ignores its token
  still runs until it returns. A lost-claim warning whose describing read throws is still logged, naming the read's
  failure, where the read's exception failed the job.
- `FileJobStorage.PurgeJobsAsync` deletes a job's history files before its record, the kept `.corrupted-*` copies
  included, and keeps the record with its complete history, logging a warning, while a file cannot be deleted; the
  next purge tries again. Before, the record went first and a file that could not be deleted stayed behind for good.
  The warning for a missing `jobs.json` restored from its backup now says the last change to the file may be lost.
- `JobServer.StopAsync` after the token passed to `StartAsync` was cancelled waits for the workers up to
  `ShutdownTimeout` and resets the server, where it returned at once and left a later `StartAsync` doing nothing;
  concurrent `StopAsync` calls share one stop. `StartAsync` throws `InvalidOperationException` while the start token is
  cancelled or a stop has not finished, and stays a no-op on a running server. A `StartAsync` that throws (its job
  registry cannot be read) or a `StopAsync` that throws leaves the server stopped, so a later `StartAsync` starts it,
  where it reported running with no workers or refused every start.
- A `JobServer.StopAsync` during a `StartAsync` waits for that start and stops the server, where it returned at once
  and left the server running; a `StartAsync` after `Dispose` or `DisposeAsync` has begun throws
  `ObjectDisposedException`; a `StartAsync` that throws after its loops started (such as from its start log line)
  cancels them and leaves the server stopped. The server's loops start on the thread pool, so `StartAsync` returns
  before any of them runs and job bodies no longer run on the thread that called it.
- A `ServiceContainer` or scope resolve that finishes after `Dispose` (the singleton and scoped factories, and a
  transient resolved in a scope) disposes the new instance and throws `ObjectDisposedException`, where the instance
  was cached or returned and never disposed; a resolve already past the disposed check throws before running the
  factory again. `RegisterInstance` on a disposed container throws without disposing the caller's instance.
- The proxy providers' list fetch reads at most 16 MiB of a response body and treats a larger one as a failed fetch
  (null), where the whole body was buffered first; the client's timeout now bounds the whole fetch, the body
  included, and a cancellation of the caller's token still throws.
- `ProxyService` treats a provider whose list holds only `0.0.0.0` hosts as a failed provider, logging that it
  returned only `0.0.0.0` hosts, so `GetNewProxyAsync` moves on to the next provider or throws
  `InvalidOperationException`, where it threw `ArgumentOutOfRangeException`.
- `EpubArchive` opens a file with `FileShare.Read`, so other readers may open it at the same time; a stream it
  refuses as not a ZIP archive is disposed unless `leaveOpen` is set; a null argument throws `ArgumentNullException`
  naming it.
- `HtmlNodeExtensions.Remove` on an `HtmlAttribute` takes the attribute off its owner element.
- XPath `name()` and `local-name()` of an attribute return the attribute's name.
- `TextEncryptor.DecryptUnauthenticated` and `MigrateUnauthenticated` read as AES-CBC a value that starts with the
  authenticated format's version byte but does not authenticate under the key, so a value written under another key
  can rarely decode to meaningless text (and `MigrateUnauthenticated` re-encrypts it); `Decrypt` is not affected.
- A `jobs.json` restored from `jobs.json.bak` loses the last write to it: a job whose completion was that write runs
  again, and an enqueue that write acknowledged is gone.
- With a retry policy, a custom `RetryOptions.ShouldRetry` is consulted for POST, PATCH and any other request not
  safe to replay only on a 429: such a request is never replayed on another status the predicate accepts.
- `EpubWriter` stores `mimetype`; the bytes of every written book change.
- A named character reference without `;` is decoded only for the names HTML allows without one, and never in an
  attribute value before `=`, a letter or a digit, so `&lang=` in a URL stays as written.
- What an `iframe`, `noembed` or `noframes` holds is read and written as raw text, as a `script`'s is, so markup in it
  makes no elements and an open tag there no longer takes in what follows.
- `OuterHtml`, `InnerHtml`, `ToHtml`, `Save`, `ToString` and `HtmlWriter` write a tree of any nesting depth: the
  writer walks with an explicit stack and no longer throws `InvalidOperationException` past 1,024 levels; indented
  output stops indenting deeper past level 1,024.
- Writing a `script`, `style` or `xmp` element whose content holds its own end tag (`</script` followed by a space,
  `/` or `>`, in any case; built through the DOM, since a parsed document cannot hold it) throws `HtmlDomException`
  from `OuterHtml` (a comment's under such an element included), `InnerHtml`, `ToHtml`, `Save` and `HtmlWriter`,
  where the text was written as markup. `ToString()` of a document, element or comment never throws for it and
  writes that content with `&`, `<` and `>` escaped.
- The `Save` and `SaveAsync` overloads and `HtmlWriter.WriteToStream` write a character of text or of an attribute
  value that the encoding cannot represent as a numeric character reference, not as `?`.
- `HtmlParser.Parse` of input that ends before the body (an empty or whitespace string, a lone doctype, comment or
  head, or an unclosed `title`, `template` or `noscript` in the head) builds `html` with `head` and `body`, so `Body`
  is no longer null; input that reaches the body, a frameset document and a null string parse as before.
- `TextEncryptor.DecryptUnauthenticated` refuses bytes that are not valid UTF-8 and a value that authenticates.
- `HtmlWriter` writes `xmp` text verbatim (escaped before) and no longer escapes `title` and `textarea` text a second
  time.
- `string()`, `name()` and `number()` of a node-set take its first node in document order, so `name(ancestor::*)` is
  `html`.
- In raw text, a pending `<` or partial end-tag name at the end of input is kept as written.
- `SettingsStore`: `settings.json` is replaced, not rewritten. Its identity changes at every save: a file watcher sees
  a rename, a hard link to it keeps the old content, and on Windows the new file takes the folder's inherited
  permissions. A symbolic link is written through. A file whose access rules were set on the file itself, on Windows,
  loses them to the folder's. On Linux and macOS the new file keeps the old one's permission bits but belongs to the
  user and group of the process that saved it. Where the system refuses the rename (another handle on the file without delete
  sharing, a folder that takes no new file), the store writes in place as before and says so once in the log.
- `SettingsStore`: a save is refused, through `SaveFailed`, while a copy of an unreadable file cannot be written, and
  for the whole run of a store whose first read of an existing `settings.json` failed with an I/O error. Before, the
  save replaced the file with defaults.
- `SettingsStore`: an unreadable `settings.json`, one whose root is not a JSON object, and one with a section that
  cannot be read, is kept as `settings.json.corrupted-<hash>`. A process killed during a save can leave a
  `settings.json.<hex>.tmp`. The store removes neither.
- `SettingsStore`: a save flushes to disk, so it is slower (one save, median of 51 on a real disk: 86 µs without the
  flush, 5155 µs with it). On the Win32UI marshal that time is spent on the UI thread.
- `ServiceContainer`: a container no longer inherits another container's constructor choice, and a type resolved
  again after a registration was added can be built through a different constructor than before it.
- `ServiceContainer`: factories of different scoped services of one scope can run concurrently.
- `DebounceDispatcher`: a call made while an action runs now runs its own action afterwards and returns its own task;
  a call with a cancelled token is refused at once; callers that pass a cancellable token receive a task of their own.
- `PauseTokenSource`: `PauseAsync` completes when the source is resumed before any worker paused. A worker cancelled
  while paused is woken: `InterruptionToken.WaitForCancelOrPause` throws, `WaitForCancelOrPauseAsync` is cancelled,
  `Wait` returns.
- `PathHelper.CopyFileSafe` copies to a bare file name, and throws for a null, empty or root destination where it
  returned silently, also when the source is missing.
- `FileJobStorage` never reads an unreadable file as empty: it restores the file from its backup, or throws
  `JobStorageCorruptedException` (a job's history file restarts empty instead). Every write keeps the previous content
  as `<file>.bak` beside `jobs.json`, `recurring.json` and each history file, and an unreadable copy is kept as
  `<file>.corrupted-<hash>`. Deleting `jobs.json` by hand no longer empties the queue while `jobs.json.bak` exists:
  delete both.
- `JobServer.StopAsync` returns after `JobsOptions.ShutdownTimeout` even when a job has not ended. That job stays
  `Processing`, its claim is no longer renewed, and it runs again only after `AbandonedJobTimeout`; the outcome it
  writes after that is refused.
- A running job's worker renews its claim every `AbandonedJobTimeout / 4` in `FileJobStorage`, so a job that runs
  longer than `AbandonedJobTimeout` on a live server is no longer run a second time, and a completion from a worker
  that lost its claim is refused. The cost: a body that ignores the cancellation of its timeout keeps its claim while
  its process lives, so it stays `Processing` and holds a worker until the process ends, where the sweep used to run
  it again after `AbandonedJobTimeout`. `EfCoreJobStorage` keeps neither claims nor heartbeats yet.
- Every state change the executor writes is checked: a transition the store refuses writes no history entry and starts
  no continuation, and is logged as a warning.
- A recurring occurrence fires once when several servers share a store, a recurring job removed while a scheduler was
  firing it stays removed, and `TriggerRecurringAsync` no longer writes an older schedule over a scheduler's advance.
- A permanently failed, cancelled or deleted parent fails its whole continuation chain, not only its direct
  continuations: a client cancel of a job that is not running and a delete in any state fail every continuation
  below it, and a requeue of the parent does not bring them back.
- `IJobClient.DeleteAsync` on a running job stops it: its worker's next claim renewal finds the claim gone and cancels
  the body, on whichever server it runs. `CancelAsync` stays process-local.
- Every process sharing a job store directory must run this version or later, with the same `AbandonedJobTimeout` and
  clocks that agree: an older build drops the claims when it rewrites `jobs.json`, so the newer servers' running jobs
  are cancelled at their next renewal and run again after the sweep. Stop an older process before a newer one starts
  on the same directory.
- Code that serialises a `JobRecord` with reflection-based `System.Text.Json` (a dashboard endpoint, for example) now
  also emits `claimId` and `heartbeatAt`, because that serializer honours `[JsonInclude]` on internal properties.
- **Breaking:** `GifQuantizerKind` and `GifDither` (`Darkraise.Imaging.Codecs.Gif`) are replaced by `PaletteQuantizer`
  and `PaletteDither` in `Darkraise.Imaging.Codecs`, with the member names unchanged (`MedianCut`, `Wu`; `None`,
  `FloydSteinberg`, `Ordered`); `GifEncoderOptions.Quantizer` and `Dither` take the new types and GIF output is
  byte-identical.
- `CodecRegistry.CreateDefault()` holds ten codecs (ICO, CUR, TGA, PNM and QOI after WebP), so the registry's sniff
  read is 22 bytes.
- BMP decoding follows libnsbmp where it differed (owner ruling of 2026-12-07 on
  `tools/conformance/bmp_outcome_changes.json`):
  - A BMP that ends inside its pixel data decodes with the warning `bmp.truncated`, its missing pixels transparent
    black, instead of failing with `MalformedFileException`.
  - A pixel no RLE4 or RLE8 command paints is transparent (0, 0, 0, 0), not opaque black.
  - Alpha is honoured for more mask layouts: `BI_BITFIELDS` with an alpha mask in a 56, 108 or 124-byte header,
    whatever the order or width of the masks (swapped colours, 4, 7 or 10-bit channels, 16-bit 4-4-4-4 and 1-5-5-5).
  - A 16-byte header, a 2-bit image, a 16-bit image under a 12-byte header and compression 4 at 24 bits (OS/2 RLE24)
    decode instead of failing; compression 6 at 32 bits is read as `BI_ALPHABITFIELDS`, so such a file is refused only
    when one of its masks is not one run of bits.
- **Breaking:** `CodecRegistry.CreateDefault()` holds `WebPCodec`, so the default registry decodes and encodes WebP. A
  host WebP codec added after `CreateDefault()` at `CodecPriority.Default` now loses to `WebPCodec`, because codecs of
  equal priority resolve in the order they were added; one added above `CodecPriority.Default` still takes WebP.
  `EngineOptions.WebPUnavailableNote` and `ExportService.NoWebPEncoderNote` remain for a registry with no WebP
  encoder. Consumers: darkfoto and darkraise-modder add their WebP codec above `CodecPriority.Default` or drop it.
- `GifEncoderOptions.Dither` is a `PaletteDither` (`None`, `FloydSteinberg`, `Ordered`) instead of a `bool`, and
  `LoopForever` is replaced by `LoopCount` (plays, 0 forever). `CodecRegistryBuilder.AddWindowsCodecs()` skips
  `WicGifCodec` on a builder from `CodecRegistry.CreateDefault()`, whose `GifCodec` now decodes too; a host adds
  `new WicGifCodec()` above `CodecPriority.Default` to keep WIC for GIF.
- A `Panel` or `ContainerControl` with no layout, and a `Window`, no longer arrange their hidden children. A hidden
  child keeps its last bounds until it is shown; showing it lays the host out, which arranges it at the size of that
  moment.
- `GitBlame.ReadAsync` resolves its revision once and returns the lines of the file as committed; a path with a textconv
  driver (Git for Windows sets one for `.docx` and `.pdf`) used to return the converted text. On Windows a path holding
  `\` now throws `ArgumentException`, as `GitTree.ReadBlobAsync` does; `git blame` used to accept it.
- `GitDiff.ReadUntrackedAsync` reports a file over `DiffOptions.MaxBytes` as binary when its first 8,000 bytes hold a NUL;
  it used to report every such file as truncated.
- `MergePanes`: ticking every conflict of one side is one edit, so one undo reverts it, except where an empty conflict
  starts on the line of the one below it: then each conflict is its own edit.
- `DiffView` lays out a diff of more than 20,000 lines or 1,000,000 characters on the thread pool, showing "Preparing
  diff…" meanwhile, and draws, highlights and measures only the visible part of a line over 1,000 cells.
- `CodeDisplay` joins its whole text only when `Code` is read after an edit, and an edit recomputes search matches and
  bracket depths only for the lines it touched and the lines painted.

- `RepositoryWatcher` watches the work tree and the git directory as separate roots: the work-tree root drops paths
  under its own `.git/`, and its buffer overflow is reported as `WorkingTree` rather than `Full`, with a back-off
  between such reports (3 s doubling to 30 s, reset after a quiet minute). A git root's overflow is still `Full`.
- `RepositoryWatcher.SuppressDuringWrite()` returns `WriteSuppression`, which implements `IDisposable`, in place of
  `IDisposable`.

- `Darkraise.Win32UI` windows repaint only what changed: `Invalidate()`, `InvalidateBoxStyle()` and `Enabled` on a
  visual node dirty its box plus its shadow and focus-ring reach (at least 32 px), and the window paints that
  rectangle on a `RetainContents` render target, skipping nodes outside it; geometry, visibility, tree, theme, zoom
  and DPI changes, effects and backdrop blur still repaint the whole window. A control that paints beyond its box
  overrides `Control.InvalidatesWholeWindow`. `FrameScheduler` invalidates each control whose tick changed its
  visuals instead of the whole window, ticks every 15 ms without `timeBeginPeriod`, and stops its timer once nothing
  is registered. Text measurements are cached in a 2048-entry least-recently-used cache. `DRUI_PARTIAL_REPAINT=0`
  and `DRUI_PAINT_CULLING=0` switch the partial paint and the culling off; `DRUI_OUTLINE_DIRTY=1` outlines each dirty
  rectangle.
- `Control.ReleaseMouseCapture()` ends the armed press without a mouse-up or a click, as a real window already did
  through `WM_CAPTURECHANGED`; a second mouse button no longer replaces the first button's press; `DiffView` keeps
  the first hunk actions (Stage before Discard) when the header is too narrow for all of them.
- `CommitGraph` hands its `LaneColor` hook author-avatar colors over the whole non-negative `int` range (previously
  0-7; the value modulo 8 is unchanged), so a hook wraps the value by its own palette: a hook that indexes a palette
  directly must wrap the value first. Without a hook the default avatar colors may change, because the theme fallback
  wraps by the chart palette length (5). `MergeView` no longer raises
  `CurrentConflictChanged` when a new `Document` leaves the current conflict at -1, as it already was. An
  unconstrained `DiffView` measure now includes the border and `Padding`.
- Win32UI layout honours child margins everywhere: `DockLayout`, `GridLayout` and `CanvasLayout` now offer a child the
  space minus its `Margin`, reserve the margin, and arrange the child inside it, as `StackLayout`, `FlowLayout`,
  `ToolBarLayout` and `UniformGridLayout` already did, and a container with no layout manager, which already reserved
  a child's margin, now arranges the child inside it too. A margin that was set and
  silently ignored now applies, `.drui` markup included (`DramlBuilder` maps `Margin`), so a docked, gridded or canvas
  child authored with a margin moves. The `Animate` and `Transition` wrappers apply the `Margin` of the child they
  wrap too.
- Win32UI controls that paint inside their content box and size from their content now measure their own `Padding`
  and border: `Label` (a wrapped label wraps inside its padding), `CheckBox`, `RadioButton`, `Icon`, `Image`,
  `Divider` and `InputOTP`; `Animate` and `Transition` place their child inside their own `Padding` and border.
  The protected `Control.InflateByBoxInsets` is the shared rule for
  custom controls. `CheckBox` and `RadioButton` no longer add their own `Margin` to their measured size, which their
  layout already reserves.
- A Win32UI `Panel` with a border arranges its children inside it, the content box the renderer paints into, and
  measures the border around them, so a bordered `Card` or panel that hugs its content is 2 px larger and its
  content moves in by 1 px. Until now only an explicit `BorderThickness` inset the children. Field composites
  (`AdornedInput`, `NumberInput`, `PasswordInput`, `TagsInput`, `DateInput`, `DatePicker`, `DateRangePicker`,
  `TimePicker`), whose inner field already allows for the border, and `SidebarItem`, whose border comes and goes
  with its state, keep their children spanning the border. Setting `Padding`, `Margin`, `BorderColor` or
  `ShowBorder` now lays out the host again.
- `Darkraise.Imaging.Editor` looks and sizes anew (spec 2026-10-14): icon-only buttons are square; controls are about
  10 to 15 percent smaller, from one `EditorMetrics`; the tool rail is grouped, with variant flyouts, the active-tool
  bar and color chips at its foot; option strips use scrub fields and a brush-tip preview; panel headers are small
  capitals with a summary while collapsed, and Layers and History share one tabbed group; layer rows are 24, 30 or 48
  px with larger thumbnails, mask thumbnails, link and clip marks and a blend and opacity line; adjustments are glyph
  tiles; Curves in Properties has channel buttons over the luma histogram; Develop has gradient tracks, a preset
  thumbnail grid and section power switches; the checkerboard follows the theme, lies inside the document only and
  sits on a chosen surround; rulers read theme tokens. `PanelLayoutSettings.Order` and `Visible`, stored before and
  never read, are now applied.
- **Breaking:** `Darkraise.Imaging.Editor` features are opt-in. `EditorSessionOptions.ShowDevelop`,
  `ImageEditorSession.ShowDevelop` and `ImageEditorWorkspace.ShowsDevelop` are gone: a host that showed everything
  sets `Features = EditorFeatures.All`, and one that set `ShowDevelop = false` lists the flags it wants.
  `EditorMenuSource` takes the features as its third argument. `EditorMenus.Build` returns only the menus and rows
  the features enable, no Filter menu and no Save Selection… or Load Selection… row, and lists Distort and
  Perspective in Edit after Free Transform. `PanelRegionView.Build` takes the features.
  `ImageEditorWorkspace.QuickMask` throws without `EditorFeatures.QuickMask`. A workspace's `CommandDispatcher`
  ignores a registration its features disable, so a host's `CommandId.Preferences` needs
  `EditorFeatures.Preferences`. `FakeEditorSettingsStore` is `InMemoryEditorSettingsStore`, in the editor.
  `CommandDispatcher`, `ShortcutManager`, `ShortcutResolver.Resolve` and `LayerActions` each gained an optional
  parameter, which is source compatible but needs a rebuild of code compiled against an earlier package.
  `ToolManager.OptionsFor` returns null for a tool the features disable.
- `Darkraise.Win32UI` automation: `Keyboard.ReleaseAll()` releases every held modifier key and mouse button;
  `JobObject` kills every process assigned to it when it closes; `DetachedProcess.Start` starts a program with no
  console window, in its own process group and outside the caller's job when the job allows it;
  `ProcessHelper.AllowSetForeground` passes this process's foreground right to another;
  `ConsoleControl.EnableCtrlC()` undoes an inherited "ignore Ctrl+C".
- `Darkraise.Win32UI` automation: `AutomationDialog.Show` and `AutomationDialog.ShowInput` take a
  `CancellationToken`; cancelling it closes the open dialog and throws `OperationCanceledException`, whatever buttons a
  message box has. `JobObject(allowBreakaway)` lets the job's processes start children outside it, and
  `JobObject.Terminate(exitCode)` ends every process in the job. `DetachedProcess.StartTracked` starts a program like
  `Start` and returns a `StartedProcess` that reports its exit and exit code; `showWindow` gives a console program a
  console window of its own.
- `LogView` (`Darkraise.Win32UI.Controls`): a virtualized, append-only list of log lines with Info, Warning and Error
  levels, a line cap (`MaxLines`, default 10000), tail following while scrolled to the bottom, and `LineActivated` on
  click or Enter. The Win32UI Demo shows it under LogView.
- `NodeGraph.ConnectionDropped`: a drag-to-connect from a source handle released on empty canvas (past the drag
  threshold, over no visible node) reports the source node, its handle and the drop point in graph space.
- `Darkraise.Win32UI` automation: `TemplateCache.Get` decodes a template outside the cache's lock, so a call for one
  file no longer waits while another file decodes; callers asking for the same version of one file still share one
  decode. An image whose decode was under way when `TemplateCache.Clear` ran is returned to its callers but not cached.
- `Darkraise.Win32UI` automation: the `minScore` searches of `ImageFinder` find exactly what scoring every position
  finds, so thin masked icons and templates with an odd side are no longer missed, and they are much faster: for a 979x116
  template in 1980x1153 pixels of a screen, `Match` and `Find` take about 0.05 s where it is found, and where it is absent
  about 0.05 s at a `minScore` of 0.95 and 0.3 to 0.5 s at 0.9; they took over 6 s. `MatchAll` and `FindAll`, which cannot
  stop at a perfect match, take about 0.4 to 0.7 s at 0.9, found or absent. Averages of pixel blocks, from 16x16 down to
  2x2, rule out the positions that cannot reach the score; the score and the order of the matches are unchanged.
- `Darkraise.Win32UI` automation: every search of `ImageFinder` looks at its token before each comparison of the whole
  template and not only once per row, which with a large plain template went on for seconds after a cancellation.
- `TriggerManager`: `Add*` and `Remove*` work while the loop runs, applied on its message thread before they return
  (5 s, then `TimeoutException`), and hooks are installed when the first trigger needing them arrives and removed
  when the last one leaves. A hook that fails to install makes `Add*`, `Run` and `RunAsync` throw
  `AutomationException` instead of only reaching `AutomationFaults`; `RunAsync` now returns once the hooks are in.
  The loop blocks in `MsgWaitForMultipleObjectsEx` instead of polling every 10 ms; window scopes are matched on the
  message thread when the foreground window changes, not inside the keyboard and mouse hooks; WinEvents for anything
  but a whole window are ignored; low-level hooks are installed afresh every 10 minutes. Edge triggers read each
  monitor's own edges (an edge another monitor continues is none) and fire once per visit instead of on every move.
- `Darkraise.Win32UI` automation: MSAA runs on source-generated COM (`IAccessible` is a `[GeneratedComInterface]`,
  children come from `AccessibleChildren`), so `UIElement` and `UIElementFinder` are NativeAOT-safe and lose their
  `RequiresDynamicCode` and `RequiresUnreferencedCode` attributes. `UIElement.Invoke`, `SetValue`, `Select` and
  `Focus` (and `Expand`, `Collapse` and `Toggle`, which invoke) throw `AutomationException` when the element refuses,
  instead of doing nothing, and `ObjectDisposedException` on a disposed element. `UIElementFinder` skips invisible
  and offscreen elements by default, and skips an element whose role, state or name cannot be read, with its subtree,
  instead of ending the search (an object that has no name to give stays readable). `UIElementFinder.FindAll` also
  returns the matches below a match, in pre-order. The
  `ImageMatch` constructor throws `ArgumentOutOfRangeException` for a score that is NaN or outside 0 to 1. The
  `tolerance` searches of `ImageFinder` fill `ImageMatch.Score`.
- `Keyboard.SendKeys`: a brace key's repeat count above 1000, such as `{Enter 2000}`, throws `ArgumentException`
  before anything is sent, instead of pressing the key that many times.

- Dialog Enter and Escape routing. The focused control now gets both keys before the dialog does:
  - On a `WindowDialog`, Enter on a focused button activates that button and Escape closes an open dropdown first.
    `Window.PreviewKeyDown` and `Window.AppPreviewKeyDown` are offered both keys on a `WindowDialog`, as on any
    window, and can swallow them: an application hook that claims a bare Enter or Escape now also claims it on the
    themed dialogs.
  - A preset `WindowDialog` opens with focus, and the focus ring, on Cancel where it has one, so a reflexive
    Enter cancels an OK/Cancel or Yes/No/Cancel dialog instead of committing it.
  - `WindowDialog.DefaultButton` and `ModalDialog.DefaultButton` are clicked by an Enter nothing else claims.
  - Enter typed in a text field with no `Submitted` handler, and Escape typed in one with no `Cancelled` handler,
    reach the enclosing dialog. Enter in a `NumberInput` commits the value and then reaches it.
  - A `ModalDialog` opens on the first focusable control in its body, else on its default button.
  - An Enter or Escape nothing claims no longer leaves an open modal, drawer or popover.
    With nothing focused, Enter and Escape now reach any `Window.OnKeyDown`.
  - `Collapsible` no longer toggles when Enter or Space is pressed on a control inside its body.
- **Breaking:** `Darkraise.Imaging` is no longer a project or a package: its code is part of `Darkraise`, under the
  same `Darkraise.Imaging.*` namespaces, and its Windows half is in `Darkraise.Win32UI`.
  - Replace a `ProjectReference` or `PackageReference` to `Darkraise.Imaging` with one to `Darkraise`; a host
    that wants JPEG, TIFF and GIF or text also references `Darkraise.Win32UI` (`net11.0-windows`) and creates its
    engine with `EngineOptions.UseWindowsImaging()` (`using Darkraise.Win32UI.Imaging;`). Without it an engine
    has no system codecs and no text backend.
  - `Darkraise.Imaging.Windows.WindowsImaging` is `Darkraise.Win32UI.Imaging.WindowsImaging`; `WicFactory`,
    `WicDecoder`, `WicEncoder` and the DirectWrite types are in `Darkraise.Win32UI.Imaging` too.
  - `ExportService` comes from `EngineRuntime.Export`; `TextParametricContent`'s constructor takes the text
    backend; `DecodedImage`, `MetadataBlocks` and `PixelDepthOption` moved from `Darkraise.Imaging.Formats.Wic` to
    `Darkraise.Imaging.Formats`, `ChromaSubsampling` to `Darkraise.Imaging.Pixels` and `TiffCompression` to
    `Darkraise.Imaging.Codecs.Tiff`.
  - `Darkraise.Imaging.Benchmarks` and its runner target `net11.0-windows`; `Darkraise.Imaging.Testing`'s
    `TestEngines.Create` no longer registers the Windows backends: a Windows test host calls
    `TestEngines.Use(CodecRegistry.CreateDefault().ToBuilder().AddWindowsCodecs().Build(), WindowsImaging.Text,
    WindowsImaging.Fonts)` once.
- **Breaking:** the engine's image formats go through the codec module (see Added); the old `Formats` codec seam is
  removed with no forwarding (see Removed).
  - `EngineOptions.Codecs` is a `CodecRegistry?` (null: `CodecRegistry.CreateDefault()`), and
    `EngineRuntime.Codecs` and `DocumentManager.Codecs` return it. `EngineOptions.SystemCodecs`,
    `EngineOptions.WebPEncoder` and `EngineRuntime.WebPEncoder` are removed: register a WebP `IImageCodec` that
    encodes instead. `UseWindowsImaging()` adds the WIC codecs to the host's registry (or the default one) at
    `CodecPriority.SystemFallback`, behind any portable codec for the same format.
  - Open and place detect with `DocumentFormatSniffer` (`.dfp`, PSD and camera raw keep their own paths) and decode
    everything else through the registry. A file over the document limits fails with
    `LimitExceededException` instead of `MalformedFileException`; a codec's unexpected exception fails it with
    `CodecFaultException`.
  - `ExportSettings.Format` is the codec's format id (`"jpeg"`, `"png"`, `"tiff"`, `"webp"`, `"gif"`), lower-cased
    on construction; preset files written with the old enum names (`"Jpeg"`) still load. `ExportFormatOption`
    carries `FormatId`, and `ExportFormats.For` takes the registry. Export encodes through
    `CodecRegistry.Encode`.
  - Metadata: a document carries its EXIF, XMP and IPTC-IIM blocks (`DocumentMetadata.IptcBlock` is new) and Preserve
    export writes them through the codec. A WIC-to-WIC export no longer copies maker-specific blocks outside EXIF;
    `export.metadata-not-carried` names each held block the target codec cannot write.
  - `IRawDecoder.DecodeCameraSpace` takes an `IPixelSink`; `WicDecoder.DecodeToSink` writes to an `IPixelSink`.
    `ChromaSubsampling` is in `Darkraise.Imaging.Pixels` and `TiffCompression` in `Darkraise.Imaging.Codecs.Tiff` (both
    were in `Darkraise.Imaging.Formats`).
  - `ExportSettings` refuses a `Format` its `Options` are not written for (`"png"` with `JpegOptions`), and
    `ExportPresetStore.Load` treats a preset file holding one as corrupt. A document's IPTC block is saved in
    `.dfp` as `metadata/iptc.bin`.
  - `Darkraise.Text.Epub` is `Darkraise.Documents.Epub` (and `.Format`), with the same type names.
  - Consumers at 2.0: darkhold replaces its `Darkraise.Text.Epub` usings with `Darkraise.Documents.Epub` (six source
    files and one test file); darkfoto and darkraise-modder move their codec plug-ins onto `IImageCodec` registered
    through `EngineOptions.Codecs`, replace `IWebPEncoder` with a WebP codec that encodes, keep
    `UseWindowsImaging()` (it now extends the registry they pass), and read Store codec status from
    `WindowsCodecStore.Query()`.
- **Breaking:** `Darkraise.Win32UI` public names changed so that every naming rule passes.
  - `Darkraise.Win32UI.Controls`: `Single` is `One` in `ListSelectionMode`, `CalendarSelectionMode`,
    `TreeSelectionMode` and `DataGridSelectionMode` (also in `.draml` markup: `SelectionMode="One"`);
    `MouseWheelEventArgs` is `MouseWheelInput`; `IconKind.Pointer` is `PointerHand`; the layout primitive
    `Stack` is `StackPanel` (`View.Stack` and the markup element `<Stack>` keep their names).
  - `IconKind` loses 14 deprecated alias members, which renumbers every later member (persist the name, not
    the integer); use the member that draws the same icon: `ArrowDownAZ`,
    `ArrowDownZA`, `ArrowUpAZ`, `ArrowUpZA`, `Axis3d`, `FileAxis3d`, `Grid2x2`, `Grid2x2Check`, `Grid2x2Plus`,
    `Grid2x2X`, `Grid3x3`, `Move3d`, `Rotate3d`, `Scale3d` (dropped: `ArrowDownAz`, `ArrowDownZa`, `ArrowUpAz`,
    `ArrowUpZa`, `Axis3D`, `FileAxis3D`, `Grid2X2`, `Grid2X2Check`, `Grid2X2Plus`, `Grid2X2X`, `Grid3X3`,
    `Move3D`, `Rotate3D`, `Scale3D`).
  - `Darkraise.Win32UI.Controls.CodeHighlighting`, `.Symbols` and `Darkraise.Win32UI.Theming`:
    `TokenKind.String`, `SyntaxTheme.String` and `SyntaxTokens.String` are `StringLiteral`; `SymbolKind.Object`
    is `ObjectLiteral`; `LexerCursor.Pos`, `TokenizerState.Context` and `TokenizerState.Data` are properties.
  - `Darkraise.Win32UI.Draml`: `DramlSetter.Int`, `Double` and `String` are `WholeNumber`, `Number` and `Text`.
  - `Darkraise.Win32UI.Automation`: `CaptureFlags`, `AutotextFlags` and `FindWindowFlags` are `CaptureOptions`,
    `AutotextOptions` and `FindWindowOptions`; `WindowTriggerEvent.ActiveNew` and `VisibleNew` are
    `ActiveCreated` and `VisibleCreated`; `Mouse.ClickEx` is `ClickWith`; `FileWatchEventArgs` and
    `WinEventArgs` are `FileWatchChange` and `WinEventInfo`; `AutotextPostfix.Char` is `Character`;
    `KeyCode.Decimal` is `NumPadDecimal` (the key name `"Decimal"` still parses); `OsVersion.MinWin10_1607`,
    `MinWin10_1809`, `MinWin10_1903`, `MinWin11_22H2`, `MinWin11_23H2` and `MinWin11_24H2` are `MinWin10V1607`,
    `MinWin10V1809`, `MinWin10V1903`, `MinWin11V22H2`, `MinWin11V23H2` and `MinWin11V24H2`.
  - `PaintEventArgs`, `TreeDragEventArgs`, `TreeNodeRenameEventArgs`, `TabClosingEventArgs`,
    `WindowClosingEventArgs`, `DialogClosingEventArgs` and `TriggerEventArgs` derive from `System.EventArgs`.
  - Override parameters take the names their base declares (a caller passing them by name changes): `area` is
    `contentArea` in the `OnPaintContent` and `OnPaintForeground` overrides of `AppBar`, `ColorSwatchButton`,
    `DockPane`, `Image`, `ImageView`, `InputGroup`, `NotificationCard`, `NumberInputStepper`, `StatusBarItem`,
    `SystemCaptionButton`, `Textarea`, `Window`, `WindowDialog` and `WindowTitleBar`; `mx` and `my` are `x` and
    `y` in `NumberInputStepper.OnMouseMove`, `OnMouseDown` and `OnMouseUp`.
  - `ThemeRenderer` is a static class: call `ThemeRenderer.DrawText(...)`. `ThemeRenderer.Instance`, the
    protected `Control.Renderer` and the `Renderer` property of `TreeViewItemContext`, `TabStripRenderContext`,
    `TabMeasureContext`, `DataGridHeaderPaintContext` and `DataGridCellPaintContext` are removed, and
    `TabGlyphLayout.PaintHeaderContent` no longer takes a `renderer` argument.
  - Members that read no instance state are static, so they are reached through the type: `Control.Tokens`,
    and on `ThemeTokens` `SelectionFillFor`, `SubtleForegroundFor`, `DisabledOpacity`, `ReadOnlyOpacity`,
    `FocusHaloAlpha`, `FocusHaloWidth`, `FormLabelGap`, `ScrimOwnerDim`, `ScrimModalBackdrop`,
    `ScrimMediaHover`, `ScrimMediaRest`, `MotionMicroMs`, `MotionStateMs`, `MotionOpenMs`,
    `MotionExpressiveMs`, `MotionLargeMs`, `HoverOutMs`, `MotionExitFactor`, `RadiusPill` and `FontFamilyMono`
    (`ThemeTokens.MotionMicroMs`). Also static: `ListBoxItemContext.DrawIcon` and `TreeViewItemContext.DrawIcon`
    (the overload with a colour), `Control.ResolveColor`, `Control.ResolveColorSet` and
    `Control.ResolveFontSize`.
- **Breaking:** Windows automation and crash dumps moved from `Darkraise` to `Darkraise.Win32UI`, with new
  namespaces: `Darkraise.Automation[.*]` → `Darkraise.Win32UI.Automation[.*]`, `Darkraise.Diagnostics` →
  `Darkraise.Win32UI.Diagnostics`. A consumer of these types now references `Darkraise.Win32UI`.
  `Darkraise.Win32UI` targets `net11.0-windows`, so a project that used Automation from a plain `net10.0` project
  must retarget to `net11.0-windows` (or stay on the 1.x packages). `Darkraise` is portable: it builds and its
  tests pass on Windows, Linux and macOS. Every package moves to 2.0.0.
- **Breaking:** `EpubFile.AbsolutePath`, `Href`, `MimeType` and `Content` are `required`: an `EpubTextFile` or
  `EpubByteFile` built outside the library sets all four in its initializer.
- `DibV5.Encode` and `DibV5.EncodeLegacyDib` throw `ArgumentOutOfRangeException` for an empty size and
  `ArgumentException` for a buffer shorter than the image, instead of `FileFormatException`; the engine's PNG encoder
  does the same.
- The DirectWrite text layouts throw `ObjectDisposedException` when used after `Dispose`.
- A PNG's `iCCP` profile or `iTXt` XMP packet whose zlib stream is cut short, lacks its checksum or has bytes after its end is
  dropped instead of kept in part.
- `Darkraise` (core) builds with `TreatWarningsAsErrors` and `AnalysisLevel=latest-recommended`, the engine
  included. Five rules that would force a public rename or move are off for core
  (`src/Darkraise/.editorconfig`), and `CA1822` checks only non-public members.
- `Darkraise.Win32UI` builds with `TreatWarningsAsErrors` and `AnalysisLevel=latest-recommended`, with no rule
  turned off.
- `AlertDialog.ConfirmText` and `CancelText` override `ModalDialog`'s properties instead of hiding them, so a
  text set through a `ModalDialog` reference reaches the buttons. Their declared type is `string?`; they never
  return null, and a null assigned to them becomes the default text.
- `DarkraiseApplication` and `ContextMenu` implement `IDisposable` (`Dispose()` and a protected virtual
  `Dispose(bool)`), releasing the cancellation source and popup they own.
- `ScreenCapture` returns an empty image, and `ImageLoader.LoadFromFile` throws, when the native call that reads
  the pixels or the size fails, instead of returning an all-zero image.
- `OpfReader` (reached through the EPUB readers) throws `EpubParseException` instead of `System.Exception` for
  an unsupported EPUB version; the message gains the "EPUB parsing error: " prefix, and code catching
  `Exception` still catches it.
- `Darkraise.Documents.Epub` and `Darkraise.Documents.Epub.Format`: public members that can be absent are now annotated
  nullable: `EpubBook.Title`, `EpubBook.CoverImage`, `EpubChapter.Id`, `EpubChapter.AbsolutePath`,
  `EpubChapter.RelativePath`, `EpubChapter.HashLocation`, `EpubChapter.Title`, `EpubChapter.Parent`,
  `EpubChapter.Previous`, `EpubChapter.Next`, `EpubArchive.FindEntry`, `ZipArchiveExt.TryGetEntryImproved`,
  `EpubWriter.AddChapter` parameter `fileId`, and the members of the format models.
- `Darkraise.Text.Ini` (and `.Core`) and `Darkraise.Text.Structured` (and `.Models`, `.Builders`): lookups that
  can miss and members that can be absent are now annotated nullable. `Block.Children` is now an empty list
  instead of null.
- HTML node, child and attribute collections guard their state with `System.Threading.Lock` instead of a
  `ReaderWriterLockSlim` each, so an element no longer holds two undisposed reader-writer locks; concurrent
  readers of one collection now take turns.
- `TextEncryptor` derives its key with `Rfc2898DeriveBytes.Pbkdf2`, which yields the same bytes, so existing
  ciphertext still decrypts.
- `ServiceContainer` reports the full type name as `ObjectDisposedException.ObjectName`, and `SpanWriter`'s
  `ArgumentOutOfRangeException.ParamName` is now `value` (was `_position`).
- `JobRetryAttribute.RetryBaseDelaySeconds` now defaults to `0`, meaning "no preference", rather
  than `30`. The property was previously never read, so no behaviour depended on the old
  default; keeping it would have made every `[JobRetry(n)]` job start overriding a configured
  `JobsOptions.RetryBaseDelay` the moment the property became live.
- `IJobClient.CancelAsync` takes a `CancellationToken`. New API, no migration.
- **Behaviour change:** `JobTimeoutAttribute` and `JobsOptions.JobTimeout` now apply to
  `IJob<TArgs>` implementations, which they never did. `JobTimeout` defaults to 30 minutes, so
  any typed job that has been quietly running longer will now be cancelled and retried. Set an
  explicit `[JobTimeout]` or raise the option before upgrading.
- `Darkraise.Imaging.Editor`: `ImageEditorSession.Commands`, `Status` and `ShowExportDialogAsync`,
  `EditorHost.Documents` and the one-argument `ImageEditorWorkspace` constructor are removed; their
  replacements are on the workspace.
- `Darkraise.Imaging`: a raw open with no raw decoder is refused before the file is read; whole decoded bands
  skip the sink's band buffer.
- `Darkraise.Imaging` reads and writes PNG and reads BMP with its own managed codecs on every OS; WIC no longer
  handles either. **Behaviour changes:** a 16-bit
  greyscale PNG opens at 16 bits per channel (WIC reduced it to 8); a PNG's `eXIf` block is read into the
  document's metadata and its XMP packet is kept as written; a PNG with truncated or corrupt image data is
  refused with `MalformedFileException` instead of opening degraded; an exported PNG holds the same pixels in
  different bytes; a BMP with a 52-byte header opens.
- `Darkraise.Imaging`: an atomic save renames with `File.Replace` or `File.Move` and no longer calls `kernel32`.
  The rename of a file that did not exist before is no longer flushed to disk, so a power cut right after a
  first save can lose it. `DiskFullException`'s free-byte figure is read from the path's root: it reads 0 for a
  UNC destination, and for a folder mounted as a volume, or on Linux and macOS a separately mounted filesystem
  such as `/home` or `/Volumes/<disk>`, it reports the root filesystem's free space instead.
- **Breaking:** the `CaptureOptions` parameter of `ScreenCapture.CaptureWindow` and of the window overloads of
  `ImageFinder.Find`, `FindAll` and `Wait` is named `options` (was `flags`), and that of `OcrFinder.Find`,
  `Recognize`, `Wait` and `FindAll` is named `captureOptions` (was `captureFlags`). Only a call that names the
  argument changes.
- `DarkraiseApplication` disposes itself when `Run` or `RunAot` returns, and when a second instance hands its
  arguments to the first. A later `Dispose` is harmless; an override of `Dispose(bool)` must tolerate a second call.
- `TriggerManager.Stop` called from an action running on the manager's own message thread
  (`TriggerOptions.UseThreadPool = false`) returns at once instead of waiting 5 s for itself.
- `Darkraise.Win32UI`: `Slider` paints its track one visible step above its host instead of in `SurfaceSunken`, which
  matched a sidebar's own colour and nearly vanished on a dark page (1.05:1 against `Background`).
- `Darkraise.Imaging.Editor` visual pass: every option strip names its tool and is empty in Develop, the strips
  fit beside the Layers|Develop switcher at 1,800 px, the four scrolling dialogs are as tall as their rows, colour
  fields are pickers that never open blank, Rotate Canvas pairs a dial with its number, dialog numbers carry their
  unit and spin buttons and fill their column, the Adjustments buttons wrap, the panel column is inset from its
  grip, empty states are muted, and every label spells "Color".
- **Breaking:** `KtexDecoder.TryDecode` returns false for a texture that holds fewer than half of level 0's bytes; it
  returned a mostly transparent image.
- **Breaking:** `KtexFile.Decode` throws `DstFormatException` for such a level, for one with a negative dimension and
  for one too large for an array; it returned a mostly transparent image or threw `OverflowException`.
- **Breaking:** `KtexFile.Decode` throws `DstFormatException` for a pixel format number that does not decode (3, 6, 7
  and 8 to 31); it threw `NotSupportedException`.
- **Breaking:** `Zlib.UnpackZL` and `Zl01Stream.Decompress` throw `ResFormatException` when the stream does not
  inflate to exactly the size its header declares, or the header declares more than an array can hold. `UnpackZL`
  returned whatever inflated; `Zl01Stream.Decompress` returned a buffer of the declared size, cut or padded with
  zeros. `UnpackZL` reads the size of a `ZL01` block little-endian and of a `ZL02` block big-endian. The rule
  reaches their callers: `DatFileLoader.FromDatFile` refuses such a DAT file, which ends
  `ModComparator.CompareModsAsync` and the `ScanCollectibleModsAsync` loop that called it with that exception, and
  `GaiFrameDecoder` refuses such a frame.
- **Breaking:** `Zlib.UnpackZL`, `Zl01Stream.Decompress` and `ZlibChunkStream.Decompress` throw `ResFormatException`
  for every malformed input, where they threw `InvalidDataException`, or `ArgumentOutOfRangeException` for a chunk
  shorter than its header or a cut chunk length. A caller that catches `InvalidDataException` around them, around
  `PkgEntryExtractor.Extract` or around `GaiFrameDecoder` no longer catches these failures.
- `DstFormatException` and `ResFormatException` derive from `Darkraise.Imaging.FileFormatException` (they derived
  from `Exception`), so a `catch (FileFormatException)` or a `catch (ImagingException)` now catches what the Don't
  Starve and Space Rangers readers throw.
- `KtexFile.Decode` throws `LimitExceededException` for a level over the default limits that an array could
  hold: more than 268,435,456 pixels.
- `Zlib.UnpackZL` returns null for a buffer under 4 bytes and throws `ResFormatException` for a ZL signature with
  fewer than 8 bytes; both threw an argument exception. A DAT file refused by `DatFileLoader.FromDatFile` is named in
  the exception's message.
- `ZlibChunkStream.Decompress` and `PkgEntryExtractor.Extract` throw `ResFormatException` for a declared size above
  1,032 times the entry's stored bytes, where they allocated it and then threw `InvalidDataException`.
- DDS: an image of more than 536 million pixels is refused with an `ArgumentException`, not an `OverflowException`.
- `IImageCodec.DecodeFrames` crops each frame to `DecodeRequest.Region` in every codec: DDS, BMP, JPEG, TGA, PNM and QOI delivered
  it whole. A region that misses a DDS sub-image, a small mip level for example, is refused as a TIFF page is.
- Every codec called directly refuses a `DecodeRequest` that carries both `Region` and `TargetSize` with an `ArgumentException`,
  as `CodecRegistry`, JPEG and JPEG 2000 did; most ignored the target size.
- AVIF: an animation of more than 65,535 pixels a side is refused with an `ArgumentException`; it was written as a file nobody can
  read.
- JPEG 2000: a `TileSize` far larger than the picture no longer overflows or ignores the compression ratio. A JP2 file whose
  codestream passes 2 GiB is refused with an `ArgumentException` that names the bare codestream as the way out, not an
  `IOException`.
- **Imaging, recovery:** `DocumentManager.CloseAsync` deletes the closed document's autosaved recovery data, so work given up on
  purpose is no longer offered at the next start. A document still open when the engine is disposed keeps it.
- **Imaging, export:** a `ResizeOnExport` value that is not a finite number above 0 throws `ArgumentOutOfRangeException`, and a
  resized picture over `DocumentLimits` throws `DocumentLimitException`. Such values gave a 1x1 picture or an `OverflowException`
  before.
- `Hyphenator.For` finds the region of a tag wherever it stands: `en-GB-oxendict` and `en-Latn-AU` get the British patterns, where
  they got the American ones.
- `GlyphPainter` throws `MalformedFileException` for a bitmap glyph whose picture is no picture, where it threw
  `UnsupportedFormatException`; an SVG drawing leaves such a glyph out.
- Video: a negative `VideoDecodeOptions.Threads` is refused with an `ArgumentOutOfRangeException`, as in `VideoEncoderOptions`;
  before it counted as 0.
- Streaming: `StreamPackager` begins a package at 0 with the first video or sound of its sources. A piece of a longer recording,
  which keeps its old times in Matroska files and MP4 files in fragments, got a first segment as long as all that was before it.
- Streaming: `StreamPackage.LeftOut` also has the chosen tracks in which there is nothing; `MediaTranscoder.WriteLadder` tells
  them too.
- Transcoding: video that does not tell its colours is converted to `VideoEncoderOptions.Color` when that is set, from BT.709 for
  720 rows or more and else BT.601; before its samples only got another name.
- `VorbisEncoderOptions.Quality` outside 0 to 1, or NaN, throws an `ArgumentOutOfRangeException` when the encoder is made. It was
  taken as 0 or 1 before, and NaN made a large file.
- `Loudness.Measure` (and `AudioEdits.Normalize`) weigh clips of 5, 7 and 8 channels as BS.1770-4 does: the channel for low
  effects of 6.1 and 7.1 does not count, and the surround channels (the side ones of 6.1 and 7.1) count 1.41 times. A last block
  of less than 400 ms no longer counts.
- The packets of an Ogg file that was recorded from a running stream begin at the time 0, as those of a transport stream do;
  `MediaReader.StartTime` tells what the file calls its start.
- **Breaking:** the methods above have a new optional parameter: programs built against an earlier version must be built again,
  and `workbook.Save` is no `Action<Stream>` any more (write `stream => workbook.Save(stream)`).
- **Breaking:** `Workbook.Save` throws `InvalidOperationException` for a link or a note that is on no cell. It wrote `ref="0"`.
- `BookFile.Open` ends for its token with any book but an EPUB; before, only with a FictionBook.
- `ByteSource.FromFile` lets the file be deleted or replaced while it is open. The source goes on with the old bytes.
- `EpubWriter.AddFile` and `AddChapter` throw an `ArgumentException` for a file name that the book already has (whatever the case
  of its letters) or that leads out of the book. Before, they made a book that no reader opens.
- `EpubWriter.AddChapter` makes an identifier from a `fileId` that XML does not allow or that is taken, and escapes the address of
  the file; `EpubChapter.Id` says which identifier it is.
- `EpubPackageOptions.MaxExpandedBytes` limits what an archive unpacks to, checked when it is opened, and no longer how much of an
  open `EpubPackage` can be read. `ExpandedBytesRead` still counts every read.
- `EpubPackage.OpenItem` and `ReadItem` throw `EpubParseException` instead of `InvalidDataException` for a file that is encrypted,
  damaged or packed in an unknown way. What `OpenItem` returns still throws `InvalidDataException` for damage found while it is
  read.
- `EpubBook.ToPlainText` gives one line for each block of a page, keeps the characters it changed or dropped before (dashes,
  quotation marks, numeric references) and leaves out scripts and styles.
- `EpubTextFile.TextContent` and `EpubPackage.ReadText` read the encoding a file has. A text that is set is kept as UTF-8, and its
  XML declaration is made to say so.
- `PdfDocument.Open(IByteSource)` owns the source from the call on: it disposes it when the file cannot be opened, as
  `ArchiveFile`, `DjvuDocument`, `KindleBook` and the Office documents do. `MediaReader`, `VideoReader` and
  `AudioDecoderRegistry.Open` never dispose theirs, which their READMEs now say.
- `PdfPageWriter.Dispose` no longer throws while a group is open, so an error or a cancellation inside the group reaches the
  caller. The page stays open, and `PdfWriter.Finish` throws the `InvalidOperationException`.
- `PdfWriter.Append` puts the title, the author and the other words of the options into the file's XMP metadata too. Metadata that
  is damaged is left out then.
- `PdfSignatureReport.LaterChanges` does not count a change of the document's XMP metadata any more, as it never counted one of
  the `Info` dictionary: neither is shown.
- `PdfPageWriter.AddLink` writes characters outside ASCII as percent signs and digits.
- `PdfLimits.MaxDrawingWork` counts every pixel that a mesh's triangles cover, those under other triangles too.
- A PDF file that is encrypted with AES of 128 bits and another cipher with a shorter key is refused with a
  `MalformedFileException` when it is opened.
- The lists of the PDF module (`Pages`, `GetAnnotations`, `GetSignatures`, a form's fields with their values, options and places,
  a report's certificates) are read-only.
- Saving a `.dfp` that could not be opened again is refused with a `SaveRefusedException` that names the limit, and the file at the path stays as it was. Before, a layer name over 512 characters, a manifest over 64 MiB, a text over 1 MiB, metadata or a profile over 16 MiB, or a layer value out of range was saved without an error.
- `SetLayerEffectsCommand` refuses an effect size, distance or stroke width over 1,000 pixels, an angle that is not a finite number and an undefined blend mode or alignment.
- Opening a `.dfp` refuses, with a `MalformedFileException`, what the commands refuse: layer effects and adjustments out of range, an opacity outside 0 to 1, a resolution that is not above 0, undefined enum numbers, numbers that are not finite, gradients without stops, and two layers with one id.
- A camera raw file over 512 MiB that a document names is reported as changed and is not read.
- The tile map of a `.dfp` no longer lists fully transparent tiles, so a document with many empty layers has a much smaller manifest. Earlier versions read these files.
- **`LayerEffectRenderer.MeasureOutset` counts the full width of an inside stroke:** an edit inside a layer reaches that far through the stroke, so callers that grow a dirty rectangle by it now repaint enough.
- **Reveal All also reveals text, shape and placed layers:** `RevealAllCommand` grows the canvas to the bounds of every kind of layer, not of raster layers alone.
- **The reduced levels of a composite weigh colour by alpha:** `PyramidMath.Downsample2x2` averages straight-alpha colour by its alpha. Opaque pixels keep their values; a see-through edge is no longer darkened at zoom levels below 100 %.
- `MergeDownCommand` is refused with `LayerOperationError.MergeTargetNotBakeable` when either layer is hidden, and when an unclipped layer would be merged onto a layer that is clipped to another base. It used to drop the hidden layer's pixels, or to show the clipped layer outside its base.
- `ConvertToProfileCommand` converts the pixels Develop captured together with the base layer, so the Develop settings stay and go on from the right colours.
- `ComputeHistogramAsync` does not count transparent pixels any more, and `HistogramRequest.RespectSelection` limits the count to the selection. `HistogramData.PixelCount` is smaller accordingly, and 0 for an empty layer.
- The Yellows, Cyans and Magentas sliders of `BlackAndWhiteParameters` work. A stored Black & White adjustment therefore converts yellow, cyan and magenta (and the hues between) to other greys than before; at the usual 60, 60 and 80 per cent they become lighter than at the 40 per cent used until now.
- `SetSelectionShapeCommand` refuses a feather radius over 1,000 or one that is not a number, as `ModifySelectionCommand` does.
- `MemoryStatus.UndoBytes` is the sum over all open documents.
- Metadata: `MetadataEdit.Remove` of the EXIF, XMP or IPTC block takes it from every picture of a JPEG that holds several (a Multi-Picture Format file, or further JPEGs right behind the first), as it did for HEIF and AVIF. A changed later picture keeps its length: marker fill bytes take the place of what was removed.
- Metadata: a rewrite with `RemoveGps` or `Remove` is refused with `MalformedFileException` when a later picture of a JPEG cannot be searched, and one with `RemoveGps` when the EXIF or XMP block of another picture does not parse (a JPEG, HEIF or AVIF; `ReplaceUnreadableBlocks` replaces that block, with a warning).
- Metadata: `RemoveGps` on a TIFF-family file is refused with `MalformedFileException` where only another page or a SubIFD holds a GPS directory, or an XMP packet with a position. Before, the position stayed in the file without a word.
- A run of right-to-left text that is passed to `BidiParagraph.Create` with a paragraph separator inside an isolate is resolved as rule BD13 asks: the characters after the separator no longer decide the levels before it. A paragraph as `BidiParagraph.Split` gives it has the levels it had.
- An SVG drawing is refused with `LimitExceededException` once the paths, dashes, glyph outlines and filters of its scene have more than 67,108,864 numbers (512 MB) together. Reading transforms, conditions and the number lists of filters and texts counts against `SvgLimits.MaxWork`.
- PDF: `PdfWriter.Append` with a title, author, dates or other words of the document leaves out XMP metadata of more than 4 MiB (unpacked), as it already does with metadata that cannot be read. The older document information dictionary still gets the words.
- PDF: drawing a page counts the length of a dash pattern each time it is set (`PdfLimits.MaxContentBytes`) or drawn with, and 16 steps for each character that is drawn or clips (`PdfLimits.MaxDrawingWork`). Ordinary pages stay far below both limits.
- Saving a workbook, document, presentation, EPUB or audio file by its path refuses a file that may not be written on Linux and macOS too, as it did before files were replaced as a whole, and writes directly to a device or a pipe. A file is replaced by a new one, so other names of it (hard links) keep the old content.
- An EPUB with files whose names differ only in being escaped, such as `a b.css` and `a%20b.css`, is read; it was refused as having one file twice.
- The package document and the NCX of an EPUB are read in the encoding they really have, as its pages are: also in Windows-1251, or in UTF-8 where they say `us-ascii`.
- Media: `MediaPacket.Duration` of a picture in an MP4 file is how long it is until the next one is shown. It was how long it is until the next one is decoded, which differs when H.264 or HEVC pictures come out of order at an uneven rate. In files in fragments it is the shorter of the two.
- Audio tags: `AudioTagInfo.Duration` of Ogg files that stand behind each other in one file is the length of all of them, as `MediaReader.Duration` tells it. It was that of the last one, or none. It is null where only reading the whole file tells it: for such a file, or one without a page of its sound in the last MiB, that is longer than `AudioTagOptions.MaxTagBytes` (256 MiB by default). The tags are read and written as before.
- Audio: `AudioClip.Read` throws `ArgumentOutOfRangeException` for a negative `maxFrames`. It was an `AudioLimitExceededException`, or an `OverflowException` when the stream does not tell its length.
- Media: a transport stream with MP3 below 32 kHz announces it as MPEG-2 sound (stream type 4), as the standard asks. It was announced as MPEG-1 sound.
- `AddLayerCommand` and `SetLayerPropertiesCommand` throw `ArgumentOutOfRangeException` for an opacity outside 0 to 1, `AddLayerCommand` also for effects out of range, and `DocumentManager.CreateAsync` for a resolution that is not a positive number. Such a document could not be saved.
- A layer effect works only on the pixels that the drawn tile reads, a row at a time, and with the same result to the last bit: a tile with a glow of 400 pixels takes a tenth of a second instead of half a minute. The tiles drawn in parallel share a memory budget of 256 MB for their effects, so tiles with very large effects wait for each other.
- `LayerCompositor.CompositeRootTile` and `CompositeRootTileBelow` take a `CancellationToken`, and `Compositor.CompositeTile` obeys its own inside a tile, also at level 0: a cancelled call throws `OperationCanceledException` between two layers or inside a layer's effects.
- `RecoveryManager.DiscardAsync` succeeds when the candidate is already gone, for example because the document recovered from it was saved. It threw `InvalidOperationException` ("No recovery candidate found").
- A command of the image engine fails with a `DocumentLimitException` where its document could not be saved or its file not
  be opened again: an id that is in use, a layer name over 512 characters, an unknown blend mode, adjustment parameters, a
  stroke or a transform out of range, a guide that is nowhere, too many gradient stops, a text over its cap, a layer over the
  largest size, or groups nested more than 30 deep. Such a command succeeded, and the save after it failed. This holds for a
  command of your own too, because `CommandContext.With` checks what changes; a preview is not checked.
- `AssignProfileCommand` and `ConvertToProfileCommand` refuse a profile over 16 MiB, and the slice commands bounds that reach
  past the largest coordinate; a saved document could not hold them.
- `CommandContext.NewLayerId` passes over ids that the document's layers have already.
- A copy of a layer keeps to 512 characters: the end of a long name is cut before " copy".
- Media: `MediaWriter` leaves out sound packets of which nothing is heard, as an Ogg or a Matroska file can tell of its last ones, in MP4 files and, unless they are Opus, in transport streams, because these cannot tell it. `StreamPackager` leaves them out too.
- Media: whether a fragment of an MP4 file has reached `FragmentDuration` is measured to the time when the next key picture is decoded, no longer with how long the last picture is shown. At an uneven rate that can move the start of a fragment.
- With .NET 11, a file in a ZIP archive whose content does not have the checksum that the archive tells is damaged: an EPUB, a
  zipped FictionBook and a `.dfp` with such a file were read without a word.

### Removed

- **Breaking:** classes that only the core library itself used are no longer public: `ZipArchiveExt` and `StringExt`
  (`Darkraise.Documents.Epub`), `XhtmlEntities` (`.Epub.Checking`), and of `Darkraise.Imaging` the types of `.Kernels`, `FormatCaps`
  and `SafeBinaryReader` (`.Formats.Hardening`) and `VerificationHooks` (`.Diagnostics`).
- `AudioLimits.MaxPages`: no list of the pages of an Ogg file is kept any more, so there is nothing to limit.
- **Breaking:** the enum `PixelLayout` of `Darkraise.Imaging.Color`, which collided with
  `Darkraise.Imaging.Pixels.PixelLayout`; `ColorTransformKey` takes a `PixelFormat` instead.

- **Breaking:** `HtmlParserOptions.DecodeEntities` and `HtmlWriterOptions.EncodeEntities`: character references are
  always decoded when parsed and text is always escaped when written.
- **Breaking:** the WebP container reader and animation writer `WebPContainer`, `WebPContainerInfo`, `WebPFrame` and
  `WebPAnimationWriter` (namespace `Darkraise.Imaging.Formats.WebP`). `WebPCodec` replaces them: its `Identify`,
  `Decode` and `DecodeFrames` read a still or an animation (canvas, frames, offsets, delays, loop count) in place of
  `WebPContainer.Read`, and `WebPCodec.Encode` of several frames writes an animation in place of
  `WebPAnimationWriter`, with `WebPEncoderOptions.LoopCount` for its loop count. Consumers to check: darkfoto and
  darkraise-modder.
- `GifQuantizer` and `GifIndexed` are no longer public: encode through `GifCodec` with `GifEncoderOptions`.

- **Breaking:** core's assembly scanning and reflective members, so that `Jobs`, `Net`, `Settings`, `Configurations`,
  `Extensions` and `Business` run under NativeAOT. Every handler, action and job is now registered by its type.
  Removed members and their replacements:
  - `CqrsRegistration.AddCqrs()` and `AddCqrs(Assembly)`: one `AddQueryHandler<TQuery, TResult, THandler>()`,
    `AddCommandHandler<TCommand, THandler>()` or `AddCommandHandler<TCommand, TResult, THandler>()` call per handler.
  - `AddQueryHandler<THandler>()` and `AddCommandHandler<THandler>()`: the same three methods, which name the request
    and result types.
  - Both `BusinessActionsRegistration.AddBusinessActions<TContext>` overloads: `AddBusinessAction<TAction>()` per
    action.
  - `Darkraise.Api`: both `DarkraiseApiBuilder.AddCqrs` and both `AddBusinessActions<TContext>` overloads:
    `AddQueryHandler<TQuery, TResult, THandler>()`, `AddCommandHandler<TCommand, THandler>()`,
    `AddCommandHandler<TCommand, TResult, THandler>()` and `AddBusinessAction<TAction>()` on the builder.
  - `JobsBuilder.AddJobs(Assembly)`: `AddJob<TJob>()` for an `IJob`, `AddJob<TJob, TArgs>()` for an `IJob<TArgs>`.
  - `ApplicationSettings<T>` and every `AddApplicationSettings` overload (`ApplicationSettingsRegistration`):
    `AddSettings()` and `AddSettingsSection<T>()` (`SettingsStore`, `IApplicationSettings<T>`).
  - `IniConfigFileProvider`: `JsonConfigFileProvider`.
  - `ObjectExtensions.GetPropertyValue` and `SetPropertyValue`: none; read and write the properties directly.
  - `FormUrlEncodedSerializer`: none; it was unused and its `Deserialize` threw. Send form data as
    `FormUrlEncodedContent`.
  - `IniFileSerializer.Serialize<T>` and `Deserialize<T>`: none; `IniFileSerializer.Serialize(IniFile)` and
    `IniParser` stay.
  - `AssemblyExtensions.GetLoadableTypes` (and `HasClosedGenericBase`): none in core; `GetLocation` stays.
  - `Dispatcher(IServiceResolver, ISimpleLogger?)` becomes `Dispatcher(IServiceResolver, CqrsHandlerMap,
    ISimpleLogger?)`; the registration methods create the container's `CqrsHandlerMap`.

  Added with it: `CqrsHandlerMap`, `JobsOptions.TypeInfoResolver`, `RestClientOptions.TypeInfoResolver`, an optional
  resolver parameter on `JsonContentSerializer` and `JsonConfigFileProvider`. Under NativeAOT, or in a `PublishAot`
  project even under the JIT, a JSON type the resolver does not list throws `NotSupportedException`.

  Behaviour changes:
  - Registering a different second handler for a request type that already has one throws `InvalidOperationException`
    naming both; the same handler again is still a no-op.
  - A handler or job that is only in the container (plain `Register`, `AddScoped<IQueryHandler<…>, …>()`) is not
    dispatched or run: the dispatcher reports `No handler registered for query type X; register it with
    AddQueryHandler` (or `AddCommandHandler`).
  - `AddJob<TJob>()` throws for a job that implements `IJob<TArgs>`; register it with `AddJob<TJob, TArgs>()`.
  - Enqueueing, scheduling, adding a recurring job or a continuation for a job type not registered with `AddJob`
    throws `InvalidOperationException`; `TriggerRecurringAsync` for an unregistered stored name throws too, and so
    does every `TriggerRecurringAsync` on a `JobClient` built with its public constructor, which has no registry
    (resolve `IJobClient` from a container set up with `AddJobs()` instead).
  - A stored typed job whose arguments type name differs from the registered one fails naming both, under the retry
    policy; it used to run the untyped `ExecuteAsync` when that name did not resolve.
  - A stored job whose type is not registered fails without retry (`Cannot resolve job type: X; register it with
    AddJob`), with its continuations; `RequeueAsync` runs it again once the type is registered. `JobServer.StartAsync`
    logs one Error per unregistered stored job name, and the recurring scheduler logs one per recurring id and does not
    enqueue it. Every server sharing a job store must therefore register every job type stored in it.
  - The settings object itself, and the non-generic `IApplicationSettings`, are no longer registered as services;
    resolve `IApplicationSettings<T>` and read its `Settings`.
  - `SettingsStore` does not read a `{AppName}.config` file: it keeps one sectioned `settings.json`, so moving an
    existing file is a manual step.

  Jobs must be registered with `AddJob<TJob>()` or `AddJob<TJob, TArgs>()`. darkhold is the known consumer to update in
  its own repository: its two `Register(typeof(…Job))` calls in `Darkhold.Server/Program.cs` become
  `AddJob<LibraryScanJob, LibraryScanArgs>()` and its other job's `AddJob<TJob, TArgs>()` on the `AddJobs()` builder.
- **Breaking:** the string-based git wrapper: `GitCommand`, `GitCommandExtensions`, `GitArguments`, `GitRepository`,
  `GitResult`, `GitProgressReporter`, `GitHelper` and `GitWorkingDirectory` (use the `Darkraise.Git` engine above).
  `GitConfigFile` stays.
- `Darkraise` no longer contains `Darkraise.Automation`; it continues in `Darkraise.Win32UI` as
  `Darkraise.Win32UI.Automation` (see Changed).
- **Breaking:** `Darkraise.Win32UI.AutomationApp` (1.x `Darkraise.AutomationApp`), the class-based script runtime:
  `ScriptBase`, `AutomationApplicationBase`, `ScriptScanner`, the resolution-based collections, the image and text search
  helpers, the script loggers and notifiers, the Azure and Google OCR engines, and the registrations `AddAutomation`,
  `AddEmailNotifier`, `AddTelegramNotifier` and the empty `AddAutomationCore`. Nothing replaces the runtime: a program
  runs its own loop over `Darkraise.Win32UI.Automation`, which keeps input, windows, image search and triggers. For text,
  use its `WindowsOcrEngine` or `TesseractOcrEngine` with `OcrFinder`, or put a cloud service behind an `IOcrEngine` of
  your own; `Darkraise.Telegram` and `Darkraise.Mailing` send messages.
- **Breaking:** `OcrText.ToCaseInsensitive` and the prefix `**i ` of a text to find: leave both out. The
  comparison ignores case by default, and a text is now taken as it is written.
- `Darkraise.Win32UI.Automation.Os.TrayIcon` (1.x `Darkraise.Automation.Os.TrayIcon`): use
  `Darkraise.Win32UI.Controls.TrayIcon`, created on a thread that runs a message loop.
- **Breaking:** the old image codec seam: `IImageCodecPlugin`, `IImageCodecBackend`, `IRasterSink`,
  `SystemDecodeResult`, `MetadataCarry`, `FileFormat`, `CodecSource`, `ProbeResult`, `CodecDescriptor`,
  `StoreCodecStatus`, `PngImage`, `Rgba8Image`, `CodecRegistry` (with `All` and `ProbeAsync`) in
  `Darkraise.Imaging.Formats`; `GifAnimationWriter` and `GifLoop` (use `GifCodec`); `IWebPEncoder`;
  `DocumentMetadata.MetadataBlocks`; `WindowsImageCodecs` and `WindowsImaging.Codecs` (use `AddWindowsCodecs()`).
- The `Darkraise.WpfEx.MaterialDesign` project and its assembly. The solution never built it and the pack list does
  not hold it.

### Fixed

- `RestClient`, and with it the clients for language models, no longer sends a request on a connection that an HTTP/1.0 server closes
  after its answer. Such requests failed with 'The response ended prematurely'.
- Asking a time authority for the time of a PDF signature no longer fails by chance, once in 512 times, with an `ArgumentException` about an integer.
- `AudioPlayer` no longer ends the process when a device is lost and the next one does not open: `State` is then `Failed`, with the reason
  in `Error`. A device that is lost again while it is opened is tried anew, and one whose stream Windows takes away is opened again.
- Windows codecs and text (`UseWindowsImaging`): each picture that WIC reads or writes, and each text layout, gives its native memory
  back at once. It was kept, with the whole copy of the file, until a garbage collection.
- `MediaFoundationAudioDecoder` refuses a file with `UnsupportedFormatException` on a Windows without Media Foundation, where it threw
  `DllNotFoundException`, and a read that is cancelled or fails midway returns the frames it has, where it lost them.
- `THIRD-PARTY-NOTICES.md` has the licence of the XHTML entity sets that the EPUB checker carries.
- Thumbnails of photographs taken sideways stand upright, and thumbnails kept from before are drawn again.
- The NuGet packages carry `THIRD-PARTY-NOTICES.md`, the licence texts of the code they contain.
- An Ogg file made of nothing but starts of pages is refused as damaged and no longer keeps a core busy.
- A damaged Ogg Vorbis stream no longer gives samples that are not numbers.
- Ogg Vorbis files with lost, repeated or moved pages: a seek gives the sound that playing gives, and a lost page keeps its time.
- PDF pages with a pattern whose tiles are more than 46,340 pixels high are drawn and no longer fail.
- Ogg Vorbis files whose last page has no packet, as `VorbisEncoder` writes them, lost up to a block of samples at the start.
- Icons: the profile, EXIF and text of a PNG image inside an icon are no longer read, since an icon reports none of them,
  and each image is decoded under what the images before it left of `DecodeLimits.MaxDecompressedBytes`.
- Raw develop: sharpening keeps a sample that is not a number where it was instead of spreading it.
- PSD: opening can be cancelled. A layer that declares a channel twice, a length no array can hold and a layer count of
  -32,768 are refused as corrupt, and a layer without a colour channel no longer allocates its pixels.
- `.dfp`: tiles that share a chunk cost one read of it, a chunk inflates to no more than its tiles cover, and opening can
  be cancelled. A stored colour profile that is corrupt gives a `ProfileDiscarded` warning instead of refusing the document.
  A raw source path that names a device or a pipe is reported as changed and never read. A damaged zip directory, and a
  manifest that lacks a part or holds a null where one belongs, throw `MalformedFileException`; they used to escape as
  .NET's `InvalidDataException` and `NullReferenceException`.
- GIF: the encoder holds at most 42 bytes a pixel where it held up to 112, its output is the same byte for byte, and serving
  now fits a GIF of 2,048 pixels a side in its default 256 MiB budget.
- Image engine: a cancelled gesture whose document has closed ends as cancelled, not with `ObjectDisposedException`; a save
  that races an autosave no longer marks as saved a recovery copy that holds newer edits.
- Export: AVIF, HEIC, JPEG XL, JPEG 2000, BMP, TGA, ICO, PNM and QOI (`AvifOptions`, `HeicOptions`, `JpegXlOptions`,
  `Jpeg2000Options`, `BmpOptions`, `TgaOptions`, `IcoOptions`, `PnmOptions`, `QoiOptions`), each with its pane in the
  editor's Export As dialog, and PackBits for TIFF. A deep AVIF or HEIC is written with 10 bits a channel. What an encoder
  refuses is a message in the dialog, and AVIF, HEIC and JPEG XL ask before they estimate the size of a picture over
  4 million pixels.
- Export and Image Size: an opaque picture stays opaque to its border when it is resized. All filters but `Nearest` used
  to count what lies beyond the picture as transparent.
- WIC codecs: a colour profile and metadata blocks over `DecodeLimits.MaxMetadataBytes` together are refused before their
  memory is taken.
- Serving: an output over 256 pixels a side for an icon or cursor, or over 65,535 for a TGA, is refused before decoding.
- Camera profiles: a tag that a directory repeats is read once, from its last entry, and reading can be cancelled.
- Image engine: work still queued when its document closes or its engine is disposed (saves, recovery snapshots,
  commands, undo, previews) ends with `ObjectDisposedException`, and queued work whose token is cancelled ends as
  cancelled, instead of never ending. A cancelled Move commit restores the baseline and frees the gesture.
- Git: on Linux and macOS a password or editor prompt that waited while another connection ended at once is answered
  instead of refused, and a refused peer or a lack of file handles no longer stops the prompt server.
- `ImageServer.Serve` no longer refuses a thin, noisy JPEG or AVIF output (2x16000 pixels at quality 100, say) with
  `LimitExceededException`: it reserves the whole blocks those encoders code. A JPEG or AVIF output whose sides are
  no multiple of the block therefore needs a slightly larger `ServeRequest.MemoryBudget`.
- `TiffCodec.EncodeFormats` is read-only: a caller could cast it to an array and change what the encoder accepts.
- `Banner`, `Chart`, `CodeDisplay`, `EmptyState`, `FormGrid`, `MergePanes` and `StatusLine` follow a live density change:
  their paddings and gaps, and the editor's font size, kept the density they were built at. A layout or a font size the
  caller set stays, and so does a padding that differs from the current default. `CodeDisplay.ResetZoom` goes back to the
  size that follows.
- `WindowDialog`: the frame of an open dialog follows a live density change: the insets of its header, body and footer, the
  header image, the gaps and the button heights. The window keeps its size and the focus stays. `ContentPadding` follows
  until the caller sets it.
- `Popover`: content that missed a theme change while the popover was closed takes it up before it is measured, so the
  popover opens at the size of its content.
- `CheckBox` and `RadioButton`: the indicator lies on whole pixels. In a row with an odd spare height it was centred half a
  pixel off, so its 1px border smeared over two rows and lost about half its contrast.
- `Tooltip`, and the row tooltips of `ListBox` and `TreeView`: they open over the content of a `Popover` too. The content has
  no window above it, only the one it borrows, so their delay never ran.
- `Label`: a wrapping label with a `MaxWidth` counts its lines at that width. In a wider pane it was measured as one line and
  drew the rest outside its box, so a long `EmptyState` text lost its last words.
- `WindowDialog`: a dialog centred on its owner stays inside the work area of the owner's monitor. One larger than a small
  owner at a screen edge opened with its title bar off the screen.
- `Button.TrimText`: a button with a border (Secondary, Outline, a neutral disabled Primary) no longer trims a label it was
  measured for, and a trimming button measures its label rounded up, so its padding is whole.
- `MergePanes`: Ctrl+Z, Ctrl+Y and Ctrl+Shift+Z undo and redo in the result from any focus inside the panes (a header
  tick, a conflict button, a side pane), not only from the result. The focus stays where it is.
- `ApplicationConfiguration.SingleInstance`: a second launch while the first copy runs as administrator exits as any
  second launch does. It ended with an unhandled `UnauthorizedAccessException`.
- `ApplicationConfiguration.ForwardArguments`: a second launch as administrator reaches a running copy that was started
  normally. It exited without a word, and the running copy stayed where it was.
- `Window.Activate`: a window that was hidden and shown again while no other one became active gets the keyboard focus
  back. Every key it was sent did nothing until it was clicked.
- `WindowHandle.SetAlwaysOnTop(true)` also takes effect on a window that was never placed before: Windows reported
  success and left it below the others.
- `AutomationDialog.ShowInput`: the dialog works by keyboard and follows the display scale. It opens with its text
  focused and selected, Tab and Shift+Tab go through the text box, OK and Cancel, Enter accepts, or cancels on Cancel, and
  Escape cancels. Its sizes and Windows' message font are those of the monitor's scale, whatever the DPI awareness of
  the process, also after a move to a monitor with another one, and it opens centred in the work area.
- `OcrFinder.Find`, `FindAll` and `Wait` return the place of the text they found; they returned the rectangle of
  everything that was read, so `OcrResult.MouseClick` clicked its middle. `skip` finds the later places, counted in
  reading order, and `FindAll` returns one result for each. A result's `Text` and `Words` hold only the words found; for
  everything that was read, call `OcrFinder.Recognize`.
- `Resizable`: in a split of three or more panes a drag or an arrow key moves the two panes beside its handle and no
  other, also off a pixel bound, and the split stays as it was left until the window's size changes. A reset of the only
  handle moved brings back the declared split at every size.
- `Resizable`: `minPixels` and `maxPixels` hold at every layout, also when the room one pane gives or takes brings
  another to its own bound. What a `maxPixels` leaves over goes to a pane without any share too, not to an empty band.
- `LogView`: once a key or a scrollbar drag has scrolled the log under a resting pointer, the line now under it is hovered
  and clicked instead of the one that was there. A key pressed between a resize and its paint scrolls by the new height.
- `Window`: a press on a control no longer activates a window styled `WS_EX_NOACTIVATE`, so with
  `WindowShowMode.Inactive` it leaves the keyboard with the window in front. A control that is typed into
  (`Control.TakesTextInput`) still activates it, also when it is clicked again after the user went back to that window.
  A list, dialog or menu that closes and gives such a control its focus back does not, nor does a control that went away
  and passes its focus on (`KeepsFocusPlace`, a tab change, the editor of a `WebView` field).
- `Window`: one shown `WindowShowMode.Inactive` reports `IsActive` false, and draws its caption inactive, until it is
  activated. It used to count as active from the start. Giving it a `TitleBar` later no longer activates it.
- `Clipboard`, and pasting into `CodeDisplay` and `TagsInput`: the clipboard is opened with a hidden window, so no other
  program, such as a clipboard manager looking at the last change, can take it away in the middle of a read or a write, nor
  lose it to one. Such a read answered as if the clipboard were empty, and such a write left it empty or half written;
  Windows also kept a USER object for each block it then refused until the user signed out, and enough of those keep every
  program from opening a window.
- `Clipboard.GetFiles`, `Clipboard.GetHtml`, `ImageSource.FromClipboard`, and pasting into `CodeDisplay`, `TagsInput` and
  the file browser of `FileDialogs`: they wait, for up to half a second, for a program that is in the middle of writing to
  the clipboard. They answered as if there were nothing on it.
- Copying from `CodeDisplay` no longer leaves its window as the clipboard's owner. When that window closed while another
  thread of the program was reading the clipboard, Windows freed the data under it, which could end the program. The copy
  also waits for up to half a second for a clipboard that another program has open; it gave up after about 50 ms.
- `Textarea` paints its text selection with `TextSelectionFill`, as `TextBox` does, not with the row token
  `SelectionFill`.
- Win32UI: a window shown `Hidden` keeps its requested size on a desktop smaller than it instead of being clamped to
  the work area, so an offscreen capture (`DRUI_WINDOW_SIZE`, `tools/ci-capture.sh --size`) is no longer limited to
  the hosted runner's 1024x768 desktop. A window a user can see keeps the work-area limit.
- The SMTP client no longer sends a UTF-8 byte-order mark before its first command on a connection and before its
  first command after `STARTTLS`.
- `CommitGraph.ScrollToIndex`, `DataGrid.ScrollIntoView` and `DataGrid.VerticalOffset` called while the control or an
  ancestor is hidden wait until it is shown, instead of scrolling against the size it had when it was hidden. The image
  editor's command search is sized and centred on the canvas host instead of the canvas, which is hidden with no
  document open, and an open search follows a resize of the host with no document open.
- `CommitGraph` hit-testing, hover and the scrollbar now work inside `Padding` and a border instead of an outer box;
  a row cut by the bottom edge is painted, and the End key reveals the last row again after it was scrolled away.
- `TreeView` no longer starts a drag on a later hover when the press that armed it lost its capture or handed it to a
  popup.
- A window torn down while a drag held an app zoom change no longer applies that change, and a window shown again
  forgets it.
- `DiffView` starts no line selection from a press on its border or `Padding`, ignores scroll keys while it shows a
  placeholder, drops hunk-button targets placed at the old height when `RowHeight` changes, and highlights a changed
  span in whole code points instead of splitting a surrogate pair.
- `MergeView` ignores clicks on conflict buttons hidden under the caption row, raises no `CurrentConflictChanged` for
  a new `Document` that leaves no current conflict, and draws nothing for an empty placeholder text.
- `TriggerManager` autotext resolves each typed key with the keyboard layout of the foreground window's thread,
  falling back to the hook thread's when there is no foreground window, so an application with its own input language
  no longer types the wrong character.
- `TriggerManager` autotext: keys the user presses while an expansion erases and types are held and replayed after it,
  so they no longer land between its Backspaces and the replacement. The hold ends when the expansion does, at the
  first key pressed after one second, or when the trigger manager stops.
- `TriggerManager` autotext: a key held during an expansion is replayed with the scan code and extended-key flag it was
  pressed with. Both were made up again from the virtual key, so the numeric keypad's Enter came back as the other Enter,
  and its Home, End, arrow and Page keys without Num Lock as the ones beside it.
- `TriggerManager` autotext: an expansion that still runs when a key is pressed after the hold's one second is reported to
  `AutomationFaults` as a `TimeoutException` that names it, and the keys held for it go out in the order they were
  pressed. That key overtook them, so a Shift released just then came up before its held press and stayed down. The late
  end of such an expansion no longer ends the hold of a later one. Held keys that do not go out within a further second,
  because Windows does not take one or the expansion has not even started, no longer hold every later key back for good;
  the release of a key still waits for its press when that is held.
- `TriggerManager` autotext: `AutotextTrigger.Scope` is read. A trigger with one expanded in every window; it now expands
  only while a window in its scope is in the foreground.
- `TriggerManager` autotext: text typed in one window no longer expands after a change to another, where the expansion
  erased as many characters of that window's own text. Neither does text typed before the manager was stopped, paused or
  left without an autotext, once keys have gone by that it did not read.
- `AutomationFaults.Report` no longer throws when a trace listener does, such as one that writes to a full disk. The
  exception ended the process, or the replay of the keys an autotext expansion had held.
- `TriggerManager`: pausing triggers (`Disabled = true`) ends every edge visit in progress, so a pause and resume
  before the dwell ends no longer fires for a cursor that left the edge in between, and a cursor back at the edge
  starts a fresh visit. An autotext ending key that was swallowed (the default, without `DontErase`) has its key-up
  swallowed too, so no application sees a key-up without its key-down.
- `WindowHandle.ClientRectInScreen` of a window laid out right to left (`WS_EX_LAYOUTRTL`) lay its own width too far
  right, so `ScreenCapture.CaptureWindow` copied the screen beside the window, and `ImageFinder` and `OcrFinder` gave
  places there.
- `ScreenCapture.CaptureScreen` and window captures that fall back to the window's device context returned a black
  image of the asked size when `BitBlt` failed (a locked desktop or a secure prompt); they now return
  `ImageData.Empty`, as they already did when any other step of the capture failed.
- `TriggerManager`: autotext read every key without Shift, Ctrl, Alt or CapsLock, because the hook thread's own key
  state never has them, so capitals and symbols never matched and shortcuts such as Ctrl+C added letters. The typed
  character now follows the desktop's key state, and a key pressed with Ctrl alone, Alt alone or Win adds nothing
  (Ctrl+Alt, which is AltGr, still types what the layout gives).
- `TriggerManager`: autotext never matched what a user typed. The call that turns a key into its character
  (`ToUnicodeEx`) was declared so that it threw, or returned an empty buffer, so no typed character was ever read.
- `TriggerManager`: while an autotext trigger existed, reading each key's character also consumed the keyboard's
  pending dead key, so an accented character typed in any application could lose its accent. The read now leaves the
  dead-key state alone.
- `Darkraise.Win32UI`: the frame whose tick settles the last animating control now repaints. `FrameScheduler` invalidated
  the window only while a control was still registered, so a control that unregistered in its final tick (a
  `ScrollViewer` reaching the end of a wheel scroll) left its last position unpainted until something else repainted;
  an editor panel column then looked cut short of its footer.
- `Darkraise.Imaging.Editor`: Esc closes an open Adjustments presets row and returns focus to the tile that opened it,
  preset tiles show their full name in a tooltip, the name prompt no longer opens with its error showing, and the
  Curves Input and Output fields go blank, not stale, when no point is selected.
- `Darkraise.Imaging`: on Linux and macOS a save that fails because the user's disk quota is exhausted (EDQUOT)
  reports the disk-full error, as one that runs out of space already did, instead of a generic IO failure.
- `Darkraise.Win32UI.Automation`: `Coord.ToString` writes its fraction and reverse forms in the invariant culture,
  so `0.50f` reads the same under every locale.
- `WindowInput.SendKeys`: a combination stopped while its key is held waits, for up to
  `WindowInput.StopWaitMilliseconds`, until the window has taken the key, not only until it answers once. A busy window
  could still read the key without its modifier.
- `WindowInput.SendKeys` and `SendText`: keys or text that close their window throw `WindowInputFailure.Destroyed`
  instead of `KeysNotTaken` or `NotResponding`, and a window whose thread has ended no longer counts as one whose
  modifier keys could not be put back.
- `WindowInput`: keys, text or a click that close only the control they went to, as Ctrl+W closes a tab, count as taken
  while the window lives on. They were reported as not taken in time, or the window as gone. Input that is still to go to
  that control throws the new `WindowInputFailure.ControlGone`.
- `Clipboard.Copy` and `Clipboard.Paste` leave the clipboard alone while `AutomationSettings.RefuseRealInput` is in
  force. They cleared or replaced it before their keys were refused, and never put the old text back.
- `Clipboard.Copy` waits up to a second for the copied text, as it was meant to. Its own clearing of the clipboard ended
  the wait at once, so text that arrived a moment later was missed. A copy of nothing, or of something without text, now
  takes that second and returns an empty string, also when another program kept `Copy` from clearing the old text.
- `Clipboard.Copy` and `Clipboard.Paste` call off the restore that an earlier one left pending. It came 200 ms later,
  over the text of the next paste, and passed for the text of the next copy. After several in a row, the text from before
  the first comes back, even when `RestoreClipboard` is off by the later call; anything else `Clipboard` writes meanwhile
  stays, and an old text that could not be read is no longer replaced with an empty one.
- `Darkraise.Imaging`: a file whose embedded profile is CMYK or Gray (a CMYK JPEG, for one) opens as an sRGB
  document instead of one tagged with a profile no document may have.
- `Darkraise.Win32UI`: the DirectWrite text backend places centred and right-aligned point text about its anchor,
  where it was drawn half or all of a 1,000,000 px box away.
- `Darkraise.Win32UI`: a `Panel` without a layout manager places its children after its left and top border, not
  over it.
- `Darkraise.Win32UI`: a `ContainerControl` with both sizes explicit, and a horizontal `SegmentedControl` with an
  explicit width, measure the size they were given rather than the size of their last arrange.
- `Darkraise.Win32UI`: a `ColorPicker` swatch the colour of its host is outlined in `ForegroundSubtle`, so a disabled
  white swatch on a light dialog no longer disappears into the card.
- `Darkraise.Imaging.Editor`: the gradient strip's swatch follows Reverse and shows keyboard focus; the Shapes strip
  disables its Fill and Stroke pickers while their check boxes are off, as the dialogs do.
- `Darkraise.Win32UI`: a `ModalDialog` measured before it had a size reordered its close button while the pass was
  enumerating its children, which threw "Collection was modified" when a `ColorPicker` was built during the first
  measure; the close button now stays last as children are added.
- `Collapsible`: a title wider than its header now ends in an ellipsis instead of being hard-clipped.
- `ComboBox`: setting `IsReadOnly` on a focused box changes its border at once, both ways, where the old one stayed
  until the pointer or the focus moved; setting it to true closes an open dropdown, which could still change the value.
- `TextBox` and `Textarea`: setting `IsReadOnly` on a field that is already on screen takes effect. Its native EDIT was
  made read-only only at creation, so the field went on taking what was typed; the clear button now follows at once.
  Setting it to true drops the undo history, since Alt+Backspace could still undo in a locked `TextBox`.
- `CodeDisplay`: setting `ReadOnly` to true closes the completion list, the quick-fix menu, the rename box and a snippet
  session; they stayed open, and choosing a quick fix still ran its command. Set back to false, the editor offers the
  quick fixes at the caret at once, not only after the caret moves.
- `DataGridColumn.IsReadOnly`: locking a column closes an editor or dropdown that is open on it, as locking the grid
  does; the edit could still be committed. Locking or unlocking it repaints the grid, so a Combo cell changes its look
  at once.
- `RatingGroup`: setting `IsReadOnly` while the pointer rests on it drops the hover preview, which went on showing a
  rating the control does not have.
- `TriggerManager`: autotext with `AutotextPostfix.Character` or `Key` (the default) never fired, because Space, Tab
  and Enter resolved to characters before the ending check. It now fires on those keys; without
  `AutotextOptions.DontErase` the ending key is swallowed and the typed text erased first.
- `ScreenCapture.CaptureWindow` with `CaptureOptions.PrintWindow` returns `ImageData.Empty` when the copy out of the
  printed window fails, instead of an image of unfilled pixels.
- `UIElement.ScrollIntoView` gives the element the focus (`SELFLAG_TAKEFOCUS`, 0x1), which a list or tree scrolls
  to. It sent 0x10, `SELFLAG_REMOVESELECTION`, under the name `SELFLAG_EXTENDSELECTION`, so a list item lost its
  selection instead of scrolling into view.
- `tools/capture.sh` kills its leftover demo from an `EXIT` trap, so an interrupted capture no longer leaves it
  running.
- `Darkraise.Win32UI` automation: a simple MSAA child (an element with a child id) has no children and its `Parent`
  is the object that owns it, instead of repeating that object's children; disposing one `UIElement` no longer
  invalidates another over the same object. `UIElement.Navigate`, `FindAll`, `FindByName` and `FindByRole` dispose
  every element they visit and do not return, including when the predicate throws. The automation PNG encoder ends
  its zlib stream with the Adler-32 checksum, which strict PNG readers require.
- `Darkraise.Win32UI`: `Window.PreviewKeyDown`, `Window.AppPreviewKeyDown` and the app zoom chords fire while a
  `TextBox` with a native EDIT has focus. The EDIT holds OS focus, so its keys never reached the window's preview;
  it now offers each key-down there first, and a claimed key's character is swallowed so Ctrl+S or '/' does not
  also type into the field. A preview handler that claims an editing chord such as Ctrl+C now takes it from the
  field as well.
- `Darkraise.Win32UI`: a control on an overlay surface shows a pressed fill again in light mode. Eleven of the
  twelve built-in light palettes author `BorderHover` equal to `Surface3`, so the press fill matched the hover
  fill; where `BorderHover` is not a visible step past `Surface3` the press now continues the surface ladder by
  its last step. A control resting on `Surface3` (the filled `Swap`) likewise presses one step past its hover,
  in every palette and mode. `BorderHover` itself and dark overlay presses are unchanged.
- `Darkraise.Win32UI` file dialogs: renaming an entry to a different capitalisation of its own name is one
  move instead of two through a temporary name, so a failure can no longer leave the entry under that name.
- Win32UI reads machine-facing text culture-invariant: registry values through `RegistryHelper.GetValue<T>`,
  and numbers bound from `.draml` markup.
- `RegistryHelper.GetValue<T>` no longer calls itself without end (a stack overflow on every call).
- A window title, an input dialog's text and a dropped or copied file path are read at the length the system
  reports for the second read, instead of a string padded with NUL characters when that read fails or the text
  shrank.
- `GetModuleHandleW` is declared with Unicode marshaling in the automation interop; the unused
  `WinApi.FindWindowEx` declaration is removed.
- EPUB archive paths, media types and entity names are compared and lower-cased culture-invariant.
- The EPUB readers return empty collections, instead of null, when an optional parent element (OPF metadata,
  manifest or spine, NCX head, nav body, container root files) is missing. A nav document without a body no
  longer makes the table of contents throw; it falls back to the NCX. `NcxWriter` (navPoint id and content
  source) and `OpfWriter` (EPUB 2 meta text) omit the attribute for a null value instead of throwing.
- An XPath number literal's text form is culture-invariant.
- `ModuleInfo.ToString` (the ModuleInfo.txt writer) and `ModComparator` write numbers culture-invariant, so a
  negative priority no longer depends on the user's locale.
- The INI parser recognises section and comment markers by ordinal comparison.
- `Darkraise.Text.Structured`: reading text that leaves a block unclosed after a closed one no longer throws
  `NullReferenceException`; the unclosed block is ignored, as it already was when it was the only block.
- The job server forwards its cancellation token to storage in the worker's fetch, the scheduled and retry
  poller, the recurring scheduler and maintenance, so shutdown no longer waits for those calls; the shutdown
  re-enqueue and the worker's Processing history entry still complete, so a job claimed as shutdown begins is
  still re-enqueued as before.
- `SimpleTextFormatter` writes timestamps culture-invariant, so log lines no longer change with the user's
  locale.
- Telegram numeric parameters, proxy ports, SMTP headers and hex strings are formatted culture-invariant, and
  `StringExtensions` separator lookups and `UrlHelper` prefix checks compare ordinally.
- `ProxyService` and the Notion rate-limit provider forward their cancellation token to pings and Notion API
  calls. The Notion tracking provider skips a page with a null title or text instead of throwing
  `NullReferenceException`, and `RouteTracer` treats a null address as not the destination.
- A job that observed cancellation and returned was recorded as `Succeeded`. It is now
  recorded as `Cancelled`.
- A job that let `OperationCanceledException` escape was treated as a failure and retried.
  Cancellation is now terminal and is never retried.
- A cancellation request made after a worker claimed a job but before the executor registered
  its in-process signal could be lost. The executor now reconciles the persisted request before
  invoking the job body.
- `JobTimeoutAttribute` and `JobsOptions.JobTimeout` had no effect on `IJob<TArgs>`
  implementations: the typed path invoked the job before the timeout wrapper and handed the
  wrapper an already-running Task, so the timeout token never reached the job. Typed jobs now
  time out like untyped ones.
- `JobRetryAttribute.RetryBaseDelaySeconds` was never read; backoff always used the global
  `JobsOptions.RetryBaseDelay`. It is now honoured, falling back to the global value.
- Abandoned jobs were swept only inside the hourly purge loop, so a crashed server could leave
  a job claimed for up to the sum of `MaintenanceInterval` and `AbandonedJobTimeout`. The
  sweep now runs on its own interval.
- `Darkraise.Imaging`: an ICC profile whose tone curve evaluates to a non-finite value is malformed (the
  document opens as sRGB) instead of producing NaN pixels; `ImagingProcess.Configure` updates the name and the
  verification hooks under one lock.
- `Darkraise.Imaging`: a JPEG export stamps EXIF orientation 1 whenever it carries a metadata carrier or the
  document holds stored EXIF or XMP, under any metadata policy, as a TIFF export already did; a document
  reopened from a `.dfp` exported the source's rotation over pixels that were already turned upright. The
  `eXIf` block of a PNG source is stored on the document, but WIC does not accept its TIFF-header form, so a
  JPEG export does not carry it.
- `Image` and `Avatar` draw their picture in offscreen captures (`Window.CaptureClient`, `ControlRasterizer`),
  which refuse retained bitmaps; the picture was missing there.
- `TriggerManager` installs its keyboard and mouse hooks afresh when the system resumes from sleep (`WM_POWERBROADCAST`
  with `PBT_APMRESUMEAUTOMATIC` or `PBT_APMRESUMESUSPEND`), so hotkey, autotext and mouse triggers keep firing if
  Windows dropped a hook while the machine slept.
- `KtexDecoder.TryDecode` and `KtexFile.Decode` check a level's declared size and how much of its data the file holds
  before they allocate its pixels, and flip rows in place: a 16384 x 16384 header with no data allocated two 1 GiB
  buffers.
- `Zl01Stream.Decompress` and `ZlibChunkStream.Decompress` no longer allocate whatever size their input declares
  before reading it: a few bytes declaring 2 GiB allocated 2 GiB. Before any data is read, `Zl01Stream.Decompress`
  and `Zlib.UnpackZL` now allocate at most 16 MiB and `ZlibChunkStream.Decompress` at most 1,032 times the stored
  bytes. `Zlib.UnpackZL` no longer ignores the size its header declares.
- `ModComparator.CompareModsAsync` compares a file typed `ModFileType.Pkg` by content instead of by length, so a
  same-length `.pkg` whose bytes differ is reported as `Modified`. An unchanged pair typed `Pkg` is now read in full,
  where two lengths were read. The scanner types a `.pkg` as `Misc`, so a scanned `.pkg` was already compared by
  content and costs what it did.
- `ModComparator.CompareModsAsync` no longer reports two `.dat` files as unchanged when either cannot be loaded (it
  does not decrypt, fails its checksum or is not ZL data): it compares their bytes.
- DDS: with `DdsAlphaHandling.Premultiplied` the colour is multiplied by alpha before the mip levels are filtered, in
  `DdsEncoder`, `DdsCodec` and `TextureEncoding.EncodeDds`, so generated levels are no longer too dark beside transparent pixels.
  The levels of such files change; level 0, and every other alpha handling, does not.
- `DecodeLimits.MaxInputBytes`: the documentation says that `CodecRegistry` enforces it and that a direct caller of a codec checks
  the source's length.
- AVIF: a sequence whose delays are all 0 is written with 1 ms for each and can be read again; it was refused as malformed unless
  `LoopCount` was 1.
- AVIF: `ImageInfo.Exif` and `ImageInfo.Xmp` of an animation are read from the file's meta box and count against
  `MaxMetadataBytes`; a damaged box costs the metadata alone, with the warning `avif.metadata-ignored`.
- JPEG XL: a frame delay longer than `TimeSpan` holds is `TimeSpan.MaxValue`, not a negative or short one.
- WebP: an empty ICC, EXIF or XMP block is not written, and an empty chunk is read as none.
- WebP: a lossless encode at effort 6 reacts to cancellation within its histogram clustering, which could take seconds.
- PNG: rows too wide for a band of 256 to fit one buffer arrive in smaller bands (only with `MaxWidth` raised), and a single row
  too wide for a buffer is a `LimitExceededException`.
- The upright copy of a turned picture keeps its ICC profile, so small previews of turned wide-gamut photographs have the right
  colours.
- The documentation of the GIF, BMP, ICO, CUR, TGA, PNM, QOI and DDS encoders says that `PixelBuffer.Orientation` is not written.
- **Imaging, recovery:** a snapshot whose tile file is over 2 GB can be opened again.
- **Imaging, save:** `DocumentManager.SaveAsync` streams the `.dfp` into the temporary file beside the target, so a file over 2 GB
  can be saved.
- **Imaging, export:** callers of `ExportService.EstimateSizeAsync` that ask the same question share the work, and each token ends
  only its own wait.
- **Imaging, engine:** a failed `EngineRuntime.Create` ends its worker threads and removes its scratch file; a scratch drive that
  cannot take more reports `ScratchStorageException` and edits go on; freed tile memory is kept only within the memory budget; a
  tile read while it is moved to the scratch file no longer fails.
- **Imaging, serving:** `ImageServer` serves half and single float pictures with alpha.
- **Imaging, metadata:** `MetadataScope.NoLocation` also removes location properties inside nested XMP structures.
- **Imaging, textures:** `MipOptions.PreserveAlphaCoverage` leaves an even alpha as it is and scales alpha no more than the
  coverage needs; `UvPainting.Dab`/`Stroke` with `wrap` paint strokes longer than the texture in full; `ChannelPacking` resizes a
  map's channels independently of its alpha.
- `TextBlock.BreakLines` with `LineOverflow.BreakClusters` no longer returns a line of several clusters that is wider than asked
  when the cut makes the piece of a word wider: it takes as many clusters as fit.
- `TextBlock`, `TextShaper` and vertical SVG text take time in proportion to the text when a style has a feature range for each of
  many characters; it grew with the square of the length.
- SVG text of many spans is laid out in time proportional to its length.
- `FontCollection.MatchText` looks at its cancellation token for each character it searches and takes linear time over characters
  that no font has.
- `CollectionFont.Load` gives every thread the same face, also when several load it at once.
- A path of 32,768 shapes on each other, or a multiple of it, is filled under the non-zero rule; it drew nothing.
- `PathBuilder.ArcTo` with radii so large that the arc cannot be told from its chord adds a line, where it could add a whole turn
  of the ellipse.
- Video: a packet of HEVC that begins at a recovery point and names more pictures than any level holds is refused before gray ones
  are made for them; such a packet could take hundreds of megabytes past `VideoLimits`.
- Media: the `Duration` of an MP4 file in fragments is the time when its last picture has been shown, not when it has been
  decoded; with H.264 and HEVC it was too short by some pictures.
- Transcoding: with `MaxFrameRate` the last picture stays until the source ends, and a very high rate no longer leaves out nearly
  all pictures.
- `MediaReader.Duration` and `AudioTagFile` tell how long such an Ogg file plays, and not what its last page counts to.
- `AudioTagFile` finds the sound of an MP3 file behind a second large ID3 tag, and up to 256 KiB behind the tags.
- After an `AudioStream.Seek` that failed or was cancelled, `Read` goes on at `Position`; it gave other sound or silence before.
- `Loudness.Measure` gives a finite loudness for clips of fewer than 3,364 samples a second, and `AudioEdits.Normalize` returns a
  clip as it is when its loudness is no finite number.
- `AudioEdits.SoundBounds` and `AudioEdits.Limit` take any padding and window, also `TimeSpan.MaxValue`.
- `AudioClip.Read` throws `AudioLimitExceededException` when a stream has more samples than an array holds, and does not cut it
  short. A stream of exactly `maxFrames` frames is read, and so is a shorter one of unknown length when `maxFrames` is below
  48,000; before, both were refused. `long.MaxValue` stands for no cap.
- `Workbook`, `WordDocument` and `SlideShow` can be saved over the file they were opened from. On Linux the open document read
  damaged data afterwards, on Windows the save should have failed. The old file stays until the new one is whole.
- A table cell of several rows stays merged in a DOCX when the row below has fewer cells before it.
- FictionBooks in EUC-KR, EUC-JP, EUC-CN and ISO-2022-JP are read as such, not as Windows-1251.
- Closing the stream of a ZIP entry, or a 7z archive, ends its decoders at once; their memory waited for the finalizer.
- After the search for an entry of a solid 7z archive went over `MaxExpandedBytes`, the next entry is no longer called damaged.
- `EpubWriter.Write(string)` and `Write(EpubBook, string)` keep the file that was there when the new one cannot be written, and
  names leave out the control characters that XML does not allow.
- `EpubWriter.SetCover` takes a file name and an identifier that the book does not have, names the cover of an EPUB 2 with `<meta
  name="cover">`, and does not remove a page that the book calls its cover.
- `EpubWriter.ClearChapters` also removes what the landmarks, the page lists and the media overlays had for the removed files.
- `EpubWriter` writes a file once that the manifest declares more than once.
- A navigation document in UTF-16 no longer makes an EPUB unreadable, and an opened item can be read again after seeking back.
- `NcxNavTarget.Label` is the label of the target, not of its list.
- `EpubPackageProbeOptions.MaximumWrapperEntryCount` is the most files an archive around an EPUB may have, not the exact number,
  and limits over 2 GiB no longer make the probe throw.
- `FictionBookFile.SetCover` removes the picture it replaces when nothing else shows it, and a picture whose base64 has no padding
  or stray signs is read to its last byte.
- Pictures in PDF files with PNG predictors and pixels of 12 or 20 bits, or the like, had wrong colours.
- An inline image of impossible size ended `GetText` and `Render` with an `ArgumentOutOfRangeException`.
- `PdfPage.Render` gives its buffers back to the pool when it is stopped, and those of tiling patterns always.
- The search of a damaged file that starts while a page is read stops with the caller's token, and so does a long row of a mesh.
- Texts with U+0018 to U+001F or U+007F, such as an attachment's description, are read back as they were written. U+001B is left
  out.
- A time stamp of a time before 1601 is reported as `NotTimeValid` on Windows, too.
- Opening a `.dfp` with nested groups no longer takes memory in proportion to the size of the manifest times the depth of the groups, and a manifest cannot make the engine build surfaces for millions of alpha channels.
- A null section in the develop settings of a `.dfp` is a warning, as other unreadable settings are, and no longer a `NullReferenceException`.
- Fields that a newer version wrote into a `.dfp` (at the top, in the canvas, layers, masks, channels, guides and slices), and the kind and settings of a live filter layer, survive an open and a save.
- A camera profile (`.dcp`) with a NaN or an infinity in a hue/saturation or look table is refused; it turned ordinary pixels into NaN.
- **An inside stroke on a layer larger than a tile drew a grid:** the stroke appeared along every 256-pixel tile border inside the layer, in exports, merges and flattens too.
- **A pass-through group below 100 % opacity, or with a mask, darkened its layers over transparency.**
- **Canvas Size, Crop, Reveal All and Rotate Canvas by any angle move every layer:** text, shape and placed layers stayed where they were while the raster layers moved or turned; a crop or straighten committed in Develop had the same fault.
- **Rotating, transforming or resizing a layer mask that reveals what lies outside it hid parts of the layer:** the area between the turned mask and its bounding box became hidden.
- **Slices follow a crop committed in Develop,** and a straighten removes them with the warning `SlicesDroppedOnRotate`, as the Crop command does.
- **Image Size of a large document failed or took gigabytes of memory:** a pure scale works tile by tile and holds no buffer of target width times source height, whose size overflowed for sizes within `DocumentLimits`.
- **The composite thumbnail brightened see-through colours, and layer thumbnails darkened them.**
- **`UvPainting.Dab` and `Stroke` with `wrap` and a brush larger than the texture took time that grew with the square of the radius;** the work is now bounded by the texture's size.
- Merge Visible, Flatten Image and `ArrangeSlicesCommand` baked in a layer that was hidden because the base it is clipped to is hidden.
- Merge Down of two layers clipped to one base showed the result outside the base.
- Feather and Smooth take the same time for every radius, and all five changes of a selection stop when their token is cancelled; so does the commit of a transformed selection, which also reports progress. Feather and Smooth give the same coverage as before, to one level of rounding.
- The magic wand and the paint bucket need a few bytes for each pixel instead of up to 45, also with "all layers".
- The outline of a noisy selection is given up at its vertex budget instead of after the whole pass.
- Closing a history group in which nothing was recorded removed the steps that could be redone and marked the document as changed.
- Convert to Profile left the effect colours of groups and placed layers in the old profile.
- A latest-wins `IInteractiveSession` could hand its handler an input made of two updates, or change it during the call.
- A document opened by `RecoveryManager.RecoverAsync` and then closed or saved is not offered again at the next start, and neither is a document saved right before the engine is disposed.
- Metadata: `RemoveGps` removes the position from every picture of a JPEG with several and from every EXIF and XMP item of a HEIF or AVIF file. It stayed in the second and later pictures. The sizes and offsets of the MPF index follow each picture that changes.
- Metadata: an edit that replaces the EXIF or XMP block of a HEIF or AVIF file keeps the blocks that describe its other pictures. It deleted them.
- AVIF: a sequence whose `meta` box uses something the reader does not support (an `iloc` version 3, an `infe` version 1) decodes again, without its EXIF and XMP and with the warning `avif.metadata-ignored`.
- JPEG XL: an empty XMP box that is Brotli-compressed gives no `Xmp`, as a plain empty one does.
- DDS: with raised limits, a block-compressed texture near 2,147,483,647 pixels wide or tall is checked against the size of the file, and a row that no array can hold is a `LimitExceededException`. The first decoded as a few rows, the second threw `ArgumentOutOfRangeException` or `OutOfMemoryException`.
- JPEG and AVIF: with raised limits, a lossless JPEG or an AV1 frame whose plane has more samples than an array can hold throws `LimitExceededException`, not `ArgumentOutOfRangeException`.
- A small SVG document that repeats one long path, dash list, style or font list no longer takes gigabytes of memory: the copies share one value.
- A small SVG document with a long transform, filter matrix or list in `em` no longer keeps a thread busy for minutes within the default limits, and drawing it can be cancelled.
- An SVG clip or mask in user space whose own clip or mask is measured by the box of the element is placed for each element, not only for the first.
- SVG gradients, patterns, clips, masks and filters in user space with lengths in per cent are measured in the view of each element that uses them, and masks and patterns with `context-fill` take the colour of each `use`.
- `BidiParagraph.Create` takes time in proportion to the text also when paragraph separators lie inside isolates.
- Many small clipped fills with one large `MeshPaint` look only at the triangles in the rows of the clip.
- A small SVG document that uses one filter of many steps very often can be cancelled while it is drawn and counts against `SvgLimits.MaxWork`, as do the children that texts and gradients are searched for.
- PDF: `PdfWriter.Append` no longer takes many times the size of a file's XMP metadata in memory, nor minutes for metadata with many namespaces, and its token stops the change of the metadata.
- PDF: `PdfDocument.GetSignatures` stops the search of a damaged file with its token, also when the form was read before.
- PDF: a picture whose data ends early no longer takes the memory of the rows it lacks (raw, fax and JPEG pictures). A 10 KB file could take 800 MB.
- PDF: a long clip path before many small ones, many marks around many objects, and a long `ActualText` without visible characters no longer make drawing or reading a page take minutes.
- Files with names of nearly 255 bytes can be saved again: workbooks, documents, presentations, EPUBs and audio files, and the image engine's documents, exports and presets.
- The image engine keeps the mode of a file it replaces on Linux and macOS, so a private `.dfp`, export or preset stays private.
- `EpubWriter`: a book whose manifest lists its package document, `mimetype`, `container.xml` or NCX is written with each of them once; before, no reader took the copy. The same holds for a container that begins its path with a slash.
- EPUB files and chapters with a percent sign and two digits in their names, such as `100%25.xhtml`, are found again by the reader.
- `EpubWriter.ClearChapters` leaves no heading without entries in the landmarks or the page list, and takes linear time.
- An EPUB's navigation document and NCX are found however their address is written, such as `./nav.xhtml` beside a package document at the root, or in another case.
- XHTML that says `us-ascii` but holds UTF-8 keeps its letters.
- Pages of KF8 books without a namespace become XHTML with one `head`; elements without a namespace are read as HTML or FictionBook ones everywhere.
- KF8 pages with many links that lead nowhere, sections with many drawings of one picture, and the conversion to FictionBook of many links that lead out of the book take linear time.
- RAR 2.9 to 4: a PPMd block that names no escape character keeps the one before it.
- Media and transcoding: a video with a pause whose H.264 or HEVC pictures come out of order ends with the picture that is shown last. `MediaReader.Duration` of an MP4 file in fragments, a transcoded file, a streaming package and a copy could end seconds later.
- Media: transport streams keep how much of the end of Opus sound is not heard, when they are written and when they are read. What the encoder adds at the end was played.
- Media: an Ogg file whose first page of sound is damaged keeps its times and its length. It was taken for a recording of a running stream, and the time of the damaged page was lost.
- Media: the first Vorbis packet behind a seek in a Matroska file no longer has a duration that comes from the packet read before the seek. It is 0, as at the start of a file.
- Media and audio: damaged Opus in transport streams, damaged headers of Vorbis, padding of Opus packets over 2 GB as they tell it, and Vorbis sound with heights that no floor has no longer end in `ArgumentOutOfRangeException`, `IndexOutOfRangeException` or `OverflowException`.
- `MetadataEdit.RemoveGps` also drops a second EXIF or XMP block of a JPEG, PNG, GIF, WebP or JPEG XL file, which is not read and could keep the position.
- The Move tool no longer picks a layer that is clipped to a hidden one, and the editor offers Merge Down only where the command takes it.
- `RevealAllCommand` no longer adds an empty column or row for a scaled shape, text or placed picture that ends at the canvas edge, and no longer enlarges the canvas for a shape without fill and stroke.
- Rotating the canvas or a layer by an arbitrary angle of 90, 180 or 270 degrees no longer adds an empty column or row: 200 x 100 pixels turned by 180 degrees became 200 x 102.
- The reduced levels of an opaque 16-bit document are built without the division for each colour that weighing by alpha needs.
- A feather radius too small to change anything (below 0.2 pixels) leaves the selection as it is; one near 0 emptied it.
- Saving over an existing file works again where the file system refuses to change a file's mode, such as some mounted shares:
  `.dfp`, exports, presets, books, Office and audio files. The save failed, for a `.dfp` with "Destination is read-only".
- A `.dfp` whose layers lie in up to 30 groups is saved whatever the innermost layer holds. A rich layer deep in groups, or
  any layer in 30, ended the save in a `JsonException`. A build before this one refuses such a file.
- A `.dfp` with half a character (a lone surrogate escape) in a field this version does not know opened and could not be
  saved again. It becomes U+FFFD when the file is read; in a field this version knows, it no longer keeps the file from opening.
- Audio tags: `AudioTagFile.Read`, `Write` and `Save` of a long Ogg file, such as a radio recording of several files behind each other, no longer read all of its sound without a limit.
- Media: a copy of an Ogg file whose last page ends more than one packet early ends where the source does, in every container and in a streaming package. The packets that are not heard were played, and copies to Ogg and MP4 also played the part that is cut off the packet before them.
- Media: the samples of a fragment or of a segment of a streaming package add up to the start of the next one, also when pictures come out of order at an uneven rate.
- With .NET 11, a picture or data in base64 whose last letter tells more bits than its bytes need ("QR==" for "QQ==") was
  refused: pictures of FictionBook files, data URIs of glTF files and web pages, covers in Vorbis comments. They are read as
  before, and such pictures in SVG files, which were always left out, are drawn too.
- With .NET 11, an EPUB, a zipped FictionBook or a `.dfp` with an entry that says to be encrypted ended in a
  `NotSupportedException` or an `ArgumentException`. It is refused as damaged.

### Darkraise.Win32UI — 1.0 polish

A framework-wide conformance pass bringing every control up to the published design
system. Highlights, in consumer terms:

#### Theming and design tokens

- Complete token model: a nine-step surface ladder, a seven-step type ramp, spacing /
  radius / motion scales, semantic color ramps (accent, destructive, warning, success,
  info) with hover / pressed / on-color / subtle derivations, a five-color chart
  palette, and derived recipe tokens (`SelectionFill`, `SubtleHoverFill`,
  `HighlightFill`, `AccentBorderFor`, focus halo, `DisabledOpacity`). All palettes are
  contrast-verified in both light and dark themes; the default accent is Teal.
- Token discipline is **build-enforced**: analyzer diagnostic `DRUI020` fails the build
  (error severity) on any hardcoded color, spacing, radius, size, font, weight, or
  duration literal inside the control and builder layers. The only survivors are
  audited `[ThemeExempt(reason)]` sites (fixed reference palettes such as the bracket
  rainbow and color-picker presets).
- Runtime theme switching now reaches everything, including detached pages, popover
  content, and manually hosted subtrees — no stale-theme corners.

#### Interaction states

- Every interactive control implements the full state matrix: rest, hover, pressed,
  focus-visible, disabled, invalid (`HasError`), and busy (`IsBusy`).
- Hover and press fills are **host-surface-relative** — a control resting on a card,
  an overlay, or the page always steps to a visibly different surface, in every
  built-in palette and both themes.
- Disabled rendering is one centralized 45% dim (per-control recolor branches are
  gone); focus rings render only for keyboard focus; inputs, selection controls,
  dialogs, and data surfaces expose error and busy states (including DataGrid and
  Chart loading skeletons).

#### Keyboard operability

- Full keyboard reach across the framework: Tab traversal with focus scopes and modal
  traps, an Esc dismissal chain that closes the innermost overlay first, Enter/Space
  activation with proper arm/disarm semantics, roving focus in radio / segmented /
  button groups, value keys on sliders, ratings, and scroll hosts, a complete menu
  family key map (menubar, dropdown, context menus, submenus, type-ahead), DataGrid
  header sort access and paging, Calendar grid navigation, typed segment editing in
  the date/time fields, and Tab/Esc forwarding out of native edit hosts.

#### Motion

- All animation tempi are token-driven on one scale with accelerating exits; the OS
  reduced-motion setting is honored everywhere (durations collapse, indicators degrade
  per spec, smooth scrolling snaps); idle discipline holds — nothing ticks when
  nothing is animating.

#### Structural control rebuilds

- ButtonGroup (fused segments with shared borders), Button size ramp (Sm/Md/Lg),
  NumberInput (committed-value model, steppers, focused wheel, key auto-repeat),
  TagsInput (real chip controls, paste splitting, validation), segmented date/time
  editing in DateInput / TimePicker / DatePicker (culture-derived patterns,
  never-coerce validation, keyboard-first open, focus restore on close), Calendar
  range selection with band painting, CascadeSelect drill-in panels, AlertDialog as a
  real modal control (semantic badge, busy verbs, type-to-confirm), a built-in
  CodeDisplay find/replace bar, vertical Slider plus a rebuilt AngleSlider, and
  HoverCard close-grace / Tooltip warm-chain hover timing.

#### Layout and rendering correctness

- Unbounded-measure guards across all containers (no more integer-overflow layouts),
  universal Min/Max width and height, a per-container `Overflow` API, single-line text
  ellipsis, hug-honest measurement, and density-scaled gap ladders.
- Direct2D fixes: correct rounded and non-uniform corner clipping (including gradients
  and inset shadows), cached image uploads, a shared text measurer (a COM leak is
  fixed), and correct SVG arc-flag parsing.
- A framework-wide leak is fixed: detaching a subtree (page navigation, popover close,
  tab switch) now releases nested animation registrations and restores them on
  reattach — previously a hidden animated control could keep the window repainting
  every frame.

#### Testing and verification

- The suite stands at 6,373 tests with a **zero-HWND policy**: no test may create a
  real window (enforced by a guard in the test host); real-window behavior is verified
  by a dedicated GUI harness (`Darkraise.Win32UIGuiVerify`) with on-screen pixel
  assertions, plus a full-page capture harness that renders every demo page in both
  themes.

#### Demo

- The demo app now covers 104 pages: a live design-token gallery, a keyboard
  operability walk, and variant/state rows for every control including busy and
  invalid states — with all example copy conforming to the design system's writing
  rules.

### Darkraise.Win32UI — OS file drop

- Added `Window.EnableFileDrop(DropTargetStateMachine)` and `Window.DisableFileDrop()`.
  One drop target per window. The window owns `OleInitialize`, `RegisterDragDrop`, the
  COM wrapper's lifetime, and revokes registration on destruction while the HWND is
  still valid.
- The window must be **realized** (have a live HWND) before calling
  `EnableFileDrop`; calling it earlier throws `InvalidOperationException`.
- Hit-testing which part of the window received the drop is the caller's job — the
  state machine reports coordinates, and the caller decides what is under them.
- `IDropTarget` and `OleDropTarget` remain **internal**, deliberately: they are
  implementation plumbing for the registration, not part of the public surface.
- `OleUninitialize` is deliberately **never** called. The thread that calls
  `OleInitialize` is the UI thread and lives for the process; uninitializing OLE while
  any OLE object (including a still-registered drop target) may be alive is a
  use-after-free.

### Darkraise.Win32UI — cancellable window close

- Added `Window.Closing` (`Action<WindowClosingEventArgs>`) and
  `Window.RequestClose()`. Set `WindowClosingEventArgs.Cancel` to veto a close and
  leave the window open — the seam an application needs to warn about unsaved work
  before the window goes.
- `Closing` is raised for every close the **user** asks for: the caption X, Alt+F4, and
  closing from the taskbar (all of which arrive as `WM_CLOSE`), plus `RequestClose()`.
- `Close()` is unchanged and stays the **unconditional** close: it does not raise
  `Closing`. The pair mirrors `TabControl.RemoveTabAt` / `TabControl.RequestCloseTab` —
  route an application's own Exit command through `RequestClose()` so one gate answers
  for every close gesture.
- A `Closing` handler that throws is treated as a veto, matching
  `TabControl.RequestCloseTab`: a bug in consumer code must not become a silent discard
  of the user's work.
- `Close()` no longer drops the window's theme and motion subscriptions. It only posts
  `WM_CLOSE`, and the window is live until that is dispatched; unsubscribing there left
  it deaf to theme changes for that interval, and permanently deaf when there was no
  HWND to post to. The `WM_CLOSE` and `WM_DESTROY` arms still unsubscribe, after the
  veto has been consulted.
