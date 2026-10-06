using System.Collections.Immutable;
using Darkraise.Imaging.Editor;

namespace Darkraise.Imaging.Editor.Testing.Fakes;

/// <summary>An <see cref="IEditorSettingsStore"/> held in memory, starting from every default.</summary>
public sealed class FakeEditorSettingsStore : IEditorSettingsStore
{
    public EditorSettings Current { get; private set; } =
        new(
            new ToolOptionsSettings(),
            new ViewSettings(),
            new PanelLayoutSettings(),
            new ExportDefaultsSettings(),
            ImmutableDictionary<string, string?>.Empty
        );

    public event EventHandler? Changed;

    public void Update(Func<EditorSettings, EditorSettings> mutate)
    {
        Current = mutate(Current);
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
