using Darkraise.Win32UI.Controls;

namespace Darkraise.Win32UI.Scenes;

internal sealed record BuiltScene(Control Root, Action<int> Step, bool ActionIsAdvance = false);

internal sealed record SceneDefinition(string Id, int Frames, Func<BuiltScene> Build);

internal static class SceneCatalog
{
    internal static IReadOnlyList<SceneDefinition> All { get; } = [new SceneDefinition("cards-50", 200, CardsScene.Build)];

    internal static IReadOnlyList<string> Ids { get; } = [.. All.Select(scene => scene.Id)];
}

internal static class SceneTree
{
    internal static int Count(Control root)
    {
        int count = 1;
        if (root is ContainerControl container)
        {
            foreach (Control child in container.Children)
                count += Count(child);
        }

        return count;
    }
}
