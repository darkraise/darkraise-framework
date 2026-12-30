using Darkraise.Assets.Sweep;

namespace Darkraise.Tests.Assets.Sweep;

public sealed class ManifestTests
{
    [Theory]
    [InlineData("a.png", "png")]
    [InlineData("A.PNG", "png")]
    [InlineData("photo.jpg", "jpg")]
    [InlineData("photo.jpeg", "jpg")]
    [InlineData("anim.gif", "gif")]
    [InlineData("old.bmp", "bmp")]
    [InlineData("tex.dds", "dds")]
    [InlineData("scan.jb2", "jbig2")]
    [InlineData("scan.JBIG2", "jbig2")]
    [InlineData("icon.svg", "svg")]
    [InlineData("scene.gltf", "gltf")]
    [InlineData("scene.glb", "glb")]
    [InlineData("mesh.obj", "obj")]
    [InlineData("rig.fbx", "fbx")]
    [InlineData("hit.wav", "wav")]
    [InlineData("music.ogg", "ogg")]
    [InlineData("music.mp3", "mp3")]
    [InlineData("notes.txt", null)]
    [InlineData("png", null)]
    [InlineData("clip.swf", null)]
    public void A_path_maps_to_its_format_by_extension(string path, string? format) =>
        Assert.Equal(format, SweepFormats.FromPath(path));

    [Fact]
    public void Every_format_a_path_maps_to_is_a_listed_id() =>
        Assert.Equal(
            ["png", "jpg", "gif", "bmp", "dds", "jbig2", "svg", "gltf", "glb", "obj", "fbx", "wav", "ogg", "mp3"],
            SweepFormats.Ids
        );

    [Fact]
    public void Scan_lists_the_in_scope_files_of_each_root_with_totals_per_format()
    {
        using TempTree first = new();
        using TempTree second = new();
        first.Write("b.png", 3);
        first.Write("sub/A.PNG", 5);
        first.Write("c.jpeg", 2);
        first.Write("d.jpg", 1);
        first.Write("notes.txt", 100);
        second.Write("deep/er/hit.wav", 7);

        Manifest manifest = Manifest.Scan([first.Root, second.Root], []);

        Assert.Equal([first.Root, second.Root], manifest.Roots.Select(root => root.Path));
        Assert.Equal(
            [
                new ManifestFile("png", 3, "b.png"),
                new ManifestFile("jpg", 2, "c.jpeg"),
                new ManifestFile("jpg", 1, "d.jpg"),
                new ManifestFile("png", 5, "sub/A.PNG"),
            ],
            manifest.Roots[0].Files
        );
        Assert.Equal([new FormatTotal("png", 2, 8), new FormatTotal("jpg", 2, 3)], manifest.Roots[0].Totals);
        Assert.Equal([new ManifestFile("wav", 7, "deep/er/hit.wav")], manifest.Roots[1].Files);
        Assert.Equal([new FormatTotal("wav", 1, 7)], manifest.Roots[1].Totals);
    }

    [Fact]
    public void Scan_skips_an_ignored_folder_at_any_depth_whatever_its_case_and_keeps_a_file_of_that_name()
    {
        using TempTree tree = new();
        tree.Write(".git/a.png", 1);
        tree.Write("sub/NODE_MODULES/pkg/b.png", 1);
        tree.Write("cache/c.png", 1);
        tree.Write("cache.png", 1);
        tree.Write("sub/kept.png", 1);

        Manifest manifest = Manifest.Scan([tree.Root], [.. Manifest.DefaultIgnored, "cache"]);

        Assert.Equal(["cache.png", "sub/kept.png"], manifest.Roots[0].Files.Select(file => file.RelativePath));
        Assert.Equal([.. Manifest.DefaultIgnored, "cache"], manifest.Ignored);
    }

    [Fact]
    public void Scan_refuses_a_root_that_does_not_exist()
    {
        using TempTree tree = new();
        Assert.Throws<DirectoryNotFoundException>(() => Manifest.Scan([Path.Combine(tree.Root, "missing")], []));
    }

    [Fact]
    public void A_written_manifest_holds_each_roots_totals_and_reads_back_equal()
    {
        using TempTree tree = new();
        tree.Write("a.png", 3);
        tree.Write("sub/b.png", 5);
        tree.Write("c.glb", 9);
        Manifest written = Manifest.Scan([tree.Root], ["bin", "obj"]);

        using StringWriter text = new();
        written.Write(text);
        string[] lines = text.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries);

        Assert.Equal(
            [
                "darkraise-asset-manifest\t1",
                "ignore\tbin\tobj",
                $"root\t{tree.Root}",
                "total\tpng\t2\t8",
                "total\tglb\t1\t9",
                "file\tpng\t3\ta.png",
                "file\tglb\t9\tc.glb",
                "file\tpng\t5\tsub/b.png",
            ],
            lines
        );

        Manifest read = Manifest.Read(new StringReader(text.ToString()));
        Assert.Equal(written.Ignored, read.Ignored);
        ManifestRoot root = Assert.Single(read.Roots);
        Assert.Equal(tree.Root, root.Path);
        Assert.Equal(written.Roots[0].Files, root.Files);
    }

    [Theory]
    [InlineData("")]
    [InlineData("something else\n")]
    [InlineData("darkraise-asset-manifest\t2\n")]
    [InlineData("darkraise-asset-manifest\t1\nfile\tpng\t3\ta.png\n")]
    [InlineData("darkraise-asset-manifest\t1\nroot\tr\nfile\tpng\tmany\ta.png\n")]
    [InlineData("darkraise-asset-manifest\t1\nroot\tr\nfile\tpng\t-1\ta.png\n")]
    [InlineData("darkraise-asset-manifest\t1\nroot\tr\nfile\tpng\t3\n")]
    [InlineData("darkraise-asset-manifest\t1\nroot\tr\nfile\ttxt\t3\ta.txt\n")]
    [InlineData("darkraise-asset-manifest\t1\nroot\tr\nfolder\tx\n")]
    [InlineData("darkraise-asset-manifest\t1\nroot\n")]
    [InlineData("darkraise-asset-manifest\t1\ntotal\tpng\t1\t1\n")]
    public void Read_refuses_text_that_is_not_a_manifest(string text) =>
        Assert.Throws<InvalidDataException>(() => Manifest.Read(new StringReader(text)));
}
