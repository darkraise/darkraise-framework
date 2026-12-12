using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.LayoutPrimitives;

namespace Darkraise.Win32UI.Scenes;

internal static class AnimationScene
{
    private const int Spinners = 24;
    private const int ProgressBars = 24;
    private const int Skeletons = 12;

    internal static BuiltScene Build()
    {
        var panel = new WrapPanel();
        for (int i = 0; i < Spinners; i++)
            panel.Add(new Spinner());
        for (int i = 0; i < ProgressBars; i++)
            panel.Add(new ProgressBar { IsIndeterminate = true, Width = 120 });
        for (int i = 0; i < Skeletons; i++)
            panel.Add(new Skeleton { Width = 120, Height = 16 });

        return new BuiltScene(panel, _ => { }, ActionIsAdvance: true);
    }
}
