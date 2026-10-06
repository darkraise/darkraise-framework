using System.Diagnostics.CodeAnalysis;
using Darkraise.Imaging.Viewports;

namespace Darkraise.Imaging.Editor.Ports;

/// <summary>
/// The app-facing face of a ViewportView. Sealed engine types cannot be faked, so the canvas and the
/// frame pump bind to this instead. Member names mirror ViewportView one-for-one so the adapter reads
/// as a pass-through.
/// </summary>
public interface IFrameSource
{
    event Action<IFramePayload>? FrameAvailable;
    void Update(in ViewportSpec spec);
    void RequestFullFrame();
    void Suspend();

    [SuppressMessage(
        "Naming",
        "CA1716:Identifiers should not match keywords",
        Justification = "Mirrors ViewportView.Resume() one-for-one; renaming only this half of the "
            + "Suspend/Resume pair would obscure that the adapter is a pass-through."
    )]
    void Resume();
}
