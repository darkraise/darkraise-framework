using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Heic;
using Darkraise.IO;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.Heic;

// A5 and D11: a token cancelled at a check site stops the decode there. Each row decodes a commit case that reaches the
// site, cancels the token from the site's first check, and expects the next check, whichever site it is, to throw
// before the site runs again; a token cancelled before the call stops every entry at once.
public sealed class HeicCancellationTests
{
    public static TheoryData<string, string, bool> Sites() =>
        new()
        {
            { nameof(HeicCheckpoint.Nal), "single-8bit", false },
            { nameof(HeicCheckpoint.CtuRow), "single-10bit", false },
            { nameof(HeicCheckpoint.FilterRow), "single-8bit", false },
            { nameof(HeicCheckpoint.CtuRow), "alpha-depth", true },
            { CodecCheckpoints.HeifGridTile, "grid-partial", false },
            { CodecCheckpoints.HeifConvertBand, "single-8bit", false },
        };

    [Theory]
    [MemberData(nameof(Sites))]
    public void A_token_cancelled_at_a_site_stops_the_decode_there(string site, string caseId, bool auxiliary)
    {
        byte[] file = HeicCorpus.File(HeicCorpus.Row(caseId));

        List<string> uncancelled = Decode(file, site, auxiliary, cancelAtFirst: false, out Exception? none);
        Assert.Null(none);
        Assert.Contains(site, uncancelled);

        List<string> cancelled = Decode(file, site, auxiliary, cancelAtFirst: true, out Exception? error);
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
        byte[] file = HeicCorpus.File(HeicCorpus.Row("alpha-depth"));
        var codec = new HeicCodec();
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        using IByteSource source = ByteSource.FromMemory(file);
        Assert.ThrowsAny<OperationCanceledException>(() => codec.Identify(source, DecodeLimits.Default, cts.Token));
        Assert.ThrowsAny<OperationCanceledException>(() => codec.GetAuxiliaryImages(source, DecodeLimits.Default, cts.Token));
        using (var sink = new BufferSink())
            Assert.ThrowsAny<OperationCanceledException>(() => codec.Decode(source, new DecodeRequest(), sink, cts.Token));
        using (var sink = new BufferSink())
        {
            Assert.ThrowsAny<OperationCanceledException>(() =>
                codec.DecodeAuxiliary(source, 0, new DecodeRequest(), sink, cts.Token)
            );
        }
    }

    // Every check the decode (or the second auxiliary image's decode) reaches, by site name, in order; with
    // cancelAtFirst the token is cancelled from the site's first check, and the error the decode ends with is returned.
    private static List<string> Decode(byte[] file, string site, bool auxiliary, bool cancelAtFirst, out Exception? error)
    {
        var seen = new List<string>();
        using var cts = new CancellationTokenSource();
        void Seen(string name)
        {
            seen.Add(name);
            if (cancelAtFirst && name == site)
                cts.Cancel();
        }

        HeicCheckpoints.Hook = (checkpoint, _) => Seen(checkpoint.ToString());
        CodecCheckpoints.Hook = (id, _) => Seen(id);
        error = null;
        try
        {
            using var sink = new BufferSink();
            if (auxiliary)
                new HeicCodec().DecodeAuxiliary(ByteSource.FromMemory(file), 1, new DecodeRequest(), sink, cts.Token);
            else
                new HeicCodec().Decode(ByteSource.FromMemory(file), new DecodeRequest(), sink, cts.Token);
        }
        catch (Exception e)
        {
            error = e;
        }
        finally
        {
            HeicCheckpoints.Hook = null;
            CodecCheckpoints.Hook = null;
        }

        return seen;
    }
}
