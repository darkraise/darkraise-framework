using System.Text;
using Darkraise.Git.Log;
using Darkraise.Git.Objects;

namespace Darkraise.Tests.Git.CrossCheck;

public sealed class IdentityCrossCheckTests : IDisposable
{
    private readonly GitTestEnvironment _environment = new();

    private static void AppendCommit(MemoryStream script, int mark, byte[] author, byte[]? encoding, byte[] message)
    {
        void Write(string text) => script.Write(Encoding.ASCII.GetBytes(text));
        Write($"commit refs/heads/main\nmark :{mark}\nauthor ");
        script.Write(author);
        Write($" 1700000{mark:000} +0100\ncommitter ");
        script.Write(author);
        Write($" 1700001{mark:000} -0230\n");
        if (encoding is not null)
        {
            Write("encoding ");
            script.Write(encoding);
            Write("\n");
        }
        Write($"data {message.Length}\n");
        script.Write(message);
        Write(mark > 1 ? $"\nfrom :{mark - 1}\n\n" : "\n\n");
    }

    [Fact]
    public async Task Mailmap_entries_from_the_work_tree_and_mailmap_file_match_git()
    {
        var repository = await _environment.InitRepositoryAsync("mailmap");
        string[] identities =
        [
            "someone <proper@example.invalid>",
            "x <old@example.invalid>",
            "Y <MIXED@example.INVALID>",
            "Commit Name <shared@example.invalid>",
            "COMMIT NAME <SHARED@example.invalid>",
            "Unknown Name <shared@example.invalid>",
            "other name <shared@example.invalid>",
            "Global <gl@example.invalid>",
            "Untouched <untouched@example.invalid>",
        ];
        using (var script = new MemoryStream())
        {
            for (var i = 0; i < identities.Length; i++)
                AppendCommit(script, i + 1, Encoding.UTF8.GetBytes(identities[i]), null, Encoding.UTF8.GetBytes($"identity {i}"));
            await SyntheticHistory.ImportAsync(_environment, repository, script.ToArray());
        }
        await File.WriteAllTextAsync(
            Path.Combine(repository, ".mailmap"),
            "# comment line\n"
                + "Proper Name <proper@example.invalid>\n"
                + "<fixed@example.invalid> <old@example.invalid>\n"
                + "Both Fixed <both@example.invalid> <Mixed@Example.Invalid>\n"
                + "Named Only <named@example.invalid> Commit Name <shared@example.invalid>\r\n"
                + "Other Named <other@example.invalid> Other Name <shared@example.invalid>\n"
                + "   \n"
        );
        await File.WriteAllTextAsync(
            Path.Combine(_environment.Home, "global.mailmap"),
            "Global Fix <global@example.invalid> <gl@example.invalid>\nProper Override <proper@example.invalid>\n"
        );
        await File.AppendAllTextAsync(Path.Combine(_environment.Home, ".gitconfig"), "[mailmap]\n\tfile = ~/global.mailmap\n");

        var records = string.Join('\n', await CrossCheckHarness.AssertManagedMatchesGitAsync(_environment, repository));

        foreach (
            var mapped in new[]
            {
                "Proper Override",
                "fixed@example.invalid",
                "both@example.invalid",
                "Other Named",
                "global@example.invalid",
                "Unknown Name",
            }
        )
            Assert.Contains(mapped, records);
        Assert.Equal(4, records.Split("Named Only").Length - 1);
    }

    [Fact]
    public async Task A_mailmap_blob_falls_back_to_git()
    {
        var repository = await _environment.InitRepositoryAsync("mailmap-blob");
        await _environment.CommitFileAsync(repository, "names", "Blob Name <test@darkraise.invalid>\n", "add names");
        await _environment.GitAsync(repository, "config", "mailmap.blob", "HEAD:names");
        var layout = await CrossCheckHarness.LayoutAsync(_environment, repository);
        var query = await CrossCheckHarness.QueryAsync(_environment.Runner, layout, null, null);

        await Assert.ThrowsAsync<ManagedHistoryUnavailableException>(() =>
            CrossCheckHarness.ManagedRecordsAsync(_environment.Runner, layout, query)
        );
        var records = new List<string>();
        await foreach (var commit in GitHistory.ReadAsync(_environment.Runner, layout, query))
            records.Add(CrossCheckHarness.FormatRecord(commit));
        var git = await CrossCheckHarness.GitRecordsAsync(_environment.Runner, layout, query);
        CrossCheckHarness.AssertSameRecords(git, records);
        Assert.Contains("Blob Name", git[0]);
    }

    [Fact]
    public async Task Verified_commit_encodings_match_git()
    {
        var repository = await _environment.InitRepositoryAsync("encodings");
        var latin1 = Encoding.Latin1;
        using (var script = new MemoryStream())
        {
            AppendCommit(
                script,
                1,
                latin1.GetBytes("José <jose@example.invalid>"),
                "ISO-8859-1"u8.ToArray(),
                latin1.GetBytes("Café crème\n\nbody é")
            );
            AppendCommit(
                script,
                2,
                "Euro <e@example.invalid>"u8.ToArray(),
                "ISO-8859-15"u8.ToArray(),
                [.. "price "u8, 0xA4, .. " 5"u8]
            );
            AppendCommit(
                script,
                3,
                CodePages("koi8-r").GetBytes("Иван <ivan@example.invalid>"),
                "KOI8-R"u8.ToArray(),
                CodePages("koi8-r").GetBytes("Привет")
            );
            AppendCommit(script, 4, latin1.GetBytes("Latin é <l@example.invalid>"), null, latin1.GetBytes("no header é"));
            AppendCommit(
                script,
                5,
                "Bad <b@example.invalid>"u8.ToArray(),
                "UTF-8"u8.ToArray(),
                [.. "bad "u8, 0xFF, .. " byte"u8]
            );
            AppendCommit(
                script,
                6,
                "Win <w@example.invalid>"u8.ToArray(),
                "windows-1252"u8.ToArray(),
                [.. "euro "u8, 0x80, .. " sign"u8]
            );
            AppendCommit(
                script,
                7,
                "Win <w@example.invalid>"u8.ToArray(),
                "windows-1252"u8.ToArray(),
                [.. "undefined "u8, 0x81, .. " byte"u8]
            );
            await SyntheticHistory.ImportAsync(_environment, repository, script.ToArray());
        }

        var records = string.Join('\n', await CrossCheckHarness.AssertManagedMatchesGitAsync(_environment, repository));

        foreach (
            var text in new[]
            {
                "José",
                "Café crème",
                "price € 5",
                "Иван",
                "Привет",
                "euro € sign",
                "undefined � byte",
                "no header �",
            }
        )
            Assert.Contains(text, records);
    }

    [Fact]
    public async Task Every_verified_encoding_decodes_every_defined_byte_like_git()
    {
        var repository = await _environment.InitRepositoryAsync("every-encoding");
        var names = CommitObjectParser.VerifiedEncodings.Order(StringComparer.Ordinal).ToArray();
        var expected = new List<string>();
        using (var script = new MemoryStream())
        {
            for (var i = 0; i < names.Length; i++)
            {
                var encoding = CodePages(names[i]);
                var run = DefinedHighBytes(encoding);
                byte[] author = [.. "Name A"u8, .. run, .. Encoding.ASCII.GetBytes($"Z <e{i}@example.invalid>")];
                byte[] message = [.. "subject A"u8, .. run, .. "Z"u8];
                AppendCommit(script, i + 1, author, Encoding.ASCII.GetBytes(names[i]), message);
                if (encoding.CodePage != UsAsciiCodePage)
                    expected.Add("A" + encoding.GetString(run) + "Z");
            }
            await SyntheticHistory.ImportAsync(_environment, repository, script.ToArray());
        }

        var records = string.Join('\n', await CrossCheckHarness.AssertManagedMatchesGitAsync(_environment, repository));

        foreach (var text in expected)
            Assert.Contains(text, records);
    }

    private const int UsAsciiCodePage = 20127;

    // Every byte from 0x80 up that the encoding decodes, less those the Windows code pages leave undefined (.NET
    // maps them to C1 controls, which iconv rejects). US-ASCII keeps all of them: git and the reader then both
    // fall back to the raw bytes, which this pins.
    private static byte[] DefinedHighBytes(Encoding encoding)
    {
        if (encoding.CodePage == UsAsciiCodePage)
            return [.. Enumerable.Range(0x80, 0x80).Select(b => (byte)b)];

        var strict = Encoding.GetEncoding(
            encoding.CodePage,
            EncoderFallback.ExceptionFallback,
            DecoderFallback.ExceptionFallback
        );
        var bytes = new List<byte>();
        for (var b = 0x80; b <= 0xFF; b++)
        {
            string decoded;
            try
            {
                decoded = strict.GetString([(byte)b]);
            }
            catch (DecoderFallbackException)
            {
                continue;
            }
            if (encoding.CodePage is >= 1250 and <= 1258 && decoded.Any(c => c is >= '\u0080' and <= '\u009f'))
                continue;
            bytes.Add((byte)b);
        }
        return [.. bytes];
    }

    [Fact]
    public async Task Unverified_commit_encodings_are_read_through_git()
    {
        var repository = await _environment.InitRepositoryAsync("unverified");
        var shiftJis = CodePages("shift_jis");
        using (var script = new MemoryStream())
        {
            AppendCommit(script, 1, "Plain <p@example.invalid>"u8.ToArray(), null, "plain"u8.ToArray());
            AppendCommit(
                script,
                2,
                shiftJis.GetBytes("日本 <nihon@example.invalid>"),
                "Shift_JIS"u8.ToArray(),
                shiftJis.GetBytes("日本語のメッセージ")
            );
            AppendCommit(script, 3, "Greek <g@example.invalid>"u8.ToArray(), "ISO-8859-7"u8.ToArray(), [.. "alpha "u8, 0xE1]);
            AppendCommit(
                script,
                4,
                "Unknown <u@example.invalid>"u8.ToArray(),
                "x-darkraise-unknown"u8.ToArray(),
                Encoding.UTF8.GetBytes("raw é")
            );
            await SyntheticHistory.ImportAsync(_environment, repository, script.ToArray());
        }
        var layout = await CrossCheckHarness.LayoutAsync(_environment, repository);
        var query = await CrossCheckHarness.QueryAsync(_environment.Runner, layout, null, null);

        // Without a commit-graph the walk meets the commits; with one, the first batch does.
        foreach (var withGraph in new[] { false, true })
        {
            if (withGraph)
                await _environment.GitAsync(repository, "commit-graph", "write", "--reachable");
            await Assert.ThrowsAsync<NotSupportedException>(() =>
                CrossCheckHarness.ManagedRecordsAsync(_environment.Runner, layout, query)
            );
            var records = new List<string>();
            await foreach (var commit in GitHistory.ReadAsync(_environment.Runner, layout, query))
                records.Add(CrossCheckHarness.FormatRecord(commit));
            var git = await CrossCheckHarness.GitRecordsAsync(_environment.Runner, layout, query);
            CrossCheckHarness.AssertSameRecords(git, records);
            Assert.Contains("日本語のメッセージ", string.Join('\n', git));
        }
    }

    [Fact]
    public async Task A_mailmap_git_reads_differently_sends_the_read_to_git()
    {
        var repository = await _environment.InitRepositoryAsync("odd-mailmap");
        await _environment.CommitFileAsync(repository, "a.txt", "a", "one");
        await File.WriteAllBytesAsync(
            Path.Combine(repository, ".mailmap"),
            [.. "Na"u8, 0xFF, .. "me <test@darkraise.invalid>\n"u8]
        );
        var layout = await CrossCheckHarness.LayoutAsync(_environment, repository);
        var query = await CrossCheckHarness.QueryAsync(_environment.Runner, layout, null, null);

        await Assert.ThrowsAsync<InvalidDataException>(() =>
            CrossCheckHarness.ManagedRecordsAsync(_environment.Runner, layout, query)
        );
        var records = new List<string>();
        await foreach (var commit in GitHistory.ReadAsync(_environment.Runner, layout, query))
            records.Add(CrossCheckHarness.FormatRecord(commit));
        CrossCheckHarness.AssertSameRecords(await CrossCheckHarness.GitRecordsAsync(_environment.Runner, layout, query), records);
    }

    private static Encoding CodePages(string name)
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        return Encoding.GetEncoding(name);
    }

    public void Dispose() => _environment.Dispose();
}
