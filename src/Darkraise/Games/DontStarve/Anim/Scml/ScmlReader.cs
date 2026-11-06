namespace Darkraise.Games.DontStarve.Anim.Scml;

using System.Globalization;
using System.Xml;
using System.Xml.Linq;

/// <summary>Reads a Spriter <c>.scml</c> project with Klei's defaults, refusing what Klei's compiler cannot use.</summary>
public static class ScmlReader
{
    public const long MaxBytes = 64L * 1024 * 1024;

    public static ScmlProject Read(Stream input, string fileName)
    {
        using var bytes = ReadCapped(input, fileName);
        var root = Parse(bytes, fileName);
        return new Loader(fileName).Project(root);
    }

    private static MemoryStream ReadCapped(Stream input, string fileName)
    {
        if (input.CanSeek && input.Length > MaxBytes)
            throw TooLarge(fileName);
        var bytes = new MemoryStream();
        byte[] chunk = new byte[81920];
        while (true)
        {
            int read = input.Read(chunk, 0, (int)Math.Min(chunk.Length, MaxBytes + 1 - bytes.Length));
            if (read == 0)
                break;
            bytes.Write(chunk, 0, read);
            if (bytes.Length > MaxBytes)
            {
                bytes.Dispose();
                throw TooLarge(fileName);
            }
        }
        bytes.Position = 0;
        return bytes;
    }

    private static ScmlFormatException TooLarge(string fileName) => new($"{fileName} is larger than 64 MB.");

    private static XElement Parse(Stream bytes, string fileName)
    {
        var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null };
        try
        {
            using var reader = XmlReader.Create(bytes, settings);
            return XElement.Load(reader, LoadOptions.SetLineInfo);
        }
        // A prohibited DTD is reported without a position (measured on net10); an empty file is too, with another message.
        catch (XmlException ex) when (ex.LineNumber == 0 && ex.Message.Contains("DTD", StringComparison.Ordinal))
        {
            throw new ScmlFormatException($"{fileName} uses a DTD, which is not allowed.");
        }
        catch (XmlException ex)
        {
            throw new ScmlFormatException($"{fileName} line {ex.LineNumber}, column {ex.LinePosition}: {Describe(ex)}.");
        }
    }

    private static string Describe(XmlException ex)
    {
        string what = ex.Message;
        string position = $" Line {ex.LineNumber}, position {ex.LinePosition}.";
        if (what.EndsWith(position, StringComparison.Ordinal))
            what = what[..^position.Length];
        return what.EndsWith('.') ? what[..^1] : what;
    }

    private sealed class Loader(string fileName)
    {
        private readonly List<(XElement Element, int Folder, int File)> objectRefs = [];

        public ScmlProject Project(XElement root)
        {
            if (root.Name != "spriter_data")
                throw Fail(root, "the root element is not spriter_data");
            var folders = new List<ScmlFolder>();
            foreach (var folder in root.Elements("folder"))
                folders.Add(Folder(folder));
            var entities = new List<ScmlEntity>();
            foreach (var entity in root.Elements("entity"))
                entities.Add(Entity(entity));
            CheckObjectRefs(folders);
            return new ScmlProject(Text(root, "generator_version", ""), folders, entities);
        }

        private ScmlFolder Folder(XElement e)
        {
            int id = Int(e, "id", 0);
            string name = Text(e, "name", "");
            var files = new List<ScmlFile>();
            foreach (var file in e.Elements("file"))
                files.Add(File(file));
            return new ScmlFolder(id, name, files);
        }

        private ScmlFile File(XElement e) =>
            new(
                Int(e, "id", 0),
                Text(e, "name", ""),
                Int(e, "width", 0),
                Int(e, "height", 0),
                Float(e, "pivot_x", 0f),
                Float(e, "pivot_y", 0f),
                Int(e, "offset_x", 0),
                Int(e, "offset_y", 0)
            );

        private ScmlEntity Entity(XElement e)
        {
            int id = Int(e, "id", 0);
            string name = Text(e, "name", "");
            var animations = new List<ScmlAnimation>();
            foreach (var animation in e.Elements("animation"))
                animations.Add(Animation(animation));
            return new ScmlEntity(id, name, animations);
        }

        private ScmlAnimation Animation(XElement e)
        {
            int id = Int(e, "id", 0);
            string name = Text(e, "name", "");
            int length = Int(e, "length", 0);
            int? interval = e.Attribute("interval") is null ? null : Int(e, "interval", 0);
            // Klei compares the attribute with "true" exactly.
            bool looping = e.Attribute("looping") is not { } loopingAttribute || loopingAttribute.Value == "true";
            var mainline = new List<ScmlMainlineKey>();
            if (e.Element("mainline") is { } mainlineElement)
            {
                bool first = true;
                foreach (var key in mainlineElement.Elements("key"))
                {
                    mainline.Add(MainlineKey(key, first));
                    first = false;
                }
            }
            var timelines = new List<ScmlTimeline>();
            foreach (var timeline in e.Elements("timeline"))
                timelines.Add(Timeline(timeline));
            return new ScmlAnimation(id, name, length, looping, interval, mainline, timelines);
        }

        private ScmlMainlineKey MainlineKey(XElement e, bool first)
        {
            int id = Int(e, "id", 0);
            int time = Time(e, first);
            var bones = new List<ScmlBoneRef>();
            var objects = new List<ScmlObjectRef>();
            foreach (var child in e.Elements())
            {
                if (child.Name == "bone_ref")
                    bones.Add(
                        new ScmlBoneRef(
                            Int(child, "id", 0),
                            Int(child, "parent", -1),
                            Int(child, "timeline", 0),
                            Int(child, "key", 0)
                        )
                    );
                else if (child.Name == "object_ref")
                    objects.Add(
                        new ScmlObjectRef(
                            Int(child, "id", 0),
                            Int(child, "parent", -1),
                            Int(child, "timeline", 0),
                            Int(child, "key", 0),
                            Int(child, "z_index", 0)
                        )
                    );
            }
            return new ScmlMainlineKey(id, time, bones, objects);
        }

        private ScmlTimeline Timeline(XElement e)
        {
            int id = Int(e, "id", 0);
            string? name = e.Attribute("name")?.Value;
            string objectType = Text(e, "object_type", "sprite");
            // Klei's is_valid_timeline: anything that is not "bone" is an object timeline.
            bool bone = objectType == "bone";
            var keys = new List<ScmlTimelineKey>();
            bool first = true;
            foreach (var key in e.Elements("key"))
            {
                keys.Add(TimelineKey(key, first, bone));
                first = false;
            }
            return new ScmlTimeline(id, name, objectType, keys);
        }

        private ScmlTimelineKey TimelineKey(XElement e, bool first, bool bone)
        {
            int id = Int(e, "id", 0);
            int time = Time(e, first);
            int spin = Int(e, "spin", 1);
            if (bone)
            {
                var b = e.Element("bone") ?? throw Fail(e, "the key has no bone");
                return new ScmlTimelineKey(id, time, spin, null, Bone(b));
            }
            var o = e.Element("object") ?? throw Fail(e, "the key has no object");
            return new ScmlTimelineKey(id, time, spin, Object(o), null);
        }

        private ScmlObject Object(XElement e)
        {
            var o = new ScmlObject(
                Int(e, "folder", 0),
                Int(e, "file", 0),
                FloatOrNull(e, "x"),
                FloatOrNull(e, "y"),
                FloatOrNull(e, "pivot_x"),
                FloatOrNull(e, "pivot_y"),
                Float(e, "angle", 0f),
                Float(e, "scale_x", 1f),
                Float(e, "scale_y", 1f),
                Float(e, "a", 1f)
            );
            objectRefs.Add((e, o.Folder, o.File));
            return o;
        }

        private ScmlBone Bone(XElement e) =>
            new(Float(e, "x", 0f), Float(e, "y", 0f), Float(e, "angle", 0f), Float(e, "scale_x", 1f), Float(e, "scale_y", 1f));

        // Klei keeps the first folder of a duplicated id, and the first file of a duplicated id within it.
        private void CheckObjectRefs(List<ScmlFolder> folders)
        {
            var files = new Dictionary<int, HashSet<int>>();
            foreach (var folder in folders)
                files.TryAdd(folder.Id, folder.Files.Select(f => f.Id).ToHashSet());
            foreach (var (element, folder, file) in objectRefs)
            {
                if (!files.TryGetValue(folder, out var ids))
                    throw Fail(element, $"the object names folder {folder}, which the project does not have");
                if (!ids.Contains(file))
                    throw Fail(element, $"the object names file {file} of folder {folder}, which the folder does not have");
            }
        }

        // A missing time means 0 on the first key of its parent only; Spriter omits it there.
        private int Time(XElement key, bool first)
        {
            if (key.Attribute("time") is null && !first)
                throw Fail(key, "the key has no time");
            return Int(key, "time", 0);
        }

        private static string Text(XElement e, string attribute, string fallback) => e.Attribute(attribute)?.Value ?? fallback;

        private int Int(XElement e, string attribute, int fallback)
        {
            if (e.Attribute(attribute) is not { } a)
                return fallback;
            if (int.TryParse(a.Value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int value))
                return value;
            throw Fail(e, $"the {e.Name.LocalName}'s {attribute} '{a.Value}' is not a whole number");
        }

        private float Float(XElement e, string attribute, float fallback) => FloatOrNull(e, attribute) ?? fallback;

        private float? FloatOrNull(XElement e, string attribute)
        {
            if (e.Attribute(attribute) is not { } a)
                return null;
            if (
                float.TryParse(a.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out float value)
                && float.IsFinite(value)
            )
                return value;
            throw Fail(e, $"the {e.Name.LocalName}'s {attribute} '{a.Value}' is not a number");
        }

        private ScmlFormatException Fail(XElement at, string what)
        {
            var line = (IXmlLineInfo)at;
            return new ScmlFormatException($"{fileName} line {line.LineNumber}, column {line.LinePosition}: {what}.");
        }
    }
}
