using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Diagnostics;

namespace Darkraise.Win32UI.Scenes;

internal interface ISceneHost
{
    (int Width, int Height) LogicalClientSize { get; }

    void Mount(Control root);

    void Unmount();

    // Scripted hosts may supply a completed sample directly from Paint.
    void BeginStep(int index) { }

    void Advance(TimeSpan duration);

    FrameTimings? Paint();

    // Why the frame just painted cannot count (input reached the window), or null.
    string? Interference() => null;
}
