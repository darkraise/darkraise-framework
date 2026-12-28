# Text recognition

`Darkraise.Ocr` reads the text of pictures (OCR) from .NET alone, on any system, with the models that Tesseract 4 and 5 use. It
references `Darkraise.IO`, the pixels and codecs of `Darkraise.Imaging`, and nothing native.

```csharp
TextRecognizer recognizer = TextRecognizer.Open("models/eng.traineddata", "models/vie.traineddata");
using PixelBuffer picture = CodecRegistry.CreateDefault().DecodeToBuffer(ByteSource.FromFile("page.png"), target: PixelFormat.Bgra8);

RecognizedPage page = recognizer.Read(picture);
Console.WriteLine(page.Text);
foreach (RecognizedWord word in page.Blocks.SelectMany(block => block.Lines).SelectMany(line => line.Words))
    Console.WriteLine($"{word.Text} at {word.Bounds}, {word.Confidence:P0} sure");
```

## Models

The package has no model: each language is a file of its own. Take them from
[tessdata_fast](https://github.com/tesseract-ocr/tessdata_fast) (Apache-2.0), whose weights are bytes, or from
[tessdata_best](https://github.com/tesseract-ocr/tessdata_best), which takes about four times as long and reads a little better. Both are
tested; models of Tesseract 3, which have no network, are refused, and so is `osd.traineddata`, which is not needed.

With several models, each line is read with every one and the surest text counts, so give only the languages that are on the
page. A model for Chinese, Japanese or Korean knows Latin letters too.

`TextRecognizer` can be used by several threads at the same time. Keep it, because reading the models takes time.

## Pages

A `RecognizedPage` has blocks in the order in which they are read, with lines, with words. `Bounds` are in pixels of the picture as
it was given, also when the page was turned. `RecognizedLine.IsCell` tells the cells of a table from the line before; `Text` puts
a tab between them.

- `TextRecognizerOptions.Layout` is `Page` (columns, titles, tables), `Column` (lines one below another) or `Line` (the picture is
  one line, as from a form).
- Pages that lie on their side or upside down are found and turned, and so are lines that are up to 12 degrees from level;
  `Rotation` says by how much. `FindRotation = false` turns the search off.
- Light text on dark paper, shaded paper and noise are read. Lines should be at least 20 pixels high; 300 dots per inch are good.
- `MinimumConfidence` leaves out what the network is not sure of, which is mostly what it reads into photographs.
- `Darkraise.Pdf.Ocr` makes searchable PDF files of scans (`src/Darkraise/Pdf/README.md`).
- `MaxPixels` bounds the picture, and one with more than four million specks, as fine dithering has, is refused.
  A page of 1640 by 2320 pixels takes about 0.3 s on 24 cores, or 20 ms for each line on one.

Not done: vertical lines, as in Japanese books, handwriting, and formulas.

## How well it reads

A line gives exactly what Tesseract 5.5.0 gives with the same model: the same characters, places and certainties, on all lines of the
corpus and of a larger set in seven languages. The search for the lines of a page is not Tesseract's. On 154 pages in seven languages
that a browser drew, some skewed, noisy, shaded, turned or in columns, 1.6% of the characters were wrong, against 13.3% with
Tesseract's own layout. No scanned paper is in that set, so expect more errors there.

## Where it comes from

`Models`, `Network` and `Recognition` follow Tesseract 5.5.0 (Apache-2.0), and the scaling of a line Leptonica (BSD); `Layout` was
written here. A model is data that others wrote, and may be hostile: its sizes are checked before anything is allocated, and the
memory of a line is bounded.

The corpus is `tests/assets/verification/conformance/ocr`, the fuzz target `ocr-read`.
