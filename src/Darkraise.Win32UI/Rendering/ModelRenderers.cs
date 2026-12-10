using Darkraise.Models.Rendering;

namespace Darkraise.Win32UI.Rendering;

/// <summary>Chooses the renderer a model view draws with.</summary>
public static class ModelRenderers
{
    /// <summary>The Direct3D 11 renderer when a hardware device can be created, else the software renderer.</summary>
    public static IModelRenderer CreateDefault() => CreateDefault(() => Direct3DRenderer.TryCreate());

    internal static IModelRenderer CreateDefault(Func<IModelRenderer?> direct3D) => direct3D() ?? new SoftwareRenderer();
}
