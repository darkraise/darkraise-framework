using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Formats.Raw;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;

namespace Darkraise.AotTests.Modules;

// The makers' raw decoders under NativeAOT, one camera file a decoder, cut to a few rows (conformance/raw-vendor-<part>): the
// stored samples are the reference decoder's, and the public decoder gives a whole picture.
internal static class RawVendorChecks
{
    private const string Folder = "Imaging/Formats/Raw/";

    internal static void Register(List<Check> checks)
    {
        Add(checks, "Canon", "canon", "canon-eos-5d-mark-ii");
        Add(checks, "Nikon", "nikon-sony", "nikon-1-v1");
        Add(checks, "Sony", "nikon-sony", "sony-dslr-a100");
        Add(checks, "Fujifilm", "fujifilm", "fujifilm-finepix-s5000");
        Add(checks, "Olympus", "compact", "olympus-e-pm2");
        Add(checks, "Panasonic", "compact", "panasonic-dmc-lx7");
        Add(checks, "Pentax", "compact", "pentax-k-3-ii");
        Add(checks, "Samsung", "compact", "samsung-nx500");
        Add(checks, "MediumFormat", "medium", "phase-one-p65plus");
        Add(checks, "GoPro", "gopro", "gopro-hero7-black--smallest");
        Add(checks, "Legacy", "legacy", "kodak-dc120");
        Add(checks, "Sigma", "sigma", "sigma-dp2-merrill");
        Add(checks, "LibRaw", "crx", "canon-powershot-sx70-hs--three-levels");
        Add(checks, "LibRaw", "libraw", "fujifilm-x-t50");
        Add(checks, "LibRaw", "libraw", "panasonic-dc-gh5s--12-bits");
    }

    private static void Add(List<Check> checks, string folder, string part, string id) =>
        checks.Add(new(Folder + folder, $"{id} decodes to the reference's samples", context => Decode(context, part, id)));

    private static void Decode(CheckContext context, string part, string id)
    {
        byte[] kept = Resource(id + ".cut");
        context.Require(
            !kept.AsSpan().StartsWith("version https://git-lfs"u8),
            $"{id}.cut was a Git LFS pointer when the app was built"
        );
        using JsonDocument cases = JsonDocument.Parse(Resource($"raw-vendor.{part}.json"));
        JsonElement item = cases
            .RootElement.GetProperty("cases")
            .EnumerateArray()
            .Single(e => e.GetProperty("id").ValueEquals(id));
        using IByteSource source = ByteSource.FromMemory(Restore(kept, item));

        var decoding = RawDecodeContext.Create(DecodeLimits.Default, CancellationToken.None);
        IRawFormatReader reader = RawFormats.Resolve(source);
        using (RawFrame frame = reader.ReadFrame(source, decoding))
        {
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            for (int y = 0; y < frame.Height; y++)
                hash.AppendData(MemoryMarshal.AsBytes(frame.Row(y)));
            string samples = Convert.ToHexStringLower(hash.GetHashAndReset());
            string expected = item.GetProperty("samples").GetProperty("sha256").GetString()!;
            context.Require(samples == expected, $"the samples of {id} hash to {samples}, not {expected}");
        }

        using var sink = new BufferSink();
        new RawDecoder().DecodeCameraSpace(source, DecodeLimits.Default, sink);
        using PixelBuffer image = sink.TakeBuffer();
        SizeI size = reader.ReadSize(source, decoding);
        context.Require(
            image.Format == PixelFormat.Bgra16 && image.Width == size.Width && image.Height == size.Height,
            $"decoded {image.Width}x{image.Height} {image.Format}, not {size.Width}x{size.Height} Bgra16"
        );
    }

    // The camera's file: the kept ranges in their places, every other byte zero.
    private static byte[] Restore(byte[] kept, JsonElement item)
    {
        byte[] file = new byte[item.GetProperty("length").GetInt32()];
        int place = 0;
        foreach (JsonElement range in item.GetProperty("ranges").EnumerateArray())
        {
            int length = range[1].GetInt32();
            kept.AsSpan(place, length).CopyTo(file.AsSpan(range[0].GetInt32()));
            place += length;
        }

        return file;
    }

    private static byte[] Resource(string name)
    {
        using Stream stream =
            typeof(RawVendorChecks).Assembly.GetManifestResourceStream(name)
            ?? throw new CheckFailedException($"the app holds no {name}");
        byte[] bytes = new byte[stream.Length];
        stream.ReadExactly(bytes);
        return bytes;
    }
}
