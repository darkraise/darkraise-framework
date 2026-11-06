namespace Darkraise.Tests.Games.DontStarve.Anim.Scml;

using System.Xml.Linq;
using Darkraise.Games.DontStarve.Anim.Scml;

[Trait("Category", "Corpus")]
public class ScmlCorpusRoundTripTests
{
    private static byte[] WriteBytes(ScmlProject project)
    {
        using var ms = new MemoryStream();
        ScmlWriter.Write(ms, project);
        return ms.ToArray();
    }

    [Fact]
    public void EveryCorpusProject_ReadsWritesAndRereadsToTheSameText_AndKeepsEveryElement()
    {
        foreach (string path in ScmlCorpus.Projects())
        {
            string name = Path.GetFileName(path);
            ScmlProject project;
            using (var stream = File.OpenRead(path))
                project = ScmlReader.Read(stream, name);
            var doc = XDocument.Load(path);
            var animations = project.Entities.SelectMany(e => e.Animations).ToList();

            Assert.Equal(doc.Descendants("folder").Count(), project.Folders.Count);
            Assert.Equal(doc.Descendants("file").Count(), project.Folders.Sum(f => f.Files.Count));
            Assert.Equal(doc.Descendants("entity").Count(), project.Entities.Count);
            Assert.Equal(doc.Descendants("animation").Count(), animations.Count);
            Assert.Equal(doc.Descendants("mainline").Elements("key").Count(), animations.Sum(a => a.Mainline.Count));
            Assert.Equal(doc.Descendants("object_ref").Count(), animations.Sum(a => a.Mainline.Sum(k => k.Objects.Count)));
            Assert.Equal(doc.Descendants("bone_ref").Count(), animations.Sum(a => a.Mainline.Sum(k => k.Bones.Count)));
            Assert.Equal(doc.Descendants("timeline").Count(), animations.Sum(a => a.Timelines.Count));
            Assert.Equal(
                doc.Descendants("timeline").Elements("key").Count(),
                animations.Sum(a => a.Timelines.Sum(t => t.Keys.Count))
            );

            byte[] first = WriteBytes(project);
            byte[] second = WriteBytes(ScmlReader.Read(new MemoryStream(first), name));
            Assert.True(first.AsSpan().SequenceEqual(second), $"{name} changed on the second write");
        }
    }
}
