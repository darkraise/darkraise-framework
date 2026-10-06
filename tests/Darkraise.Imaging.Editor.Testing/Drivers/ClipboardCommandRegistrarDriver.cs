using Darkraise.Imaging.Documents;

namespace Darkraise.Imaging.Editor.Testing;

/// <summary>The clipboard registrar's layer-selection delegate, as the host wired it (D-ED9).</summary>
public static class ClipboardCommandRegistrarDriver
{
    public static Action<LayerId> SelectLayerForTest(this ClipboardCommandRegistrar registrar) =>
        registrar.SelectLayerForTest;
}
