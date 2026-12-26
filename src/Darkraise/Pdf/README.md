# Darkraise.Pdf

Reads PDF files on any system, with .NET alone: their pages, objects and encryption. Drawing pages, their text and writing
files are not in it yet.

```csharp
using PdfDocument document = PdfDocument.Open("report.pdf", new PdfOpenOptions { Password = "secret" });
foreach (PdfPage page in document.Pages)
    Console.WriteLine($"{page.Index}: {page.CropBox.Width} x {page.CropBox.Height} points, turned by {page.Rotation}");
```

- `PdfDocument.Open` takes a path, bytes or an `IByteSource`. Objects are read when they are asked for, so the source stays open
  until the document is disposed. Any number of threads may read one document.
- `Pages` is looked up at its first use. A page has its paper (`MediaBox`), what is shown of it (`CropBox`) and its `Rotation`,
  its own or those of the page tree around it.
- `PdfPasswordException` means that the file needs a password, or another one (`HadPassword`). `Permissions` is what the author
  allows whoever opened it; a host has to honour it itself.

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

`PdfLimits` bounds a file that is not trusted: `MaxStructureBytes` counts what objects, cross-references and object streams take
for as long as the document is open, `MaxStreamBytes` the data of one stream at each step of its unpacking, and `MaxPages`. Past
one, `ImageLimitExceededException` is thrown. Values nest up to 128 deep, page trees up to 256.

## Inside

| Folder | What it does |
|---|---|
| `Objects` | `PdfReader` (words and values), `CrossReferenceReader`, `ObjectSearch` (damaged files), `ObjectStream`, `PdfFile` (objects by number) |
| `Filters` | Flate, LZW, ASCII hex, ASCII 85, run length and predictors; `StreamDecoder` stops at a filter that makes a picture and names it |
| `Security` | keys, passwords and ciphers |

The module names nothing of the framework but `Darkraise.IO` and the exceptions of file formats (`PdfLayeringTests`). Its corpus is
PDFium's test files (`tests/assets/verification/conformance/pdf`), checked against PDFium and qpdf; its fuzz target is
`pdf-read`.
