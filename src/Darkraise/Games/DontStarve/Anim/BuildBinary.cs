namespace Darkraise.Games.DontStarve.Anim;

public static class BuildBinary
{
    public static BuildFile Read(byte[] data)
    {
        var r = new KleiReader(data);
        r.Magic("BILD");
        uint version = r.U32("version");
        if (version != 6)
            throw new DstFormatException(4, $"BILD version {version} is not supported (only 6)");
        int symbols = r.Count("symbol", 8);
        uint storedFrames = r.U32("frame total");
        var file = new BuildFile { Version = version, Name = r.Str("build name") };
        int atlases = r.Count("atlas", 4);
        for (int i = 0; i < atlases; i++)
            file.AtlasNames.Add(r.Str("atlas name"));
        for (int i = 0; i < symbols; i++)
        {
            var s = new BuildSymbol { NameHash = r.U32("symbol hash") };
            int frames = r.Count("symbol frame", 32);
            for (int j = 0; j < frames; j++)
                s.Frames.Add(
                    new BuildSymbolFrame
                    {
                        FrameNumber = r.U32("frame number"),
                        Duration = r.U32("duration"),
                        X = r.F32("x"),
                        Y = r.F32("y"),
                        Width = r.F32("width"),
                        Height = r.F32("height"),
                        VertexStart = r.U32("vertex start"),
                        VertexCount = r.U32("vertex count"),
                    }
                );
            file.Symbols.Add(s);
        }
        int vertices = r.Count("vertex", 24);
        for (int i = 0; i < vertices; i++)
            file.Vertices.Add(new BuildVertex(r.F32("vx"), r.F32("vy"), r.F32("vz"), r.F32("u"), r.F32("v"), r.F32("w")));
        // 20 corpus builds end here, without even the name count; the game loads them.
        if (r.Remaining == 0)
            file.Names.Present = false;
        else
        {
            int names = r.Count("name", 8);
            for (int i = 0; i < names; i++)
                file.Names.AddRaw(r.U32("name hash"), r.Str("name"));
            r.End();
        }
        uint counted = (uint)file.Symbols.Sum(s => s.Frames.Count);
        if (counted != storedFrames)
            file.Diagnostics.Add($"stored frame total {storedFrames} differs from counted {counted}");
        return file;
    }

    public static byte[] Write(BuildFile file)
    {
        var w = new KleiWriter();
        w.Raw("BILD"u8);
        w.U32(file.Version);
        w.U32((uint)file.Symbols.Count);
        w.U32((uint)file.Symbols.Sum(s => s.Frames.Count));
        w.Str(file.Name);
        w.U32((uint)file.AtlasNames.Count);
        foreach (string a in file.AtlasNames)
            w.Str(a);
        foreach (var s in file.Symbols)
        {
            w.U32(s.NameHash);
            w.U32((uint)s.Frames.Count);
            foreach (var f in s.Frames)
            {
                w.U32(f.FrameNumber);
                w.U32(f.Duration);
                w.F32(f.X);
                w.F32(f.Y);
                w.F32(f.Width);
                w.F32(f.Height);
                w.U32(f.VertexStart);
                w.U32(f.VertexCount);
            }
        }
        w.U32((uint)file.Vertices.Count);
        foreach (var v in file.Vertices)
        {
            w.F32(v.X);
            w.F32(v.Y);
            w.F32(v.Z);
            w.F32(v.U);
            w.F32(v.V);
            w.F32(v.W);
        }
        if (file.Names.Present)
        {
            w.U32((uint)file.Names.Entries.Count);
            foreach (var (hash, name) in file.Names.Entries)
            {
                w.U32(hash);
                w.Str(name);
            }
        }
        return w.ToArray();
    }
}
