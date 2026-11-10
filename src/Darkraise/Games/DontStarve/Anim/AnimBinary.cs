namespace Darkraise.Games.DontStarve.Anim;

public static class AnimBinary
{
    public static AnimFile Read(byte[] data) => Read(data, keepFrames: true);

    /// <summary>Reads and checks the whole file as <see cref="Read(byte[])"/> does, refusing the same input with the same
    /// message and noting the same diagnostics, but keeps no frame: every animation's Frames is empty. For a reader that
    /// needs only the animations' names, facings and banks and the name table.</summary>
    public static AnimFile ReadWithoutFrames(byte[] data) => Read(data, keepFrames: false);

    private static AnimFile Read(byte[] data, bool keepFrames)
    {
        var r = new KleiReader(data);
        r.Magic("ANIM");
        uint version = r.U32("version");
        if (version != 4)
            throw new DstFormatException(4, $"ANIM version {version} is not supported (only 4)");
        uint storedElements = r.U32("element total"),
            storedFrames = r.U32("frame total"),
            storedEvents = r.U32("event total");
        uint e = 0,
            f2 = 0,
            ev = 0;
        var file = new AnimFile { Version = version };
        int animations = r.Count("animation", 17);
        for (int i = 0; i < animations; i++)
        {
            var a = new Animation
            {
                Name = r.Str("animation name"),
                Facing = (AnimFacing)r.U8("facing"),
                BankHash = r.U32("bank hash"),
                FrameRate = r.F32("frame rate"),
            };
            int frames = r.Count("frame", 24);
            for (int j = 0; j < frames; j++)
            {
                float x = r.F32("frame x"),
                    y = r.F32("frame y"),
                    width = r.F32("frame width"),
                    height = r.F32("frame height");
                var f = keepFrames
                    ? new AnimFrame
                    {
                        X = x,
                        Y = y,
                        Width = width,
                        Height = height,
                    }
                    : null;
                int events = r.Count("event", 4);
                for (int k = 0; k < events; k++)
                {
                    uint hash = r.U32("event hash");
                    f?.Events.Add(hash);
                }
                int elements = r.Count("element", 40);
                for (int k = 0; k < elements; k++)
                {
                    var element = new AnimElement(
                        r.U32("symbol hash"),
                        r.U32("symbol frame"),
                        r.U32("layer hash"),
                        r.F32("a"),
                        r.F32("b"),
                        r.F32("c"),
                        r.F32("d"),
                        r.F32("tx"),
                        r.F32("ty"),
                        r.F32("z")
                    );
                    f?.Elements.Add(element);
                }
                f2++;
                e += (uint)elements;
                ev += (uint)events;
                if (f is not null)
                    a.Frames.Add(f);
            }
            file.Animations.Add(a);
        }
        int names = r.Count("name", 8);
        for (int i = 0; i < names; i++)
            file.Names.AddRaw(r.U32("name hash"), r.Str("name"));
        r.End();
        if (e != storedElements || f2 != storedFrames || ev != storedEvents)
            file.Diagnostics.Add(
                $"stored totals {storedElements}/{storedFrames}/{storedEvents} differ from counted {e}/{f2}/{ev}"
            );
        return file;
    }

    public static byte[] Write(AnimFile file)
    {
        var w = new KleiWriter();
        w.Raw("ANIM"u8);
        w.U32(file.Version);
        var (e, f, ev) = Totals(file);
        w.U32(e);
        w.U32(f);
        w.U32(ev);
        w.U32((uint)file.Animations.Count);
        foreach (var a in file.Animations)
        {
            w.Str(a.Name);
            w.U8((byte)a.Facing);
            w.U32(a.BankHash);
            w.F32(a.FrameRate);
            w.U32((uint)a.Frames.Count);
            foreach (var fr in a.Frames)
            {
                w.F32(fr.X);
                w.F32(fr.Y);
                w.F32(fr.Width);
                w.F32(fr.Height);
                w.U32((uint)fr.Events.Count);
                foreach (uint h in fr.Events)
                    w.U32(h);
                w.U32((uint)fr.Elements.Count);
                foreach (var el in fr.Elements)
                {
                    w.U32(el.SymbolHash);
                    w.U32(el.SymbolFrame);
                    w.U32(el.LayerHash);
                    w.F32(el.A);
                    w.F32(el.B);
                    w.F32(el.C);
                    w.F32(el.D);
                    w.F32(el.Tx);
                    w.F32(el.Ty);
                    w.F32(el.Z);
                }
            }
        }
        w.U32((uint)file.Names.Entries.Count);
        foreach (var (hash, name) in file.Names.Entries)
        {
            w.U32(hash);
            w.Str(name);
        }
        return w.ToArray();
    }

    private static (uint Elements, uint Frames, uint Events) Totals(AnimFile file)
    {
        uint e = 0,
            f = 0,
            ev = 0;
        foreach (var a in file.Animations)
        foreach (var fr in a.Frames)
        {
            f++;
            e += (uint)fr.Elements.Count;
            ev += (uint)fr.Events.Count;
        }
        return (e, f, ev);
    }
}
