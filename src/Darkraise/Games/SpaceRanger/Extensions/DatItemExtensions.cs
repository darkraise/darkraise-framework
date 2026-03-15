using Darkraise.Extensions;
using Darkraise.Games.SpaceRanger.Enums;
using Darkraise.Games.SpaceRanger.Models;

namespace Darkraise.Games.SpaceRanger.Extensions;

/// <summary>
/// Extensions for DatItem manipulation.
/// </summary>
public static class DatItemExtensions
{
    public static bool IsSameItem(this DatItem thisItem, DatItem other) =>
        thisItem.Type == other.Type && thisItem.Path == other.Path;

    /// <summary>
    /// Flattens the item tree into a list of pair items.
    /// </summary>
    public static List<DatItem> Flatten(this DatItem datItem)
    {
        var result = new List<DatItem>();

        foreach (var child in datItem.Children)
        {
            if (child.Type == DatItemType.Pair)
                result.Add(child);
            else
                result.AddRange(child.Flatten());
        }

        return result;
    }

    /// <summary>
    /// Converts item to binary format.
    /// </summary>
    public static byte[] ToBytes(this DatItem datItem, SupportedFormats format)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        datItem.ToStream(writer, format);
        return stream.ToArray();
    }

    /// <summary>
    /// Writes item to binary stream.
    /// </summary>
    public static void ToStream(this DatItem datItem, BinaryWriter stream, SupportedFormats format)
    {
        if (datItem.Level > -1)
        {
            stream.Write((byte)datItem.Type);
            stream.WriteWideString(datItem.Name);
        }

        if (datItem.Type == DatItemType.Pair)
        {
            stream.WriteWideString(datItem.Value);
        }
        else if (datItem.Type == DatItemType.Block)
        {
            if (format.In(SupportedFormats.HDMain, SupportedFormats.ReloadMain, SupportedFormats.SR1))
            {
                stream.Write(datItem.Sorted);
            }
            stream.Write((uint)datItem.Children.Count);

            if (format.In(SupportedFormats.HDMain, SupportedFormats.ReloadMain, SupportedFormats.SR1) && datItem.Sorted)
            {
                var gloIndex = 0;
                var locIndex = 0;
                var name = "\0";
                foreach (var child in datItem.Children)
                {
                    if (child.Name == name)
                    {
                        gloIndex = 0;
                        locIndex += 1;
                    }
                    else
                    {
                        locIndex = 0;
                        gloIndex = datItem.Children.Count(x => x.Name == name);
                    }
                    name = child.Name;
                    stream.Write((uint)locIndex);
                    stream.Write((uint)gloIndex);
                    child.ToStream(stream, format);
                }
            }
            else
            {
                foreach (var child in datItem.Children)
                {
                    child.ToStream(stream, format);
                }
            }
        }
        else
        {
            throw new InvalidDataException();
        }
    }
}
