using Darkraise.Imaging;
using Darkraise.Imaging.Editor.Ports;
using Darkraise.Imaging.Formats.Dcp;

namespace Darkraise.Imaging.Editor.Testing;

/// <summary>The open port's internal camera-profile scan seam (D-ED9).</summary>
public static class EngineDocumentOpenPortDriver
{
    public static EngineDocumentOpenPort Create(
        EngineRuntime engine,
        Action<Action>? post,
        Func<Task<CameraProfileStore>> scanCameraProfilesAsync
    ) => new(engine, post, scanCameraProfilesAsync);
}
