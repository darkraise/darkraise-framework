namespace Darkraise.Tests.Games.DontStarve.Lua;

using System.Globalization;
using System.IO.Compression;
using System.Text;
using Darkraise.Games.DontStarve.Lua;

/// <summary>
/// Acceptance tests for the corpus statements of the Lua and Don't Starve Together completion spec. They read the real
/// game scripts from DARKRAISE_DST_INSTALL and do nothing when it is not set.
/// </summary>
public class LuaDstCompletionAcceptance(ITestOutputHelper output)
{
    private static string? Install => Environment.GetEnvironmentVariable("DARKRAISE_DST_INSTALL") is { Length: > 0 } v ? v : null;

    // Read straight from the zip so the sweep does not depend on the framework's own script reader.
    private static IEnumerable<(string Name, byte[] Bytes)> ZipScripts(string install)
    {
        string zipPath = Path.Combine(install, "data", "databundles", "scripts.zip");
        using var archive = ZipFile.OpenRead(zipPath);
        foreach (var entry in archive.Entries)
        {
            string name = entry.FullName.Replace('\\', '/');
            if (
                !name.StartsWith("scripts/", StringComparison.OrdinalIgnoreCase)
                || !name.EndsWith(".lua", StringComparison.OrdinalIgnoreCase)
            )
                continue;
            using var stream = entry.Open();
            using var buffer = new MemoryStream();
            stream.CopyTo(buffer);
            yield return (name, buffer.ToArray());
        }
    }

    // Precompiled Lua 5.1 bytecode starts with ESC 'L' 'u' 'a': a binary chunk is not Lua source text.
    private static bool IsBytecode(byte[] bytes) =>
        bytes.Length >= 4 && bytes[0] == 0x1B && bytes[1] == (byte)'L' && bytes[2] == (byte)'u' && bytes[3] == (byte)'a';

    [Fact]
    public void a21_the_corpus_sweep_fails_on_any_script_with_an_error_statement_outside_a_named_allowlist()
    {
        if (Install is not { } install)
        {
            output.WriteLine("DARKRAISE_DST_INSTALL is not set: sweep not run");
            return;
        }
        int files = 0;
        var errorFiles = new List<string>();
        var bytecodeFiles = new List<string>();
        foreach (var (name, bytes) in ZipScripts(install))
        {
            files++;
            if (IsBytecode(bytes))
            {
                bytecodeFiles.Add(name);
                continue;
            }
            string text = new StreamReader(
                new MemoryStream(bytes),
                Encoding.UTF8,
                detectEncodingFromByteOrderMarks: true
            ).ReadToEnd();
            var chunk = LuaParser.Parse(text);
            if (chunk.Errors.Count > 0)
            {
                var first = chunk.Errors[0];
                errorFiles.Add(
                    string.Create(CultureInfo.InvariantCulture, $"{name}:{first.Line + 1}:{first.Column + 1}: {first.Message}")
                );
            }
        }
        output.WriteLine($"files={files} bytecode={string.Join(",", bytecodeFiles)} errorFiles={errorFiles.Count}");
        foreach (string line in errorFiles)
            output.WriteLine(line);
        Assert.True(files > 3000, $"only {files} script files were read");
        Assert.True(errorFiles.Count == 0, "scripts with an ErrorStatement:\n" + string.Join("\n", errorFiles));
        // The allowlist is the files that are not Lua source at all; anything else that fails to parse fails the sweep.
        Assert.True(bytecodeFiles.Count <= 3, "unexpectedly many non-source files: " + string.Join(",", bytecodeFiles));
    }

    [Fact]
    public void a21_a_script_with_a_syntax_error_is_reported_by_the_parser()
    {
        var chunk = LuaParser.Parse("local x = = 1\nlocal y = 2\n");
        Assert.NotEmpty(chunk.Errors);
        Assert.Empty(LuaParser.Parse("local x = 1\nlocal y = 2\n").Errors);
    }
}
