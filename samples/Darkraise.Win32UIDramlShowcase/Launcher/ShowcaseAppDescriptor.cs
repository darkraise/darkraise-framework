namespace Darkraise.Win32UIDramlShowcase.Launcher;

using Darkraise.Win32UI.Controls;

/// <summary>
/// One launcher card: key, display metadata, and the open delegate. <see cref="Mark"/> is the
/// letter-tile glyph for the <c>AppMark</c> apps; empty means the card uses its stock
/// <see cref="Icon"/> tinted Primary.
/// </summary>
public sealed record ShowcaseAppDescriptor(
    string Key,
    string Title,
    string Tagline,
    IconKind Icon,
    string Mark,
    Func<Window> Open
);
