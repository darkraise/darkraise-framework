using System.Diagnostics.CodeAnalysis;
using System.Text;

namespace Darkraise.Remote.Sftp.Transfers;

// Which names that a server sent may name something in a local folder. This is what stands between a hostile server and the rest
// of the disk, so a name is refused rather than changed: one that was made to fit could meet another one. The rules are those of
// the system the module runs on, because a name that Linux keeps as it is may be a path, a stream or a device on Windows.
[Experimental("DRREMOTE001")]
internal static class SftpLocalNames
{
    // '/' and the control characters are refused on every system, so they are not here.
    private const string NotOnWindows = "<>:\"\\|?*";

    // Says of two names, or two paths, whether they are one on this system.
    public static IEqualityComparer<string> Comparer { get; } =
        ComparerFor(
            ignoresCase: OperatingSystem.IsWindows() || OperatingSystem.IsMacOS(),
            ignoresForm: OperatingSystem.IsMacOS()
        );

    // Windows and macOS do not tell "a" from "A", and macOS takes a letter with its accent and the two of them one after the
    // other for one name.
    public static IEqualityComparer<string> ComparerFor(bool ignoresCase, bool ignoresForm)
    {
        StringComparer comparer = ignoresCase ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        return ignoresForm ? new FormComparer(comparer) : comparer;
    }

    // Why the name cannot be used, as the rest of a sentence that starts with "it", or null when it can.
    public static string? Refusal(string name, bool windows)
    {
        ArgumentNullException.ThrowIfNull(name);
        if (name.Length == 0)
        {
            return "is empty";
        }

        if (name is "." or "..")
        {
            return "stands for a directory";
        }

        for (int i = 0; i < name.Length; i++)
        {
            char c = name[i];
            if (c == '/')
            {
                return "holds a slash";
            }

            if (char.IsControl(c))
            {
                return "holds a control character";
            }

            if (char.IsSurrogate(c))
            {
                if (i + 1 == name.Length || !char.IsSurrogatePair(c, name[i + 1]))
                {
                    return "holds bytes that are not text";
                }

                i++;
            }
            else if (windows && NotOnWindows.Contains(c))
            {
                return "holds a character that Windows gives a meaning";
            }
        }

        if (!windows)
        {
            return null;
        }

        // Windows drops them without a word, so that "x." is "x".
        if (name[^1] is '.' or ' ')
        {
            return "ends in a dot or a space";
        }

        return IsDevice(name) ? "is a device of Windows" : null;
    }

    // The path of the name in the directory, by the rules of this system. The path is checked too, because Path.Combine does not
    // promise to stay in the directory: what the rules above do not know must not lead out of it. Where a path holds a '~',
    // GetFullPath looks at the disk on Windows: the short name of another file becomes its long one, which is refused here, and a
    // name gets the case in which it is there, which makes it no other.
    public static bool TryResolve(string directory, string name, [NotNullWhen(true)] out string? path)
    {
        ArgumentException.ThrowIfNullOrEmpty(directory);
        path = null;
        if (Refusal(name, OperatingSystem.IsWindows()) is not null)
        {
            return false;
        }

        string folder = Path.GetFullPath(directory);
        string expected = Path.EndsInDirectorySeparator(folder) ? folder + name : folder + Path.DirectorySeparatorChar + name;
        if (!Comparer.Equals(Path.GetFullPath(Path.Combine(folder, name)), expected))
        {
            return false;
        }

        path = expected;
        return true;
    }

    // A device keeps its meaning in every folder and behind every extension, and a space before the dot changes nothing. Windows
    // takes the three superscript digits for digits here.
    private static bool IsDevice(string name)
    {
        int dot = name.IndexOf('.');
        ReadOnlySpan<char> stem = name.AsSpan(0, dot < 0 ? name.Length : dot).TrimEnd(' ');
        if (stem.Length == 4 && stem[3] is (>= '0' and <= '9') or '\u00B9' or '\u00B2' or '\u00B3')
        {
            stem = stem[..3];
            return Is(stem, "COM") || Is(stem, "LPT");
        }

        return Is(stem, "CON")
            || Is(stem, "PRN")
            || Is(stem, "AUX")
            || Is(stem, "NUL")
            || Is(stem, "CONIN$")
            || Is(stem, "CONOUT$");

        static bool Is(ReadOnlySpan<char> text, string device) => text.Equals(device, StringComparison.OrdinalIgnoreCase);
    }

    // The decomposed form, because in it the letters without their accents remain, whose case the other comparer knows.
    private sealed class FormComparer(StringComparer comparer) : IEqualityComparer<string>
    {
        public bool Equals(string? x, string? y) =>
            x is null || y is null ? ReferenceEquals(x, y) : comparer.Equals(KeyOf(x), KeyOf(y));

        public int GetHashCode(string obj) => comparer.GetHashCode(KeyOf(obj));

        // .NET normalizes no text with U+FFFE in it, which is a character to a server and to the disk. Such a name has one form.
        private static string KeyOf(string name)
        {
            try
            {
                return name.Normalize(NormalizationForm.FormD);
            }
            catch (ArgumentException)
            {
                return name;
            }
        }
    }
}
