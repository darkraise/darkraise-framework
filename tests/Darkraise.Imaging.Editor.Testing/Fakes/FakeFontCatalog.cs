using Darkraise.Imaging.Editor.Ports;

namespace Darkraise.Imaging.Editor.Testing.Fakes;

/// <summary>
/// A font list a test names itself, so a picker or a style view-model never has to ask the machine what
/// it has installed — the answer differs between machines and would make an assertion about the picker's
/// contents a statement about the runner instead.
/// </summary>
public sealed class FakeFontCatalog(params string[] families) : IFontCatalogPort
{
    public IReadOnlyList<string> Families { get; } = families;
}
