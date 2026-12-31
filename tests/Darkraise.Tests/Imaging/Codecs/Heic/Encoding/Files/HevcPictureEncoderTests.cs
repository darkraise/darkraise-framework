using Darkraise.Imaging.Codecs.Heic;
using Darkraise.Imaging.Codecs.Heic.Hevc.Encoding;
using Darkraise.Imaging.Tests.Codecs.Heic.Encoding.Residual;
using Darkraise.Imaging.Tests.Codecs.Heic.Encoding.Sao;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.Heic.Encoding.Files;

public sealed class HevcPictureEncoderTests
{
    public static TheoryData<string> Cases() => HeicEncodeCorpus.Ids(_ => true);

    public static TheoryData<string> Photos() => HeicEncodeCorpus.Ids(row => row.Source == "photo" && row.Qp == 25);

    [Theory]
    [MemberData(nameof(Cases))]
    public void A_slice_is_Kvazaars_at_every_vector_width(string id)
    {
        HeicEncodeCase row = HeicEncodeCorpus.Case(id);
        HevcEncoderInput input = HeicEncodeCorpus.Input(row);
        byte[] expected = HeicEncodeCorpus.Slice(row);

        HevcKernelTraces.AtEveryWidth(() =>
        {
            HevcEncoderPicture? finished = null;
            HevcEncodedPicture picture = HevcPictureEncoder.Encode(
                input,
                row.Settings,
                CancellationToken.None,
                p => finished = p
            );

            Assert.Equal(expected, picture.Slice);
            Assert.Equal(row.Reconstruction, HeicEncodeCorpus.Hash(row, HevcSaoReplay.Reconstruct(finished!)));
        });
    }

    // Views of 128x96 samples; the second hangs over the planes' right and bottom edges.
    [Theory]
    [MemberData(nameof(Photos))]
    public void A_picture_coded_after_another_is_what_it_is_alone(string id)
    {
        HeicEncodeCase row = HeicEncodeCorpus.Case(id);
        HevcEncoderInput photo = HeicEncodeCorpus.Input(row);
        var encoder = new HevcPictureEncoder(row.Settings);

        foreach (HevcEncoderInput view in new[] { View(photo, 0, 0), View(photo, 128, 96), View(photo, 64, 32) })
        {
            byte[] alone = HevcPictureEncoder.Encode(view, row.Settings, CancellationToken.None).Slice;
            Assert.Equal(alone, encoder.Encode(view, CancellationToken.None).Slice);
        }

        static HevcEncoderInput View(HevcEncoderInput whole, int x, int y) =>
            whole with
            {
                Width = 128,
                Height = 96,
                SourceWidth = Math.Min(128, whole.Width - x),
                SourceHeight = Math.Min(96, whole.Height - y),
                YOffset = (y * whole.YStride) + x,
                ChromaOffset = (y / 2 * whole.ChromaStride) + (x / 2),
            };
    }

    [Fact]
    public void The_token_is_checked_before_each_CTU()
    {
        HeicEncodeCase row = HeicEncodeCorpus.Case("photo-8-420-q38-fast"); // 228x150: 4x3 CTUs
        var checks = new List<(HeicCheckpoint, long)>();
        HeicCheckpoints.Hook = (checkpoint, value) => checks.Add((checkpoint, value));
        try
        {
            HevcPictureEncoder.Encode(HeicEncodeCorpus.Input(row), row.Settings, CancellationToken.None);
        }
        finally
        {
            HeicCheckpoints.Hook = null;
        }

        Assert.Equal(Enumerable.Range(0, 12).Select(index => (HeicCheckpoint.EncodeCtu, (long)index)), checks);
    }
}
