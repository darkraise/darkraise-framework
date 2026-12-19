using System.Text.Json;
using Darkraise.Imaging.Codecs.Heif;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.Heic;

// A3, ruling 14: the planes the layer assembles for every grid (partial last tiles, reversed dimg, alpha grids) and
// every iden item equal libheif's, before alpha rescaling.
public sealed class HeicGridTests
{
    public static TheoryData<string> Assembled() =>
        HeicCorpus.Ids(row => HeicCorpus.Decodes(row) && row.GetProperty("assembled").GetArrayLength() > 0);

    [Theory]
    [MemberData(nameof(Assembled))]
    public void Each_grid_and_iden_assembles_to_libheifs_planes(string id)
    {
        JsonElement row = HeicCorpus.Row(id);
        HeicCorpus.Opened opened = HeicCorpus.Open(HeicCorpus.File(row));
        Dictionary<uint, HeifImageNode> nodes = HeicCorpus.Nodes(opened.Description);
        foreach (JsonElement entry in row.GetProperty("assembled").EnumerateArray())
        {
            uint itemId = entry.GetProperty("item").GetUInt32();
            HeifImageNode node = nodes[itemId];
            Assert.Equal(entry.GetProperty("type").GetString(), node is HeifGridNode ? "grid" : "iden");
            YuvPlanes planes = opened.Composer.ComposePlanes(node, null, CancellationToken.None).Planes;
            Dictionary<string, string> mine = HeicCorpus.Md5s(planes);
            // libheif attaches the alpha plane ("a") to the colour grid; the alpha grid is its own entry.
            Dictionary<string, string> theirs = entry
                .GetProperty("planes")
                .EnumerateObject()
                .Where(p => p.Name is "y" or "u" or "v")
                .ToDictionary(p => p.Name, p => p.Value.GetProperty("md5").GetString()!);
            Assert.Equal(theirs, mine);
            JsonElement luma = entry.GetProperty("planes").GetProperty("y");
            Assert.Equal(luma.GetProperty("width").GetInt32(), planes.Width);
            Assert.Equal(luma.GetProperty("height").GetInt32(), planes.Height);
        }
    }
}
