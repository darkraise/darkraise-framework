using System.Text;
using Darkraise.Imaging.Codecs.Avif;
using Darkraise.Imaging.Codecs.Avif.Av1;

namespace Darkraise.Imaging.Testing;

/// <summary>What one round-trip case encodes to: the AVIF file and the encoder's colour reconstruction as y4m.</summary>
public sealed record AvifRoundTripOutput(byte[] File, byte[] Y4m);

/// <summary>
/// Drives the AVIF encoder's picture seam for tools/conformance/avif-encode-host, which reaches no internals: an
/// 8-bit picture in the coded layout, whose samples come from a function of plane, x and y.
/// </summary>
public static class AvifRoundTrip
{
    /// <summary>Encodes one still and returns the file and its reconstruction in avif_reference's y4m form.</summary>
    /// <param name="width">The picture's width.</param>
    /// <param name="height">The picture's height.</param>
    /// <param name="layout">"mono", "420" or "444".</param>
    /// <param name="qIndex">The base qindex, 1 to 255.</param>
    /// <param name="sample">The 8-bit sample of a plane (0 Y, 1 Cb, 2 Cr) at x and y in that plane.</param>
    public static AvifRoundTripOutput Encode(int width, int height, string layout, int qIndex, Func<int, int, int, int> sample)
    {
        ArgumentNullException.ThrowIfNull(sample);
        (Av1ChromaLayout coded, int subX, int subY, string tag) = layout switch
        {
            "mono" => (Av1ChromaLayout.Mono, 0, 0, "Cmono XYSCSS=400"),
            "420" => (Av1ChromaLayout.Y420, 1, 1, "C420jpeg XYSCSS=420JPEG"),
            "444" => (Av1ChromaLayout.Y444, 0, 0, "C444 XYSCSS=444"),
            _ => throw new ArgumentException($"Unknown layout '{layout}'.", nameof(layout)),
        };

        Av1Plane Plane(int index, int w, int h)
        {
            var plane = new Av1Plane(w, h, 8);
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                    plane.Samples[y * w + x] = (ushort)Math.Clamp(sample(index, x, y), 0, 255);
            }

            return plane;
        }

        int cw = (width + subX) >> subX;
        int ch = (height + subY) >> subY;
        Av1Picture picture =
            coded == Av1ChromaLayout.Mono
                ? new Av1Picture(Plane(0, width, height), null, null, coded)
                : new Av1Picture(Plane(0, width, height), Plane(1, cw, ch), Plane(2, cw, ch), coded);
        var settings = new Av1EncodeSettings { BaseQIndex = qIndex, Layout = coded };
        AvifEncodeResult result = AvifCodec.EncodeForTest(picture, settings, CancellationToken.None);

        using var y4m = new MemoryStream();
        y4m.Write(Encoding.ASCII.GetBytes($"YUV4MPEG2 W{width} H{height} F25:1 Ip A0:0 {tag} XCOLORRANGE=FULL\n"));
        foreach (Av1Picture frame in result.Colour)
        {
            y4m.Write("FRAME\n"u8);
            foreach (Av1Plane? plane in new[] { frame.Y, frame.U, frame.V })
            {
                if (plane is null)
                    continue;
                foreach (ushort value in plane.Samples)
                    y4m.WriteByte((byte)value);
            }
        }

        return new AvifRoundTripOutput(result.File, y4m.ToArray());
    }
}
