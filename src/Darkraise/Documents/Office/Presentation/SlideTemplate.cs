using Darkraise.Documents.Office.Packaging;

namespace Darkraise.Documents.Office.Presentation;

/// <summary>What the shapes of a slide take from its layout and from the design: places and bullets.</summary>
internal sealed class SlideTemplate
{
    // Every paragraph is looked up among them.
    private const int MaxHolders = 1000;

    private readonly List<Holder> _layout = [];
    private readonly List<Holder> _master = [];
    private readonly Dictionary<string, SlideBullet?[]> _styles = [];

    /// <summary>What a layout has where a slide has a shape of its own.</summary>
    /// <param name="Type">What it is for.</param>
    /// <param name="Index">Its number in the layout.</param>
    /// <param name="Box">Where it is.</param>
    /// <param name="Bullets">What stands before the paragraphs of each level.</param>
    internal sealed record Holder(string Type, int Index, SlideBox? Box, SlideBullet?[] Bullets);

    internal static SlideTemplate Read(OfficePackage package, string? layout)
    {
        var template = new SlideTemplate();
        if (layout is null)
            return template;
        template.ReadPart(package, layout, template._layout);
        if (package.Relate(layout, "slideMaster") is { } master)
            template.ReadPart(package, master, template._master);
        return template;
    }

    /// <summary>The kinds of the design that a layout's kinds follow.</summary>
    private static string BaseOf(string type) =>
        type switch
        {
            "title" or "ctrTitle" => "title",
            "dt" or "ftr" or "sldNum" => type,
            _ => "body",
        };

    internal SlideBox? BoxOf(string type, int index) =>
        Find(type, index).Select(holder => holder.Box).FirstOrDefault(box => box is not null);

    internal SlideBullet BulletOf(string? type, int index, int level)
    {
        if (type is null)
            return StyleOf("otherStyle");
        foreach (Holder holder in Find(type, index))
        {
            if (holder.Bullets[level] is { } bullet)
                return bullet;
        }

        return StyleOf(
            BaseOf(type) switch
            {
                "title" => "titleStyle",
                "body" => "bodyStyle",
                _ => "otherStyle",
            }
        );

        SlideBullet StyleOf(string name) => _styles.GetValueOrDefault(name)?[level] ?? SlideBullet.None;
    }

    private IEnumerable<Holder> Find(string type, int index)
    {
        Holder? near =
            BaseOf(type) == "title"
                ? _layout.Find(holder => BaseOf(holder.Type) == "title")
                : _layout.Find(holder => holder.Index == index && BaseOf(holder.Type) != "title");
        if (near is not null)
            yield return near;
        string wanted = BaseOf(near?.Type ?? type);
        if (_master.Find(holder => BaseOf(holder.Type) == wanted) is { } far)
            yield return far;
    }

    private void ReadPart(OfficePackage package, string path, List<Holder> holders)
    {
        using PartReader? xml = package.OpenXml(path);
        if (xml is not null)
            Read(xml, holders, package);
    }

    private void Read(PartReader xml, List<Holder> holders, OfficePackage package)
    {
        int depth = xml.Depth;
        while (xml.NextChild(depth))
        {
            package.Count();
            switch (xml.Name)
            {
                case "cSld" or "spTree":
                    Read(xml, holders, package);
                    break;
                case "sp":
                    if (holders.Count < MaxHolders && ReadHolder(xml) is { } holder)
                        holders.Add(holder);
                    break;
                case "txStyles":
                    int inner = xml.Depth;
                    while (xml.NextChild(inner))
                        _styles[xml.Name] = ReadBullets(xml);
                    break;
            }
        }
    }

    private static Holder? ReadHolder(PartReader xml)
    {
        (string Type, int Index)? place = null;
        SlideBox? box = null;
        SlideBullet?[] bullets = new SlideBullet?[9];
        int depth = xml.Depth;
        while (xml.NextChild(depth))
        {
            string name = xml.Name;
            if (name is not ("nvSpPr" or "spPr" or "txBody"))
                continue;
            int inner = xml.Depth;
            while (xml.NextChild(inner))
            {
                if (xml.Name == "nvPr")
                    place = ReadPlace(xml);
                else if (xml.Name == "xfrm")
                    box = SlideFrame.Read(xml)?.Box;
                else if (xml.Name == "lstStyle")
                    bullets = ReadBullets(xml);
            }
        }

        return place is { } found ? new Holder(found.Type, found.Index, box, bullets) : null;
    }

    /// <summary>Reads which place of the layout a shape takes; null for none.</summary>
    internal static (string Type, int Index)? ReadPlace(PartReader xml)
    {
        (string, int)? place = null;
        int depth = xml.Depth;
        while (xml.NextChild(depth))
        {
            if (xml.Name == "ph")
                place = (xml.Get("type") ?? "obj", xml.GetNumber("idx") ?? 0);
        }

        return place;
    }

    internal static SlideBullet?[] ReadBullets(PartReader xml)
    {
        var bullets = new SlideBullet?[9];
        int depth = xml.Depth;
        while (xml.NextChild(depth))
        {
            // lvl1pPr to lvl9pPr
            if (xml.Name is ['l', 'v', 'l', >= '1' and <= '9' and var level, 'p', 'P', 'r'])
                bullets[level - '1'] = ReadBullet(xml);
        }

        return bullets;
    }

    /// <summary>Reads what the settings of a paragraph say about the mark before it; null for nothing.</summary>
    internal static SlideBullet? ReadBullet(PartReader xml)
    {
        SlideBullet? bullet = null;
        int depth = xml.Depth;
        while (xml.NextChild(depth))
        {
            bullet = xml.Name switch
            {
                "buNone" => SlideBullet.None,
                "buChar" or "buBlip" => SlideBullet.Mark,
                "buAutoNum" => SlideBullet.Number,
                _ => bullet,
            };
        }

        return bullet;
    }
}
