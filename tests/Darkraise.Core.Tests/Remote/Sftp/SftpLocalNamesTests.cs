using Darkraise.Remote.Sftp.Transfers;

namespace Darkraise.Tests.Remote.Sftp;

// Which names of a server become the name of a local file. The rules of Windows, which has most of the traps, are looked at on
// every system.
public sealed class SftpLocalNamesTests : IDisposable
{
    private readonly SftpTreeFolderForTests _folder = new();

    public void Dispose() => _folder.Dispose();

    // With the reason, so that none of them is refused by accident. The bytes 80 to FF that are no UTF-8 come as U+DC80 to
    // U+DCFF.
    [Theory]
    [InlineData("", "is empty")]
    [InlineData(".", "stands for a directory")]
    [InlineData("..", "stands for a directory")]
    [InlineData("/", "holds a slash")]
    [InlineData("a/b", "holds a slash")]
    [InlineData("a/", "holds a slash")]
    [InlineData("/etc/passwd", "holds a slash")]
    [InlineData("../up", "holds a slash")]
    [InlineData("a\0b", "holds a control character")]
    [InlineData("two\nlines", "holds a control character")]
    [InlineData("\u001B[2J", "holds a control character")]
    [InlineData("a\u007F", "holds a control character")]
    [InlineData("\u0080", "holds a control character")]
    [InlineData("a\u009Fb", "holds a control character")]
    [InlineData("\uDC80", "holds bytes that are not text")]
    [InlineData("caf\uDCE9", "holds bytes that are not text")]
    [InlineData("a\uD83D", "holds bytes that are not text")]
    [InlineData("\uD83Da", "holds bytes that are not text")]
    [InlineData("\uDE00\uD83D", "holds bytes that are not text")]
    public void No_system_gets_such_a_name(string name, string reason)
    {
        Assert.Equal(reason, SftpLocalNames.Refusal(name, windows: true));
        Assert.Equal(reason, SftpLocalNames.Refusal(name, windows: false));
    }

    // A colon makes a drive or a stream, a backslash a path, and a dot or a space at the end is dropped without a word.
    [Theory]
    [InlineData("a<b", "holds a character that Windows gives a meaning")]
    [InlineData("a>b", "holds a character that Windows gives a meaning")]
    [InlineData("a:b", "holds a character that Windows gives a meaning")]
    [InlineData("a\"b", "holds a character that Windows gives a meaning")]
    [InlineData("a\\b", "holds a character that Windows gives a meaning")]
    [InlineData("a|b", "holds a character that Windows gives a meaning")]
    [InlineData("a?b", "holds a character that Windows gives a meaning")]
    [InlineData("a*b", "holds a character that Windows gives a meaning")]
    [InlineData("C:", "holds a character that Windows gives a meaning")]
    [InlineData("C:x", "holds a character that Windows gives a meaning")]
    [InlineData("C:\\Windows", "holds a character that Windows gives a meaning")]
    [InlineData("notes.txt::$DATA", "holds a character that Windows gives a meaning")]
    [InlineData("..\\up", "holds a character that Windows gives a meaning")]
    [InlineData("\\\\server\\share", "holds a character that Windows gives a meaning")]
    [InlineData("\\\\?\\C:\\x", "holds a character that Windows gives a meaning")]
    [InlineData("a.", "ends in a dot or a space")]
    [InlineData("a ", "ends in a dot or a space")]
    [InlineData("...", "ends in a dot or a space")]
    [InlineData(".. ", "ends in a dot or a space")]
    [InlineData(" ", "ends in a dot or a space")]
    [InlineData("NUL.", "ends in a dot or a space")]
    public void Windows_does_not_get_such_a_name(string name, string reason)
    {
        Assert.Equal(reason, SftpLocalNames.Refusal(name, windows: true));
        Assert.Null(SftpLocalNames.Refusal(name, windows: false));
    }

    // Windows takes the superscript digits 1 to 3 for digits.
    [Theory]
    [InlineData("CON")]
    [InlineData("PRN")]
    [InlineData("AUX")]
    [InlineData("NUL")]
    [InlineData("CONIN$")]
    [InlineData("CONOUT$")]
    [InlineData("COM0")]
    [InlineData("COM1")]
    [InlineData("COM5")]
    [InlineData("COM9")]
    [InlineData("COM\u00B9")]
    [InlineData("COM\u00B2")]
    [InlineData("COM\u00B3")]
    [InlineData("LPT0")]
    [InlineData("LPT1")]
    [InlineData("LPT5")]
    [InlineData("LPT9")]
    [InlineData("LPT\u00B9")]
    [InlineData("LPT\u00B2")]
    [InlineData("LPT\u00B3")]
    public void A_device_stays_one_in_any_case_and_before_any_dot(string device)
    {
        string[] names =
        [
            device,
            device.ToLowerInvariant(),
            device[..1] + device[1..].ToLowerInvariant(),
            device + ".txt",
            device + ".tar.gz",
            device + " .txt",
            device + "   .txt",
        ];
        Assert.All(names, static name => Assert.Equal("is a device of Windows", SftpLocalNames.Refusal(name, windows: true)));
        Assert.All(names, static name => Assert.Null(SftpLocalNames.Refusal(name, windows: false)));
    }

    [Theory]
    [InlineData("a")]
    [InlineData("a b.txt")]
    [InlineData(" a")]
    [InlineData(".hidden")]
    [InlineData("..hidden")]
    [InlineData("-rf")]
    [InlineData("~")]
    [InlineData("$HOME")]
    [InlineData("%TEMP%")]
    [InlineData("a;b&c'd`e")]
    [InlineData("caf\u00E9")]
    [InlineData("cafe\u0301")]
    [InlineData("\u65E5\u672C")]
    [InlineData("\uD83D\uDE00.png")]
    [InlineData("a\u00A0")]
    [InlineData("COM")]
    [InlineData("COM10")]
    [InlineData("COM\u2074")]
    [InlineData("COM1x")]
    [InlineData("COMA")]
    [InlineData("LPT")]
    [InlineData("LPT10")]
    [InlineData("CON1")]
    [InlineData("CONSOLE")]
    [InlineData("CONIN")]
    [InlineData("CONOUT")]
    [InlineData("AUXILIARY")]
    [InlineData("NUL_")]
    [InlineData(" NUL")]
    [InlineData("a.NUL")]
    [InlineData(".NUL")]
    public void Every_system_gets_any_other_name(string name)
    {
        Assert.Null(SftpLocalNames.Refusal(name, windows: true));
        Assert.Null(SftpLocalNames.Refusal(name, windows: false));
    }

    // The file system has the last word: what may be used is the name of one file in the folder, and a listing gives it back as
    // it was.
    [Fact]
    public void Each_name_that_may_be_used_is_a_file_of_that_name_in_the_folder()
    {
        string[] parts =
        [
            .. ". :\\/*?\"<>|\0\n\u007F\u0080\uDC80\u00A0\u00E9a~$-".Select(static part => new string(part, 1)),
            "\uD83D\uDE00",
        ];
        string[] names = [.. parts, .. parts.SelectMany(first => parts.Select(second => first + second))];
        string tree = Directory.CreateDirectory(_folder.Tree).FullName;
        var used = new SortedSet<string>(StringComparer.Ordinal);
        foreach (string name in names)
        {
            if (SftpLocalNames.TryResolve(tree, name, out string? path))
            {
                File.WriteAllText(path, "");
                used.Add(name);
            }
        }

        Assert.Contains("a", used);
        Assert.Contains(".a", used);
        Assert.Contains("\uD83D\uDE00-", used);
        string[] expected = [.. used];
        string[] found = [.. _folder.Paths.Skip(1).Select(static path => path["tree/".Length..])];
        Assert.Equal(expected, found);
    }

    [Fact]
    public void A_name_is_put_behind_its_folder_and_one_separator()
    {
        string folder = Path.GetFullPath("folder");
        string root = Path.GetPathRoot(folder)!;
        char separator = Path.DirectorySeparatorChar;
        Assert.Equal($"{folder}{separator}a b", PathOf(folder, "a b"));
        Assert.Equal($"{folder}{separator}a b", PathOf(folder + separator, "a b"));
        Assert.Equal($"{folder}{separator}a b", PathOf("folder", "a b"));
        Assert.Equal($"{root}a b", PathOf(root, "a b"));
        Assert.Null(PathOf(folder, ""));
        Assert.Null(PathOf(folder, ".."));
        Assert.Null(PathOf(folder, "a/b"));
    }

    // Path.Combine would leave the folder with the first two of them.
    [Theory]
    [InlineData("C:x")]
    [InlineData("\\x")]
    [InlineData("a:b")]
    [InlineData("x.")]
    [InlineData("NUL")]
    public void This_system_decides_whether_the_rules_of_Windows_hold(string name)
    {
        string folder = Path.GetFullPath("folder");
        string? expected = OperatingSystem.IsWindows() ? null : $"{folder}/{name}";
        Assert.Equal(expected, PathOf(folder, name));
    }

    // Where a path holds a '~', Windows gives the name the case that the file there has. That is the same file still.
    [Fact]
    public void A_file_that_is_there_in_another_case_refuses_no_name()
    {
        string folder = Path.GetDirectoryName(_folder.Write("a~b/README", "1"u8))!;
        Assert.Equal(Path.Combine(folder, "readme"), PathOf(folder, "readme"));
    }

    // Some volumes of Windows give a file with a long name a short one too. It would be written over by a file that has nothing
    // to do with it.
    [Fact]
    public void The_short_name_of_another_file_is_refused()
    {
        string folder = Path.GetDirectoryName(_folder.Write("tree/longfilename.txt", "1"u8))!;
        string path = Path.Combine(folder, "LONGFI~1.TXT");
        Assert.Equal(File.Exists(path) ? null : path, PathOf(folder, "LONGFI~1.TXT"));
    }

    // Whether the two are one name on Linux, on Windows and on macOS.
    [Theory]
    [InlineData("README", "README", true, true, true)]
    [InlineData("README", "ReadMe", false, true, true)]
    [InlineData("\u00C9t\u00E9", "\u00E9t\u00C9", false, true, true)]
    [InlineData("\u00E9", "e\u0301", false, false, true)]
    [InlineData("\u00C9", "e\u0301", false, false, true)]
    [InlineData("\uAC00", "\u1100\u1161", false, false, true)]
    [InlineData("\u00E9", "e", false, false, false)]
    [InlineData("\uFB01", "fi", false, false, false)]
    [InlineData("a", "b", false, false, false)]
    public void Two_names_are_one_where_the_system_takes_them_for_one(
        string name,
        string other,
        bool onLinux,
        bool onWindows,
        bool onMacOS
    )
    {
        Assert.Equal(onLinux, AreOne(SftpLocalNames.ComparerFor(ignoresCase: false, ignoresForm: false), name, other));
        Assert.Equal(onWindows, AreOne(SftpLocalNames.ComparerFor(ignoresCase: true, ignoresForm: false), name, other));
        Assert.Equal(onMacOS, AreOne(SftpLocalNames.ComparerFor(ignoresCase: true, ignoresForm: true), name, other));
        bool expected =
            OperatingSystem.IsWindows() ? onWindows
            : OperatingSystem.IsMacOS() ? onMacOS
            : onLinux;
        Assert.Equal(expected, AreOne(SftpLocalNames.Comparer, name, other));
    }

    // A server may send U+FFFE in a name, which .NET does not normalize. No system takes the character for nothing.
    [Fact]
    public void A_name_without_a_normal_form_is_compared_as_it_is()
    {
        IEqualityComparer<string> comparer = SftpLocalNames.ComparerFor(ignoresCase: true, ignoresForm: true);
        Assert.True(AreOne(comparer, "a\uFFFE", "A\uFFFE"));
        Assert.False(AreOne(comparer, "a\uFFFE", "a"));
        Assert.False(AreOne(comparer, "a", "a\uFFFE"));
    }

    private static string? PathOf(string folder, string name) =>
        SftpLocalNames.TryResolve(folder, name, out string? path) ? path : null;

    // A set asks for the hash code too.
    private static bool AreOne(IEqualityComparer<string> comparer, string name, string other) =>
        new HashSet<string>([name], comparer).Contains(other);
}
