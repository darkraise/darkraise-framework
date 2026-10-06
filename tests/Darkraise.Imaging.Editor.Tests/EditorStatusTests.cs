using Darkraise.Imaging.Editor;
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
}
