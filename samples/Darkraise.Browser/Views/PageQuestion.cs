namespace Darkraise.Browser.Views;

/// <summary>What a page asks for and the user decides, in a bar over the page.</summary>
/// <param name="Text">The question, safe to show. It names the site.</param>
/// <param name="Yes">What the button that agrees says.</param>
/// <param name="Accept">What the user's click does.</param>
/// <param name="Refuse">What everything else does.</param>
internal sealed record PageQuestion(string Text, string Yes, Action Accept, Action Refuse);
