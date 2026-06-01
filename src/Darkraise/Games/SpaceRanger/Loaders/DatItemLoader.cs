using Darkraise.Games.SpaceRanger.Cryptography;
using Darkraise.Games.SpaceRanger.Enums;
using Darkraise.Games.SpaceRanger.Extensions;
using Darkraise.Games.SpaceRanger.Models;

namespace Darkraise.Games.SpaceRanger.Loaders;

/// <summary>
/// Loads DatItem structures from binary streams.
/// </summary>
public static class DatItemLoader
{
    public static DatItem FromStream(
        BinaryReader stream,
        SupportedFormats format,
        int level = -1,
        DatItem? parent = null,
        int depth = 0
    )
    {
        if (depth > 100)
            throw new InvalidDataException("DAT file exceeds maximum nesting depth.");

        var result = new DatItem
        {
            Type = (DatItemType)stream.ReadByte(),
            Name = stream.ReadWideString(),
            Level = level,
            Parent = parent,
        };

        result.Path = string.IsNullOrEmpty(parent?.Path) ? result.Name : $"{parent.Path}.{result.Name}";

        if (result.Type == DatItemType.Pair)
        {
            result.Value = stream.ReadWideString();
        }
        else if (result.Type == DatItemType.Block)
        {
            if (!DatCryptor.CacheFormats.Contains(format))
                result.Sorted = stream.ReadBoolean();

            var childCount = stream.ReadUInt32();

            for (var i = 0; i < childCount; i++)
            {
                if (result.Sorted)
                {
                    stream.ReadUInt32();
                    stream.ReadUInt32();
                }
                var child = FromStream(stream, format, level + 1, result, depth + 1);
                result.Children.Add(child);
            }
        }
        else
        {
            throw new InvalidDataException();
        }

        return result;
    }

    public static DatItem FromBytes(byte[] data, SupportedFormats format)
    {
        using var stream = new MemoryStream(data);
        using var reader = new BinaryReader(stream);
        return FromStream(reader, format);
    }
}
