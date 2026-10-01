using System;
using System.Collections.Generic;
using System.Linq;
using Darkraise.Games.SpaceRanger.Res.Formats.Qmm;
using Xunit;

namespace Darkraise.Tests.Games.SpaceRanger;

public sealed class QmmTextPatcherTests
{
    private static readonly Dictionary<QmmTextAddress, string> None = new();

    [Theory]
    [InlineData(0x423A35D6u)]
    [InlineData(0x423A35D7u)]
    [InlineData(0x069F6BD7u)]
    public void An_empty_patch_is_byte_identical(uint header)
    {
        var bytes = QmmReaderTests.BuildQuest(header);

        Assert.Equal(bytes, QmmTextPatcher.Apply(bytes, None));
    }

    [Fact]
    public void Replacements_read_back_and_keep_every_other_text()
    {
        var bytes = QmmReaderTests.BuildQuest(0x423A35D7u);

        var patched = QmmTextPatcher.Apply(
            bytes,
            new Dictionary<QmmTextAddress, string>
            {
                [new QmmTextAddress(QmmTextKind.Task, 0, 0)] = "Deliver the cargo",
                [new QmmTextAddress(QmmTextKind.LocationText, 0, 1)] = "Second\r\ntext, longer than before",
                [new QmmTextAddress(QmmTextKind.JumpDescription, 0, 0)] = "",
            }
        );

        var quest = QmmReader.Read(patched);
        Assert.Equal("Deliver the cargo", quest.TaskText);
        Assert.Equal(new[] { "Первый текст", "Second\r\ntext, longer than before" }, quest.Locations[0].Texts);
        Assert.Equal("", quest.Jumps[0].Description);
        Assert.Equal("Лететь", quest.Jumps[0].Text);
        Assert.Equal("Победа!", quest.SuccessText);
        Assert.Equal((1, 2), (quest.Jumps[0].FromLocationId, quest.Jumps[0].ToLocationId));
        Assert.True(QmmTextPatcher.SameOutsideTexts(bytes, patched));
    }

    [Theory]
    [InlineData(0x423A35D6u)]
    [InlineData(0x423A35D7u)]
    public void Bytes_around_a_replaced_string_are_unchanged(uint header)
    {
        var bytes = QmmReaderTests.BuildQuest(header);
        var task = QmmReader.ReadTexts(bytes).Single(s => s.Address.Kind == QmmTextKind.Task);

        var patched = QmmTextPatcher.Apply(bytes, new Dictionary<QmmTextAddress, string> { [task.Address] = "T" });

        int newLength = 8 + 2;
        Assert.Equal(bytes.AsSpan(0, task.Offset).ToArray(), patched.AsSpan(0, task.Offset).ToArray());
        Assert.Equal(bytes.AsSpan(task.Offset + task.Length).ToArray(), patched.AsSpan(task.Offset + newLength).ToArray());
    }

    [Fact]
    public void An_absent_string_becomes_present()
    {
        var bytes = QmmReaderTests.BuildQuest(0x423A35D6u, success: null);

        var patched = QmmTextPatcher.Apply(
            bytes,
            new Dictionary<QmmTextAddress, string> { [new QmmTextAddress(QmmTextKind.Success, 0, 0)] = "Victory" }
        );

        Assert.Equal("Victory", QmmReader.Read(patched).SuccessText);
    }

    [Fact]
    public void An_unknown_address_is_refused()
    {
        var bytes = QmmReaderTests.BuildQuest(0x423A35D6u);

        Assert.Throws<ArgumentException>(() =>
            QmmTextPatcher.Apply(
                bytes,
                new Dictionary<QmmTextAddress, string> { [new QmmTextAddress(QmmTextKind.LocationText, 5, 0)] = "x" }
            )
        );
    }

    [Fact]
    public void A_changed_byte_between_texts_is_seen()
    {
        var bytes = QmmReaderTests.BuildQuest(0x423A35D6u);
        var changed = (byte[])bytes.Clone();
        changed[8] ^= 0xFF;

        Assert.True(QmmTextPatcher.SameOutsideTexts(bytes, bytes));
        Assert.False(QmmTextPatcher.SameOutsideTexts(bytes, changed));
    }
}
