namespace Darkraise.Games.DontStarve.Anim.Scml;

using System.Globalization;
using System.Text;
using System.Xml;

/// <summary>Writes a Spriter project the way krane does: UTF-8 without a byte order mark, tab indentation.</summary>
public static class ScmlWriter
{
    public static void Write(Stream output, ScmlProject project)
    {
        using var text = new StreamWriter(output, new UTF8Encoding(false), bufferSize: -1, leaveOpen: true);
        // Written by hand: XmlWriter would spell the encoding "utf-8".
        text.Write("<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n");
        var settings = new XmlWriterSettings
        {
            OmitXmlDeclaration = true,
            Indent = true,
            IndentChars = "\t",
            NewLineChars = "\n",
        };
        using (var xml = XmlWriter.Create(text, settings))
        {
            xml.WriteStartElement("spriter_data");
            xml.WriteAttributeString("scml_version", "1.0");
            xml.WriteAttributeString("generator", "BrashMonkey Spriter");
            xml.WriteAttributeString("generator_version", project.GeneratorVersion);
            foreach (var folder in project.Folders)
                WriteFolder(xml, folder);
            foreach (var entity in project.Entities)
                WriteEntity(xml, entity);
            xml.WriteEndElement();
        }
        text.Write('\n');
    }

    private static void WriteFolder(XmlWriter xml, ScmlFolder folder)
    {
        xml.WriteStartElement("folder");
        Attribute(xml, "id", folder.Id);
        xml.WriteAttributeString("name", folder.Name);
        foreach (var file in folder.Files)
        {
            xml.WriteStartElement("file");
            Attribute(xml, "id", file.Id);
            xml.WriteAttributeString("name", file.Name);
            Attribute(xml, "width", file.Width);
            Attribute(xml, "height", file.Height);
            Attribute(xml, "pivot_x", file.PivotX);
            Attribute(xml, "pivot_y", file.PivotY);
            if (file.OffsetX != 0 || file.OffsetY != 0)
            {
                Attribute(xml, "offset_x", file.OffsetX);
                Attribute(xml, "offset_y", file.OffsetY);
            }
            xml.WriteEndElement();
        }
        xml.WriteEndElement();
    }

    private static void WriteEntity(XmlWriter xml, ScmlEntity entity)
    {
        xml.WriteStartElement("entity");
        Attribute(xml, "id", entity.Id);
        xml.WriteAttributeString("name", entity.Name);
        foreach (var animation in entity.Animations)
            WriteAnimation(xml, animation);
        xml.WriteEndElement();
    }

    private static void WriteAnimation(XmlWriter xml, ScmlAnimation animation)
    {
        xml.WriteStartElement("animation");
        Attribute(xml, "id", animation.Id);
        xml.WriteAttributeString("name", animation.Name);
        Attribute(xml, "length", animation.Length);
        if (animation.Interval is { } interval)
            Attribute(xml, "interval", interval);
        if (!animation.Looping)
            xml.WriteAttributeString("looping", "false");

        xml.WriteStartElement("mainline");
        foreach (var key in animation.Mainline)
        {
            xml.WriteStartElement("key");
            Attribute(xml, "id", key.Id);
            Attribute(xml, "time", key.Time);
            foreach (var bone in key.Bones)
            {
                xml.WriteStartElement("bone_ref");
                Attribute(xml, "id", bone.Id);
                if (bone.Parent >= 0)
                    Attribute(xml, "parent", bone.Parent);
                Attribute(xml, "timeline", bone.Timeline);
                Attribute(xml, "key", bone.Key);
                xml.WriteEndElement();
            }
            foreach (var obj in key.Objects)
            {
                xml.WriteStartElement("object_ref");
                Attribute(xml, "id", obj.Id);
                if (obj.Parent >= 0)
                    Attribute(xml, "parent", obj.Parent);
                Attribute(xml, "timeline", obj.Timeline);
                Attribute(xml, "key", obj.Key);
                Attribute(xml, "z_index", obj.ZIndex);
                xml.WriteEndElement();
            }
            xml.WriteEndElement();
        }
        xml.WriteEndElement();

        foreach (var timeline in animation.Timelines)
            WriteTimeline(xml, timeline);
        xml.WriteEndElement();
    }

    private static void WriteTimeline(XmlWriter xml, ScmlTimeline timeline)
    {
        xml.WriteStartElement("timeline");
        Attribute(xml, "id", timeline.Id);
        if (timeline.Name is not null)
            xml.WriteAttributeString("name", timeline.Name);
        if (timeline.ObjectType != "sprite")
            xml.WriteAttributeString("object_type", timeline.ObjectType);
        foreach (var key in timeline.Keys)
        {
            xml.WriteStartElement("key");
            Attribute(xml, "id", key.Id);
            Attribute(xml, "time", key.Time);
            Attribute(xml, "spin", key.Spin);
            if (key.Object is { } o)
            {
                xml.WriteStartElement("object");
                Attribute(xml, "folder", o.Folder);
                Attribute(xml, "file", o.File);
                OptionalAttribute(xml, "x", o.X);
                OptionalAttribute(xml, "y", o.Y);
                OptionalAttribute(xml, "pivot_x", o.PivotX);
                OptionalAttribute(xml, "pivot_y", o.PivotY);
                Attribute(xml, "angle", o.Angle);
                Attribute(xml, "scale_x", o.ScaleX);
                Attribute(xml, "scale_y", o.ScaleY);
                Attribute(xml, "a", o.Alpha);
                xml.WriteEndElement();
            }
            if (key.Bone is { } b)
            {
                xml.WriteStartElement("bone");
                Attribute(xml, "x", b.X);
                Attribute(xml, "y", b.Y);
                Attribute(xml, "angle", b.Angle);
                Attribute(xml, "scale_x", b.ScaleX);
                Attribute(xml, "scale_y", b.ScaleY);
                xml.WriteEndElement();
            }
            xml.WriteEndElement();
        }
        xml.WriteEndElement();
    }

    private static void Attribute(XmlWriter xml, string name, int value) =>
        xml.WriteAttributeString(name, value.ToString(CultureInfo.InvariantCulture));

    private static void Attribute(XmlWriter xml, string name, float value) =>
        xml.WriteAttributeString(name, value.ToString("R", CultureInfo.InvariantCulture));

    private static void OptionalAttribute(XmlWriter xml, string name, float? value)
    {
        if (value is { } v)
            Attribute(xml, name, v);
    }
}
