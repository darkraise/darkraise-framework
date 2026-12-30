using Microsoft.Win32;

namespace Darkraise.Win32UI.Automation.Ocr;

/// <summary>Where an installed Tesseract keeps its library and its language data.</summary>
internal sealed class TesseractInstallation
{
    private const string RegistryPath = @"SOFTWARE\Tesseract-OCR";

    private TesseractInstallation(string folder, string libraryFile)
    {
        Folder = folder;
        LibraryFile = libraryFile;
    }

    public string Folder { get; }

    public string LibraryFile { get; }

    /// <summary>The names of the languages it has data for.</summary>
    public string[] Languages
    {
        get
        {
            var data = Path.Combine(Folder, "tessdata");
            if (!Directory.Exists(data))
                return [];
            return
            [
                .. Directory
                    .EnumerateFiles(data, "*.traineddata")
                    .Select(f => Path.GetFileNameWithoutExtension(f))
                    // Not languages: they find a page's direction and its formulas.
                    .Where(n => n is not ("osd" or "equ"))
                    .Order(StringComparer.Ordinal),
            ];
        }
    }

    /// <summary>The Tesseract in <paramref name="folder"/>, or the first in one of the usual places when it is null.</summary>
    /// <exception cref="AutomationException">There is none.</exception>
    public static TesseractInstallation Find(string? folder) =>
        folder is null ? FindIn(UsualFolders(Registry.LocalMachine, Registry.CurrentUser)) : FindIn([Absolute(folder)]);

    /// <summary>The first of <paramref name="folders"/> that holds a Tesseract library.</summary>
    /// <exception cref="AutomationException">None of them does.</exception>
    internal static TesseractInstallation FindIn(IReadOnlyList<string> folders)
    {
        foreach (var folder in folders.Where(Directory.Exists))
        {
            // The installer's name for it, then the one of other builds; the newest of several.
            var file =
                Directory.EnumerateFiles(folder, "libtesseract-*.dll").Max(StringComparer.OrdinalIgnoreCase)
                ?? Directory.EnumerateFiles(folder, "tesseract*.dll").Max(StringComparer.OrdinalIgnoreCase);
            if (file is not null)
                return new TesseractInstallation(folder, file);
        }
        throw new AutomationException(
            $"Tesseract is not installed in {string.Join(" or ", folders)}. "
                + "Install it, for example with 'winget install tesseract-ocr.tesseract', or name its folder."
        );
    }

    /// <summary>The folders the installer wrote down for all users and for this one, and the one it proposes.</summary>
    internal static IReadOnlyList<string> UsualFolders(params RegistryKey[] roots)
    {
        var folders = new List<string>();
        foreach (var root in roots)
        {
            using var key = root.OpenSubKey(RegistryPath);
            foreach (var name in new[] { "Path", "InstallDir" })
            {
                if (key?.GetValue(name) is string folder && Path.IsPathFullyQualified(folder))
                    folders.Add(Path.TrimEndingDirectorySeparator(folder));
            }
        }
        folders.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Tesseract-OCR"));
        return [.. folders.Distinct(StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>The data file of a language.</summary>
    /// <exception cref="AutomationException">There is none, or the name is not one language's.</exception>
    public string DataFileOf(string language)
    {
        var file = Path.Combine(Folder, "tessdata", language + ".traineddata");
        if (language.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-') && File.Exists(file))
            return file;
        var installed = Languages is { Length: > 0 } languages ? string.Join(", ", languages) : "none";
        throw new AutomationException(
            $"Tesseract in {Folder} has no data for '{language}'. Installed: {installed}. "
                + $"Put {language}.traineddata into its tessdata folder."
        );
    }

    // A relative path would load whatever library lies in the folder a program happens to run in.
    private static string Absolute(string folder) =>
        Path.IsPathFullyQualified(folder)
            ? Path.TrimEndingDirectorySeparator(folder)
            : throw new AutomationException($"'{folder}' is not a full path to the folder of Tesseract.");
}
