using System.Text.Json;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Heic;
using Darkraise.Imaging.Testing;
using Darkraise.IO;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.Heic;

// D2, D6, D11, rulings 6, 7, 11, 17, 18: each refused and malformed file fails with exactly its expected type, when it
// is identified and when it is decoded.
public sealed class HeicMalformedTests
{
    public static TheoryData<string> Refused() => HeicCorpus.Ids(row => !HeicCorpus.Decodes(row));

    [Theory]
    [MemberData(nameof(Refused))]
    public void A_refused_file_fails_with_its_type(string id)
    {
        JsonElement row = HeicCorpus.Row(id);
        byte[] file = HeicCorpus.File(row);
        string expected = row.GetProperty("expected").GetProperty("exception").GetString()!;
        var codec = new HeicCodec();

        Exception? decode = Record.Exception(() =>
            codec.Decode(ByteSource.FromMemory(file), new DecodeRequest(), new MemoryPixelSink(), CancellationToken.None)
        );
        Exception? identify = Record.Exception(() =>
            codec.Identify(ByteSource.FromMemory(file), new DecodeLimits(), CancellationToken.None)
        );

        Assert.NotNull(decode);
        Assert.Equal(expected, decode.GetType().Name);
        Assert.NotNull(identify);
        Assert.Equal(expected, identify.GetType().Name);
    }
}
