using System.Buffers;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.JpegXl;

// D10: a plane the bitstream leaves unwritten decodes to the zeros libjxl gives it, never to what a pooled buffer
// held. The shared pools are filled with junk on the test's thread first, so a plane or row taken from them without
// clearing would show in the frames. synth-crop-empty-canvas places two cropped frames over reference slot 0, which
// nothing saved: the canvas around each crop is that slot's zeros.
public sealed class JxlUninitialisedTests
{
    [Fact]
    public void Crops_over_an_unsaved_slot_decode_to_their_reference_after_junk_in_the_pools()
    {
        FillPoolsWithJunk();
        JxlConformance.Check("jpeg-xl", "synth-crop-empty-canvas");
    }

    private static void FillPoolsWithJunk()
    {
        for (int length = 16; length <= 1 << 22; length <<= 1)
        {
            var floats = new float[8][];
            var bytes = new byte[8][];
            for (int i = 0; i < 8; i++)
            {
                floats[i] = ArrayPool<float>.Shared.Rent(length);
                floats[i].AsSpan().Fill(float.NaN);
                bytes[i] = ArrayPool<byte>.Shared.Rent(length);
                bytes[i].AsSpan().Fill(0xA5);
            }

            for (int i = 0; i < 8; i++)
            {
                ArrayPool<float>.Shared.Return(floats[i]);
                ArrayPool<byte>.Shared.Return(bytes[i]);
            }
        }
    }
}
