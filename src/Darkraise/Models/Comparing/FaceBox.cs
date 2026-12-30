using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace Darkraise.Models.Comparing;

/// <summary>Where a figure's face is in one of its reference pictures.</summary>
/// <param name="View">The view's name.</param>
/// <param name="Left">The first column, in dots from the figure's middle; below 0 left of it in the picture.</param>
/// <param name="Top">The first row.</param>
/// <param name="Right">The column behind the last, in dots from the figure's middle.</param>
/// <param name="Bottom">The row behind the last.</param>
[Experimental("DRMODEL001")]
public sealed record FaceBox(string View, double Left, double Top, double Right, double Bottom)
{
    /// <summary>The box as it is typed: <c>front:-18,30,18,66</c>.</summary>
    public override string ToString() =>
        string.Create(CultureInfo.InvariantCulture, $"{View}:{Left:0.###},{Top:0.###},{Right:0.###},{Bottom:0.###}");
}
