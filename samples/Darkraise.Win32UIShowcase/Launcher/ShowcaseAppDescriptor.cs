namespace Darkraise.Win32UIShowcase.Launcher;

using Darkraise.Win32UI.Controls;

/// <summary>
/// One launcher card (shared doc §1.2): key, display metadata, and the open delegate.
/// <see cref="Mark"/> is the letter-tile glyph for the <c>AppMark</c> apps; empty means
/// the card uses its stock <see cref="Icon"/> tinted Primary (the dashboard).
/// </summary>
public sealed record ShowcaseAppDescriptor(
    string Key,
    string Title,
    string Tagline,
    IconKind Icon,
    string Mark,
    int Stage,
    Func<Window> Open
);
