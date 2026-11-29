using System.Text;
using Darkraise.Git.Layout;
using Darkraise.Git.Objects;

namespace Darkraise.Git.Log;

// git's mailmap.c: entries keyed by commit email, optionally refined by commit name, both compared with
// ASCII-only case folding (strcasecmp); a later line replaces what an earlier line set for the same key.
public sealed class Mailmap
{
    private const int MaxLineLength = 1022;

    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private readonly Dictionary<string, Entry> _entries = new(AsciiCaseInsensitiveComparer.Instance);

    private sealed class Entry
    {
        public string? Name { get; set; }

        public string? Email { get; set; }

        public Dictionary<string, (string? Name, string? Email)> ByName { get; } = new(AsciiCaseInsensitiveComparer.Instance);
    }

    internal int Count => _entries.Count;

    // Work-tree .mailmap, then the mailmap.file named in the repository's own config files; includes and the
    // global and system config are not read here (GitHistory asks git for the effective value).
    // InvalidDataException for a file git would read differently from this class (see AddFile and AddText).
    public static Mailmap Load(RepositoryLayout layout)
    {
        ArgumentNullException.ThrowIfNull(layout);
        return Load(layout, ReadMailmapFileSetting(layout));
    }

    internal static Mailmap Load(RepositoryLayout layout, string? mailmapFile)
    {
        var mailmap = new Mailmap();
        if (layout.WorkTree is not null)
            mailmap.AddFile(Path.Combine(layout.WorkTree, ".mailmap"), followLinks: false);
        if (!string.IsNullOrEmpty(mailmapFile))
            mailmap.AddFile(Path.Combine(layout.WorkTree ?? layout.GitDir, mailmapFile), followLinks: true);
        return mailmap;
    }

    internal static Mailmap Parse(string text)
    {
        var mailmap = new Mailmap();
        mailmap.AddText(text);
        return mailmap;
    }

    public GitSignature Apply(GitSignature signature)
    {
        ArgumentNullException.ThrowIfNull(signature);

        if (!_entries.TryGetValue(signature.Email, out var entry))
            return signature;

        var (name, email) = (entry.Name, entry.Email);
        if (entry.ByName.Count > 0 && entry.ByName.TryGetValue(signature.Name, out var byName))
            (name, email) = byName;
        if (name is null && email is null)
            return signature;

        return signature with
        {
            Name = name ?? signature.Name,
            Email = email ?? signature.Email,
        };
    }

    private void AddFile(string path, bool followLinks)
    {
        byte[] bytes;
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists || (!followLinks && info.LinkTarget is not null))
                return;
            bytes = File.ReadAllBytes(path);
        }
        catch (DirectoryNotFoundException)
        {
            return;
        }
        catch (FileNotFoundException)
        {
            return;
        }

        // git reads lines with fgets into a 1024-byte buffer and parses each as a C string. A NUL byte, a line
        // the buffer would split, or invalid UTF-8 would make git compare other bytes than this reader's
        // strings, so such a file is refused and the caller reads the history through git.
        if (bytes.AsSpan().IndexOf((byte)0) >= 0)
            throw new InvalidDataException($"Mailmap '{path}' contains a NUL byte.");
        var start = 0;
        while (start < bytes.Length)
        {
            var newline = Array.IndexOf(bytes, (byte)'\n', start);
            var end = newline < 0 ? bytes.Length : newline;
            if (end - start > MaxLineLength)
                throw new InvalidDataException($"Mailmap '{path}' has a line longer than git reads at once.");
            start = end + 1;
        }

        string text;
        try
        {
            // Bytes, not ReadAllText: git keeps a byte-order mark as part of the first line.
            text = StrictUtf8.GetString(bytes);
        }
        catch (DecoderFallbackException exception)
        {
            throw new InvalidDataException($"Mailmap '{path}' is not valid UTF-8.", exception);
        }
        AddText(text);
    }

    private void AddText(string text)
    {
        // A commit identity that is not valid UTF-8 reaches this class with U+FFFD in it, so an entry holding
        // U+FFFD could match where git's byte comparison does not.
        if (text.Contains('\uFFFD'))
            throw new InvalidDataException("A mailmap entry contains U+FFFD.");

        foreach (var line in text.Split('\n'))
        {
            if (line.Length == 0 || line[0] == '#')
                continue;

            var rest = ParseNameAndEmail(line, allowEmptyEmail: false, out var newName, out var newEmail);
            string? oldName = null;
            string? oldEmail = null;
            if (rest is not null)
                ParseNameAndEmail(rest, allowEmptyEmail: true, out oldName, out oldEmail);
            if (newEmail is not null)
                AddMapping(newName, newEmail, oldName, oldEmail);
        }
    }

    private void AddMapping(string? newName, string? newEmail, string? oldName, string? oldEmail)
    {
        if (oldEmail is null)
        {
            oldEmail = newEmail!;
            newEmail = null;
        }

        if (!_entries.TryGetValue(oldEmail, out var entry))
        {
            entry = new Entry();
            _entries[oldEmail] = entry;
        }

        if (oldName is null)
        {
            if (newName is not null)
                entry.Name = newName;
            if (newEmail is not null)
                entry.Email = newEmail;
        }
        else
        {
            entry.ByName[oldName] = (newName, newEmail);
        }
    }

    // Returns the text after the closing '>', or null at the end of the line or when no address was found.
    private static string? ParseNameAndEmail(string buffer, bool allowEmptyEmail, out string? name, out string? email)
    {
        name = email = null;
        var left = buffer.IndexOf('<');
        if (left < 0)
            return null;
        var right = buffer.IndexOf('>', left + 1);
        if (right < 0 || (!allowEmptyEmail && left + 1 == right))
            return null;

        var start = 0;
        while (start < left && CommitObjectParser.IsGitSpace(buffer[start]))
            start++;
        var end = left - 1;
        while (end > start && CommitObjectParser.IsGitSpace(buffer[end]))
            end--;
        name = start <= end ? buffer[start..(end + 1)] : null;
        email = buffer[(left + 1)..right];
        return right + 1 < buffer.Length ? buffer[(right + 1)..] : null;
    }

    private static string? ReadMailmapFileSetting(RepositoryLayout layout)
    {
        string? value = null;
        foreach (var path in new[] { Path.Combine(layout.CommonDir, "config"), Path.Combine(layout.GitDir, "config.worktree") })
        {
            var text = ObjectDirectories.ReadShared(path);
            if (text is null)
                continue;
            foreach (var entry in ObjectStoreSupport.ParseConfig(text))
            {
                if (entry.Section == "mailmap" && entry.Subsection is null && entry.Key == "file")
                    value = entry.Value;
            }
        }

        if (value is not null && value.StartsWith("~/", StringComparison.Ordinal))
        {
            var home =
                Environment.GetEnvironmentVariable("HOME") ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            value = Path.Combine(home, value[2..]);
        }
        return value;
    }

    private sealed class AsciiCaseInsensitiveComparer : IEqualityComparer<string>
    {
        public static readonly AsciiCaseInsensitiveComparer Instance = new();

        public bool Equals(string? x, string? y)
        {
            if (x is null || y is null)
                return x is null && y is null;
            if (x.Length != y.Length)
                return false;
            for (var i = 0; i < x.Length; i++)
            {
                if (Fold(x[i]) != Fold(y[i]))
                    return false;
            }
            return true;
        }

        public int GetHashCode(string value)
        {
            var hash = new HashCode();
            foreach (var c in value)
                hash.Add(Fold(c));
            return hash.ToHashCode();
        }

        private static char Fold(char c) => c is >= 'A' and <= 'Z' ? (char)(c + 32) : c;
    }
}
