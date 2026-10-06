using Darkraise.Imaging.Adjustments;

namespace Darkraise.Imaging.Editor.Panels;

/// <summary>The four per-channel tabs map exactly onto CurvesParameters' four nullable slots.</summary>
public enum CurveChannel : byte
{
    Composite,
    Red,
    Green,
    Blue,
}

public sealed class CurvesEditorState
{
    public CurveModel Composite { get; } = new();
    public CurveModel Red { get; } = new();
    public CurveModel Green { get; } = new();
    public CurveModel Blue { get; } = new();

    public CurveChannel ActiveChannel { get; set; }

    public CurveModel Active =>
        ActiveChannel switch
        {
            CurveChannel.Red => Red,
            CurveChannel.Green => Green,
            CurveChannel.Blue => Blue,
            _ => Composite,
        };

    /// <summary>An untouched channel emits null, which is how the engine spells "no curve here".</summary>
    public CurvesParameters ToParameters() =>
        new(Definition(Composite), Definition(Red), Definition(Green), Definition(Blue));

    public void LoadFrom(CurvesParameters parameters)
    {
        ArgumentNullException.ThrowIfNull(parameters);
        Composite.LoadFrom(parameters.Composite);
        Red.LoadFrom(parameters.Red);
        Green.LoadFrom(parameters.Green);
        Blue.LoadFrom(parameters.Blue);
    }

    private static CurveDefinition? Definition(CurveModel model) =>
        model.IsIdentity ? null : model.ToDefinition();
}
