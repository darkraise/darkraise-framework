# Darkraise.Pdf

Reads PDF files on any system, with .NET alone: their pages, text, bookmarks, attachments and encryption. Drawing pages and
writing files are not in it yet.

```csharp
using PdfDocument document = PdfDocument.Open("report.pdf", new PdfOpenOptions { Password = "secret" });
foreach (PdfPage page in document.Pages)
    foreach (PdfTextBlock block in page.GetText().GetBlocks())
        Console.WriteLine(block.Text);
```

- `PdfDocument.Open` takes a path, bytes or an `IByteSource`. Objects are read when they are asked for, so the source stays open
  until the document is disposed. Any number of threads may read one document.
- `Pages` is looked up at its first use. A page has its paper (`MediaBox`), what is shown of it (`CropBox`) and its `Rotation`,
  its own or those of the page tree around it.
- `PdfPasswordException` means that the file needs a password, or another one (`HadPassword`). `Permissions` is what the author
  allows whoever opened it; a host has to honour it itself.

## Text

`PdfPage.GetText` follows what the page shows, forms included, and gives a `PdfPageText`:

- `Text` is the page's text as PDFium gives it, in the order the page shows it, with a line feed between lines and blanks where
  the page only leaves a gap.
- `Characters` has each character with its box, its place on the baseline, its size and its `Origin`: shown, a gap, a guess, a
  hyphen that breaks a word (which is not in `Text`), or a replacement the file gives.
- `GetBlocks` finds the lines and words in the order they are read, columns one after the other. The page says nothing about that, so it
  is found from where the words stand: from papers, books, forms and articles it is right as far as they were looked at, but
  numbers in a margin join the line beside them, and tables come row by row.

Characters come from `ActualText`, a font's `ToUnicode` map, its encoding and glyph names, Adobe's maps of Chinese, Japanese and
Korean characters, or the font program itself. A font that is not in the file is measured with the stand-in PDFium uses, so its
glyphs' boxes are only near. Text in pictures is not found.

Each call reads the page again. Its result keeps the blocks once they are found, and holds nothing of the document, so it stays good after the document is disposed.

## Bookmarks and attachments

`PdfDocument.GetOutline` gives the tree of bookmarks, each with its title and a `PdfDestination` (the page, and what of it to show)
or an address. `GetAttachments` lists the files a document carries, and `PdfAttachment.Read` unpacks one. Names and addresses come from the file: a
host checks them before it writes a file or opens a page. Files attached to an annotation of a page are not listed.

## Damaged files

What PDFium opens, this opens, with the same pages. References are followed from the newest section to the oldest. When they
cannot be followed, or lead to no pages, the file is searched for its objects, the last of each number wins, and `IsRepaired` is
set; when one object is not where it should be, the search is made for its sake. A stream with a wrong length ends at
`endstream` or `endobj`, and data that is damaged is kept as far as it can be unpacked. An object that cannot be read is null, as
the format says of one that is missing.

A file that has no pages at all is refused with `MalformedFileException`.

## Encryption

The standard security handler with revisions 2 to 6: RC4 of 40 to 128 bits, AES of 128 and 256 bits, crypt filters, and files
whose metadata is open. Either password opens a file. One that is not ASCII is tried in the encoding its revision asks for and
in the other, because programs do not agree. Files encrypted for a certificate are refused with `UnsupportedFormatException`.

## Limits

`PdfLimits` bounds a file that is not trusted: `MaxStructureBytes` counts what objects, cross-references, object streams, bookmarks
and the names of attachments take for as long as the document is open, `MaxStreamBytes` the data of one stream at each step of its
unpacking, `MaxContentBytes` what following the content of one page takes, with the fonts it is the first to use, and `MaxPages`.
Past one, `ImageLimitExceededException` is thrown. Values nest up to 128 deep, page trees up to 256. A document keeps the fonts it
has read until they take about 256 MiB, and reads them again after that.

## Inside

| Folder | What it does |
|---|---|
| `Objects` | `PdfReader` (words and values), `CrossReferenceReader`, `ObjectSearch` (damaged files), `ObjectStream`, `PdfFile` (objects by number) |
| `Filters` | Flate, LZW, ASCII hex, ASCII 85, run length and predictors; `StreamDecoder` stops at a filter that makes a picture and names it |
| `Security` | keys, passwords and ciphers |
| `Navigation` | bookmarks, destinations, attachments and the trees of names |
| `Content` | `ContentReader` follows a page's operators and gives its texts and what else tells where text belongs |
| `Fonts` | the kinds of font, maps of codes (`CMap`, `ToUnicodeMap`), the 14 standard fonts, and `FontRepair` for damaged ones |
| `Text` | `PageTextReader` (PDFium's order, gaps and hyphens) and `LayoutReader` (words, lines and blocks) |

`tools/pdf/fonts_generate.py` writes `Fonts/Data` and the `.g.cs` tables from PDFium's sources.

The module names nothing of the framework but `Darkraise.IO`, `Darkraise.Text.Fonts`, `Darkraise.Text.Unicode` and the exceptions
of file formats (`PdfLayeringTests`). Its corpus is PDFium's test files (`tests/assets/verification/conformance/pdf`), checked
against PDFium and qpdf; its fuzz target is `pdf-read`.
