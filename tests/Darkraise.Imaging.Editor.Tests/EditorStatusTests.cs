using Darkraise.Imaging.Editor;
using Darkraise.Imaging.Editor.Tools;
using Darkraise.Win32UI.Controls;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests;

public sealed class EditorStatusTests
{
    [Fact]
    public void EveryWriteRaisesItsProperty_EvenWhenTheValueIsUnchanged()
    {
        var status = new EditorStatus();
        var raised = new List<string?>();
        status.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        status.Message = "Nothing to undo in Develop";
        status.Message = "Nothing to undo in Develop";
        status.ZoomPercent = 100;
        status.Document = null;

        Assert.Equal(
            [
                nameof(EditorStatus.Message),
                nameof(EditorStatus.Message),
                nameof(EditorStatus.ZoomPercent),
                nameof(EditorStatus.Document),
            ],
            raised
        );
    }

    [Fact]
    public void ANullMessageReadsAsEmpty()
    {
        var status = new EditorStatus { Message = "Saved" };

        status.Message = null!;

        Assert.Equal("", status.Message);
    }

    [Fact]
    public void HintAndModifiersRaiseOnEveryWrite_EvenWhenUnchanged()
    {
        var status = new EditorStatus();
        var raised = new List<string?>();
        status.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        status.Hint = "Drag to paint.";
        status.Hint = "Drag to paint.";
        status.Modifiers = KeyModifiers.Shift;
        status.Modifiers = KeyModifiers.Shift;

        Assert.Equal(
            [
                nameof(EditorStatus.Hint),
                nameof(EditorStatus.Hint),
                nameof(EditorStatus.Modifiers),
                nameof(EditorStatus.Modifiers),
            ],
            raised
        );
        Assert.Equal(KeyModifiers.Shift, status.Modifiers);
    }

    [Fact]
    public void ANewStatusHasNoHintAndNoKeys_AndANullHintReadsAsEmpty()
    {
        var status = new EditorStatus();
        Assert.Equal("", status.Hint);
        Assert.Equal(KeyModifiers.None, status.Modifiers);

        status.Hint = "Drag to paint.";
        status.Hint = null!;

        Assert.Equal("", status.Hint);
    }

    [Fact]
    public void AToolWithNothingToSayHasAnEmptyHint()
    {
        IToolController tool = new PlaceholderToolController(ToolId.Brush);

        Assert.Equal("", tool.HintFor(KeyModifiers.Shift | KeyModifiers.Alt));
    }
}
