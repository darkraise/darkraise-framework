namespace Darkraise.Web;

/// <summary>
/// One act of the user, a button or a key going down or an address given, and what scripts have had of it. Letting the button
/// go and holding the key are the same act. A page begins with one, so that what needs no act happens once without any.
/// </summary>
internal sealed class UserAct
{
    /// <summary>Gets or sets whether a file was given to save.</summary>
    public bool HasSavedFile { get; set; }

    /// <summary>Gets or sets whether an address of another program was given to the host.</summary>
    public bool HasOpenedProgram { get; set; }

    /// <summary>Gets or sets whether the page had the user asked to send a form again.</summary>
    public bool HasAskedToResend { get; set; }

    /// <summary>Gets or sets what the user said when the page wanted to be asked before it goes; null when it was not asked.</summary>
    public bool? MayLeave { get; set; }
}
