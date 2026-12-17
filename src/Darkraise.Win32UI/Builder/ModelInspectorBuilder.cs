namespace Darkraise.Win32UI.Builder;

using Darkraise.Models;
using Darkraise.Win32UI.Controls;

/// <summary>Builds a <see cref="ModelInspector"/>.</summary>
public class ModelInspectorBuilder : ViewBuilder<ModelInspector, ModelInspectorBuilder>
{
    public ModelInspectorBuilder()
        : base(new ModelInspector()) { }

    /// <summary>The model listed; null shows the empty text.</summary>
    public ModelInspectorBuilder Model(Model? model)
    {
        Control.Model = model;
        return this;
    }

    /// <summary>The text shown, centred and muted, without a model.</summary>
    public ModelInspectorBuilder EmptyText(string text)
    {
        Control.EmptyText = text;
        return this;
    }

    /// <summary>Called with the image's index when a loaded texture slot is activated.</summary>
    public ModelInspectorBuilder OnTextureActivated(Action<int> handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        Control.TextureActivated += (_, e) => handler(e.Image);
        return this;
    }
}
