# Darkraise.Pdf

Reads and writes PDF files on any system, with .NET alone: their pages, text, notes, forms, bookmarks, attachments, signatures and
encryption. It draws pages, makes new files, and adds to files that are there.

```csharp
using PdfDocument document = PdfDocument.Open("report.pdf", new PdfOpenOptions { Password = "secret" });
foreach (PdfPage page in document.Pages)
    foreach (PdfTextBlock block in page.GetText().GetBlocks())
        Console.WriteLine(block.Text);

using PixelBuffer picture = document.Pages[0].Render(new PdfRenderOptions { Scale = 150 / 72.0 });
```

- `PdfDocument.Open` takes a path, bytes or an `IByteSource`. Objects are read when they are asked for, so the source stays open
  until the document is disposed. The document owns the source: `Open` disposes it when the file cannot be opened. Any number of
  threads may read one document.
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
- `GetBlocks` finds the lines and words in the order they are read, columns one after the other. The page says nothing about that,
  so it is found from where the words stand: from papers, books, forms and articles it is right as far as they were looked at, but
  numbers in a margin join the line beside them, and tables come row by row.

Lines with text from right to left come in the order they are read. A file does not say which way a line runs: as in PDFium, it is
the way that more of its parts run, and from left to right when they are as many, so that a short line such as an Arabic word and an
English one can come with the two exchanged. Inside a line the words of each language keep their order, and a bracket or a blank
between two languages goes with the line; PDFium turns both round in some of these lines. So does a full stop, a comma or a sign
behind a number or a letter with marks, which PDFium puts in front of it; digits that touch a Latin word, or that the file shows
together with it, go with the word. A run that the file marks as `ReversedChars`, as Chrome's files do, is turned round as a whole,
its marks and ligatures in the order of the text. On a page without that mark, an `ActualText` from right to left for a part of a
word is taken as PDFium takes it, which puts some marks before their letter.

Characters come from `ActualText`, a font's `ToUnicode` map, its encoding and glyph names, Adobe's maps of Chinese, Japanese and
Korean characters, or the font program itself. A font that is not in the file is measured with the stand-in PDFium uses, so its
glyphs' boxes are only near. Text in pictures is not found.

Each call reads the page again. Its result keeps the blocks once they are found, and holds nothing of the document, so it stays
good after the document is disposed.

## Drawing

`PdfPage.Render` makes a picture of a page, white under it unless the options say otherwise, or draws on a `Canvas` where its
matrix puts the page. It follows PDFium in how lines, fills and pictures meet the pixels, and in what it makes of damaged content.

- Colours come out in sRGB. Device CMYK is turned into it as PDFium does, embedded profiles are followed, and overprinting is not
  shown.
- A font that is not in the file gets one of PDFium's 14 stand-ins, made wider, narrower or bolder to fit. They have no Chinese,
  Japanese or Korean characters, so nothing is shown of those. The fonts of the system are not used, so a page looks the same
  everywhere.
- Glyphs are not hinted. They lie at fractions of a pixel.
- Notes and form fields are drawn with the appearance the file has for them. PDFium's own appearance is made for a highlight,
  underline, strike-out, squiggle, square, circle, ink or text note without one, and nothing for a form field.
- Layers are shown as the file's settings for a viewer say.
- A mesh of tensor patches is drawn by its edges alone, as PDFium does.

Drawing reads the page anew each time. Different pages may be drawn at once, and so may one page.

## Writing

```csharp
ShapingFont font = ShapingFont.Create(FontFile.Read(File.ReadAllBytes("font.ttf")).Faces[0].DefaultInstance);
var black = new SolidPaint(new ColorRgba(0, 0, 0, 255));

using FileStream output = File.Create("report.pdf");
using var writer = new PdfWriter(output, new PdfWriterOptions { Title = "Report" });
PdfPicture photo = writer.AddJpeg(File.ReadAllBytes("photo.jpg"));
using (PdfPageWriter page = writer.AddPage(595.28, 841.89))
{
    page.DrawText("Report", font, 24, new PointD(56, 80), black);
    page.DrawPicture(photo, new RectD(56, 110, 300, 200));
}

writer.Bookmarks.Add(new PdfBookmark("Report", 0));
writer.Finish();
```

`PdfWriter` (namespace `Darkraise.Pdf.Writing`) writes to any stream, in order, without going back. A page goes out when it is
disposed, a picture or an attachment when it is added, and `Finish` writes the rest. Nothing is a file before `Finish`.

- **Drawing.** `PdfPageWriter` is used like a `Canvas`, in points from the page's upper left corner, y downwards: `Fill`, `Stroke`,
  `Clip`, `Transform`, `Save`, `Restore`, `Opacity`, `Blend`, `BeginGroup`. Plain colours, linear and radial gradients and
  pictures stay what they are. PDF has no gradient around a point and none that repeats: those, and a host's own `Paint`, are drawn
  as a picture of `PdfWriterOptions.PaintResolution` pixels an inch.
- **Text.** `DrawText` takes a string and a font, a line of a `TextBlock`, or a shaped run with the text it was shaped from. The
  font is embedded with the glyphs that are used, and the file says which text they stand for, ligatures and reordered scripts
  included, so it can be searched and copied (see "Text from right to left"). A null paint writes text that is found and not
  seen. Colour glyphs are written in the one colour of the text, and a font of bitmaps alone cannot be written. Whether a font's
  licence allows embedding is in `FontStyle.EmbeddingFlags`, which the host heeds.
- **Pictures.** `AddPicture` keeps the pixels, at 8 bits a component, and a colour profile that fits them. `AddJpeg` puts the file in
  as it is, so a turn that its EXIF data asks for is the caller's to make. Any number of pages may show one picture.
- **Scans.** `writer.AddScan(picture, page, dotsPerInch)` (namespace `Darkraise.Pdf.Ocr`) adds a page that shows a scanned picture
  with the text that `Darkraise.Ocr` read in it, so it can be searched, marked and copied. `AddHiddenText(page, …)` puts the text
  over a page that shows its picture already, and `PdfPageWriter.AddHiddenText(text, place)` stretches any text over a rectangle.
  They need no font. Words of pages that are tilted by more than two degrees are in their places too, but some programs, poppler
  among them, tear them apart when they copy text.
- **Pages from right to left.** With `writer.IsRightToLeft` the file says that its pages follow each other that way, as in an Arabic
  book. Programs that copy text then take each line for one from right to left, which puts English or Japanese lines in a wrong order.
- **Links, bookmarks and attachments** may lead to pages that are added later.
- **Encryption.** `PdfEncryption` encrypts a new file with 256 bits of AES (revision 6), its attachments and description included.
  Permissions are a request that programs may ignore.
- **The same bytes.** The same calls with the same options give the same bytes, unless the file is encrypted or signed. No
  date is written that is not given.

`PdfWriter.Append` adds to a file: its own bytes come first as they are, and what is new or changed after them, so a signature stays
valid for what it signed. `AddPage`, `DrawOn` (over or beneath what a page has, in the coordinates it is shown in, turned or not),
`Attach`, `Bookmarks` and the options' title and other words work on it, and it keeps its encryption. The title and other words go into
the file's XMP metadata too, where it has such; metadata that is damaged is left out then. The output is another stream than the file. A damaged file is written anew with the objects that were found, which ends its signatures. The permissions of a file
are not looked at; that is the host's part.

Pages can be moved, turned and taken out (`MovePage`, `TurnPage`, `RemovePage`), and `AddPage` and `AddPages` copy pages of other
documents, with what they show, their links to each other, their notes, their form fields and their layers. A field whose name is
taken gets another (`name-2`), and a copied signature loses its value. What a removed page held stays in a file that is added to; a
copy of the other pages into a new file is without it.

Not in it: tags for screen readers, and PDF/A.

### Text from right to left

Glyphs are written from the left to the right, and readers turn what runs from right to left round by themselves. Each letter has a
code of its own for that: where a glyph stands for several letters, such as a lam with an alef, or several glyphs for one, such as
a letter with its marks, the embedded font gets a glyph composed of them, and a blank for each further letter. The marks of a
letter share one code. No part of a word is off the line or in an `ActualText`, which readers put at other places.

- pdftotext, PDFium and this module read Hebrew with points and Arabic with marks and ligatures in the order of the text. pdftotext
  gives the marks of one letter the other way round, which Unicode takes as the same text when they are of different kinds.
- A bracket is written as the one that is seen. This module and PDFium turn it round; pdftotext does not, and gives the other one.
- Which way a line of both directions runs, each reader guesses, and pdftotext puts the blanks and points beside a number or a
  word of the other direction on its other side, and a colon and a quotation mark that follow each other in the wrong order.
  PDFium, and so Chrome, gives the words of an English phrase in an Arabic line from the last to the first, and reads a word with
  points backwards in a line that runs from left to right.
- A font holds 16,384 composed glyphs. After that, and for a letter with more than 64 glyphs, an `ActualText` stands in.

### Vertical text

Letters that stand upright one below the other are written with a second font of the same file, for vertical writing (`Identity-V`,
with the distances in `W2`), so that readers know a column for a line. This module and pdftotext read columns from right to
left. What lies turned in them, as Latin words, is written as turned horizontal text: pdftotext gives a column that mixes the two
in parts, and a column of at most three letters can come behind the first letters of the next one, here too. Letters
of several sizes in one column can break its order in pdftotext.

## Forms

```csharp
using PdfDocument document = PdfDocument.Open("form.pdf");
PdfForm form = document.GetForm()!;
using FileStream output = File.Create("filled.pdf");
using var writer = PdfWriter.Append(document, output);
if (form.TryGetField("person.name", out PdfField? name))
    writer.SetField(name, "Ann");
writer.Finish();
```

`PdfDocument.GetForm` lists the fields (namespace `Darkraise.Pdf.Forms`) with their full names, kinds, values, entries and places
on the pages, those included that only a page knows. Fields of one name are one field.

`PdfWriter.SetField` gives a field its value and draws how it looks with it: text in one or several lines or in cells, lists, and
buttons, whose own looks are used where the file has them. The text is written in the field's font. When that has not every
character, `PdfWriter.FieldFont` is used, and without one `Finish` throws. A value the field does not take is refused, but
whether a field is read-only is the host's to heed.

`PdfWriter.FlattenForm` makes the fields a part of what the pages show and takes the form out, also from pages that are copied. A
field without a look gets one. Notes that lay beneath a field then lie over it.

A form's scripts are not run, so values that others are calculated from do not change those. A form in the format XFA
(`PdfForm.HasXfa`) is neither read nor changed, and a program that shows it shows the old values.

## Notes and marks

`PdfPage.GetAnnotations` lists the notes, marks and links of a page (namespace `Darkraise.Pdf.Annotations`) with their words,
author, time, colour, the lines of text they mark, and the note they answer. Fields belong to the form. Addresses come from the
file: a host checks one before it opens it.

```csharp
using var writer = PdfWriter.Append(document, output);
writer.DrawOn(document.Pages[0]).AddAnnotation(new PdfMarkup
{
    Kind = PdfAnnotationKind.Highlight,
    Areas = [new RectD(72, 100, 180, 14), new RectD(72, 114, 90, 14)],
    Text = "Is this right?",
    Author = "Ann",
});
writer.Finish();
```

`AddAnnotation` makes symbols with a text, marks on text, rectangles, ellipses and strokes of ink, and with `Draw` stamps and
texts that look as the host draws them. Each is written with its look, so programs show it alike. A page that gets nothing else
keeps its content, so an earlier signature reports only `PdfLaterChanges.Notes`. `PdfWriter.RemoveAnnotation` takes one off with
its answers; what it said stays in a file that is added to.

## Signatures

```csharp
using PdfDocument document = PdfDocument.Open("contract.pdf");
foreach (PdfSignature signature in document.GetSignatures())
{
    PdfSignatureReport report = signature.Check();
    bool isAsSigned =
        report is { Status: PdfSignatureStatus.Intact, ChainStatus: X509ChainStatusFlags.NoError, LaterChanges: PdfLaterChanges.None }
        && report.Coverage != PdfSignatureCoverage.Part;
}
```

`PdfSignature.Check` (namespace `Darkraise.Pdf.Signatures`) gives a `PdfSignatureReport`. No part of it is enough alone:

- `Status`: whether what the signature covers is what was signed.
- `Coverage`: the whole file, the file as it was at an earlier save, or only a part, which says nothing about the document.
- `LaterChanges`: what later saves changed: other signatures, form values, notes, or contents. `Contents` is also the answer for
  what the reader has no better name for. Notes and fields that were added may lie over what a page shows.
- `Digest`: the weakest digest the signature rests on. MD5 and SHA-1 can be forged.
- `ChainStatus`: whether the certificate leads to a root of the system, or of `PdfSignatureCheck.TrustedRoots`, at the time a
  trusted time stamp gives, else now. Nothing is fetched and no revocation is looked up unless `PdfSignatureCheck.IsOnline` is
  set, because the file names the addresses. What a certificate may be used for is not looked at.

`SignerName`, `Time`, `Reason` and the like are the signer's own words, and `Certification` is what the author allows to change,
which a host compares with `LaterChanges`. RSA (PKCS #1 and PSS) and ECDSA are checked, in the formats `adbe.pkcs7.detached`,
`adbe.pkcs7.sha1`, `adbe.x509.rsa_sha1`, `ETSI.CAdES.detached` and `ETSI.RFC3161`.

```csharp
var signing = new PdfSigning
{
    Signer = new PdfSigner(certificate) { Chain = [intermediate] },
    Reason = "Agreed",
    Area = new RectD(72, 700, 200, 40),
    Draw = page => page.DrawText(text, line, new PointD(4, 24), ink),
};
using var writer = PdfWriter.Append(document, output, new PdfWriterOptions { Signing = signing });
writer.Finish();
```

`PdfWriterOptions.Signing` signs the file at `Finish` (PAdES, `ETSI.CAdES.detached`), in a new field or in an empty one of the form
(`FieldName`), on the page or unseen. The key may be one of a card or a service (`PdfSigner`'s second argument). `TimeAuthority`
gets the bytes of a time-stamp request and returns the answer, so the host does the sending; without a `Signer` the file gets
only the time stamp. The output need not be one that can be read or gone back in. Several people sign one after the other, each
with `Append`. Revocation data for the long term (`DSS`) is not written.

## Bookmarks and attachments

`PdfDocument.GetOutline` gives the tree of bookmarks, each with its title and a `PdfDestination` (the page, and what of it to
show) or an address. `GetAttachments` lists the files a document carries, and `PdfAttachment.Read` unpacks one. Names and
addresses come from the file: a host checks them before it writes a file or opens a page. Files attached to an annotation of a
page are not listed.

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

`PdfLimits` bounds a file that is not trusted: `MaxStructureBytes` counts what objects, cross-references, object streams,
bookmarks and the names of attachments take for as long as the document is open, `MaxStreamBytes` the data of one stream at each
step of its unpacking, `MaxContentBytes` what following the content of one page takes, with the fonts it is the first to use,
`MaxDrawingWork` the steps that drawing one takes, and `MaxPages`. `PdfRenderOptions.MaxPixels` bounds the picture itself. Past
one, `LimitExceededException` is thrown. Values nest up to 128 deep, page trees up to 256. A document keeps the fonts it has
read until they take about 256 MiB, and reads them again after that.

## Inside

| Folder | What it does |
|---|---|
| `Objects` | `PdfReader` (words and values), `CrossReferenceReader`, `ObjectSearch` (damaged files), `ObjectStream`, `PdfFile` (objects by number) |
| `Filters` | Flate, LZW, ASCII hex, ASCII 85, run length and predictors; `StreamDecoder` stops at a filter that makes a picture and names it |
| `Security` | keys, passwords and ciphers |
| `Navigation` | bookmarks, destinations, attachments and the trees of names |
| `Content` | `ContentReader` follows a page's operators and gives its texts and what else tells where text belongs |
| `Fonts` | the kinds of font, maps of codes (`CMap`, `ToUnicodeMap`), the 14 standard fonts, and `FontRepair` for damaged ones |
| `Color` | colour spaces and functions; `Data` has PDFium's table of CMYK colours |
| `Rendering` | `PageRenderer` draws what `ContentReader` found on a `Canvas`; pictures, glyph masks, shadings, patterns, layers and notes have files of their own |
| `Forms` | `FormReader` finds the fields of a form |
| `Annotations` | `AnnotationReader` finds the notes of a page |
| `Signatures` | `SignatureChecker` and `RevisionComparer` (what a file was when it was signed, and is now); `Cms` reads, checks and makes the messages of signatures and time stamps |
| `Writing` | `PdfFileWriter` (objects, object streams, cross-references), `SyntaxWriter` (values and operators), `FontWriter`, `ShadingWriter`, `PictureWriter`, `TextWriter`, `PageCopier` (pages of other files), `FormFiller` and `FieldLook` (values and looks of fields), `MarkupWriter` (notes), `SignatureWriter`, and `PdfWriter` and `PdfPageWriter` over them |
| `Text` | `PageTextReader` (PDFium's order, gaps and hyphens) and `LayoutReader` (words, lines and blocks) |

`tools/pdf/fonts_generate.py` writes `Fonts/Data` and the `.g.cs` tables from PDFium's sources, and `color_generate.py` writes
`Color/Data`.

The module names nothing of the framework but `Darkraise.IO`, `Darkraise.Text.Fonts`, `Darkraise.Text.Unicode`,
`Darkraise.Text.Shaping`, `Darkraise.Graphics`, the engine's codecs, colours, pixels and primitives, and the exceptions of file formats
(`PdfLayeringTests`). Its corpus is PDFium's test files (`tests/assets/verification/conformance/pdf`), checked against PDFium and
qpdf, pictures included; its fuzz targets are `pdf-read`, which adds to each file, copies its pages, and changes its notes and fills its form too,
`pdf-draw` and `pdf-signature`. The writer's tests draw each scene on a `Canvas` and on a page and compare the two. With `DARKRAISE_PDF_WRITTEN` set to
a folder they keep their files there, for qpdf, PDFium and poppler to check.