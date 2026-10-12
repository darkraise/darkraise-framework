using System;
using System.IO;
using System.Linq;
using System.Text;
using Darkraise.Games.SpaceRanger.Res;
using Darkraise.Games.SpaceRanger.Res.Formats.Qmm;
using Xunit;

namespace Darkraise.Tests.Games.SpaceRanger;

public sealed class QmmReaderTests
{
    private sealed class Writer : IDisposable
    {
        private readonly MemoryStream _stream = new();
        private readonly BinaryWriter _w;

        public Writer() => _w = new BinaryWriter(_stream, Encoding.Unicode, leaveOpen: true);

        public void Dispose() => _w.Dispose();

        public Writer U32(uint v)
        {
            _w.Write(v);
            return this;
        }

        public Writer I32(int v)
        {
            _w.Write(v);
            return this;
        }

        public Writer U8(byte v)
        {
            _w.Write(v);
            return this;
        }

        public Writer F64(double v)
        {
            _w.Write(v);
            return this;
        }

        public Writer Str(string? v)
        {
            if (v is null)
            {
                _w.Write(0);
                return this;
            }
            _w.Write(1);
            _w.Write(v.Length);
            _w.Write(Encoding.Unicode.GetBytes(v));
            return this;
        }

        public byte[] ToArray()
        {
            _w.Flush();
            return _stream.ToArray();
        }
    }

    /// <summary>One parameter with one range, two locations (the first with two texts and a
    /// parameter change), one jump with one condition and one change — every text slot the reader
    /// keeps, laid out as TGE writes version 6 and 7.</summary>
    internal static byte[] BuildQuest(uint header, string? success = "Победа!")
    {
        using var w = new Writer().U32(header);
        if (header != 0x423A35D6u)
            w.I32(1).I32(0).Str(null);
        w.U8(1).U8(0).U8(64).U8(1).U8(4);
        w.I32(0).I32(800).I32(600).I32(30).I32(24).I32(0).I32(50);
        w.I32(1);
        w.I32(0).I32(100).U8(0).U8(0).U8(0).U8(0).U8(1).U8(0).U8(1);
        w.I32(1).U8(0).Str("Деньги");
        w.I32(0).I32(100).Str("Деньги: <>");
        w.Str("Вы разорены").Str(null).Str(null).Str(null).Str("[0..0]");
        for (int i = 0; i < 7; i++)
            w.Str("x");
        w.I32(2).I32(1);
        w.Str(success).Str("Доставьте груз");
        w.I32(0).I32(10).I32(20).I32(1).I32(0).U8(1);
        w.I32(1).I32(1).I32(5).U8(0).U8(1).Str("").Str("Кончились деньги").Str(null).Str(null).Str(null);
        w.I32(2).Str("Первый текст").Str(null).Str(null).Str(null).Str("Второй текст").Str(null).Str(null).Str(null);
        w.U8(0).Str("");
        w.I32(0).I32(30).I32(40).I32(2).I32(0).U8(3);
        w.I32(0);
        w.I32(1).Str("Финал").Str(null).Str(null).Str(null);
        w.U8(0).Str("");
        w.F64(1.0).I32(0).I32(7).I32(1).I32(2).U8(0).I32(0).I32(0);
        w.I32(1).I32(1).I32(0).I32(100).I32(1).U8(1).I32(5).I32(0).U8(0);
        w.I32(1).I32(1).I32(-5).U8(0).U8(1).Str("").Str("Штраф").Str(null).Str(null).Str(null);
        w.Str("").Str("Лететь").Str("Вы летите").Str(null).Str(null).Str(null);
        return w.ToArray();
    }

    [Theory]
    [InlineData(0x423A35D6u, 6)]
    [InlineData(0x423A35D7u, 7)]
    [InlineData(0x069F6BD7u, 7)]
    public void Reads_player_visible_texts(uint header, int version)
    {
        var quest = QmmReader.Read(BuildQuest(header));

        Assert.Equal(version, quest.Version);
        Assert.Equal("Доставьте груз", quest.TaskText);
        Assert.Equal("Победа!", quest.SuccessText);
        var parameter = Assert.Single(quest.Parameters);
        Assert.Equal("Деньги", parameter.Name);
        Assert.Equal("Вы разорены", parameter.CritText);
        var range = Assert.Single(parameter.Ranges);
        Assert.Equal((0, 100, "Деньги: <>"), (range.From, range.To, range.Text));
        Assert.Equal(2, quest.Locations.Count);
        Assert.Equal(1, quest.Locations[0].Id);
        Assert.Equal(new[] { "Первый текст", "Второй текст" }, quest.Locations[0].Texts);
        var change = Assert.Single(quest.Locations[0].Changes);
        Assert.Equal((1, "Кончились деньги"), (change.ParameterNumber, change.CritText));
        Assert.Equal(2, quest.Locations[1].Id);
        Assert.Equal(new[] { "Финал" }, quest.Locations[1].Texts);
        Assert.Empty(quest.Locations[1].Changes);
        var jump = Assert.Single(quest.Jumps);
        Assert.Equal((7, "Лететь", "Вы летите"), (jump.Id, jump.Text, jump.Description));
        Assert.Equal((1, 2), (jump.FromLocationId, jump.ToLocationId));
        Assert.Equal("Штраф", Assert.Single(jump.Changes).CritText);
    }

    [Fact]
    public void Rejects_an_unknown_header()
    {
        var bytes = BuildQuest(0x423A35D6u);
        BitConverter.GetBytes(0x423A35D4u).CopyTo(bytes, 0);

        var ex = Assert.Throws<ResFormatException>(() => QmmReader.Read(bytes));

        Assert.Contains("423A35D4", ex.Message);
    }

    [Fact]
    public void Rejects_trailing_bytes()
    {
        var bytes = BuildQuest(0x423A35D6u);
        Array.Resize(ref bytes, bytes.Length + 1);

        Assert.Throws<ResFormatException>(() => QmmReader.Read(bytes));
    }

    [Fact]
    public void Rejects_truncated_data()
    {
        var bytes = BuildQuest(0x423A35D7u);

        Assert.Throws<ResFormatException>(() => QmmReader.Read(bytes.AsSpan(0, bytes.Length - 3)));
    }

    [Theory]
    [InlineData(0x423A35D6u)]
    [InlineData(0x423A35D7u)]
    public void ReadTexts_lists_every_kept_text_with_its_address_and_bytes(uint header)
    {
        var bytes = BuildQuest(header);

        var spans = QmmReader.ReadTexts(bytes);

        var expected = new (QmmTextKind, int, int, string)[]
        {
            (QmmTextKind.ParameterName, 0, 0, "Деньги"),
            (QmmTextKind.ParameterRange, 0, 0, "Деньги: <>"),
            (QmmTextKind.ParameterCrit, 0, 0, "Вы разорены"),
            (QmmTextKind.Success, 0, 0, "Победа!"),
            (QmmTextKind.Task, 0, 0, "Доставьте груз"),
            (QmmTextKind.LocationChangeCrit, 0, 0, "Кончились деньги"),
            (QmmTextKind.LocationText, 0, 0, "Первый текст"),
            (QmmTextKind.LocationText, 0, 1, "Второй текст"),
            (QmmTextKind.LocationText, 1, 0, "Финал"),
            (QmmTextKind.JumpChangeCrit, 0, 0, "Штраф"),
            (QmmTextKind.JumpText, 0, 0, "Лететь"),
            (QmmTextKind.JumpDescription, 0, 0, "Вы летите"),
        };
        Assert.Equal(expected, spans.Select(s => (s.Address.Kind, s.Address.Owner, s.Address.Index, s.Text)).ToArray());
        foreach (var span in spans)
        {
            Assert.Equal(1, BitConverter.ToInt32(bytes, span.Offset));
            Assert.Equal(span.Text.Length, BitConverter.ToInt32(bytes, span.Offset + 4));
            Assert.Equal(8 + 2 * span.Text.Length, span.Length);
        }
    }

    [Fact]
    public void ReadTexts_reports_an_absent_string_as_its_flag_alone()
    {
        var bytes = BuildQuest(0x423A35D6u, success: null);

        var success = QmmReader.ReadTexts(bytes).Single(s => s.Address.Kind == QmmTextKind.Success);

        Assert.Equal(("", 4), (success.Text, success.Length));
        Assert.Equal(0, BitConverter.ToInt32(bytes, success.Offset));
    }

    [Fact]
    public void ReadTexts_rejects_truncated_data()
    {
        var bytes = BuildQuest(0x423A35D7u);

        Assert.Throws<ResFormatException>(() => QmmReader.ReadTexts(bytes.AsSpan(0, bytes.Length - 3)));
    }
}
