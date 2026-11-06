namespace Darkraise.Tests.Games.DontStarve.Anim.Scml;

public class ScmlCorpusTests
{
    private static void Put(string root, string relative, string text)
    {
        string path = Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    [Fact]
    public void Find_KeepsTheFirstPathOfEachContent_AndSkipsToolsAndAutosaves()
    {
        string root = DstCorpus.TempDir("scml-find");
        Put(root, "a/x.scml", "<one/>");
        Put(root, "b/y.scml", "<one/>");
        Put(root, "c/z.scml", "<two/>");
        Put(root, "c/z.autosave.scml", "<three/>");
        Put(root, "Tools/t.scml", "<four/>");
        Put(root, "c/notes.txt", "<five/>");

        var found = ScmlCorpus.Find([root]);

        Assert.Equal(new[] { Path.Combine(root, "a", "x.scml"), Path.Combine(root, "c", "z.scml") }, found);
    }

    [Fact]
    public void CopyProject_CopiesTheWholeFolderAndKeepsLastWriteTimes()
    {
        string source = DstCorpus.TempDir("scml-copy-source");
        string project = Path.Combine(source, "herta");
        Directory.CreateDirectory(Path.Combine(project, "face"));
        string scml = Path.Combine(project, "herta.scml");
        string png = Path.Combine(project, "face", "face-0.png");
        File.WriteAllText(scml, "<spriter_data/>");
        File.WriteAllBytes(png, [1, 2, 3]);
        var old = new DateTime(2024, 3, 4, 5, 6, 7, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(scml, old);
        File.SetLastWriteTimeUtc(png, old.AddDays(1));

        string target = DstCorpus.TempDir("scml-copy-target");
        string copy = ScmlCorpus.CopyProject(scml, target);

        Assert.Equal("herta.scml", Path.GetFileName(copy));
        Assert.StartsWith(target, copy, StringComparison.Ordinal);
        Assert.Equal(old, File.GetLastWriteTimeUtc(copy));
        string copiedPng = Path.Combine(Path.GetDirectoryName(copy)!, "face", "face-0.png");
        Assert.Equal(new byte[] { 1, 2, 3 }, File.ReadAllBytes(copiedPng));
        Assert.Equal(old.AddDays(1), File.GetLastWriteTimeUtc(copiedPng));
        Assert.Equal(old, File.GetLastWriteTimeUtc(scml));
    }
}
