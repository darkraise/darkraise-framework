namespace Darkraise.Win32UI.Builder;

using Darkraise.Models;
using Darkraise.Models.Rendering;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;

/// <summary>Fluent builder for <see cref="ModelView"/>.</summary>
public class ModelViewBuilder : ViewBuilder<ModelView, ModelViewBuilder>
{
    public ModelViewBuilder()
        : base(new ModelView()) { }

    /// <summary>Sets the model shown; it is prepared off the UI thread.</summary>
    public ModelViewBuilder Model(Model? model)
    {
        Control.Model = model;
        return this;
    }

    /// <summary>Sets the renderer that prepares and draws the model.</summary>
    public ModelViewBuilder Renderer(IModelRenderer renderer)
    {
        Control.Renderer = renderer;
        return this;
    }

    /// <summary>Sets how surfaces are drawn.</summary>
    public ModelViewBuilder Mode(RenderMode mode)
    {
        Control.Mode = mode;
        return this;
    }

    /// <summary>Sets whether the floor grid with the X and Z axes is drawn.</summary>
    public ModelViewBuilder ShowGrid(bool show = true)
    {
        Control.ShowGrid = show;
        return this;
    }

    /// <summary>Sets whether the orientation gizmo is drawn.</summary>
    public ModelViewBuilder ShowAxes(bool show = true)
    {
        Control.ShowAxes = show;
        return this;
    }

    /// <summary>Sets whether the skeleton is drawn over the model.</summary>
    public ModelViewBuilder ShowSkeleton(bool show = true)
    {
        Control.ShowSkeleton = show;
        return this;
    }

    /// <summary>Sets the colour behind the model; null for the theme's sunken surface.</summary>
    public ModelViewBuilder Background(Color? color)
    {
        Control.BackgroundColor = color;
        return this;
    }

    /// <summary>Sets the text shown while there is no model.</summary>
    public ModelViewBuilder EmptyText(string text)
    {
        Control.EmptyText = text;
        return this;
    }
}
