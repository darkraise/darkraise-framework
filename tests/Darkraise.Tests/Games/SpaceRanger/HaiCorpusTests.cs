using System;
using System.IO;
using System.Linq;
using Darkraise.Games.SpaceRanger.Res.Formats.Hai;
using Xunit;

namespace Darkraise.Tests.Games.SpaceRanger;

/// <summary>
/// Reads the owner's real HAI corpus. Passes without reading anything unless HAI_CORPUS names a directory,
/// because the ordinary suite must run on a machine that has no game folder. Read-only: nothing here
/// writes to the corpus.
/// </summary>
public sealed class HaiCorpusTests
{
    private static string? Root => Environment.GetEnvironmentVariable("HAI_CORPUS");

    private static HaiLimits Limits => new(MaxPixelsPerFrame: 16_777_216, MaxPaletteBytes: 1 << 20, MaxFrames: 65_535);

    private static bool CorpusAvailable => Root is not null && Directory.Exists(Root);

    [Fact]
    public void EveryCorpusFileIsAdmitted()
    {
        if (!CorpusAvailable)
            return;

        var files = Directory.EnumerateFiles(Root!, "*.hai", SearchOption.AllDirectories).ToArray();
        Assert.NotEmpty(files);

        var refused = files.Where(file => !Admits(file)).ToArray();

        Assert.Empty(refused);
    }

    [Fact]
    public void FrameZeroMatchesTheEagerReaderOnEverySmallCorpusFile()
    {
        if (!CorpusAvailable)
            return;

        // The eager reader loads the whole file, so parity is checked on the files small enough for it —
        // the large ones are exactly the files it cannot open, which is the point of this work.
        var files = Directory
            .EnumerateFiles(Root!, "*.hai", SearchOption.AllDirectories)
            .Where(f => new FileInfo(f).Length <= 8L << 20)
            .Take(120)
            .ToArray();
        Assert.NotEmpty(files);

        foreach (var file in files)
        {
            var eager = HaiReader.Read(File.ReadAllBytes(file));
            Assert.Equal(HaiOpenOutcome.Ok, HaiSource.TryOpen(file, Limits, out var source));
            using (source)
            {
                Assert.True(source!.TryReadFrame(0, out var frame), file);
                Assert.Equal(eager.Frames[0].Indices, frame!.Indices);
                Assert.Equal(eager.Frames[0].Palette, frame.Palette);
            }
        }
    }

    private static bool Admits(string file)
    {
        var outcome = HaiSource.TryOpen(file, Limits, out var source);
        source?.Dispose();
        return outcome == HaiOpenOutcome.Ok;
    }
}
