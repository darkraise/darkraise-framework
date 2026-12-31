using System.IO.Compression;
using Darkraise.Documents;
using Darkraise.Documents.Comics;
using Darkraise.Documents.Djvu;
using Darkraise.Documents.Epub;
using Darkraise.Documents.FictionBook;
using Darkraise.Documents.Kindle;
using Darkraise.Imaging;

namespace Darkraise.Tests.Documents;

public sealed class BookFileTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("books").FullName;

    [Theory]
    [InlineData("book-read/seeds/book.epub", typeof(EpubPackage))]
    [InlineData("book-read/seeds/whole.fb2", typeof(FictionBookFile))]
    [InlineData("book-read/seeds/packed.fbz", typeof(FictionBookFile))]
    [InlineData("kindle-read/seeds/new.azw3", typeof(KindleBook))]
    [InlineData("kindle-read/seeds/text.pdb", typeof(KindleBook))]
    [InlineData("kindle-read/seeds/old.kfx", typeof(KindleBook))]
    [InlineData("djvu-read/seeds/document.djvu", typeof(DjvuBook))]
    public void A_book_is_opened_by_what_is_in_it(string sample, Type kind)
    {
        string path = Path.Combine(_folder, "book.txt");
        File.Copy(RepositoryFiles.Path($"tests/assets/verification/fuzz/{sample}"), path);

        using (IBook book = BookFile.Open(path, TestContext.Current.CancellationToken))
        {
            Assert.Equal(kind, book.GetType());
            Assert.NotEmpty(book.Sections);
        }
    }

    [Fact]
    public void A_DjVu_file_without_its_first_mark_is_opened()
    {
        string path = Path.Combine(_folder, "book");
        File.WriteAllBytes(
            path,
            File.ReadAllBytes(RepositoryFiles.Path("tests/assets/verification/fuzz/djvu-read/seeds/text.djvu"))[4..]
        );

        using IBook book = BookFile.Open(path, TestContext.Current.CancellationToken);

        Assert.IsType<DjvuBook>(book);
    }

    [Fact]
    public void A_file_stays_until_the_new_one_is_whole()
    {
        string path = Path.Combine(_folder, "book.epub");
        File.WriteAllText(path, "old");
        using IBook book = BookFile.Open(
            RepositoryFiles.Path("tests/assets/verification/fuzz/book-read/seeds/whole.fb2"),
            TestContext.Current.CancellationToken
        );

        Assert.ThrowsAny<OperationCanceledException>(() => EpubWriter.Write(book, path, new CancellationToken(true)));
        Assert.Equal("old", File.ReadAllText(path));
        Assert.Equal(path, Assert.Single(Directory.GetFiles(_folder)));

        EpubWriter.Write(book, path, TestContext.Current.CancellationToken);
        using EpubPackage epub = EpubPackage.Open(path);
        Assert.NotEmpty(epub.Sections);
    }

    [Fact]
    public void Any_other_archive_is_a_comic_and_an_Office_file_is_no_book()
    {
        string comic = Pack("comic", "1.png"),
            office = Pack("office", "[Content_Types].xml");

        using (IBook book = BookFile.Open(comic, TestContext.Current.CancellationToken))
            Assert.IsType<ComicBook>(book);
        Assert.Throws<MalformedFileException>(() => BookFile.Open(office, TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData("")]
    [InlineData("no book")]
    public void A_file_that_is_no_book_is_refused_and_not_held_open(string content)
    {
        string path = Path.Combine(_folder, "file");
        File.WriteAllText(path, content);

        Assert.ThrowsAny<FileFormatException>(() => BookFile.Open(path, TestContext.Current.CancellationToken));

        using FileStream alone = new(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
    }

    public void Dispose() => Directory.Delete(_folder, true);

    private string Pack(string name, string entry)
    {
        string path = Path.Combine(_folder, name);
        using ZipArchive archive = ZipFile.Open(path, ZipArchiveMode.Create);
        using Stream stream = archive.CreateEntry(entry).Open();
        stream.WriteByte(1);
        return path;
    }
}
