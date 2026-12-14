namespace Darkraise.Win32UI.Builder;

using Darkraise.Models;
using Darkraise.Models.Editing;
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

    /// <summary>Sets the lights the model is drawn under in the shaded modes.</summary>
    public ModelViewBuilder Lighting(RenderLighting lighting)
    {
        Control.Lighting = lighting;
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

    /// <summary>Sets what the left mouse button does.</summary>
    public ModelViewBuilder Tool(ModelViewTool tool)
    {
        Control.Tool = tool;
        return this;
    }

    /// <summary>Sets the points drawn as dots with their labels over the frame.</summary>
    public ModelViewBuilder Markers(IReadOnlyList<ModelMarker> markers)
    {
        Control.Markers = markers;
        return this;
    }

    /// <summary>Sets the brush's radius in the model's units.</summary>
    public ModelViewBuilder BrushRadius(float radius)
    {
        Control.BrushRadius = radius;
        return this;
    }

    /// <summary>Sets the morph target weights by target name; null for none.</summary>
    public ModelViewBuilder MorphWeights(IReadOnlyDictionary<string, float>? weights)
    {
        Control.MorphWeights = weights;
        return this;
    }

    /// <summary>Sets the local transforms that replace the nodes' rest transforms, by node index; null for none.</summary>
    public ModelViewBuilder NodeOverrides(IReadOnlyDictionary<int, NodeTransform>? overrides)
    {
        Control.NodeOverrides = overrides;
        return this;
    }

    /// <summary>Sets the node the manipulator acts on, or -1 for none.</summary>
    public ModelViewBuilder SelectedNode(int node)
    {
        Control.SelectedNode = node;
        return this;
    }

    /// <summary>Calls <paramref name="handler"/> when a click of the pick tool hits the mesh.</summary>
    public ModelViewBuilder OnPicked(Action<PickHit> handler)
    {
        Control.Picked += handler;
        return this;
    }

    /// <summary>Calls <paramref name="handler"/> when the selected node changed.</summary>
    public ModelViewBuilder OnSelectedNodeChanged(Action<int> handler)
    {
        Control.SelectedNodeChanged += handler;
        return this;
    }

    /// <summary>Calls <paramref name="handler"/> while a manipulator changes a node's local transform.</summary>
    public ModelViewBuilder OnNodeTransformed(Action<int, NodeTransform> handler)
    {
        Control.NodeTransformed += handler;
        return this;
    }

    /// <summary>Calls <paramref name="handler"/> when a manipulator drag that changed a node ends.</summary>
    public ModelViewBuilder OnNodeTransformCommitted(Action<int, NodeTransform> handler)
    {
        Control.NodeTransformCommitted += handler;
        return this;
    }

    /// <summary>Calls <paramref name="handler"/> for each step of a brush dragged over the mesh.</summary>
    public ModelViewBuilder OnBrushStroke(Action<ModelBrushStroke> handler)
    {
        Control.BrushStroke += handler;
        return this;
    }
}
