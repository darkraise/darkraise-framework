using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Avif;
using Darkraise.IO;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.Avif;

// A5 and D10: a token cancelled at a check site stops the decode there. Each row decodes a commit case that reaches the
// site, cancels the token from the site's first check, and expects the next check, whichever site it is, to throw
// before the site runs again; a token cancelled before the call stops Identify, Decode and DecodeFrames at once.
public sealed class AvifCancellationTests
{
    public static TheoryData<string, string> Sites() =>
        new()
        {
            { nameof(AvifCheckpoint.TileRow), "gen-intra-d10" },
            { nameof(AvifCheckpoint.Deblock), "gen-intra-d10" },
            { nameof(AvifCheckpoint.Cdef), "gen-delta-d10" },
            { nameof(AvifCheckpoint.Restoration), "gen-intra-d10" },
            { nameof(AvifCheckpoint.Superres), "gen-superres-d10" },
            { nameof(AvifCheckpoint.FilmGrain), "gen-grain-d10" },
            { nameof(AvifCheckpoint.Frame), "gen-sequence-d12-444" },
            { CodecCheckpoints.HeifGridTile, "gen-grid" },
            { CodecCheckpoints.HeifConvertBand, "gen-intra-d8" },
        };

    [Theory]
    [MemberData(nameof(Sites))]
    public void A_token_cancelled_at_a_site_stops_the_decode_there(string site, string caseId)
    {
        byte[] file = File(caseId);

        List<string> uncancelled = Decode(file, site, cancelAtFirst: false, out Exception? none);
        Assert.Null(none);
        Assert.Contains(site, uncancelled);

        List<string> cancelled = Decode(file, site, cancelAtFirst: true, out Exception? error);
        Assert.IsAssignableFrom<OperationCanceledException>(error);
        int first = cancelled.IndexOf(site);
        Assert.True(first >= 0, $"{site} never fired");
        Assert.True(
            first == cancelled.Count - 1,
            $"{site}: {cancelled.Count - 1 - first} checks ran after the token was cancelled: {string.Join(", ", cancelled.Skip(first + 1))}"
        );
    }

    [Fact]
    public void A_token_cancelled_before_the_call_stops_every_entry()
    {
        byte[] file = File("gen-sequence-d12-444");
        var codec = new AvifCodec();
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        using IByteSource source = ByteSource.FromMemory(file);
        Assert.ThrowsAny<OperationCanceledException>(() => codec.Identify(source, DecodeLimits.Default, cts.Token));
        using (var sink = new BufferSink())
            Assert.ThrowsAny<OperationCanceledException>(() => codec.Decode(source, new DecodeRequest(), sink, cts.Token));
        Assert.ThrowsAny<OperationCanceledException>(() =>
            codec.DecodeFrames(source, new DecodeRequest(), new NullFrames(), cts.Token)
        );
    }

    // Every check the decode reaches, by site name, in order; with cancelAtFirst the token is cancelled from the site's
    // first check, and the error the decode ends with is returned.
    private static List<string> Decode(byte[] file, string site, bool cancelAtFirst, out Exception? error)
    {
        var seen = new List<string>();
        using var cts = new CancellationTokenSource();
        void Seen(string name)
        {
            seen.Add(name);
            if (cancelAtFirst && name == site)
                cts.Cancel();
        }

        AvifCheckpoints.Hook = (checkpoint, _) => Seen(checkpoint.ToString());
        CodecCheckpoints.Hook = (id, _) => Seen(id);
        error = null;
        try
        {
            new AvifCodec().DecodeFrames(ByteSource.FromMemory(file), new DecodeRequest(), new NullFrames(), cts.Token);
        }
        catch (Exception e)
        {
            error = e;
        }
        finally
        {
            AvifCheckpoints.Hook = null;
            CodecCheckpoints.Hook = null;
        }

        return seen;
    }

    private static byte[] File(string caseId)
    {
        using var corpus = AvifCorpus.Load("avif-decode");
        var row = corpus.Cases.Single(c => c.GetProperty("id").GetString() == caseId);
        byte[] file = System.IO.File.ReadAllBytes(Path.Combine(corpus.Directory, row.GetProperty("file").GetString()!));
        if (file.AsSpan().StartsWith("version https://git-lfs"u8))
            Assert.Skip("the avif-decode cases are not fetched from Git LFS");
        return file;
    }

    // Every frame into a sink that keeps nothing.
    private sealed class NullFrames : IFrameSink
    {
        public IPixelSink? BeginFrame(int index, TimeSpan delay) => new BufferSink();
    }
}
