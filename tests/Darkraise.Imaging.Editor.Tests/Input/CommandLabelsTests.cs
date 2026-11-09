using Darkraise.Imaging.Editor.Input;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Input;

public sealed class CommandLabelsTests
{
    public static TheoryData<CommandId> EveryCommand()
    {
        var data = new TheoryData<CommandId>();
        foreach (var id in Enum.GetValues<CommandId>())
            data.Add(id);
        return data;
    }

    [Theory]
    [MemberData(nameof(EveryCommand))]
    public void A23_EveryCommand_HasAMenuLabel_ThatIsNotItsId(CommandId id)
    {
        string label = CommandLabels.MenuLabel(id);

        Assert.False(string.IsNullOrWhiteSpace(label));
        Assert.DoesNotMatch("[a-z][A-Z]", label);
        Assert.DoesNotContain("…", label, StringComparison.Ordinal);
    }

    [Fact]
    public void EveryMenuRow_IsNamedByItsOwnText()
    {
        var menus = EditorMenus.Build(new EditorMenuSource(new CommandDispatcher(), _ => null, EditorFeatures.All));

        foreach (var row in Rows(menus))
            Assert.Contains(row.Text.TrimEnd('…'), CommandLabels.MenuLabel(row.Command!.Value), StringComparison.Ordinal);
    }

    [Fact]
    public void ARefusal_NamesTheMenuLabel_AndEndsWithAFullStop()
    {
        Assert.Equal("Hide All isn't available in Develop.", Unavailable.Message(CommandId.AddLayerMaskHideAll, "in Develop"));
        Assert.Equal("Brush Tool isn't available right now.", Unavailable.Message(CommandId.ToolBrush, null));
    }

    private static IEnumerable<EditorMenuItem> Rows(IEnumerable<EditorMenuItem> items)
    {
        foreach (var item in items)
        {
            if (item.Command is not null)
                yield return item;
            foreach (var child in Rows(item.Children))
                yield return child;
        }
    }
}
