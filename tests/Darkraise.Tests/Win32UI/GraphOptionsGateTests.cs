namespace Darkraise.Tests.Win32UI;

using System.Reflection;
using Darkraise.Win32UI.Controls;

public class GraphOptionsGateTests
{
    /// <summary>
    /// The phase-1 exit criterion, made executable: every public settable member on NodeGraph that
    /// is configuration must be a forwarder onto an options group, which is exactly the set marked
    /// [Obsolete]. Members listed below are not configuration -- they are content, geometry or control state.
    /// </summary>
    [Fact]
    public void EveryConfigurationPropertyIsAForwarder()
    {
        string[] notConfiguration =
        [
            "Options", "Nodes", "Edges", "Annotations", "Viewport", "Selection",
            "Width", "Height", "Name", "Tag", "Parent", "IsVisualNode", "OwnerWindow",
        ];

        var offenders = typeof(NodeGraph)
            .GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Where(p => p.CanWrite && p.SetMethod!.IsPublic)
            .Where(p => !notConfiguration.Contains(p.Name))
            .Where(p => p.GetCustomAttribute<ObsoleteAttribute>() is null)
            .Select(p => p.Name)
            .OrderBy(n => n)
            .ToList();

        Assert.Empty(offenders);
    }
}
