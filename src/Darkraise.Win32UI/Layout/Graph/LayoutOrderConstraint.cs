namespace Darkraise.Win32UI.Layout.Graph;

/// <summary><see cref="BeforeId"/> must sort strictly before <see cref="AfterId"/> under the
/// comparator (Y, then X) in the result. Both must be anchors.</summary>
public readonly record struct LayoutOrderConstraint(string BeforeId, string AfterId);
