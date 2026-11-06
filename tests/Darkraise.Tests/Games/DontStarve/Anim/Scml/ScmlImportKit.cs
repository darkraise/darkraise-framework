namespace Darkraise.Tests.Games.DontStarve.Anim.Scml;

using Darkraise.Games.DontStarve.Anim.Scml;
using Darkraise.Imaging.Formats.Png;
using Darkraise.Imaging.Primitives;

internal static class ScmlImportKit
{
    public static ScmlFile SFile(int id, string name, int width, int height, float pivotX = 0.5f, float pivotY = 0.5f) =>
        new(id, name, width, height, pivotX, pivotY, 0, 0);

    public static ScmlFolder Folder(int id, string name, params ScmlFile[] files) => new(id, name, files);

    public static ScmlObject Obj(
        int folder,
        int file,
        float x = 0,
        float y = 0,
        float angle = 0,
        float scaleX = 1,
        float scaleY = 1,
        float alpha = 1,
        float? pivotX = null,
        float? pivotY = null
    ) => new(folder, file, x, y, pivotX, pivotY, angle, scaleX, scaleY, alpha);

    public static ScmlTimelineKey TKey(int id, int time, ScmlObject obj) => new(id, time, 1, obj, null);

    public static ScmlTimeline Line(int id, string? name, params ScmlTimelineKey[] keys) => new(id, name, "sprite", keys);

    public static ScmlObjectRef Ref(int id, int timeline, int key, int z = 0) => new(id, -1, timeline, key, z);

    public static ScmlMainlineKey MKey(int id, int time, params ScmlObjectRef[] refs) => new(id, time, [], refs);

    public static ScmlAnimation Clip(
        int id,
        string name,
        int length,
        bool looping,
        ScmlMainlineKey[] mainline,
        params ScmlTimeline[] timelines
    ) => new(id, name, length, looping, null, mainline, timelines);

    public static ScmlEntity Entity(int id, string name, params ScmlAnimation[] animations) => new(id, name, animations);

    public static ScmlProject Project(ScmlFolder[] folders, params ScmlEntity[] entities) => new("b5", folders, entities);

    // Symbol "a" has files 0 and 1 (20 x 10, pivot 0.5/0.5); symbol "b" has files 0 (16 x 16, pivot 0.25/0.75) and 5 (8 x 8).
    public static ScmlFolder[] StandardFolders() =>
    [
        Folder(0, "a", SFile(0, "a/a-0.png", 20, 10), SFile(1, "a/a-1.png", 20, 10)),
        Folder(1, "b", SFile(0, "b/b-0.png", 16, 16, 0.25f, 0.75f), SFile(5, "b/b-5.png", 8, 8)),
    ];

    public static ScmlProject Single(params ScmlAnimation[] animations) =>
        Project(StandardFolders(), Entity(0, "ent", animations));

    public static ScmlProject OneAnimation(string name = "idle", int length = 100) =>
        Single(Clip(0, name, length, true, [MKey(0, 0, Ref(0, 0, 0))], Line(0, "layer", TKey(0, 0, Obj(0, 0, 3, 4)))));

    public static Dictionary<string, byte[]> ImagesFor(ScmlProject project)
    {
        var images = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        int seed = 1;
        foreach (var file in project.Folders.SelectMany(f => f.Files))
            images.TryAdd(file.Name, PngBytes(Math.Max(1, file.Width), Math.Max(1, file.Height), seed++));
        return images;
    }

    public static ScmlImportResult Compile(
        ScmlProject project,
        IReadOnlyDictionary<string, byte[]> images,
        string scmlName = "herta.scml",
        bool composeOnly = false,
        ScmlRecord? restore = null
    ) =>
        ScmlImport.Compile(
            project,
            scmlName,
            path => images.TryGetValue(path, out var bytes) ? bytes : null,
            restore,
            new ScmlImportOptions(ComposeOnly: composeOnly),
            CancellationToken.None
        );

    public static string Refusal(Action act) => Assert.Throws<ScmlFormatException>(act).Message;

    public static byte[] PngBytes(int width, int height, int seed) => Encode(BuildEditKit.Pattern(width, height, seed), width, height);

    public static byte[] SolidPng(int width, int height, byte r, byte g, byte b, byte a = 255)
    {
        var rgba = new byte[width * height * 4];
        for (int i = 0; i < rgba.Length; i += 4)
            (rgba[i], rgba[i + 1], rgba[i + 2], rgba[i + 3]) = (r, g, b, a);
        return Encode(rgba, width, height);
    }

    private static byte[] Encode(byte[] rgba, int width, int height)
    {
        var bgra = (byte[])rgba.Clone();
        for (int i = 0; i < bgra.Length; i += 4)
            (bgra[i], bgra[i + 2]) = (bgra[i + 2], bgra[i]);
        return PngEncoder.Encode(bgra, new SizeI(width, height), TileFormat.Bgra8);
    }
}

/// <summary>A seekable stream of <paramref name="length"/> spaces that allocates nothing.</summary>
internal sealed class SparseStream(long length) : Stream
{
    private long position;

    public override bool CanRead => true;
    public override bool CanSeek => true;
    public override bool CanWrite => false;
    public override long Length => length;
    public override long Position
    {
        get => position;
        set => position = value;
    }

    public override int Read(byte[] buffer, int offset, int count)
    {
        int n = (int)Math.Min(count, length - position);
        Array.Fill(buffer, (byte)' ', offset, n);
        position += n;
        return n;
    }

    public override long Seek(long offset, SeekOrigin origin) =>
        position = origin switch
        {
            SeekOrigin.Begin => offset,
            SeekOrigin.Current => position + offset,
            _ => length + offset,
        };

    public override void Flush() { }

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}
