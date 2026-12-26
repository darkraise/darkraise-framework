using System.Text.Json;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Heic;
using Darkraise.Imaging.Codecs.Heif;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Testing;
using Darkraise.IO;
using Darkraise.IO.Containers;
using Xunit;
using RectI = Darkraise.Imaging.Primitives.RectI;

namespace Darkraise.Imaging.Tests.Codecs.Heic;

// D8, A4: auxiliary images are listed with the kind, URN, size, depth, transforms and depth representation the
// corpus records (an auxiliary's own clap and irot/imir through the layer's rule, reported and not applied), Apple's
// URNs come out as Other unchanged, and each decodes at its native depth to the reference planes.
public sealed class HeicAuxiliaryTests
{
    public static TheoryData<string> WithAuxiliaries() =>
        HeicCorpus.Ids(row => HeicCorpus.Decodes(row) && row.GetProperty("auxiliary").GetArrayLength() > 0);

    [Theory]
    [MemberData(nameof(WithAuxiliaries))]
    public void The_auxiliary_images_are_listed_as_recorded(string id)
    {
        JsonElement row = HeicCorpus.Row(id);
        IReadOnlyList<HeicAuxiliaryImage> images = new HeicCodec().GetAuxiliaryImages(
            ByteSource.FromMemory(HeicCorpus.File(row)),
            new DecodeLimits(),
            CancellationToken.None
        );

        JsonElement[] expected = [.. row.GetProperty("auxiliary").EnumerateArray()];
        Assert.Equal(expected.Length, images.Count);
        for (int index = 0; index < images.Count; index++)
        {
            HeicAuxiliaryImage image = images[index];
            JsonElement entry = expected.Single(e => e.GetProperty("item").GetUInt32() == image.ItemId);
            Assert.Equal(index, image.Index);
            Assert.Equal((uint)row.GetProperty("primary").GetInt32(), image.BelongsTo);
            Assert.Equal(Enum.Parse<HeicAuxiliaryKind>(entry.GetProperty("kind").GetString()!), image.Kind);
            Assert.Equal(entry.GetProperty("urn").GetString(), image.Urn);
            Assert.Equal(entry.GetProperty("width").GetInt32(), image.Width);
            Assert.Equal(entry.GetProperty("height").GetInt32(), image.Height);
            Assert.Equal(entry.GetProperty("depth").GetInt32(), image.BitDepth);
            (RectI? clap, int orientation) = Transforms(entry);
            Assert.Equal(clap, image.CleanAperture);
            Assert.Equal(orientation, image.Orientation);
            JsonElement depth = entry.GetProperty("depthRepresentation");
            if (depth.ValueKind == JsonValueKind.Null)
            {
                Assert.Null(image.DepthRepresentation);
                continue;
            }

            DepthRepresentation representation = Assert.IsType<DepthRepresentation>(image.DepthRepresentation);
            Assert.Equal(depth.GetProperty("type").GetInt32(), representation.RepresentationType);
            Assert.Equal(depth.GetProperty("disparityReferenceView").GetInt32(), representation.DisparityReferenceViewId);
            Assert.Equal(depth.GetProperty("zNear").GetDouble(), representation.ZNear);
            Assert.Equal(depth.GetProperty("zFar").GetDouble(), representation.ZFar);
            Assert.Equal(depth.GetProperty("dMin").GetDouble(), representation.DMin);
            Assert.Equal(depth.GetProperty("dMax").GetDouble(), representation.DMax);
            Assert.Empty(representation.NonlinearModel);
        }
    }

    [Theory]
    [MemberData(nameof(WithAuxiliaries))]
    public void Each_auxiliary_image_decodes_unscaled_to_its_reference_planes(string id)
    {
        JsonElement row = HeicCorpus.Row(id);
        byte[] file = HeicCorpus.File(row);
        var codec = new HeicCodec();
        IReadOnlyList<HeicAuxiliaryImage> images = codec.GetAuxiliaryImages(
            ByteSource.FromMemory(file),
            new DecodeLimits(),
            CancellationToken.None
        );
        foreach (HeicAuxiliaryImage image in images)
        {
            var sink = new MemoryPixelSink();
            ImageInfo info = codec.DecodeAuxiliary(
                ByteSource.FromMemory(file),
                image.Index,
                new DecodeRequest(),
                sink,
                CancellationToken.None
            );

            RectI crop = image.CleanAperture ?? new RectI(0, 0, image.Width, image.Height);
            Assert.Equal(crop.Width, info.Width);
            Assert.Equal(crop.Height, info.Height);
            Assert.Equal(image.BitDepth, info.BitsPerSample);
            Assert.Equal(image.BitDepth <= 8 ? PixelFormat.Gray8 : PixelFormat.Gray16, info.PixelFormat);
            Assert.Equal(image.Orientation, info.Orientation);
            Assert.Equal(HeicCorpus.Md5(Expected(row, image, crop)), HeicCorpus.Md5(HeicCorpus.GraySamples(sink)));
        }
    }

    [Fact]
    public void An_index_past_the_list_is_out_of_range()
    {
        byte[] file = HeicCorpus.File(HeicCorpus.Row("alpha"));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new HeicCodec().DecodeAuxiliary(
                ByteSource.FromMemory(file),
                1,
                new DecodeRequest(),
                new MemoryPixelSink(),
                CancellationToken.None
            )
        );
        Assert.Empty(
            new HeicCodec().GetAuxiliaryImages(
                ByteSource.FromMemory(HeicCorpus.File(HeicCorpus.Row("single-8bit"))),
                new DecodeLimits(),
                CancellationToken.None
            )
        );
    }

    // The auxiliary's luma reference: its coded item's raw plane, or a grid's assembled one, cropped to its clap.
    private static ushort[] Expected(JsonElement row, HeicAuxiliaryImage image, RectI crop)
    {
        JsonElement? assembled = row.GetProperty("assembled")
            .EnumerateArray()
            .Where(e => e.GetProperty("item").GetUInt32() == image.ItemId)
            .Select(e => (JsonElement?)e)
            .FirstOrDefault();
        ushort[] plane = assembled is { } grid
            ? HeicCorpus.Raw(row, grid.GetProperty("planes").GetProperty("y").GetProperty("raw").GetString()!)
            : HeicCorpus.Raw(row, HeicCorpus.Item(row, image.ItemId).GetProperty("raw")[0].GetString()!);
        var cropped = new ushort[crop.Width * crop.Height];
        for (int y = 0; y < crop.Height; y++)
            plane.AsSpan(((crop.Y + y) * image.Width) + crop.X, crop.Width).CopyTo(cropped.AsSpan(y * crop.Width));
        return cropped;
    }

    // The recorded raw clap, irot and imir through the layer's rule (ruling 7).
    private static (RectI? Clap, int Orientation) Transforms(JsonElement entry)
    {
        JsonElement transforms = entry.GetProperty("transforms");
        RectI? clap = null;
        if (transforms.GetProperty("clap") is { ValueKind: JsonValueKind.Array } values)
        {
            int[] v = [.. values.EnumerateArray().Select(e => e.GetInt32())];
            clap = HeifTransformReader.CleanAperture(
                entry.GetProperty("item").GetUInt32(),
                new HeifClap((uint)v[0], (uint)v[1], (uint)v[2], (uint)v[3], v[4], (uint)v[5], v[6], (uint)v[7]),
                new SizeI(entry.GetProperty("width").GetInt32(), entry.GetProperty("height").GetInt32())
            );
        }

        int? irot =
            transforms.GetProperty("irot").ValueKind == JsonValueKind.Null ? null : transforms.GetProperty("irot").GetInt32();
        int? imir =
            transforms.GetProperty("imir").ValueKind == JsonValueKind.Null ? null : transforms.GetProperty("imir").GetInt32();
        return (clap, HeifTransformReader.Orientation(irot, imir));
    }
}
