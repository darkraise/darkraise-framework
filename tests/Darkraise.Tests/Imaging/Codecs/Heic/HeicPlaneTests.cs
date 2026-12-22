using System.Text.Json;
using Darkraise.Imaging.Codecs.Heif;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.Heic;

// D13, A2, A4, A7: every coded item of every decoded file (colour, tiles, alpha, depth and other auxiliaries) gives
// dec265's planes exactly, at its size, layout and depths, cropped to its conformance window.
public sealed class HeicPlaneTests
{
    public static TheoryData<string> Decoded() => HeicCorpus.Decoded();

    [Theory]
    [MemberData(nameof(Decoded))]
    public void Each_coded_item_decodes_to_its_reference_planes(string id)
    {
        JsonElement row = HeicCorpus.Row(id);
        HeicCorpus.Opened opened = HeicCorpus.Open(HeicCorpus.File(row));
        Dictionary<uint, HeifImageNode> nodes = HeicCorpus.Nodes(opened.Description);
        int checkedItems = 0;
        foreach (JsonElement item in row.GetProperty("items").EnumerateArray())
        {
            uint itemId = item.GetProperty("item").GetUInt32();
            Assert.True(nodes.TryGetValue(itemId, out HeifImageNode? node), $"item {itemId} is not in the image's tree");
            YuvPlanes planes = opened.Composer.ComposePlanes(node, null, CancellationToken.None).Planes;

            Assert.Equal(item.GetProperty("width").GetInt32(), planes.Width);
            Assert.Equal(item.GetProperty("height").GetInt32(), planes.Height);
            Assert.Equal(item.GetProperty("layout").GetString() == "400" ? YuvLayout.Mono : YuvLayout.Y420, planes.Layout);
            Assert.Equal(item.GetProperty("depth")[0].GetInt32(), planes.LumaDepth);
            Assert.Equal(item.GetProperty("depth")[1].GetInt32(), planes.ChromaDepth);
            Dictionary<string, string> expected = item.GetProperty("planes")
                .EnumerateObject()
                .ToDictionary(p => p.Name, p => p.Value.GetString()!);
            Assert.Equal(expected, HeicCorpus.Md5s(planes));
            checkedItems++;
        }

        Assert.True(checkedItems > 0);
    }
}
