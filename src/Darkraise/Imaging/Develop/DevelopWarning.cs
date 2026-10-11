namespace Darkraise.Imaging.Develop;

/// <summary>
/// Warning codes a develop operation can attach to its <c>CommandResult</c>, per doc 00's
/// warnings-not-errors taxonomy: the operation succeeded, and the user is told something about it.
/// </summary>
public static class DevelopWarning
{
    /// <summary>
    /// The commit rewrote the base layer's pixels while other layers were stacked above it (spec
    /// §3.6). Those layers were painted, masked or blended against the OLD base, so they may read
    /// differently over the developed one. Nothing is lost -- the commit is one undo step.
    /// </summary>
    public const string BaseChangedUnderEdits = "BaseChangedUnderEdits";

    /// <summary>
    /// The commit rewrote the base layer from the pristine source Develop captured, discarding edits
    /// made to that layer since. Develop keeps its capture across commits on purpose -- that is what
    /// makes the parameters re-editable rather than compounding -- so a stroke painted on the base
    /// layer between two develop commits is replaced by the second one. Undo restores it.
    /// </summary>
    public const string BaseLayerEditsDiscarded = "BaseLayerEditsDiscarded";
}
