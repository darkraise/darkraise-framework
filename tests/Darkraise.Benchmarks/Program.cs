using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;
using Darkraise.IO;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Png;
using Darkraise.Imaging.Pixels;

if (args is not ["probe"])
{
    Console.Error.WriteLine("usage: darkraise-bench probe");
    return 2;
}

var registry = CodecRegistry.CreateDefault();
using var original = PixelBuffer.Allocate(16, 16, PixelFormat.Rgba8);
for (int y = 0; y < 16; y++)
{
    Span<byte> row = original.GetRow(0, y);
    for (int i = 0; i < row.Length; i++)
        row[i] = (byte)(y * 16 + i);
}
using var encoded = new MemoryStream();
registry.Encode("png", [new EncodeFrame(original)], encoded, new PngEncoderOptions());
using var source = ByteSource.FromMemory(encoded.ToArray());
using var decoded = registry.DecodeToBuffer(source, target: PixelFormat.Rgba8);
for (int y = 0; y < 16; y++)
{
    if (!decoded.GetRow(0, y).SequenceEqual(original.GetRow(0, y)))
    {
        Console.Error.WriteLine("probe failed: pixels differ");
        return 1;
    }
}
string aot = RuntimeFeature.IsDynamicCodeSupported ? "false" : "true";
string v128 = Vector128.IsHardwareAccelerated ? "true" : "false";
string v256 = Vector256.IsHardwareAccelerated ? "true" : "false";
Console.WriteLine("probe ok aot=" + aot + " vector128=" + v128 + " vector256=" + v256);
return 0;
