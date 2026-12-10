using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Diagnostics;

namespace Darkraise.Win32UI.Scenes;

internal interface ISceneHost
{
    (int Width, int Height) LogicalClientSize { get; }

    void Mount(Control root);

    void Unmount();

    void Advance(TimeSpan duration);

    FrameTimings? Paint();
}
