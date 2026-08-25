namespace Darkraise.Win32UI.Layout.Graph;

/// <summary>A layout style. Deterministic: the same graph and options give the same result.</summary>
public interface IGraphLayout
{
    LayoutResult Compute(LayoutGraph graph);
}
