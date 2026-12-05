using System.IO;
using Darkraise.Games.SpaceRanger.Quests.Model;
using Darkraise.Games.SpaceRanger.Res.Formats.Qmm;

namespace Darkraise.Tests.Games.SpaceRanger.Quests;

/// <summary>Builds <c>.qmm</c> bytes field by field, for inputs no fixture has.</summary>
internal sealed class QuestBytes : IDisposable
{
    private readonly MemoryStream _stream = new();
    private readonly BinaryWriter _w;

    public QuestBytes() => _w = new BinaryWriter(_stream);

    public void Dispose() => _w.Dispose();

    public QuestBytes U32(uint v)
    {
        _w.Write(v);
        return this;
    }

    public QuestBytes I32(int v)
    {
        _w.Write(v);
        return this;
    }

    public QuestBytes U8(byte v)
    {
        _w.Write(v);
        return this;
    }

    public QuestBytes F64(double v)
    {
        _w.Write(v);
        return this;
    }

    public QuestBytes Str(string? v) => v is null ? I32(0) : RawString(1, v);

    public QuestBytes RawString(int flag, string text)
    {
        _w.Write(flag);
        _w.Write(text.Length);
        foreach (char c in text)
            _w.Write((ushort)c);
        return this;
    }

    public byte[] ToArray()
    {
        _w.Flush();
        return _stream.ToArray();
    }

    /// <summary>A version 6 header up to the parameter count. The caller writes the count, the parameters and
    /// <see cref="Substitutions"/>.</summary>
    public static QuestBytes V6Header() =>
        new QuestBytes()
            .U32(QmmHeaders.V6)
            .U8(31)
            .U8(1)
            .U8(64)
            .U8(7)
            .U8(31)
            .I32(0)
            .I32(1920)
            .I32(1080)
            .I32(10)
            .I32(8)
            .I32(0)
            .I32(50);

    public QuestBytes Substitutions() => Str("TS").Str("TP").Str("D").Str("M").Str("FP").Str("FS").Str("R");

    /// <summary>A version 6 quest up to and including the seven substitution strings, with no parameters. The caller
    /// continues with the location count, jump count, success text and task text.</summary>
    public static QuestBytes V6Preamble() => V6Header().I32(0).Substitutions();

    /// <summary>A parameter with the given type byte and unknown bytes, no ranges, and starting value <c>[0]</c>.</summary>
    public QuestBytes Parameter(byte type, byte unknown1, byte unknown2, byte unknown3) =>
        I32(0)
            .I32(10)
            .U8(type)
            .U8(unknown1)
            .U8(unknown2)
            .U8(unknown3)
            .U8(1)
            .U8(0)
            .U8(1)
            .I32(0)
            .U8(0)
            .Str("P")
            .Str("")
            .Str(null)
            .Str(null)
            .Str(null)
            .Str("[0]");

    /// <summary>A location with one text and the given changes, each a Units change with empty texts and no media.</summary>
    public QuestBytes Location(int id, QuestLocationType type, params (int Parameter, int Change)[] changes)
    {
        I32(0).I32(10).I32(20).I32(id).I32(0).U8((byte)type).I32(changes.Length);
        foreach (var (parameter, change) in changes)
            I32(parameter).I32(change).U8(0).U8(1).Str("").Str("").Str(null).Str(null).Str(null);
        return I32(1).Str("text").Str(null).Str(null).Str(null).U8(0).Str("");
    }

    /// <summary>A jump with no changes and one condition per listed parameter number, in the order given; each
    /// condition is range 0..10, must equal 5, must not be divisible by 3.</summary>
    public QuestBytes Jump(int id, int from, int to, params int[] conditionParameters)
    {
        F64(1.0).I32(0).I32(id).I32(from).I32(to).U8(0).I32(0).I32(5).I32(conditionParameters.Length);
        foreach (int parameter in conditionParameters)
            I32(parameter).I32(0).I32(10).I32(1).U8(1).I32(5).I32(1).U8(0).I32(3);
        return I32(0).Str("").Str("J").Str("").Str(null).Str(null).Str(null);
    }
}
