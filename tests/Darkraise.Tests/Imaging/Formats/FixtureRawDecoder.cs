using System.Runtime.InteropServices;
using System.Text;
using Darkraise.Imaging;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Formats.Raw;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Tests.Formats;

/// <summary>
/// A raw decoder for tests of the engine around a raw file, not of LibRaw (D-IM13). It accepts only a
/// stand-in that starts with <see cref="Magic"/>, answers with the Sony corpus frame's real camera
/// colour, and writes a deterministic synthetic camera-space image.
/// </summary>
internal sealed class FixtureRawDecoder : IRawDecoder
{
    internal static ReadOnlySpan<byte> Magic => "DFRAWFIX"u8;

    internal static readonly SizeI PixelSize = new(600, 400);

    private static readonly RawCameraColor Fixture = RawCameraFixture.Read(RawCameraFixture.FixturePath());

    internal int CameraColorReads;
    internal int CameraSpaceDecodes;

    /// <summary>A copy each time: the record's arrays are compared by reference.</summary>
    internal static RawCameraColor Camera =>
        new(
            (float[])Fixture.CamMul.Clone(),
            (float[])Fixture.PreMul.Clone(),
            (float[])Fixture.RgbCam.Clone(),
            Fixture.Make,
            Fixture.Model
        );

    internal static byte[] StandIn(string tag) => [.. Magic, .. Encoding.ASCII.GetBytes(tag)];

    public RawCameraColor ReadCameraColor(ReadOnlySpan<byte> file)
    {
        Require(file);
        Interlocked.Increment(ref CameraColorReads);
        return Camera;
    }

    public RawCameraColor DecodeCameraSpace(ReadOnlySpan<byte> file, IPixelSink sink, CancellationToken ct)
    {
        Require(file);
        Interlocked.Increment(ref CameraSpaceDecodes);
        sink.Begin(new ImageHeader(PixelSize, PixelFormat.Bgra16, 1, null, new RectI(0, 0, PixelSize.Width, PixelSize.Height)));
        int stride = PixelSize.Width * 8;
        var row = new byte[stride];
        var px = MemoryMarshal.Cast<byte, ushort>(row.AsSpan());
        for (int y = 0; y < PixelSize.Height; y++)
        {
            ct.ThrowIfCancellationRequested();
            for (int x = 0; x < PixelSize.Width; x++)
            {
                px[(x * 4) + 0] = (ushort)(x * 97);
                px[(x * 4) + 1] = (ushort)(y * 151);
                px[(x * 4) + 2] = (ushort)((x + y) * 53);
                px[(x * 4) + 3] = ushort.MaxValue;
            }
            sink.WriteRows(0, y, 1, row, stride);
        }
        return Camera;
    }

    private static void Require(ReadOnlySpan<byte> file)
    {
        if (!file.StartsWith(Magic))
            throw new RawDecodeException("LibRaw could not open the file (not a fixture stand-in).");
    }
}
