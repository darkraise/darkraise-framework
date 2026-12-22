// Origin: https://github.com/harfbuzz/ttf-parser/blob/v0.25.1/src/tables/post.rs
// Version: ttf-parser 0.25.1, ported to C#.
// Licence: MIT (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging;

namespace Darkraise.Text.Fonts.Sfnt;

internal sealed record PostTable(bool IsMonospaced, int UnderlinePosition, int UnderlineThickness)
{
    public const int HeaderBytes = 32;

    public static PostTable Parse(ReadOnlySpan<byte> data)
    {
        if (data.Length < HeaderBytes)
        {
            throw new MalformedFileException($"The post table has {data.Length} bytes; it needs {HeaderBytes}.");
        }

        var reader = new FontReader(data, "post table");
        uint version = reader.ReadUInt32();
        if (version is not (0x00010000 or 0x00020000 or 0x00025000 or 0x00030000 or 0x00040000))
        {
            throw new MalformedFileException($"The post table has the version 0x{version:X8}.");
        }

        reader.Skip(4);
        int position = reader.ReadInt16();
        int thickness = reader.ReadInt16();
        return new PostTable(reader.ReadUInt32() != 0, position, thickness);
    }
}
