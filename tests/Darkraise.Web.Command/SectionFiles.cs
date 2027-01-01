using Darkraise.Documents;
using Darkraise.Documents.Rendering;
using Darkraise.Imaging;

namespace Darkraise.Web.Command;

// A book's sections as the HTML its pages are laid out from, each beside the files it names, so that a browser shows the same.
internal static class SectionFiles
{
    internal static int Write(string path, string folder, TextWriter output, TextWriter errors)
    {
        try
        {
            using IBook book = BookFile.Open(path);
            string root = Path.GetFullPath(folder);
            foreach (BookResource resource in book.Resources)
                if (PlaceOf(root, resource.Path) is { } file)
                    File.WriteAllBytes(file, book.ReadResource(resource.Path));
            var options = new BookPageOptions();
            var files = new BookFiles(new BookCache(book));
            foreach (BookSection section in book.Sections)
            {
                if (PlaceOf(root, section.Path + ".html") is not { } file)
                    continue;
                File.WriteAllText(file, BookPages.HtmlOf(files, section, options, out _, CancellationToken.None));
                output.Write(Path.GetRelativePath(root, file).Replace('\\', '/') + "\n");
            }
            return Cli.Done;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or FileFormatException)
        {
            errors.Write($"darkraise-webpage: {path}: {e.Message}\n");
            return Cli.NotOpened;
        }
    }

    // Null for a name that leads out of the folder.
    private static string? PlaceOf(string root, string path)
    {
        string file = Path.GetFullPath(Path.Combine(root, path.TrimStart('/')));
        if (!file.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            return null;
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        return file;
    }
}
