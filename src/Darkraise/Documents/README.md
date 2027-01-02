# Documents

`Darkraise.Documents` reads, writes, checks and converts books, reads and writes Office files, and reads Markdown. It
references only .NET, `Darkraise.IO`, the HTML and CSS modules, and the file-format failures of `Darkraise.Imaging`;
`BookFile`, the comics and the Office files also reference `Darkraise.Archives`, the comics the image codecs, `EpubWriter` the
codecs and the colour management, and the DjVu reader the codecs, the resizing and the fax decoder of `Darkraise.IO.Compression`.
The pages of books (`Rendering`, `Conversion`) reference `Darkraise.Web`, `Darkraise.Layout`, the fonts and their shaping,
`Darkraise.Graphics` and `Darkraise.Pdf`; nothing else in the folder does.

## Any book

`IBook` is a book of any format as a reader or a converter needs it: `Metadata`, `Sections` (XHTML documents in reading
order), `Resources`, `Navigation`, `CoverPath` and `IsRightToLeft`; `ReadResource(path)` gives the bytes of a file.
`EpubPackage`, `FictionBookFile`, `KindleBook`, `ComicBook` and `DjvuBook` implement it, and each writer takes it.
`BookFile.Open(path)` opens a file of any of these formats by what is in it, whatever its name says:

```csharp
using IBook book = BookFile.Open("book.fb2");
EpubWriter.Write(book, "book.epub");

using EpubPackage epub = EpubPackage.Open("other.epub");
using FictionBookFile made = FictionBookFile.From(epub);
using FileStream file = File.Create("other.fb2");
made.Save(file);
```

A damaged file throws a `FileFormatException`; one over a limit throws `LimitExceededException`. A book is used by one
thread at a time.
The opening of Kindle books, comics, DjVu and Office files takes a `CancellationToken`, and so does the saving of Office files. It
holds for that call only, not for what the open book reads later.

## Pages (`Darkraise.Documents.Rendering`, `Darkraise.Documents.Conversion`)

`BookRenderer` lays any `IBook` out on pages, with the book's style sheets, pictures and fonts, and `BookPdf` makes a PDF file of it:

```csharp
using IBook book = BookFile.Open("book.epub");
var options = new BookPageOptions { FontSize = 18, Css = "p { hyphens: auto; text-align: justify }" };

using (BookPages chapter = new BookRenderer(book, options).Open(0))
using (PixelBuffer page = chapter.Render(page: 0, scale: 2))
    Console.WriteLine($"{chapter.Count} pages of {page.Width} by {page.Height} pixels");

using FileStream pdf = File.Create("book.pdf");
BookPdfResult result = BookPdf.Write(book, pdf, options);
```

- **Layout:** the engine of `Darkraise.Web`, with `@media print`, `break-before`, `break-after`, `break-inside`, `orphans`, `widows`
  and hyphens (`Darkraise.Text.Hyphenation`, 18 languages). Scripts do not run, and nothing outside of the book is read.
- **Settings:** the size of a page, its margins, the font and its size stand in `BookPageOptions`; `Css` goes over the styles of the
  book. The book's own `@page` rules count when `UsesPageRules` is true.
- **Places:** `FindPage` finds the page of an `id`, and `GetLinks` gives what a page leads to.
- **Books that are read from right to left** (`IBook.IsRightToLeft`): the first page is a left one, `recto` is the left page and
  `verso` the right one, for breaks and for `@page`. The order of the pages says nothing about the direction of the text, which
  the documents say, and the other way round.
- **Vertical lines** (`writing-mode` and its older names): the pages are parted from right to left or from left to right as the
  lines follow each other, and the lines of all pages are as long as the lowest page is high. Where the body is horizontal and
  everything in it is vertical in one way, as in books whose styles are all on classes, the pages are vertical too, which a browser would
  not do. Tables, flex boxes, grids and form fields stay horizontal, for which `IsComplete` is false.
- **PDF:** text stays text that can be found and copied, JPEG pictures keep their bytes, and the links and the table of contents work.
  The languages, authors and subjects of the book are kept. The file of a book that is read from right to left says so (`/Direction
  /R2L`), and programs show its pages in pairs that way. It does not when most letters of the book run from left to right, as in a
  Japanese book for vertical writing: readers take every horizontal line of such a file for one from right to left, which would put
  Latin words and the lines of tables in a wrong order.
- **Vertical text in a PDF file** is found and copied as the page is read, a column a line; upright letters have a font of their own
  for that (`Identity-V`). In some programs columns of one or two letters can change places, and a long column with both upright
  and turned letters comes in parts.
- **Readings over a text** (ruby) stand beside their bases, and copied from a PDF file they come behind them.
- **Not supported:** columns, emphasis marks, `text-combine-upright`, repeated heads of tables, boxes in the margins of a page,
  masks and blur, and `direction` for a whole text in an SVG picture. A section past a limit of the layout is told by `IsComplete`.

## EPUB (`Darkraise.Documents.Epub`)

- `EpubPackage` opens EPUB 2 and 3 without unpacking them, under the limits of `EpubPackageOptions`: the manifest, the spine,
  the table of contents, renditions (`GetRendition`) and read-aloud text (`GetMediaOverlay`). Obfuscated fonts are given
  plain. A book with a copy protection throws `EpubProtectedException`.
- `EpubReader` and `EpubWriter` read a whole book to change it. What was read and not changed is written as it was.
- `EpubWriter.Write(IBook, …)` makes an EPUB 3 of any book: its files keep their paths, and the package document, the table of
  contents and an NCX for older readers are new. A picture that is no JPEG, PNG, GIF, WebP or SVG becomes a JPEG (AVIF, HEIC,
  JPEG 2000 and JPEG XL without transparency; a JPEG that JPEG XL packed comes back as it was) or a PNG, under the same path; one
  that cannot be read stays as it is. A file of the
  same name stays as it was until the new one is whole.
- `EpubPackageProbe` reads the metadata and the cover fast, and `EpubPackageEditor` writes a copy of a file with other metadata.

### Changing the text

`EpubTextMap` gives a document as passages of plain text, such as a paragraph or a cell, and replaces characters by their places.
Markup, entities and everything that no edit touches keep their bytes. Code, formulas and drawings are left out, and `U+FFFC` stands
where one interrupts a passage. `EpubPackageEditor.ReplaceDocumentsAsync` writes a copy of the book with the new documents:

```csharp
var documents = new Dictionary<string, byte[]>();
using (EpubPackage book = EpubPackage.Open(source))
{
    foreach (string path in book.Spine.Select(item => item.AbsolutePath).Distinct())
    {
        EpubTextMap map = EpubTextMap.Read(book.ReadItem(path));
        var edits = new List<EpubTextEdit>();
        for (int i = 0; i < map.Passages.Count; i++)
        {
            int place = map.Passages[i].Text.IndexOf("grey", StringComparison.Ordinal);
            if (place >= 0)
                edits.Add(new EpubTextEdit(i, place, "grey".Length, "gray"));
        }

        if (edits.Count > 0)
            documents[path] = map.Apply(edits);
    }
}

OperationResult<EpubPackageEditResult> written = await new EpubPackageEditor().ReplaceDocumentsAsync(
    source,
    target,
    documents
);
```

`target` must not exist, and a book with encrypted documents is refused. `EpubProofreader` of
[`Darkraise.Proofreading`](../Inference/README.md#proofreading) is built on this.

### Checking a book

```csharp
EpubValidationReport report = EpubValidator.Validate("book.epub");
foreach (EpubFinding finding in report.Findings)
    Console.WriteLine(finding);
```

`EpubValidator` checks the archive, the package document, the navigation, XHTML, SVG, CSS, links and overlays against EPUB 2 and
3, in the words and numbers of epubcheck 5.4.0 (`RSC-005`, `OPF-014`). `IsValid` is false when there is an error or when the
check was not finished (`MaxFindings`). It is checked against epubcheck's own test books: the few that differ, and why, are in
`tests/assets/verification/conformance/epub/cases.json`.

## FictionBook 2 (`Darkraise.Documents.FictionBook`)

`FictionBookFile` reads `.fb2` files in any encoding .NET knows, and `.fbz` or `.fb2.zip` archives. A file that is not
well-formed XML is mended as far as it can be, and `IsRepaired` is true. `SetMetadata` and `SetCover` change a book and leave the
rest as it is; `Save` writes it, packed or not.

- **As XHTML:** each section of the body is a document; one with more than 100,000 letters is divided into the sections in it.
  Notes are one document that is not in the reading order, with links marked as notes. The format has languages and no directions:
  a page, or a part with a language of its own, in Arabic, Hebrew, Persian, Urdu, Yiddish and a few others gets `dir="rtl"`.
- **From another book:** documents, `section` elements and headings become sections as the table of contents nests them. Notes
  that `epub:type` or `role` names go to the body of notes. The format has no lists, sounds, scripts, styles or drawings inside a
  text: lists become paragraphs with their signs, and the rest is left out. Pictures are taken over as they are; many readers
  know only JPEG and PNG.
- **Metadata:** authors, translators (`trl`) and the maker of the file (`mrk`) are kept, other contributors are not. A subject
  that is a genre code of the format becomes a genre, the others are keywords. A subtitle and the rights are written as
  `custom-info`. A date of publication is written as its year.

Files written by `From` follow the FictionBook 2.2 schema, but for a place in a series that is no whole number.

## Kindle books (`Darkraise.Documents.Kindle`)

```csharp
using KindleBook book = KindleBook.Open("book.azw3");
EpubWriter.Write(book, "book.epub");
```

`KindleBook` reads `.mobi`, `.prc`, `.azw`, `.azw3` and `.kfx` files and the text files of Palm devices; it writes none.

- **Formats:** `Format` tells the one of the book. A file that has a book twice, as old HTML and as KF8, gives the KF8 one, or
  the old one when the other is damaged.
- **Old books** are HTML 3, which becomes XHTML: attributes for the look become styles, and page breaks divide the text into
  documents. Without an index of its own, such a book has the contents that its contents page lists.
- **KF8 books** keep their documents and styles; what links to a place or a file by its number links to its path instead.
- **KFX books** have no HTML. Their sections become documents and their styles a style sheet: headings, paragraphs, lists, tables,
  notes, pictures, links, drop caps, readings over a text (ruby) and fonts in the file. A picture that is in another file of the
  book is shown by its text. Left out: drawings of the format's own (as which some formulas are stored), places on pages of a fixed
  size, columns, and readings that stand in a part of their own. Tested with own files and those of free converters: there was no
  file of Amazon's without a protection. Places in a text are counted in characters; one converter counts UTF-16 units, so that a
  look may begin a letter late behind an emoji. A direction becomes `dir`, since an EPUB may have none in its style sheets.
- **Not read:** books with a copy protection, Topaz (`.azw1`, `.tpz`) and PDF files in a Kindle container. Each throws
  `UnsupportedFormatException`.
- `KindleOptions` limits the size of the unpacked text and of each file.

After [foliate-js](https://github.com/johnfactotum/foliate-js); KFX after the public description of Amazon Ion and the notes of
[kfx_converter](https://github.com/hwanjongyu/kfx_converter). The samples are in `conformance/kindle`.

## DjVu (`Darkraise.Documents.Djvu`)

```csharp
using DjvuDocument document = DjvuDocument.Open("scan.djvu");
DjvuPage page = document.Pages[0];
using PixelBuffer picture = page.Render(new DjvuRenderOptions { Scale = 150.0 / page.Dpi });
string text = page.GetText().Text;
```

`DjvuDocument` reads scanned documents (`.djvu`, `.djv`); it writes none.

- **Pages:** `Render` draws a page at its full size or any other one, as `Rgba8`. At full size it has the same pixels as
  DjVuLibre's `ddjvu`. `Width` and `Height` are those of the page as it is shown, turned pages included.
- **Text and links:** `GetText` gives the text whoever made the file recognised, with the place of each line and word where the
  file has them; `GetLinks` and `GetOutline` give links and contents, with the page each leads to. All places are pixels of the
  shown page from its upper left corner.
- **As a book:** `DjvuBook.Open("scan.djvu")` gives an `IBook` whose pages have a fixed size: the picture of the page, a PNG when
  it has only ink and else a JPEG, under its text, which is not seen but can be searched and marked, and its links.
  `DjvuBookOptions` has the most pixels an inch gets (300) and the quality of the JPEG pictures. Pages are drawn when they are
  read.
- **Metadata:** `GetMetadata` gives what the first page says about the document, such as `title` and `author`.
- **Documents in several files** are read from the folder of the file that is opened. For any other source,
  `DjvuOptions.OpenFile` gives the files by their names, which never have a folder.
- **Differences from DjVuLibre:** a page with a ground but no colours for its ink, or with ink colours but no ground, is drawn
  with what it has, where DjVuLibre shows black and white; a shape that begins under the page is not left out.
- **Not read:** fax masks in stripes, and thumbnails. `DjvuOptions` limits the pixels of a page and the bytes of a part.
- A document and its pages are used by one thread at a time.

After [djvu-rs](https://crates.io/crates/djvu-rs). The samples are in `conformance/djvu`.

## Markdown (`Darkraise.Documents.Markdown`)

`MarkdownDocument.Parse` reads [CommonMark](https://spec.commonmark.org/0.31.2/) with what
[GitHub](https://github.github.com/gfm/) adds to it: tables, struck text, tasks, and addresses without brackets as links. Any
text is a document. `Root` is a tree of `MarkdownNode`s that know their lines, and `ToHtml` writes what belongs into the body
of a page:

```csharp
MarkdownDocument document = MarkdownDocument.Parse("# Notes\n\n- [x] one\n- two");
string html = document.ToHtml();
IEnumerable<string> headings = document.Root.Children.Where(node => node.Kind == MarkdownNodeKind.Heading).Select(node => node.GetText());
```

- **HTML in a document** is made harmless by default (`MarkdownRawHtml.Sanitize`, by `HtmlSanitizer`); `Omit` leaves it out
  and `Keep` writes it, and links to scripts, as they are, for documents of one's own. Tags like `<script>` and `<title>`,
  which would take the rest of the page with them, are shown as text when it is cleaned.
- `MarkdownOptions` turns GitHub's additions off or typographic quotes and dashes on; `MarkdownHtmlOptions.BreakLines` keeps
  the lines of the source.
- It is ported from cmark 0.31.2 and cmark-gfm 0.29.0.gfm.13 and gives what the examples of both specifications and the tests of
  both programs say (corpus `conformance/markdown`), but for these: no notes at the foot of a page (`[^1]`), strong text in strong
  text is written twice as CommonMark says, and what GitHub escapes beyond its nine tags is left to the sanitizer.
- The work grows with the length of the text, whatever the text is. Rows of tables that lack cells get them until these are
  65,536, or more than the text has characters; the rows after that are text.

## Office files (`Darkraise.Documents.Office`)

Word documents (`.docx`), Excel workbooks (`.xlsx`, `.xlsm`) and PowerPoint presentations (`.pptx`) of Office 2007 and later,
in the usual and the strict spelling. Each is read into a model that can be changed and saved **as a new file**: what the
model does not have, such as charts, macros, comments of a slide or the look of a paragraph's style, is not in the copy. To
change only the title or another property of a file, use `OfficeFile.WriteProperties`, which copies everything else as it is.

```csharp
using WordDocument document = WordDocument.Open("letter.docx");
string page = document.ToHtml();                        // harmless; pictures as data: addresses, or give a function for them

using Workbook workbook = Workbook.Open("prices.xlsx");
foreach (SheetRow row in workbook.Sheets[0].ReadRows()) // one row in memory at a time
    Console.WriteLine(string.Join(" | ", row.Cells.Select(cell => cell.Text)));

using var made = new Workbook();
Worksheet sheet = made.AddSheet("Prices");
sheet["A1"].Value = 1234.5;
sheet["A1"].Format = "#,##0.00";
sheet["A2"].Formula = "A1*2";
made.Save("made.xlsx");

using SlideShow show = SlideShow.Open("talk.pptx");
IEnumerable<string?> titles = show.Slides.Select(slide => slide.Title);
```

- **Word**: paragraphs with their styles by name, lists with the numbers a reader sees, tables, pictures, links, bookmarks,
  notes, comments, headers and footers. Text that is marked as deleted is left out and inserted text is read; a field gives
  its last result. In HTML the bookmarks have the prefix `bookmark-`. A saved list counts 1, 2, 3 or has bullets, and a saved
  document has one section, with the last header and footer of each kind. Paragraphs, list items and tables from right to left
  have `dir` in HTML; the direction of a part of a line (`w:rtl`) is not read.
- **Excel**: a cell has a `Value` (`double`, `string`, `bool` or `CellError`), its `Formula`, its `Format` and the `Text` Excel
  shows for them in English; `Date` reads a number as a date. Formulas are not calculated: a saved one has the value the cell
  was given, and Excel calculates it when it opens the file. One that needs another workbook or a table is saved as its value.
  The cells of `ReadRows` can be read only; ask the sheet for a cell by its address to change it. `NumberFormat` works without a file. Sheets that are a chart or a
  macro are left out.
- **PowerPoint**: texts, pictures and tables with their places in points, which a shape may take from the layout, notes, links
  between slides, and the texts of diagrams. A new presentation has a plain design.
- `OfficeOptions` limits what a file may cost. A file with a password, one of Office 2003 or older and a binary workbook
  (`.xlsb`) throw `UnsupportedFormatException`. A file that `Save` cannot write in a way Office opens, such as two sheets with
  one name or merged cells that meet, throws `InvalidOperationException`. The same model gives the same bytes.

The module is written from ECMA-376; its number formats are checked against SheetJS's tables, and what it reads against
python-docx, openpyxl, python-pptx and LibreOffice (`conformance/office`).

## Comics (`Darkraise.Documents.Comics`)

```csharp
using ComicBook comic = ComicBook.Open("comic.cbz");
byte[] page = comic.ReadPage(0);
EpubWriter.Write(comic, "comic.epub");
```

`ComicBook` opens any archive with pictures in it (`.cbz`, `.cbr`, `.cb7`, `.cbt`), whatever its name says.

- **Pages** are the pictures in the order of their paths, with numbers counted (`2` before `10`), without hidden files.
- **`ComicInfo.xml`** gives the metadata, bookmarks, the kind of each page and the reading direction; `Info.Values` has all that
  it says. A file that cannot be read is taken as missing.
- **As a book:** each page is a document of the size of its picture. `EpubWriter` converts pages that an EPUB cannot hold.
